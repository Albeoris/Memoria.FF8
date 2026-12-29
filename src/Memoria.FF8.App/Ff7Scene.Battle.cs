using System.Collections.Immutable;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework;

using BattlePointerRow = (Memoria.FF8.Ui.UiRect Bounds, int Owner, (Memoria.FF7.Runtime.Ff7BattleCommand Command, string Name)? Category, int? Argument, (int Slot, int Identity)? Target);

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private LgpArchive? battleArchive;
    private Ff7Installation? battleModelResources;
    private Ff7BattleRenderer.ArenaResourceCache? battleArenaResources;
    private LgpArchive? battleMagicArchive;
    private PcTexture? battleCureTexture;
    private PcTexture? battleGrenadeTexture;
    private Ff7BattleRenderer? battleRenderer;
    private CrossoverArenaSurfaceCapture? arenaSurfaceCapture;
    private GpuTriangleRenderer? battleCopyRenderer;
    private (Ff7BattleSession Battle, long Tick, NativeBattleEffectPresentation Effect, long Callback, Ff7BattleRenderFrame Frame)? completedBattleDraw;
    private Ff7BattleSession? presentedBattle;
    private readonly CrossoverGuardianMotionTimeline guardianMotion = new();
    private (SceneCameraPlacement Camera, long Callback, float Alpha)? presentedGuardianMotion;
    private ExactGuardianScene? exactGuardianScene;
    internal (long Callback, float Alpha)? PresentedInterpolatedGuardian => presentedGuardianMotion is { Alpha: > 0 and < 1 } motion ? (motion.Callback, motion.Alpha) : null;
    internal bool ReusedExactGuardianScene { get; private set; }
    private readonly record struct ExactGuardianScene(NativeBattleEffectPresentation Owner, long Callback, long Tick, Rectangle Bounds, SceneCameraPlacement Camera, bool CaptureActorBounds, bool Smoothing, long ImageVersion);
    private BattleMenuView? battleMenuView;
    private List<Ff7BattleActorState>? orderedBattleTargets;
    private BattleTargetRow[] battleTargetRows = [];
    private Ff7BattleCommandOption? selectedBattleCommand;
    private (Ff7BattleCommand Command, Ff7BattleSelection First)? firstBattleSelection;
    private DeferredBattleConfirmation? deferredBattleConfirmation;
    private (Ff7BattleCommand Command, string Name)? battleCommandPage;
    private const int PreviousGuestBattlePagePointer = -1;
    private const int NextGuestBattlePagePointer = -2;
    private Ff7BattleCommandOption? unavailableBattleCommand;
    private UiRect unavailableBattleDismissBounds;
    private Ff7BattleGuestAbilityFailure? presentedGuestAbilityFailure;
    private Ff7BattleGuestAbilityFailure? acknowledgedGuestAbilityFailure;
    private bool battleTargetGroup;
    private int? battleInputOwner;
    private bool battleCommandOpenSoundPlayed;
    private readonly BattleCursorMemory<(int Slot, int Character), (Ff7BattleCommand Command, string Name), BattleCursorChoice> battleCursor = new();
    private sealed record BattleCursorChoice(int Action, int TargetSlot, int TargetIdentity, bool Group);
    private (Ff7BattleCommand Command, string Name)? highlightedBattleCategory;
    private int? highlightedBattleArgument;
    private (int Slot, int Identity)? highlightedBattleTarget;
    private bool battlePointerPressed;
    private Point battlePointerPosition;
    private readonly List<BattlePointerRow> battlePointerRows = [];
    internal IReadOnlyList<BattlePointerRow> BattlePointerRows => battlePointerRows;
    internal bool BattleTargetConfirmationPending => deferredBattleConfirmation is not null;
    internal string? BattleCommandRejectionReason => unavailableBattleCommand?.UnsupportedReason;
    private Ff7BattleCommandOption[]? guestCapabilityPage;
    private ImmutableHashSet<CrossoverMenuChoice>? guestCapabilityOptions;
    private bool pendingLimitConfirm;
    private BattleSmartAttackPreview? displayedGuestSmartPreview;

    private bool ForceGuestPhysical => (sharedInput.HeldFieldButtons & 3) == 1;

    private BattleSmartAttackPreview? GuestAttackPreview(int owner, Ff7BattleCommandOption command, int target)
    {
        return command.Command == Ff7BattleCommand.Attack ? mixedCombat?.GuestAt(owner)?.PreviewSmartAttack(target, ForceGuestPhysical) : null;
    }

    private void UpdateBattle(GameTime gameTime, Ff7BattleSession battle)
    {
        Ff7Session session = Session!;
        EnsureMixedBattle(battle);
        if (AdvanceBattleResultsExit(gameTime, session, battle))
        {
            return;
        }
        bool mouseHeld = pointerState.LeftButton == ButtonState.Pressed;
        bool mouseClicked = mouseHeld && !battlePointerPressed;
        battlePointerPressed = mouseHeld;
        if (mixedCombat?.ActiveGuest is { ScanOwnsPresentation: true } scanGuest)
        {
            ushort buttons = (ushort)(sharedInput.HeldFieldButtons & 0xF000);
            if (scanGuest.VisibleScan is not null && (semanticInput.Confirm || semanticInput.Cancel || mouseClicked || autoPlay is { Running: true, Paused: false }))
            {
                buttons |= 0x40;
            }
            scanGuest.PublishScanInput(buttons);
            AdvanceBattleTime(gameTime, battle, escapeHeld: false);
            return;
        }
        if (battle.PartyChangePending)
        {
            ReadPartyChange(battle, mouseClicked);
            UpdateAudio();
            return;
        }
        if (battle.PartyChangeAccepted && battle.ResultReady)
        {
            SettlePresentedBattle(session, battle);
            return;
        }
        if (TryAdvanceAutoPlayBattle(gameTime, battle))
        {
            return;
        }
        mixedCombat?.SetMenuInterest(ReadGuestMenuInterest(battle));
        mixedCombat?.PrepareCommandCapabilities();
        if (UpdateEnemyScan(battle, gameTime.ElapsedGameTime.TotalSeconds, mouseClicked))
        {
            UpdateAudio();
            return;
        }
        if (battle.Outcome != Ff7BattleOutcome.Fighting)
        {
            if (!battle.ResultReady)
            {
                AdvanceBattleTime(gameTime, battle, escapeHeld: false);
                return;
            }
            UpdateAudio();
            if (battle.Outcome == Ff7BattleOutcome.Victory)
            {
                PrepareBattleResult(session);
                if (semanticInput.MenuPage < 0 || semanticInput.MenuHorizontal < 0)
                {
                    battleResults!.MoveBack();
                    return;
                }
                if (semanticInput.MenuPage > 0 || semanticInput.MenuHorizontal > 0)
                {
                    battleResults!.MoveNext();
                    return;
                }
                if (semanticInput.Confirm && battleResults!.MoveNext())
                {
                    return;
                }
            }
            if (semanticInput.Confirm)
            {
                ConfirmPresentedBattleResult(session, battle);
            }
            return;
        }
        if (ShowGuestAbilityFailure(battle))
        {
            UpdateAudio();
            return;
        }
        if (ReadUnavailableBattleCommand(mouseClicked))
        {
            UpdateAudio();
            return;
        }
        if (ReadGuestLimitProcess(gameTime.ElapsedGameTime, mouseHeld, mouseClicked))
        {
            AdvanceBattleTime(gameTime, battle, escapeHeld: false);
            ShowGuestAbilityFailure(battle);
            return;
        }
        if (CurrentBattleAtbMode == BattleAtbMode.TurnBased && sharedInput.BattleAdvanceTurnRequested)
        {
            battle.AdvanceTurn();
        }
        else if (IsBattleHudVisible && sharedInput.GameMenuRequested && battleCommandPage is null && selectedBattleCommand is null)
        {
            battle.CycleReadyPlayer();
        }
        SynchronizeBattleCommandOwner(battle);
        UpdateGuestLimitReveal(gameTime.ElapsedGameTime);
        if (battleInputOwner is int owner && IsBattleHudVisible)
        {
            ReadBattleCommand(battle, owner, mouseClicked);
        }
        else if (battle.CaitSlotsSelecting)
        {
            ReadCaitSlots(battle, mouseClicked);
        }
        else if (battle.BeatRushSelecting)
        {
            if (semanticInput.Cancel)
            {
                battle.CancelBeatRush();
                pendingLimitConfirm = false;
            }
            else
            {
                pendingLimitConfirm |= semanticInput.Confirm;
            }
        }
        if (unavailableBattleCommand is not null || displayedEnemyScan is not null)
        {
            UpdateAudio();
            return;
        }
        bool escapeHeld = IsBattleEscapeHeld(sharedInput.HeldFieldButtons);
        ReadMixedTrigger();
        AdvanceBattleTime(gameTime, battle, escapeHeld);
        ShowGuestAbilityFailure(battle);
        if (ReferenceEquals(Session?.Battle, battle) && battle.Outcome == Ff7BattleOutcome.Fighting)
        {
            SynchronizeBattleCommandOwner(battle);
            PlayBattleCommandOpenSound(battle);
        }
    }

    private int partyChangeRow;

    private void ReadPartyChange(Ff7BattleSession battle, bool mouseClicked)
    {
        bool automatic = autoPlay is { Running: true, Paused: false };
        int? clicked = mouseClicked ? battlePointerRows.FirstOrDefault(row => row.Owner == -1 && row.Bounds.Contains(pointerState.X, pointerState.Y)).Argument : null;
        if (semanticInput.MenuVertical != 0)
        {
            partyChangeRow ^= 1;
            PlayBattleCursorMoveSound();
        }
        if (automatic || semanticInput.Confirm || semanticInput.Cancel || clicked is not null)
        {
            battle.AnswerPartyChange(automatic || !semanticInput.Cancel && (clicked ?? partyChangeRow) == 1);
            partyChangeRow = 0;
            sharedInput.SuppressHeldUiInput();
        }
    }

    private void SynchronizeBattleCommandOwner(Ff7BattleSession battle)
    {
        int? readyPlayer = battle.ReadyPlayer;
        if (battleInputOwner == readyPlayer)
        {
            return;
        }
        battleInputOwner = readyPlayer;
        firstBattleSelection = null;
        battleCommandOpenSoundPlayed = false;
        highlightedBattleCategory = null;
        if (readyPlayer is int ready && PresentationPreferences.CursorMemory && battleCursor.TryGetCommand(BattleCursorActor(battle, ready), out var remembered))
        {
            highlightedBattleCategory = remembered;
        }
        highlightedBattleArgument = null;
        highlightedBattleTarget = null;
        battleCommandPage = null;
        ResetGuestScanCommand();
        ResetGuestLimitMenu();
        battleMagicCastCount = 1;
        battleMagicCastCountSelected = false;
        selectedBattleCommand = null;
        deferredBattleConfirmation = null;
    }

    private void PlayBattleCommandOpenSound(Ff7BattleSession battle)
    {
        if (audioEnabled && !battleCommandOpenSoundPlayed && battleInputOwner is int owner && IsBattleHudVisible && displayedEnemyScan is null && unavailableBattleCommand is null && InputLimitProcess is null && !battle.BeatRushSelecting && selectedBattleCommand is null && battleCommandPage is null && ReadBattleMenu(battle, owner).Groups.Length > 0)
        {
            PlayCachedBattleSound(2, 64);
            battleCommandOpenSoundPlayed = true;
        }
    }

    private void PlayBattleCursorMoveSound()
    {
        if (audioEnabled && IsBattleHudVisible)
        {
            PlayCachedBattleSound(1, 64);
        }
    }

    internal static bool IsBattleEscapeHeld(ushort sharedButtons)
    {
        return (sharedButtons & 0x03) == 0x03;
    }

    private bool ReadUnavailableBattleCommand(bool mouseClicked)
    {
        if (unavailableBattleCommand is null)
        {
            return false;
        }
        if (semanticInput.Confirm || semanticInput.Cancel || mouseClicked && unavailableBattleDismissBounds.Contains(pointerState.X, pointerState.Y))
        {
            acknowledgedGuestAbilityFailure = presentedGuestAbilityFailure;
            unavailableBattleCommand = null;
            unavailableBattleDismissBounds = default;
        }
        return true;
    }

    private bool ShowGuestAbilityFailure(Ff7BattleSession battle)
    {
        if (battle.GuestAbilityFailure is not { } failure || ReferenceEquals(failure, presentedGuestAbilityFailure))
        {
            return false;
        }
        presentedGuestAbilityFailure = failure;
        Ff7BattleCommandOption? option = battle.Commands(failure.ActorSlot).FirstOrDefault(candidate => candidate.Command == Ff7BattleCommand.Magic && candidate.Argument == failure.Ability);
        CrossoverGuestHostActions? guest = mixedCombat?.GuestAt(failure.ActorSlot);
        string? originName = failure.Ability == 0 ? guest?.ReadEquippedBattleCommands().FirstOrDefault(binding => binding.Command is 1 or 12)?.Name : guest?.MagicName(failure.Ability);
        string name = option?.DisplayName ?? originName ?? "Ability unavailable";
        unavailableBattleCommand = new(Ff7BattleCommand.Magic, failure.Ability, 0, true, false) { DisplayName = name, UnsupportedReason = failure.Reason };
        selectedBattleCommand = null;
        return true;
    }

    internal BattleWaitInteraction CurrentGuestBattleInteraction => BattleMenuInteraction.Read(selectedBattleCommand is not null || SelectingGuestScanTargets,
        battleCommandPage is not null && battleCommandPage != GuestScanCategory, battleCommandPage == GuestMagicCategory && battleMagicCastCountSelected);

    private void AdvanceBattleTime(GameTime gameTime, Ff7BattleSession battle, bool escapeHeld)
    {
        Ff7Session session = Session!;
        session.AdvanceClock(gameTime.ElapsedGameTime, gameElapsed: gameTime.ElapsedGameTime * sharedClock.SpeedMultiplier);
        tickRemainder += sharedClock.Advance(TimeSpan.FromSeconds(Math.Min(gameTime.ElapsedGameTime.TotalSeconds, 0.25)), SceneKind.Field, battle: true).TotalSeconds;
        bool turnBased = CurrentBattleAtbMode == BattleAtbMode.TurnBased;
        const double tickDuration = 1d / Ff7BattleSession.LogicUpdatesPerSecond;
        while (tickRemainder >= tickDuration && !battle.ResultReady && !battle.PartyChangePending)
        {
            tickRemainder -= tickDuration;
            bool selectingTarget = selectedBattleCommand is not null || SelectingGuestScanTargets;
            battle.SetCameraMenuPhase(selectingTarget ? (short)0 : (short)-1);
            using IDisposable? sceneDraw = RetainCompletedBattleDraw(battle);
            long previousTick = battle.Tick;
            session.AdvanceTick(advanceClock: false, waitForBattleCommand: CurrentGuestBattleInteraction != BattleWaitInteraction.Commands, confirmBattleLimit: pendingLimitConfirm, escapeBattleHeld: escapeHeld, turnBasedBattle: turnBased);
            pendingLimitConfirm = false;
            if (!ReferenceEquals(session.Battle, battle))
            {
                ResetBattlePresentation();
                if (session.Battle is { } successor)
                {
                    EnsureMixedBattle(successor);
                }
                break;
            }
            mixedCombat?.PublishVibration(previousTick);
            if (mixedCombat?.ActiveGuest?.ScanOwnsPresentation != true && UpdateEnemyScan(battle, 0) ||
                battle.GuestAbilityFailure is { } failure && !ReferenceEquals(failure, presentedGuestAbilityFailure))
            {
                break;
            }
        }
        UpdateAudio();
    }

    private void ReadBattleCommand(Ff7BattleSession battle, int owner, bool mouseClicked)
    {
        bool spellListHovered = (battleCommandPage == GuestDrawCategory || battleCommandPage == GuestMagicCategory) && selectedBattleCommand is null && battlePointerPosition != pointerState.Position;
        battlePointerPosition = pointerState.Position;
        var pointed = mouseClicked || spellListHovered ? battlePointerRows.FirstOrDefault(row => row.Owner == owner && row.Bounds.Contains(pointerState.X, pointerState.Y)) : default;
        var clicked = mouseClicked ? pointed : default;
        if (ReadGuestScanCommand(battle, owner, clicked.Category == GuestScanCategory, clicked.Argument, clicked.Target) ||
            ReadGuestDrawSelection(battle, owner, pointed.Category == GuestDrawCategory ? pointed.Argument : null, mouseClicked) ||
            ReadGuestMagicSelection(battle, owner, pointed.Category == GuestMagicCategory && pointed.Target is null && (pointed.Argument >= 0 || mouseClicked) ? pointed.Argument : null, mouseClicked) ||
            ReadGuestLimitSelection(battle, owner, clicked.Category, clicked.Argument, clicked.Target))
        {
            return;
        }
        if (selectedBattleCommand is { } selected)
        {
            if (semanticInput.Cancel)
            {
                deferredBattleConfirmation = null;
                if (!CancelGuestMagicSelection())
                {
                    selectedBattleCommand = null;
                }
                return;
            }
            Ff7BattleCommandOption? current = RefreshBattleTargetOption(firstBattleSelection is null ? battle.Commands(owner) : ReadBattleMenu(battle, owner).Options, selected);
            if (current?.UnsupportedReason is not null)
            {
                deferredBattleConfirmation = null;
                selectedBattleCommand = null;
                unavailableBattleCommand = current;
                return;
            }
            if (current is null || (current.CandidateTargets ?? current.ValidTargets) == 0)
            {
                if (deferredBattleConfirmation is not null)
                {
                    unavailableBattleCommand = selected with { UnsupportedReason = "The selected action no longer has a valid target." };
                }
                deferredBattleConfirmation = null;
                selectedBattleCommand = null;
                return;
            }
            List<Ff7BattleActorState> targets = BattleTargets(battle, current);
            if (targets.Count == 0)
            {
                if (deferredBattleConfirmation is not null)
                {
                    unavailableBattleCommand = selected with { UnsupportedReason = "The selected target is no longer available." };
                }
                deferredBattleConfirmation = null;
                selectedBattleCommand = null;
                return;
            }
            selectedBattleCommand = current;
            SynchronizeGuestMagicSelection(battle, owner, current);
            bool groupChanged = current.GroupUses > 0 && semanticInput.MenuPage != 0;
            if (groupChanged)
            {
                battleTargetGroup = !battleTargetGroup;
            }
            int direction = semanticInput.MenuVertical != 0 ? semanticInput.MenuVertical : semanticInput.MenuHorizontal;
            int previous = targets.FindIndex(target => BattleTargetIdentity(target) == highlightedBattleTarget);
            int pointer = clicked.Target is { } hit && clicked.Argument == current.Argument && clicked.Category == BattleCategory(current)
                ? targets.FindIndex(target => BattleTargetIdentity(target) == hit) : -1;
            bool confirm = pointer >= 0 || (highlightedBattleTarget is null || previous >= 0 || direction != 0) && semanticInput.Confirm;
            if (direction != 0 || semanticInput.MenuPage != 0 || pointer >= 0)
            {
                deferredBattleConfirmation = null;
            }
            int targetIndex = pointer >= 0 ? pointer : MoveBattleChoice(Math.Max(0, previous), targets.Count, direction);
            Ff7BattleActorState target = targets[targetIndex];
            highlightedBattleTarget = BattleTargetIdentity(target);
            if (groupChanged || targetIndex != Math.Max(0, previous))
            {
                PlayBattleCursorMoveSound();
            }
            int targetSlot = target.Actor.Slot;
            if (previous != targetIndex && battle.IsGuestTargetCapabilityPending(owner, current.Command, current.Argument, targetSlot))
            {
                battle.PrioritizeGuestTargetCapability(owner, current.Command, current.Argument, targetSlot);
            }
            bool useAll = battleTargetGroup && current.GroupUses > 0;
            ushort mask = SelectedBattleTargetMask(current, targetSlot, useAll);
            DeferredBattleConfirmation? waiting = deferredBattleConfirmation;
            if (waiting is not null && !waiting.Matches(battle, owner, current, target, mask, useAll, targets))
            {
                deferredBattleConfirmation = null;
                unavailableBattleCommand = current with { UnsupportedReason = "The selected target or action changed while its availability was being checked." };
                return;
            }
            BattleSmartAttackPreview? preview = GuestAttackPreview(owner, current, targetSlot);
            BattleSmartAttackPreview? previousPreview = displayedGuestSmartPreview;
            displayedGuestSmartPreview = preview;
            bool submitted = false;
            string? refusal = null;
            if (CanConfirmGuestMagicSelection(current) && (semanticInput.CardChallenge || sharedInput.UiDetailRequested))
            {
                deferredBattleConfirmation = null;
                submitted = battle.SubmitMagicSequence(owner, current.Argument, battleMagicTargets, battleMagicTargetGroups);
            }
            else if (confirm && waiting is null && current.Command == Ff7BattleCommand.Magic && battleMagicCastCount == 1 &&
                battle.TrySubmitConfirmedGuestMagic(owner, current.Argument, mask, useAll, out refusal))
            {
                submitted = true;
            }
            else if (refusal is not null)
            {
                unavailableBattleCommand = current with { UnsupportedReason = refusal };
                return;
            }
            else if (confirm || waiting is not null)
            {
                if (targets.Any(candidate => (mask & 1 << candidate.Actor.Slot) != 0 && battle.IsGuestTargetCapabilityPending(owner, current.Command, current.Argument, candidate.Actor.Slot)))
                {
                    if (waiting is null)
                    {
                        deferredBattleConfirmation = new(battle, owner, current, target, mask, useAll, targets);
                        foreach (Ff7BattleActorState candidate in targets)
                        {
                            if ((mask & 1 << candidate.Actor.Slot) != 0 && battle.IsGuestTargetCapabilityPending(owner, current.Command, current.Argument, candidate.Actor.Slot))
                            {
                                battle.PrioritizeGuestTargetCapability(owner, current.Command, current.Argument, candidate.Actor.Slot);
                            }
                        }
                    }
                    return;
                }
                deferredBattleConfirmation = null;
                string? reason = targets.Where(target => (mask & 1 << target.Actor.Slot) != 0).Select(target => battle.GuestAbilityTargetUnsupportedReason(owner, current.Command, current.Argument, target.Actor.Slot)).FirstOrDefault(reason => reason is not null);
                if (reason is not null)
                {
                    unavailableBattleCommand = current with { UnsupportedReason = reason };
                    return;
                }
                int previousCastCount = battleMagicTargets.Count;
                if (preview is not null)
                {
                    bool displayed = previousPreview is not { } displayedPreview || displayedPreview.ActorId != preview.ActorId || displayedPreview.TargetIndex != targetSlot || displayedPreview.ForcePhysical != preview.ForcePhysical || displayedPreview == preview;
                    submitted = displayed && mixedCombat!.GuestAt(owner)!.SubmitSmartAttack(preview);
                }
                else if (firstBattleSelection is { } pending)
                {
                    submitted = pending.Command == current.Command && battle.SubmitDoubleCommand(owner, current.Command, pending.First, new(current.Argument, mask, useAll));
                }
                else if (battle.CanUseDoubleCommand(owner, current.Command, current.Argument))
                {
                    Ff7BattleSelection first = new(current.Argument, mask, useAll);
                    IReadOnlyList<Ff7BattleCommandOption> choices = battle.SecondCommandOptions(owner, current.Command, first);
                    firstBattleSelection = (current.Command, first);
                    selectedBattleCommand = null;
                    highlightedBattleArgument = choices.Any(choice => choice.Argument == first.Argument) ? first.Argument : choices.FirstOrDefault()?.Argument;
                    highlightedBattleTarget = null;
                    return;
                }
                else if (!CollectGuestMagicTarget(battle, owner, current, mask, useAll, out submitted))
                {
                    submitted = current.Command == Ff7BattleCommand.Magic && battle.GuestMagicCastCounts(owner, current.Argument).Count > 1
                        ? battle.SubmitMagicSequence(owner, current.Argument, [mask], [useAll])
                        : battle.Submit(owner, current.Command, current.Argument, mask, useAll);
                }
                if (waiting is not null && !submitted && battleMagicTargets.Count == previousCastCount)
                {
                    unavailableBattleCommand = current with { UnsupportedReason = "The battle could no longer accept this selection." };
                }
            }
            if (submitted)
            {
                deferredBattleConfirmation = null;
                firstBattleSelection = null;
                if (PresentationPreferences.CursorMemory)
                {
                    battleCursor.Remember(BattleCursorActor(battle, owner), BattleCategory(current), new(current.Argument, targetSlot, target.Identity, useAll));
                }
                selectedBattleCommand = null;
                battleCommandPage = null;
            }
            return;
        }
        BattleMenuView menu = ReadBattleMenu(battle, owner);
        if (firstBattleSelection is { } firstChoice && (semanticInput.Cancel || !battle.CanUseDoubleCommand(owner, firstChoice.Command, firstChoice.First.Argument) || !battle.PlayerMenuCommands(owner).Any(option => option.Command == firstChoice.Command && option.Argument == firstChoice.First.Argument && (option.ValidTargets & firstChoice.First.Targets) != 0)))
        {
            highlightedBattleArgument = firstChoice.First.Argument;
            firstBattleSelection = null;
            return;
        }
        if (menu.Groups.Length == 0)
        {
            return;
        }
        if (battleCommandPage is { } page)
        {
            Ff7BattleCommandOption[] actions = menu.OptionsFor(page);
            if (semanticInput.Cancel || !menu.Groups.Any(group => group.Category == page))
            {
                battleCommandPage = null;
                return;
            }
            if (actions.Length == 0)
            {
                return;
            }
            if (page.Command == Ff7BattleCommand.Coin)
            {
                UpdateCoinSelection(battle, owner, actions[0], clicked.Category == page && clicked.Target is null ? clicked.Argument : null);
                return;
            }
            int previousAction = Array.FindIndex(actions, action => action.Argument == highlightedBattleArgument);
            int pointerAction = clicked.Category == page && clicked.Target is null && clicked.Argument is int argument ? Array.FindIndex(actions, action => action.Argument == argument) : -1;
            bool validConfirm = highlightedBattleArgument is null || previousAction >= 0 || semanticInput.MenuHorizontal != 0 || semanticInput.MenuVertical != 0;
            int actionIndex = Math.Max(0, previousAction);
            if (pointerAction >= 0)
            {
                actionIndex = pointerAction;
            }
            else if (menu.Guest is not null)
            {
                int pageDirection = clicked.Category == page && clicked.Target is null ? clicked.Argument switch { PreviousGuestBattlePagePointer => -1, NextGuestBattlePagePointer => 1, _ => 0 } : 0;
                int horizontal = pageDirection != 0 ? pageDirection : semanticInput.MenuPage != 0 ? semanticInput.MenuPage : semanticInput.MenuHorizontal;
                actionIndex = MoveGuestBattlePageChoice(actionIndex, actions.Length, horizontal, semanticInput.MenuVertical);
            }
            else if (page.Command == Ff7BattleCommand.Magic)
            {
                BattleDrawLayout layout = BattleDrawLayout.Calculate(actions.Length);
                (int column, int row) = layout.GetCell(Math.Min(actionIndex, actions.Length - 1));
                column = MoveBattleChoice(column, layout.Columns, semanticInput.MenuHorizontal);
                row = MoveBattleChoice(row, layout.ColumnRows(column), semanticInput.MenuVertical);
                actionIndex = layout.GetIndex(column, row);
            }
            else
            {
                actionIndex = MoveBattleChoice(actionIndex, actions.Length, semanticInput.MenuVertical);
            }
            highlightedBattleArgument = actions[actionIndex].Argument;
            if (actionIndex != Math.Max(0, previousAction))
            {
                PlayBattleCursorMoveSound();
            }
            if (previousAction != actionIndex)
            {
                PrioritizeHighlightedBattleOption(battle, owner, actions[actionIndex]);
            }
            if (pointerAction >= 0 || validConfirm && semanticInput.Confirm)
            {
                SelectBattleAction(battle, owner, actions[actionIndex]);
            }
            return;
        }
        BattleMenuGroup[] groups = menu.Groups;
        int previousCategory = Array.FindIndex(groups, group => group.Category == highlightedBattleCategory);
        int pointerCategory = clicked.Argument is null && clicked.Category is { } categoryHit ? Array.FindIndex(groups, group => group.Category == categoryHit) : -1;
        bool validCategory = highlightedBattleCategory is null || previousCategory >= 0 || semanticInput.MenuVertical != 0;
        int commandIndex = pointerCategory >= 0 ? pointerCategory : MoveBattleChoice(Math.Max(0, previousCategory), groups.Length, semanticInput.MenuVertical);
        BattleMenuGroup selectedGroup = groups[commandIndex];
        highlightedBattleCategory = selectedGroup.Category;
        if (commandIndex != Math.Max(0, previousCategory))
        {
            PlayBattleCursorMoveSound();
        }
        if (pointerCategory >= 0 || validCategory && semanticInput.Confirm)
        {
            var category = selectedGroup.Category;
            if (guestLimitCommandSelected && category.Command == Ff7BattleCommand.Attack && menu.Guest is not null)
            {
                OpenGuestLimit(battle, owner, menu);
            }
            else if (IsGuestDrawCategory(category))
            {
                OpenGuestDraw(battle, owner, menu);
            }
            else if (category == GuestMagicCategory && menu.Guest is not null)
            {
                OpenGuestMagic(battle, owner, menu);
            }
            else if (selectedGroup.OpensSubmenu)
            {
                battleCommandPage = category;
                highlightedBattleArgument = PresentationPreferences.CursorMemory ? battleCursor.Selection(BattleCursorActor(battle, owner), category)?.Action : null;
                if (highlightedBattleArgument is int rememberedArgument && !selectedGroup.Options.Any(option => option.Argument == rememberedArgument && option.UnsupportedReason is null))
                {
                    highlightedBattleArgument = null;
                }
                Ff7BattleCommandOption? first = selectedGroup.Options.FirstOrDefault(option => option.Argument == highlightedBattleArgument) ?? selectedGroup.Options.FirstOrDefault();
                if (first is not null)
                {
                    PrioritizeHighlightedBattleOption(battle, owner, first);
                }
            }
            else if (selectedGroup.Options.FirstOrDefault() is { } action)
            {
                SelectBattleAction(battle, owner, action);
            }
            else
            {
                string reason = SystemTextCatalog.Translate(localizeSystemText, "battle.ui.attack.the.selected.action.is.unavailable", "The selected action is unavailable.");
                unavailableBattleCommand = new(category.Command, 0, 0, true, false) { DisplayName = selectedGroup.Name, UnsupportedReason = reason };
            }
        }
    }

    private CrossoverMenuInterest? ReadGuestMenuInterest(Ff7BattleSession battle)
    {
        if (battle.ReadyPlayer is not int owner || InputLimitProcess is not null)
        {
            return null;
        }
        if (unavailableBattleCommand is not null || mixedCombat?.GuestAt(owner) is null)
        {
            return new(owner, null, null, 0);
        }
        if (selectedBattleCommand is { } selected)
        {
            ushort mask = highlightedBattleTarget is { Slot: int slot }
                ? SelectedBattleTargetMask(selected, slot, battleTargetGroup && selected.GroupUses > 0)
                : selected.CandidateTargets ?? selected.ValidTargets;
            return new(owner, null, GuestMenuChoice(selected), mask);
        }
        BattleMenuView menu = ReadBattleMenu(battle, owner);
        if (battleCommandPage is { } page)
        {
            if (page == GuestDrawCategory || page == GuestScanCategory)
            {
                return new(owner, ImmutableHashSet<CrossoverMenuChoice>.Empty, null, 0);
            }
            Ff7BattleCommandOption[] options = page == GuestMagicCategory && menu.Guest is not null ? menu.MagicOptions(CurrentGuestMagicSection(menu)) : menu.OptionsFor(page, guestLimitFamily);
            if (!ReferenceEquals(options, guestCapabilityPage))
            {
                guestCapabilityPage = options;
                guestCapabilityOptions = options.Select(GuestMenuChoice).ToImmutableHashSet();
            }
            return new(owner, guestCapabilityOptions, null, 0);
        }
        if (highlightedBattleCategory is { Name: "Magic" or "GF" or "Item" } category)
        {
            Ff7BattleCommandOption[] options = menu.OptionsFor(category);
            BattleCursorChoice? remembered = PresentationPreferences.CursorMemory ? battleCursor.Selection(BattleCursorActor(battle, owner), category) : null;
            Ff7BattleCommandOption? next = options.FirstOrDefault(option => option.Argument == remembered?.Action && option.UnsupportedReason is null)
                ?? options.FirstOrDefault(option => option.UnsupportedReason is null);
            if (next is { CapabilityPending: true })
            {
                ushort targets = next.CandidateTargets ?? next.ValidTargets;
                if (targets != 0)
                {
                    int preferred = remembered is { TargetSlot: int slot, TargetIdentity: int identity } && (targets & 1 << slot) != 0 && battle.Actors.Any(actor => actor.Actor.Slot == slot && actor.Identity == identity)
                        ? 1 << slot : targets & (next.DefaultsToEnemies ? 0x3F0 : 7);
                    preferred = preferred == 0 ? targets : preferred;
                    return new(owner, null, GuestMenuChoice(next), checked((ushort)(preferred & -preferred)));
                }
            }
        }
        return new(owner, menu.RootCapabilities, null, 0);
    }

    private static CrossoverMenuChoice GuestMenuChoice(Ff7BattleCommandOption option) => new(option.Command, option.Argument);

    private static ushort SelectedBattleTargetMask(Ff7BattleCommandOption option, int targetSlot, bool useAll)
    {
        if (!useAll && option.SelectSingle)
        {
            return (ushort)(1 << targetSlot);
        }
        ushort mask = option.CandidateTargets ?? option.ValidTargets;
        return option.AllTargets ? mask : (ushort)(mask & (targetSlot < 3 ? 15 : 0x3F0));
    }

    private BattleMenuView ReadBattleMenu(Ff7BattleSession battle, int owner)
    {
        IReadOnlyList<Ff7BattleCommandOption> options = firstBattleSelection is { } pending ? battle.SecondCommandOptions(owner, pending.Command, pending.First) : battle.PlayerMenuCommands(owner);
        CrossoverGuestHostActions? guest = mixedCombat?.GuestAt(owner);
        if (battleMenuView is not { } menu || !ReferenceEquals(menu.Options, options) || menu.Guest != guest)
        {
            battleMenuView = menu = new(options, guest);
        }
        return menu;
    }

    private sealed class BattleMenuView(IReadOnlyList<Ff7BattleCommandOption> options, CrossoverGuestHostActions? guest)
    {
        private ImmutableHashSet<CrossoverMenuChoice>? rootCapabilities;
        private GuestDrawChoice[]? drawStock;
        private GuestDrawChoice[]? drawCast;
        private Dictionary<BattleMagicSection, Ff7BattleCommandOption[]>? categorizedMagic;
        private BattleMagicSection[]? magicSections;
        public IReadOnlyList<Ff7BattleCommandOption> Options { get; } = options;
        public CrossoverGuestHostActions? Guest { get; } = guest;
        public BattleMenuGroup[] Groups { get; } = guest is null ? options.GroupBy(BattleCategory).Select(group => HostBattleMenuGroup(group.Key, group.ToArray())).ToArray() : ReadGuestBattleMenuGroups(options, guest.ReadEquippedBattleCommands(), guest.HasOriginItems);
        public ImmutableHashSet<CrossoverMenuChoice> RootCapabilities => rootCapabilities ??= Groups.Where(group => !group.OpensSubmenu).SelectMany(group => group.Options.Take(1))
            .Concat(LimitFamilies.SelectMany(family => family.Options.Where(option => option.Command == Ff7BattleCommand.Limit))).Select(GuestMenuChoice).ToImmutableHashSet();

        public GuestDrawChoice[] DrawChoices(Ff7BattleSession battle, bool cast)
        {
            return cast ? (drawCast ??= ReadGuestDrawChoices(battle, this, cast: true)) : (drawStock ??= ReadGuestDrawChoices(battle, this, cast: false));
        }

        private Dictionary<BattleMagicSection, Ff7BattleCommandOption[]> CategorizedMagic => categorizedMagic ??= OptionsFor(GuestMagicCategory).OrderBy(option => option.Argument)
            .GroupBy(option => BattleMagicMenu.Classify(Guest!.SpellDefinition(checked((byte)option.Argument)))).ToDictionary(section => section.Key, section => section.ToArray());

        public BattleMagicSection[] MagicSections => magicSections ??= CategorizedMagic.Keys.Order().ToArray();
        public Ff7BattleCommandOption[] MagicOptions(BattleMagicSection section) => CategorizedMagic.GetValueOrDefault(section) ?? [];

        public (BattleLimitFamily Family, string Name, Ff7BattleCommandOption[] Options)[] LimitFamilies { get; } = guest?.ReadLimitMenuFamilies(options) ?? [];

        public Ff7BattleCommandOption[] OptionsFor((Ff7BattleCommand Command, string Name) category, BattleLimitFamily? family = null)
        {
            if (category == GuestLimitCategory && Guest is not null)
            {
                return LimitFamilies.FirstOrDefault(entry => entry.Family == family).Options ?? [];
            }
            foreach (BattleMenuGroup group in Groups)
            {
                if (group.Category == category)
                {
                    return group.Options;
                }
            }
            return [];
        }
    }

    internal readonly record struct BattleMenuGroup((Ff7BattleCommand Command, string Name) Category, string Name, bool OpensSubmenu, Ff7BattleCommandOption[] Options);

    internal static BattleMenuGroup HostBattleMenuGroup((Ff7BattleCommand Command, string Name) category, Ff7BattleCommandOption[] options)
    {
        bool submenu = category.Command is Ff7BattleCommand.Magic or Ff7BattleCommand.EnemySkill or Ff7BattleCommand.Item or Ff7BattleCommand.Summon or Ff7BattleCommand.ControlledEnemy or Ff7BattleCommand.Throw or Ff7BattleCommand.Coin || category.Command is Ff7BattleCommand.Limit or Ff7BattleCommand.Technique && options.Length > 1;
        string name = !submenu && options.Length == 1 ? options[0].DisplayName ?? category.Name : category.Name;
        return new(category, name, submenu, options);
    }

    internal static BattleMenuGroup[] ReadGuestBattleMenuGroups(IReadOnlyList<Ff7BattleCommandOption> options, IReadOnlyList<BattleNativeCommandBinding> equipped, bool hasOriginItems)
    {
        List<BattleMenuGroup> groups = [];
        ILookup<(Ff7BattleCommand Command, string Name), Ff7BattleCommandOption> byCategory = options.ToLookup(BattleCategory);
        foreach (BattleNativeCommandBinding binding in equipped)
        {
            var category = binding.Command switch
            {
                1 or 12 => (Ff7BattleCommand.Attack, "Attack"),
                2 => (Ff7BattleCommand.Magic, "Magic"),
                3 => (Ff7BattleCommand.Magic, "GF"),
                4 => (Ff7BattleCommand.Item, "Item"),
                6 => (Ff7BattleCommand.Magic, "Draw"),
                _ => (Ff7BattleCommand.Magic, binding.Name)
            };
            bool submenu = binding.Command is 2 or 3 or 4 or 6;
            Ff7BattleCommandOption[] choices = binding.Command != 4 || hasOriginItems ? byCategory[category].ToArray() : [];
            if (binding.Command == 12)
            {
                choices = choices.Select(option => option with { DisplayName = binding.Name }).ToArray();
            }
            groups.Add(new(category, binding.Name, submenu, choices));
        }
        return groups.ToArray();
    }

    internal static int MoveGuestBattlePageChoice(int index, int count, int horizontal, int vertical)
    {
        const int rows = BattleHudLayout.VisibleCommandRows;
        int pages = (count + rows - 1) / rows;
        int page = MoveBattleChoice(index / rows, pages, horizontal);
        int visibleRows = Math.Min(rows, count - page * rows);
        return page * rows + MoveBattleChoice(index % rows, visibleRows, vertical);
    }

    private static (Ff7BattleCommand Command, string Name) BattleCategory(Ff7BattleCommandOption option)
    {
        return (option.Command, option.Category ?? option.Command.ToString());
    }

    private static int MoveBattleChoice(int index, int count, int direction)
    {
        return (Math.Min(index, count - 1) + Math.Sign(direction) + count) % count;
    }

    private static (int Slot, int Character) BattleCursorActor(Ff7BattleSession battle, int slot) => (slot, battle.Actors.Single(actor => actor.Actor.Slot == slot).Identity);

    private static (int Slot, int Identity) BattleTargetIdentity(Ff7BattleActorState actor) => (actor.Actor.Slot, actor.Identity);

    private void PrioritizeHighlightedBattleOption(Ff7BattleSession battle, int owner, Ff7BattleCommandOption option, (int Slot, int Identity)? preferred = null)
    {
        if (option.UnsupportedReason is not null || option.Command is not (Ff7BattleCommand.Magic or Ff7BattleCommand.Limit or Ff7BattleCommand.Item) || battle.GuestCapabilityPreparationState(owner) is null)
        {
            return;
        }
        List<Ff7BattleActorState> targets = BattleTargets(battle, option);
        if (targets.Count == 0)
        {
            return;
        }
        Ff7BattleActorState initial = (preferred is null ? null : targets.FirstOrDefault(target => BattleTargetIdentity(target) == preferred)) ?? targets[0];
        if (battle.IsGuestTargetCapabilityPending(owner, option.Command, option.Argument, initial.Actor.Slot))
        {
            battle.PrioritizeGuestTargetCapability(owner, option.Command, option.Argument, initial.Actor.Slot);
        }
    }

    private sealed class DeferredBattleConfirmation(Ff7BattleSession battle, int owner, Ff7BattleCommandOption option, Ff7BattleActorState selected, ushort mask, bool useAll, List<Ff7BattleActorState> targets)
    {
        private readonly (int Slot, int Character) source = BattleCursorActor(battle, owner);
        private readonly object? preparation = battle.GuestCapabilityPreparationState(owner);
        private readonly (int Slot, int Identity) selectedTarget = BattleTargetIdentity(selected);
        private readonly (int Slot, int Identity)[] targetIdentities = targets.Where(target => (mask & 1 << target.Actor.Slot) != 0).Select(BattleTargetIdentity).ToArray();

        public bool Matches(Ff7BattleSession currentBattle, int currentOwner, Ff7BattleCommandOption current, Ff7BattleActorState selected, ushort currentMask, bool currentUseAll, List<Ff7BattleActorState> targets)
        {
            if (!ReferenceEquals(battle, currentBattle) || source != BattleCursorActor(currentBattle, currentOwner) || !ReferenceEquals(preparation, currentBattle.GuestCapabilityPreparationState(currentOwner)) || current.Command != option.Command || current.Argument != option.Argument || current.SelectSingle != option.SelectSingle || current.AllTargets != option.AllTargets || selectedTarget != BattleTargetIdentity(selected) || currentMask != mask || currentUseAll != useAll)
            {
                return false;
            }
            int index = 0;
            foreach (Ff7BattleActorState target in targets)
            {
                if ((mask & 1 << target.Actor.Slot) != 0 && ((uint)index >= targetIdentities.Length || targetIdentities[index++] != BattleTargetIdentity(target)))
                {
                    return false;
                }
            }
            return index == targetIdentities.Length;
        }
    }

    private void SelectBattleAction(Ff7BattleSession battle, int owner, Ff7BattleCommandOption option)
    {
        deferredBattleConfirmation = null;
        if (option.UnsupportedReason is not null)
        {
            unavailableBattleCommand = option;
            return;
        }
        if (option is { Command: Ff7BattleCommand.Limit, Argument: 0xAC } && !battle.IsGuestVitalsSlot(owner))
        {
            if (battle.Submit(owner, option.Command, option.Argument, option.ValidTargets))
            {
                selectedBattleCommand = null;
                battleCommandPage = null;
            }
            return;
        }
        if (option.Command == Ff7BattleCommand.Mime || mixedCombat?.GuestAt(owner)?.StartsLimitSelectionWithoutTarget(option.Argument) == true)
        {
            if (!option.CapabilityPending && battle.Submit(owner, option.Command, option.Argument, checked((ushort)(1 << owner))))
            {
                selectedBattleCommand = null;
                battleCommandPage = null;
            }
            return;
        }
        selectedBattleCommand = option;
        BeginGuestMagicSelection(battle, owner, option);
        displayedGuestSmartPreview = null;
        BattleCursorChoice? memory = PresentationPreferences.CursorMemory ? battleCursor.Selection(BattleCursorActor(battle, owner), BattleCategory(option)) : null;
        highlightedBattleTarget = memory?.Action == option.Argument && BattleTargets(battle, option).Any(target => BattleTargetIdentity(target) == (memory.TargetSlot, memory.TargetIdentity) && battle.GuestAbilityTargetUnsupportedReason(owner, option.Command, option.Argument, target.Actor.Slot) is null)
            ? (memory.TargetSlot, memory.TargetIdentity) : null;
        PrioritizeHighlightedBattleOption(battle, owner, option, highlightedBattleTarget);
        battleTargetGroup = highlightedBattleTarget is not null && memory!.Group && option.GroupUses > 0;
    }

    private string? ActionTitle(Ff7BattleSession battle)
    {
        if (battle.ActionTitle is not { } title || !ShowBattleActionTitle(title, PresentationPreferences.ShowEnemySpellNames))
        {
            return null;
        }

        if (title.ActorSlot is int caster && battle.VisitorCommandName(caster, title.Command, title.Argument) is { } name)
        {
            return name;
        }
        return title switch
        {
            { Command: 0x20, Argument: var slot } => battle.SceneAttackName(slot),
            { Command: (byte)Ff7BattleCommand.Item, Argument: var item } => BattleItemName(item),
            { Command: (byte)Ff7BattleCommand.Magic or (byte)Ff7BattleCommand.Summon, Argument: var spell } => BattleSpellName(spell),
            { Command: (byte)Ff7BattleCommand.EnemySkill, Argument: var skill } => BattleSpellName(0x48 + skill),
            { Command: (byte)Ff7BattleCommand.Limit, Argument: var limit } => BattleLimitName(limit),
            _ => null
        };
    }

    internal static bool ShowBattleActionTitle(Ff7BattleActionTitle title, bool showEnemySpellNames) => showEnemySpellNames || title.ActorSlot is not >= 4 && title.Command != 0x20;

    private string BattleItemName(int item)
    {
        menuText ??= Ff7KernelTextResources.Load(installation);
        return menuText.ItemNames[item];
    }

    private string BattleSpellName(int spell)
    {
        return installation.KernelText.SpellNames[spell];
    }

    private string BattleLimitName(int limit) => installation.KernelText.LimitAbilityNames[limit];

    internal static string BattleGroupName(Ff7Installation installation, BattleMenuGroup group, bool guest)
    {
        if (guest || group.Category.Command == Ff7BattleCommand.ControlledEnemy || group.Options.FirstOrDefault()?.Category is not null)
        {
            return group.Name;
        }
        return Ff7BattleCommandResources.Load(installation).Name((byte)group.Category.Command);
    }

    private string CommandName(Ff7BattleCommandOption option, int owner)
    {
        CrossoverGuestHostActions? guest = mixedCombat?.GuestAt(owner);
        if (option.DisplayName is not null)
        {
            if (option.Category == "GF" && guest?.GetGuestGuardianDefinition(option.Argument) is { Name: not null } definition && definition.Name == option.DisplayName)
            {
                return GuardianRosterText.Name(definition, (key, name) => SystemTextCatalog.Translate(localizeSystemText, key, name));
            }
            return option.DisplayName;
        }
        if (option.Command == Ff7BattleCommand.Item)
        {
            if (guest is { HasOriginItems: true })
            {
                return guest.ItemName(option.Argument);
            }
            return BattleItemName(option.Argument);
        }
        if (option.Command == Ff7BattleCommand.Summon)
        {
            return BattleSpellName(option.Argument);
        }
        if (option.Command == Ff7BattleCommand.EnemySkill)
        {
            return BattleSpellName(0x48 + option.Argument);
        }
        if (option.Command == Ff7BattleCommand.Magic)
        {
            if (guest is not null)
            {
                return guest.MagicName(option.Argument);
            }
            return BattleSpellName(option.Argument);
        }
        if (option.Command == Ff7BattleCommand.Limit)
        {
            return guest is not null && option.Argument == 0
                ? "Renzokuken"
                : BattleLimitName(option.Argument);
        }
        return guest is null && (byte)option.Command < 32 ? Ff7BattleCommandResources.Load(installation).Name((byte)option.Command) : option.Command.ToString();
    }

    private List<Ff7BattleActorState> BattleTargets(Ff7BattleSession battle, Ff7BattleCommandOption command)
    {
        List<Ff7BattleActorState> targets = orderedBattleTargets ??= [];
        targets.Clear();
        ushort mask = command.CandidateTargets ?? command.ValidTargets;
        IReadOnlyList<Ff7BattleActorState> actors = battle.Actors;
        for (int pass = 0; pass < 2; pass++)
        {
            bool enemies = pass == 0 ? command.DefaultsToEnemies : !command.DefaultsToEnemies;
            for (int index = 0; index < actors.Count; index++)
            {
                Ff7BattleActorState actor = actors[index];
                int slot = actor.Actor.Slot;
                if ((slot >= 4) == enemies && (mask & (1 << slot)) != 0)
                {
                    targets.Add(actor);
                }
            }
        }
        return targets;
    }

    private Ff7BattleRenderer BattleRenderer(Ff7BattleSession battle)
    {
        if (!ReferenceEquals(presentedBattle, battle))
        {
            guardianMotion.Reset();
            exactGuardianScene = null;
            Ff7Installation selected = Session!.BattleResources;
            if (!ReferenceEquals(selected, battleModelResources))
            {
                battleArchive?.Dispose();
                battleArchive = null;
                battleArenaResources = null;
                battleModelResources = selected;
            }
            battleArchive ??= Session.ForkBattleArchive();
            battleArenaResources ??= new(battleArchive);
            battleMagicArchive ??= Session!.ForkBattleMagicArchive();
            battleCureTexture ??= Ff7BattleCureResources.Load(installation);
            battleGrenadeTexture ??= Ff7BattleGrenadeResources.Load(installation);
            battleRenderer = Ff7BattleRenderer.ForArena(battleArenaResources, battle.Formation.LocationId, battleMagicArchive, cureTexture: battleCureTexture, grenadeTexture: battleGrenadeTexture, shadow: Ff7BattleShadowResources.Load(installation, battle.Formation.LocationId), effectInstallation: installation);
            battleRenderer.AppearanceProvider = crossoverAppearance;
            arenaSurfaceCapture?.Dispose();
            arenaSurfaceCapture = new(() => new GpuTriangleRenderer(device));
            battleActorMotion.Reset();
            presentedBattle = battle;
        }
        return battleRenderer!;
    }

    private static Ff7BattleActorVisual BattleActorVisual(Ff7BattleSession battle, Ff7BattleActorState actor)
    {
        int slot = actor.Actor.Slot;
        Ff7BattlePlacement placement = battle.RenderActorPlacement(slot);
        string model = battle.ActorModelPrefix(slot);
        int? weapon = model == "rs" || actor.VincentForm is { PendingModel: false } ? null : slot < 3 ? battle.WeaponModel(slot) : actor.Identity == 16 ? 0 : null;
        (int clip, int frame) = battle.RenderActorPose(slot);
        CrossoverMotion motion = CrossoverMotion.Battle;
        long motionFrame = frame;
        if (clip == Ff7BattleSession.PlayerKnockedOutClip)
        {
            motion = CrossoverMotion.Knockout;
        }
        else if (battle.IsPlayerHitPose(slot, clip))
        {
            motion = CrossoverMotion.Hit;
        }
        else if (battle.IsPlayerVictoryPose(slot, clip))
        {
            motion = CrossoverMotion.Victory;
        }
        else if (battle.IsPlayerEscapePose(slot, clip))
        {
            motion = CrossoverMotion.Escape;
        }
        else if (battle.Action is { } action && action.Command.ActorSlot == slot)
        {
            motion = Ff7BattleSession.UsesWeaponDamage(action.Command.CommandId) ? CrossoverMotion.Attack : (Ff7BattleCommand)action.Command.CommandId switch
            {
                Ff7BattleCommand.Magic or Ff7BattleCommand.EnemySkill => CrossoverMotion.Cast,
                Ff7BattleCommand.Summon => CrossoverMotion.Summon,
                Ff7BattleCommand.Steal => CrossoverMotion.Steal,
                Ff7BattleCommand.Item => (action.Command.TargetMask & 15) == 0 ? CrossoverMotion.Throw : CrossoverMotion.Item,
                Ff7BattleCommand.Coin or Ff7BattleCommand.Throw => CrossoverMotion.Throw,
                Ff7BattleCommand.Technique when battle.PerformingTechnique is { } technique => CrossoverMotions.Technique(technique),
                _ => CrossoverMotion.Battle
            };
            if (motion != CrossoverMotion.Battle)
            {
                motionFrame = (battle.Tick - action.StartedAt) / Ff7BattleSession.LogicUpdatesPerPresentation;
            }
        }
        else if (actor.Defending)
        {
            motion = CrossoverMotion.Guard;
        }
        return new(model, placement.Position, placement.Yaw * MathF.Tau / 4096, clip, frame, weapon, battle.RenderActorLimit(slot))
        {
            Slot = slot,
            PartyCharacter = slot < 3 ? actor.Identity : null,
            GuestPose = new(motion, motionFrame, Trance: actor.VisitorGauge?.Active == true),
            ModelModifiers = battle.ActorModelOutput(slot)
        };
    }

    private readonly Ff7BattleActorMotionTimeline battleActorMotion = new();

    private void RenderBattle(Ff7BattleSession battle, Rectangle bounds)
    {
        EnsureMixedBattle(battle);
        Ff7BattleRenderer renderer = BattleRenderer(battle);
        presentedGuardianMotion = null;
        ReusedExactGuardianScene = false;
        if (displayedEnemyScan is not null)
        {
            battleActorMotion.Reset();
            guardianMotion.Reset();
            exactGuardianScene = null;
            RenderEnemyScanModel();
            if (StandaloneSenseScan)
            {
                return;
            }
        }
        bool captureActorBounds = selectedBattleCommand is not null || battleCommandPage == GuestDrawCategory || SelectingGuestScanTargets || ShowFullMagicScanHints;
        bool smooth = InterpolatePresentation && PresentationPreferences.BattleFps >= 60 && !focusPaused && !userPaused && !debugMenu && error is null;
        CrossoverGuestFireHostState? summon = mixedCombat?.ActiveGuest?.ActiveAbility;
        if (smooth && summon is null)
        {
            battleActorMotion.BeginFrame(battle.PresentationTick, battle.Tick, tickRemainder);
        }
        else
        {
            battleActorMotion.Reset();
        }
        SceneCameraPlacement camera = battle.GuestRenderCameraOutput;
        NativeBattleEffectPresentation? exactOwner = displayedEnemyScan is null && summon?.Presentation is { InitialHostCamera: not null, Effect: { Invoked: true } exactEffect } ? exactEffect : null;
        if (exactOwner is not null && exactGuardianScene is { } exact && ReferenceEquals(exact.Owner, exactOwner) && exact.Callback == exactOwner.Graphics.Callback && exact.Tick == battle.Tick && exact.Bounds == bounds && exact.Camera == camera && exact.CaptureActorBounds == captureActorBounds && exact.Smoothing == smooth && triangles.IsCurrentPresentation(exact.ImageVersion) && (!smooth || !guardianMotion.HasInterval))
        {
            ReusedExactGuardianScene = true;
            return;
        }
        Ff7BattleRenderFrame frame = BuildBattleRenderFrame(battle, camera, captureActorBounds);
        completedBattleDraw = summon?.Presentation.Effect is { Invoked: true, Complete: false } effect
            ? (battle, battle.Tick, effect, effect.Graphics.Callback, frame)
            : null;
        IReadOnlyList<CrossoverNativeEffectVisual> guestEffects = frame.GuestEffectLayers;
        if (mixedCombat?.ActiveGuest is null)
        {
            arenaSurfaceCapture!.Reset();
        }
        PrepareBattleEffectMaterials(frame);
        if (smooth && guestEffects.Count == 1 && summon is not null)
        {
            if (guardianMotion.Sample(summon, guestEffects[0], frame.SuppressArenaPrimitives, tickRemainder) is { } sampled)
            {
                frame = frame with { Camera = sampled.Camera, GuestEffectLayers = [sampled.Visual] };
                presentedGuardianMotion = (sampled.Camera, sampled.Callback, sampled.Alpha);
            }
        }
        else
        {
            guardianMotion.Reset();
        }
        renderer.Render(triangles, bounds.Width, bounds.Height, frame);
        exactGuardianScene = exactOwner is not null && presentedGuardianMotion is null ? new(exactOwner, exactOwner.Graphics.Callback, battle.Tick, bounds, camera, captureActorBounds, smooth, triangles.PresentationVersion) : null;
    }

    private Ff7BattleRenderFrame BuildBattleRenderFrame(Ff7BattleSession battle, SceneCameraPlacement camera, bool captureActorBounds)
    {
        IReadOnlyList<Ff7BattleActorState> actors = battle.Actors;
        List<Ff7BattleActorVisual> visuals = new(actors.Count);
        for (int index = 0; index < actors.Count; index++)
        {
            Ff7BattleActorState actor = actors[index];
            int slot = actor.Actor.Slot;
            if (!battle.IsActorPresentationReady(slot) || IsMixedBattleSlot(slot) || mixedCombat?.ActiveGuest?.SuppressForeignActor(slot) == true)
            {
                continue;
            }
            if (slot >= 4 && (actor.Actor.HitPoints == 0 || (actor.Actor.Conditions & 8) == 0))
            {
                bool participating = battle.Action is { } current && (current.Command.ActorSlot == slot || (current.Command.TargetMask & 1 << slot) != 0);
                if (!participating && !battle.HasActorDeathPresentation(slot))
                {
                    continue;
                }
            }
            Ff7BattleActorVisual visual = BattleActorVisual(battle, actor);
            var transform = battle.RenderActorAttachment(slot) ?? mixedCombat?.ActiveGuest?.ReadForeignPlacement(slot);
            bool attached = transform.HasValue || battle.Action is { AttachedTargetBone: not null } action && action.Command.ActorSlot == slot;
            var pose = battleActorMotion.Sample(slot, visual, attached, battleRenderer);
            if (transform is null && mixedCombat?.ActiveGuest is null && pose.Blend is null && pose.Position == visual.Position && pose.Facing == visual.FacingRadians)
            {
                visuals.Add(visual);
                continue;
            }
            visuals.Add(visual with
            {
                Position = pose.Position,
                FacingRadians = pose.Facing,
                PoseBlend = pose.Blend,
                PresentationTransform = transform,
                ShadowSuppressed = mixedCombat?.ActiveGuest?.SuppressForeignShadow(slot) == true,
                NativeColor = mixedCombat?.ActiveGuest?.ReadForeignColor(slot)
            });
        }
        CrossoverNativeEffectVisual[] guestEffects = mixedCombat?.Guests.Select(guest => guest.EffectVisual).OfType<CrossoverNativeEffectVisual>().ToArray() ?? [];
        IReadOnlySet<NativeBattleArenaPrimitiveId> replacedArena = ImmutableHashSet<NativeBattleArenaPrimitiveId>.Empty;
        if (mixedCombat is { } mixed)
        {
            HashSet<NativeBattleArenaPrimitiveId> suppressed = mixed.Guests.SelectMany(guest => guest.ArenaReplacements).SelectMany(replacement => replacement.Geometry.Faces).Select(face => face.Id).ToHashSet();
            suppressed.UnionWith(mixed.Guests.SelectMany(guest => guest.SuppressedArenaPrimitives));
            replacedArena = suppressed;
        }
        Ff7BattleSummonModelDraw? summonModel = battle.Action?.Summon?.Model;
        Ff7BattleSummonAnimation? summonAnimation = battle.RenderSummonAnimation;
        bool throwing = battle.Action?.Command.CommandId is (byte)Ff7BattleCommand.Coin or (byte)Ff7BattleCommand.Throw;
        Ff7BattleProjectileBlend? projectiles = battleActorMotion.SampleProjectiles(throwing ? battle.PrimaryEffects?.Draws : null);
        return new(camera, visuals, battle.Action?.Fire, battle.Action?.Ice, battle.Action?.Bolt, Cure: battle.Action?.Cure, Braver: battle.Action?.Braver) { CaptureActorBounds = captureActorBounds, BeatRush = battle.Action?.BeatRushEffect, BigShot = battle.Action?.BigShot, Hitmarks = battle.Hitmarks, SecondaryEffects = battle.SecondaryEffects, PrimaryEffects = battle.PrimaryEffects, ProjectileBlend = projectiles, SummonModel = summonModel, SummonAnimation = summonAnimation, SummonBlend = battleActorMotion.SampleSummon(summonModel, summonAnimation), SmokeShot = battle.Action?.SmokeShot, Smog = battle.Action?.Smog, Destroyed = battle.Action?.Destroyed, SearchScope = battle.Action?.SearchScope, Rockets = battle.Action?.Rockets, StageFade = battle.RenderStageFade, Guests = MixedBattleVisuals(battle), GuestEffectLayers = guestEffects, SuppressArenaPrimitives = replacedArena };
    }

    private void PrepareBattleEffectMaterials(Ff7BattleRenderFrame frame)
    {
        foreach (CrossoverNativeEffectVisual effect in frame.GuestEffectLayers)
        {
            arenaSurfaceCapture!.Prepare(effect);
        }
    }

    private IDisposable? RetainCompletedBattleDraw(Ff7BattleSession battle)
    {
        if (mixedCombat?.ActiveGuest?.ActiveAbility?.Presentation.Effect is not { Invoked: true, Complete: false } effect)
        {
            return null;
        }
        battleActorMotion.Reset();
        PixelBounds bounds = ViewportLayout.FieldRenderTarget(device.Viewport.Width, device.Viewport.Height, RenderLimit);
        SceneCameraPlacement camera = battle.GuestRenderCameraOutput;
        Ff7BattleRenderFrame frame = completedBattleDraw is { } retained && ReferenceEquals(retained.Battle, battle) && retained.Tick == battle.Tick &&
            ReferenceEquals(retained.Effect, effect) && retained.Callback == effect.Graphics.Callback && retained.Frame.Camera == camera
            ? retained.Frame with { CaptureActorBounds = false }
            : BuildBattleRenderFrame(battle, camera, captureActorBounds: false);
        return effect.BindCompletedHostDraw(() =>
        {
            Ff7BattleRenderer renderer = BattleRenderer(battle);
            PrepareBattleEffectMaterials(frame);
            battleCopyRenderer ??= new(device);
            const int width = NativeBattleSceneReplaySource.WordWidth;
            const int height = NativeBattleSceneReplaySource.WordHeight;
            ImmutableArray<ushort> words = default;
            renderer.Render(battleCopyRenderer, bounds.Width, bounds.Height, frame, () =>
            {
                if (!battleCopyRenderer.TryCaptureArgb(bounds.Width, bounds.Height, new(0, 0, bounds.Width, bounds.Height), width, height, out uint[] pixels))
                {
                    throw new NotSupportedException("The selected host could not read back its completed native scene.");
                }
                words = pixels.Select(pixel => (ushort)((pixel >> 19 & 31) | (pixel >> 6 & 992) | (pixel << 7 & 31744))).ToImmutableArray();
            });
            return words;
        });
    }

    private void ResetBattlePresentation()
    {
        ReleaseCaitSlotImages();
        battleResultsExitTicks = 0;
        battleActorMotion.Reset();
        guardianMotion.Reset();
        presentedGuardianMotion = null;
        exactGuardianScene = null;
        ReusedExactGuardianScene = false;
        battleRenderer = null;
        displayedEnemyScan = null;
        dismissedEnemyScan = null;
        enemyScanModel = null;
        enemyScanRenderer?.Dispose();
        enemyScanRenderer = null;
        arenaSurfaceCapture?.Dispose();
        arenaSurfaceCapture = null;
        battleCopyRenderer?.Dispose();
        battleCopyRenderer = null;
        completedBattleDraw = null;
        presentedBattle = null;
        hpFeedbackBattle = null;
        Array.Clear(battleHpFeedback);
        battleCursor.Clear();
        battlePointerRows.Clear();
        battlePointerPressed = pointerState.LeftButton == ButtonState.Pressed;
        battlePointerPosition = pointerState.Position;
        highlightedBattleCategory = null;
        highlightedBattleArgument = null;
        highlightedBattleTarget = null;
        battleResults = null;
        battleInputOwner = null;
        firstBattleSelection = null;
        battleCommandOpenSoundPlayed = false;
        battleMenuView = null;
        orderedBattleTargets?.Clear();
        battleTargetRows = [];
        pendingLimitConfirm = false;
        battleCommandPage = null;
        battleMagicCastCount = 1;
        battleMagicCastCountSelected = false;
        guestMagicSection = default;
        ResetGuestScanCommand();
        ResetGuestLimitMenu();
        unavailableBattleCommand = null;
        unavailableBattleDismissBounds = default;
        presentedGuestAbilityFailure = null;
        acknowledgedGuestAbilityFailure = null;
        selectedBattleCommand = null;
        deferredBattleConfirmation = null;
        displayedGuestSmartPreview = null;
        battleCommandPage = null;
        battleTargetGroup = false;
    }
}
