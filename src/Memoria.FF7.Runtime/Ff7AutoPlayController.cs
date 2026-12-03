using Memoria.FF7.Events;
﻿using Memoria.AutoPlay;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

/// <summary>Shared autoplay lifecycle around a game-native FFVII policy and host-owned presentation.</summary>
public sealed partial class Ff7AutoPlayController(Ff7Session session, Func<Ff7AutoplayDriver, Ff7AutoplayInput> chooseInput, Action? present = null, Action<Ff7SessionSave>? checkpoint = null, TimeProvider? clock = null, Action? advanceTick = null, Func<Ff7Dialogue, int?>? chooseDialogueSelection = null, Func<Ff7Dialogue, bool>? advanceDialoguePresentation = null, Func<bool>? hasReachedGoal = null, Action<bool>? advanceShop = null, Func<string?>? readPlanningProgress = null, Func<string?>? readFrontierProgress = null, Action<Ff7SessionSave>? retainCheckpoint = null)
{
    private readonly Ff7AutoplayDriver driver = new(session);
    private readonly List<string> recent = [];
    private readonly AutoPlayIdleDeadline deadline = new(clock ?? TimeProvider.System, TimeSpan.FromSeconds(10));
    private readonly Ff7AutoPlayTransitionGuard transitions = new();
    private readonly Ff7AutoPlayProgressWatchdog progressWatchdog = new();
    private readonly Ff7AutoPlaySemanticWatchdog semanticWatchdog = new();
    private readonly Ff7AutoPlayMovieProgress movieProgress = new();
    private Ff7SessionSave? lastSafe;

    public bool Running { get; private set; }
    public bool Paused { get; private set; }
    public bool Completed { get; private set; }
    public string? Error { get; private set; }
    public Exception? Failure { get; private set; }
    public string Status => $"{(Completed ? "Completed: " : "")}{(session.World is { } world ? $"World {world.Resources.World}, frame {world.Process.Tick}" : $"{session.Field.Name}, frame {session.Host.Process.Tick}")}, {Steps} steps";
    public long Steps { get; private set; }
    public IReadOnlyList<string> RecentActions => recent.ToArray();
    public Ff7AutoPlayPlanningProgress PlanningProgress => driver.PlanningProgress;

    public void Start()
    {
        Error = null;
        Failure = null;
        Completed = false;
        Running = true;
        Paused = false;
        deadline.Reset();
        transitions.Reset();
        progressWatchdog.Reset();
        semanticWatchdog.Reset();
        movieProgress.Reset();
        CaptureCheckpoint();
    }

    public void Pause()
    {
        Paused = true;
        CaptureCheckpoint();
    }

    public void Resume()
    {
        if (Error is not null)
        {
            throw new InvalidOperationException("Restore the standalone checkpoint after correcting the native failure before resuming.");
        }
        Paused = false;
        deadline.Reset();
        progressWatchdog.Reset();
    }

    public void ResetIdleDeadline()
    {
        // Host pauses exclude elapsed wall time; they do not establish native progress.
        deadline.Reset();
    }

    public void SaveAndStop()
    {
        CaptureCheckpoint();
        Running = false;
    }

    public void Advance(int stepBudget = 256)
    {
        AutoPlayScheduler.Advance(stepBudget, () => Running && !Paused, () =>
        {
            try
            {
                if (PauseCompletedSourceGoal() || UsesManualScene() || CompleteIfReached())
                {
                    return;
                }
                if (TryAdvanceMinigame())
                {
                    return;
                }
                if (session.Shop is { Phase: not Ff7ShopPhase.Completed } shop)
                {
                    present?.Invoke();
                    RememberPreStep();
                    ObserveProgress($"shop:{shop.RequestId}:{shop.Phase}:{shop.Alpha}:{shop.DisplayedAlpha}:{shop.LastTransaction?.Transaction.Id}");
                    bool cancel = shop.Phase == Ff7ShopPhase.Interactive;
                    AutoPlayRecording.AppendRecent(recent, $"{session.Field.Name} shop {shop.ShopId}:{shop.Tick} {(cancel ? "cancel" : "native callback")}");
                    if (advanceShop is null)
                    {
                        session.AdvanceShop(cancel);
                        session.AdvanceClock(TimeSpan.FromSeconds(1d / 60));
                    }
                    else
                    {
                        advanceShop(cancel);
                    }
                    Steps++;
                    semanticWatchdog.NativeAdvanced();
                    if (session.Shop?.Phase == Ff7ShopPhase.Completed)
                    {
                        CaptureCheckpoint();
                    }
                    return;
                }
                bool continuingTick = session.HasPendingTick;
                if (!continuingTick)
                {
                    present?.Invoke();
                    if (CompleteIfReached())
                    {
                        return;
                    }
                    ConfirmDefaultDialogueAndNames();
                }
                transitions.Observe(session);
                ObserveSessionProgress();
                driver.BeginPlanningStep();
                Ff7AutoplayInput input = continuingTick ? default : chooseInput(driver);
                if (PauseCompletedSourceGoal() || session.AutoPlayState?.PendingRestore is not null)
                {
                    return;
                }
                if (driver.PlanningPending)
                {
                    return;
                }
                string action = continuingTick ? "resume native cycle" : input.ToString();
                AutoPlayRecording.AppendRecent(recent, AutoPlayRecording.LimitActionText($"{session.Field.Name}:{session.Host.Process.Tick} {action}"));
                long previousGeneration = session.FieldGeneration;
                RememberPreStep();
                if (!continuingTick)
                {
                    driver.Apply(input);
                }
                AdvanceNativeTick();
                if (UsesManualScene() || CompleteIfReached())
                {
                    return;
                }
                if (session.FieldGeneration != previousGeneration)
                {
                    CaptureCheckpoint();
                }
            }
            catch (Exception error)
            {
                Completed = false;
                Failure = error;
                Error = error.ToString();
                Running = false;
                try
                {
                    CaptureCheckpoint(retainPreStep: true);
                }
                catch (Exception checkpointError)
                {
                    Error += Environment.NewLine + "Checkpoint writer: " + checkpointError;
                }
            }
        });
    }

    private bool UsesManualScene()
    {
        return session.Highway is not null || session.Host.Process.Menu is { Mode: 7, Completed: false };
    }

    private bool PauseCompletedSourceGoal()
    {
        if (session.HasPendingTick || session.AutoPlayState is not { SourceGoal.Completed: true, Active: null, Choice: null, PendingRestore: null })
        {
            return false;
        }
        Pause();
        return true;
    }

    private bool CompleteIfReached()
    {
        if (session.HasPendingTick || hasReachedGoal?.Invoke() != true)
        {
            return false;
        }
        SaveAndStop();
        Completed = Failure is null;
        return true;
    }

    private void RememberPreStep()
    {
        if (session.CanCaptureCheckpoint)
        {
            RetainCurrentCheckpoint();
        }
    }

    private void RetainCurrentCheckpoint()
    {
        Ff7SessionSave captured = session.Capture();
        retainCheckpoint?.Invoke(captured);
        lastSafe = captured;
    }

    private void CaptureCheckpoint(bool retainPreStep = false)
    {
        using IDisposable suspended = deadline.Suspend();
        if (!retainPreStep && session.CanCaptureCheckpoint)
        {
            try
            {
                RetainCurrentCheckpoint();
            }
            catch (Exception captureError)
            {
                Failure ??= captureError;
                Error += Environment.NewLine + "Checkpoint capture; retained the last safe native boundary: " + captureError;
                Running = false;
            }
        }
        else if (!retainPreStep && session.CanCaptureSnapshot)
        {
            // The current native battle has no public standalone checkpoint.
            return;
        }

        if (lastSafe is { } snapshot)
        {
            checkpoint?.Invoke(snapshot);
        }
    }

    private void AdvanceNativeTick()
    {
        if (advanceTick is null)
        {
            session.AdvanceTick();
        }
        else
        {
            advanceTick();
        }
        Steps++;
        semanticWatchdog.NativeAdvanced();
    }

    private bool TryAdvanceMinigame()
    {
        int? pending = (session.Host.PendingMinigame?.Command as FieldMinigameCommand)?.Game;
        if (session.Snowboard is null && session.ChocoboRace is null && session.Submarine is null && session.Condor is null && pending is not (1 or 2 or 3 or 4))
        {
            return false;
        }

        present?.Invoke();
        RememberPreStep();
        if (session.Snowboard is { } snowboard)
        {
            ObserveProgress("snowboard:" + snowboard.NativeProgress);
            session.SetSnowboardInput(Ff7SnowboardAutoPlay.ChooseInput(snowboard), 0);
        }
        else if (session.ChocoboRace is { } race)
        {
            string raceProgress = $"chocobo:{race.Phase}:{race.Countdown}:{race.FadeAlpha}:{race.DisplayedFadeAlpha}:{race.RecoveryCount}:" + string.Join(';', race.Racers.Select(racer => $"{racer.Path},{racer.Position},{racer.Stamina},{racer.Placement}"));
            ObserveProgress(raceProgress);
            session.SetChocoboInput(Ff7ChocoboAutoPlay.ChooseInput(race));
        }
        else if (session.Submarine is { } submarine)
        {
            ObserveProgress("submarine:" + submarine.NativeProgress);
            ushort held = Ff7SubmarineAutoPlay.ChooseInput(submarine);
            session.SetSubmarineInput(held, (ushort)(held & ~submarine.PreviousInput));
        }
        else if (session.Condor is { } condor)
        {
            ObserveProgress("condor:" + condor.NativeProgress);
            ushort held = Ff7CondorAutoPlay.ChooseInput(condor);
            session.SetCondorInput(held, (ushort)(held & ~condor.PreviousInput));
        }
        else
        {
            ObserveProgress(pending switch
            {
                1 => "chocobo:pending",
                2 => "snowboard:pending",
                3 => "condor:pending",
                4 => "submarine:pending",
                _ => throw new InvalidOperationException("The selected native minigame has no input owner.")
            });
        }

        long generation = session.FieldGeneration;
        AdvanceNativeTick();
        if (session.FieldGeneration != generation)
        {
            CaptureCheckpoint();
        }
        return true;
    }

    private void ConfirmDefaultDialogueAndNames()
    {
        if (session.World is { } world)
        {
            foreach (Ff7Dialogue dialogue in world.Process.Dialogues.Where(dialogue => !dialogue.Completed && dialogue.AwaitingInput && world.CanConfirmDialogue(dialogue.RequestId)).ToArray())
            {
                Ff7Dialogue selected = chooseDialogueSelection?.Invoke(dialogue) is int selection ? Ff7DialogueCursor.Select(dialogue, selection) : dialogue;
                world.UpdateDialogue(selected);
                if (advanceDialoguePresentation?.Invoke(selected) == true)
                {
                    continue;
                }
                world.UpdateDialogue(Ff7DialogueCursor.Confirm(selected, FieldText.Read(world.Texts[dialogue.Text].Span)));
            }
            return;
        }
        if (session.Host.Process.Menu is { Completed: false, Mode: 14 } saveMenu)
        {
            session.Host.CancelSaveMenu(saveMenu.RequestId);
        }
        if (session.Host.Process.Menu is { Completed: false, Mode: 6 } menu)
        {
            session.CompleteNamingMenu(menu.RequestId, session.Progress.Characters.Single(character => character.Id == menu.Parameter).Name);
        }
        foreach (Ff7Dialogue dialogue in session.Host.Process.Dialogues.Where(dialogue => !dialogue.Completed && dialogue.AwaitingInput && session.Host.CanConfirmDialogue(dialogue.RequestId)).ToArray())
        {
            Ff7Dialogue selected = chooseDialogueSelection?.Invoke(dialogue) is int selection ? Ff7DialogueCursor.Select(dialogue, selection) : dialogue;
            session.Host.UpdateDialogue(selected);
            if (advanceDialoguePresentation?.Invoke(selected) == true)
            {
                continue;
            }
            Ff7Dialogue confirmed = Ff7DialogueCursor.Confirm(selected, FieldText.Read(session.Field.Scripts.Texts[dialogue.Text].Span));
            session.Host.UpdateDialogue(confirmed);
        }
    }
}
