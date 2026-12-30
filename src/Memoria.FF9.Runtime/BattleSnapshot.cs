using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;

[assembly: InternalsVisibleTo("Memoria.FF9.Runtime.Tests")]

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    internal sealed record Snapshot(int Id, bool RandomEncounter, int Pattern, BattleStartType Start, int Frame, int Phase,
        bool Initialized, int Result, bool InResult, int? PendingResult, bool VictoryPose, int? NextMap,
        EventSnapshot Machine, BattleUnit.Snapshot[] Units, BattleRewards.Snapshot Rewards,
        Command[] Queue, Command? Current, BattleAction[] Actions, BattlePerformance.Snapshot? Performance,
        Controls Input, Messages Text, Presentation Visuals, EscapeState Escape, int EidolonOwner, int EidolonAbility, int EidolonTime, bool AwaitingSummon = false, ushort? ReactionCommand = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RequestedGem = null);

    internal sealed record Controls(int Buttons, int X, int? Ready, BattleActionKind Action, int Target, BattleChoice[] Choices,
        int ChoiceIndex, Command? FirstCast, bool Group, bool Aiming, int[]? ReadyOrder = null, bool CommandPanel = false, int? ReturnChoice = null,
        MenuCursor[]? Cursors = null, bool InteractiveMenu = false, bool HelpVisible = false, bool HudHidden = false, bool AutoAttack = false, int ListStart = 0);

    internal sealed record Messages(DialogState? Dialog, DialogWait? Owner, string? Message, bool Title, int Priority, int Duration,
        Dictionary<int, int> Values, int? ScannedSlot, bool Detect, int Page, int Signal, int Choice);

    internal sealed record Presentation(int Camera, BattleCameraSample[] CameraSamples, ScreenFade? Fade, FallState?[] Falls, int NextDeathSound, int OpeningFrame = 0, bool MusicFaded = false, BattleFigure[]? Figures = null, EntryStage Entry = EntryStage.None);
    internal sealed record EscapeState(int Hold, bool Held, bool Queued, bool Flee, int Fade);

    internal Snapshot Capture(bool randomEncounter)
    {
        if (HasGuests)
        {
            throw new InvalidOperationException("A mixed battle must finish before saving.");
        }
        if (Finished || Rewards.Paid)
        {
            throw new InvalidOperationException("The finished battle is no longer an active encounter.");
        }

        // Both event machines refer to the same global storage in the field save.
        EventSnapshot machine = _machine.Capture() with { Globals = [] };
        Controls input = new(_previousButtons, _previousX, ReadySlot, SelectedAction, SelectedTarget, [.. _choices],
            ChoiceIndex, _firstCast, _group, _aiming, [.. _readyOrder], _commandPanel, _returnChoice,
            [.. _menuCursors], _interactiveMenu, HelpVisible, HudHidden, AutoAttack, ListStart);
        Messages text = new(Dialog, _messageOwner, BattleMessage, BattleTitle, _messagePriority, _messageDuration,
            new(MessageValues), ScannedSlot, _detectItems, _inspectionPage, _signal, _choice);
        Presentation visuals = new(Camera, cameraSamples.Skip(cameraIndex).ToArray(), Fade,
            _knockouts.Select(track => track?.Capture()).ToArray(), _nextDeathSound, OpeningFrame, MusicFaded, [.. figures], entryStage);
        EscapeState escape = new(_escapeHold, _escapeHeld, _escapeQueued, _flee, _escapeFade);
        return new Snapshot(Resources.Id, randomEncounter, PatternIndex, StartType, Frame, Phase,
            _initialized, Result, _inResult, _pendingResult, VictoryPose, NextMap, machine,
            Units.Select(unit => unit.Capture()).ToArray(), Rewards.Capture(Resources.Scene),
            [.. _commands], _currentCommand, [.. _actions], Performance?.Capture(), input, text, visuals, escape,
            _eidolonOwner, _eidolonAbility, _eidolonTime, _awaitingSummon, _reactionCommand, _requestedGem);
    }

    internal static Ff9Battle Restore(Ff9Resources resources, GameProgress progress, byte[] globals, Snapshot saved, bool retainEffectGraphics)
    {
        if (progress.LastBattle != saved.Id || saved.Frame < 0 || saved.Frame > progress.Ticks ||
            saved.Phase is not (ScriptPhase or ActivePhase or EscapePhase or DefeatPhase or ClosePhase))
        {
            throw new InvalidDataException("Invalid saved battle encounter.");
        }
        return new Ff9Battle(resources.LoadBattle(saved.Id), progress, resources.Party, globals, null, saved.Pattern, saved, retainEffectGraphics)
        {
            RandomEncounter = saved.RandomEncounter
        };
    }

    private void RestoreState(Snapshot saved)
    {
        if (saved.Units?.Length != Units.Count || saved.Units.Any(unit => unit == null) ||
            saved.Machine?.Globals?.Length != 0 || saved.Rewards == null || saved.Queue == null || saved.Actions == null ||
            saved.Input?.Choices == null || saved.Text?.Values == null || saved.Visuals?.Falls?.Length != _knockouts.Length ||
            saved.Visuals.CameraSamples == null || saved.Escape == null || saved.Current.HasValue != (saved.Performance != null))
        {
            throw new InvalidDataException("Incomplete battle snapshot.");
        }
        _machine.Restore(saved.Machine with { Globals = _machine.Globals });
        _initialized = saved.Initialized;
        Phase = saved.Phase;
        Result = saved.Result;
        _inResult = saved.InResult;
        _pendingResult = saved.PendingResult;
        VictoryPose = saved.VictoryPose;
        NextMap = saved.NextMap;
        Rewards = BattleRewards.Restore(Resources.Scene, saved.Rewards);
        if (!Enum.IsDefined(saved.Visuals.Entry) || saved.Visuals.OpeningFrame < 0 || saved.Visuals.OpeningFrame > int.MaxValue - saved.Frame)
        {
            throw new InvalidDataException("Invalid entry camera state.");
        }
        OpeningFrame = saved.Visuals.OpeningFrame;
        entryStage = saved.Visuals.Entry;

        if (saved.Performance != null)
        {
            RestorePerformance(saved.Performance, saved.Current!.Value, saved.Frame, saved.Units);
        }
        Frame = saved.Frame;
        for (int i = 0; i < Units.Count; i++)
        {
            Units[i].Restore(saved.Units[i], _slots);
        }
        _currentCommand = saved.Current;
        foreach (Command queued in saved.Queue)
        {
            ValidateCommand(queued);
            _commands.Enqueue(queued);
        }
        _actions.AddRange(saved.Actions);

        RestoreControls(saved.Input);
        RestoreText(saved.Text);
        RestoreVisuals(saved.Visuals);
        (_escapeHold, _escapeHeld, _escapeQueued, _flee, _escapeFade) = saved.Escape;
        _eidolonOwner = saved.EidolonOwner;
        _eidolonAbility = saved.EidolonAbility;
        _eidolonTime = saved.EidolonTime;
        _awaitingSummon = saved.AwaitingSummon;
        _reactionCommand = saved.ReactionCommand ?? (saved.Current is { } current ? PackCommand(current) : (ushort)0);
        _requestedGem = saved.RequestedGem;
    }

    private void ValidateCommand(Command command)
    {
        if (!Enum.IsDefined(command.Kind) || (uint)command.Slot >= _slots.Length || _slots[command.Slot] == null ||
            (uint)command.TargetMask > byte.MaxValue || (uint)command.Ability > byte.MaxValue)
        {
            throw new InvalidDataException("Invalid saved battle command.");
        }
    }

    private void RestorePerformance(BattlePerformance.Snapshot saved, Command active, int frame, BattleUnit.Snapshot[] current)
    {
        BattlePerformance.Launch launch = saved.Opening;
        if (launch?.Actors?.Length != Units.Count || launch.Action == null || launch.Action.Slot != active.Slot ||
            launch.Action.Kind != active.Kind || launch.Action.Ability != active.Ability || launch.Action.Frame < 0 ||
            saved.Timing == null || frame <= saved.Timing.Start || frame > saved.Timing.End ||
            saved.Reflection != null && saved.Reflection.Counts?.Length != _slots.Length)
        {
            throw new InvalidDataException("Invalid saved command timing.");
        }
        ValidateCommand(launch.Command);
        ValidateCommand(active);

        // Only regenerate the immutable animation, sound and impact schedule from the
        // installed resources. Dispatch starts at the saved frame, so neither the
        // command's costs nor callbacks preceding that frame can run a second time.
        Frame = launch.Action.Frame;
        for (int i = 0; i < Units.Count; i++)
        {
            Units[i].StartsPaused = current[i].StartsPaused;
            Units[i].RestorePose(launch.Actors[i], _slots, current[i].AttachmentBone);
        }
        Performance = new BattlePerformance(this, launch.Action, saved.Reflection, launch.Command, saved.Timing, launch)
        {
            ItemSpent = saved.ItemSpent,
            Miss = saved.Miss,
            Sacrifice = saved.Sacrifice
        };
        if (Performance.Timing != saved.Timing)
        {
            throw new InvalidDataException("The installed battle sequence no longer matches the saved command.");
        }
        Performance.RestoreScreen(saved.Still, frame);
    }

    private void RestoreControls(Controls input)
    {
        if (input.Ready is int slot && ((uint)slot >= 4 || _slots[slot] == null) ||
            input.Target != -1 && ((uint)input.Target >= _slots.Length || _slots[input.Target] == null) ||
            (uint)input.ChoiceIndex >= Math.Max(1, input.Choices.Length) ||
            input.ReturnChoice is int previous && (!input.CommandPanel || (uint)previous >= input.Choices.Length))
        {
            throw new InvalidDataException("Invalid battle menu selection.");
        }
        if (input.FirstCast is Command first)
        {
            ValidateCommand(first);
        }
        _previousButtons = input.Buttons;
        _previousX = input.X;
        if (input.ReadyOrder is { } order)
        {
            if (order.Length > 4 || order.Any(id => (uint)id >= 4 || _slots[id] == null) || order.Distinct().Count() != order.Length ||
                (order.Length == 0 ? input.Ready.HasValue : order[0] != input.Ready))
            {
                throw new InvalidDataException("Invalid ready party order.");
            }
            _readyOrder.AddRange(order);
        }
        else if (input.Ready is int active)
        {
            // Older saves recorded the current actor only. Other full
            // gauges used physical party order on the next handoff.
            _readyOrder.Add(active);
            _readyOrder.AddRange(Units.Where(unit => unit.Slot != active && ReadyForInput(unit)).Select(unit => unit.Slot));
        }
        SelectedAction = input.Action;
        SelectedTarget = input.Target;
        _choices.AddRange(input.Choices);
        ChoiceIndex = input.ChoiceIndex;
        _firstCast = input.FirstCast;
        _group = input.Group;
        _aiming = input.Aiming;
        _commandPanel = input.CommandPanel;
        _returnChoice = input.ReturnChoice;
        if (input.Cursors is { } cursors)
        {
            if (cursors.Length != _menuCursors.Length || cursors.Any(cursor => (uint)cursor.Row >= CommandRowCount || cursor.Side is not (0 or 4 or 7) || cursor.FirstAbility < 0 || cursor.SecondAbility < 0 || cursor.Item < 0))
            {
                throw new InvalidDataException("Invalid battle cursor memory.");
            }
            cursors.CopyTo(_menuCursors, 0);
        }
        _interactiveMenu = input.InteractiveMenu || input.CommandPanel;
        _tranceMenu = TranceMenu;
        HelpVisible = input.HelpVisible;
        HudHidden = input.HudHidden;
        AutoAttack = input.AutoAttack;
        ListStart = Math.Clamp(input.ListStart, 0, ChoiceIndex);
    }

    private void RestoreText(Messages text)
    {
        if (text.Duration < 0 || text.ScannedSlot is int slot && ((uint)slot >= _slots.Length || _slots[slot] == null))
        {
            throw new InvalidDataException("Invalid battle message.");
        }
        _signal = text.Signal;
        _choice = text.Choice;
        _messageOwner = text.Owner;
        BattleMessage = text.Message;
        BattleTitle = text.Title;
        _messagePriority = text.Priority;
        _messageDuration = text.Duration;
        foreach ((int key, int value) in text.Values)
        {
            MessageValues.Add(key, value);
        }
        if (text.Dialog != null)
        {
            RestoreDialog(text.Dialog);
        }
        ScannedSlot = text.ScannedSlot;
        _detectItems = text.Detect;
        _inspectionPage = text.Page;
    }

    private void RestoreVisuals(Presentation visuals)
    {
        Camera = visuals.Camera;
        if (visuals.CameraSamples.Any(sample => sample.Matrix?.Length != 13 || sample.Matrix.Any(value => !float.IsFinite(value))))
        {
            throw new InvalidDataException("Invalid saved battle camera.");
        }
        cameraSamples = visuals.CameraSamples;
        Fade = visuals.Fade;
        for (int i = 0; i < _knockouts.Length; i++)
        {
            if (visuals.Falls[i] is { } fall)
            {
                _knockouts[i] = KnockoutTrack.Restore(this, Unit(i), fall);
            }
        }
        _nextDeathSound = visuals.NextDeathSound;
        MusicFaded = visuals.MusicFaded;
        RestoreFigures(visuals.Figures);
    }
}
