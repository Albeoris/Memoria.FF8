using System.Collections.Immutable;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions : IFf7BattleGuestProcess, IFf7BattleGuestPresentationOnly
{
    private const string RetainedCapabilityOnSelection = "Checked on selection";
    private BattleNativeDuelState? mixedDuel;
    private BattleNativeShotState? mixedShot;
    private BattleNativeSlotsRoll? mixedSlots;
    private BattleNativeSlotsDeal? mixedSlotsDeal;
    private BattleNativeAction? processAction;
    private BattleNativeAction? nextProcessAction;
    private byte? pendingDuelFinisher;
    private byte? pendingDuelOpening;
    private CrossoverGuestFireHostState? processBackground;
    private ImmutableArray<CrossoverNativeMagicParticipant> processParticipantBindings = [];
    private CrossoverGuestFireHostState? PresentedFire => fire ?? processBackground;
    public bool HasProcessBackground => processBackground is not null;
    private ushort processTarget;
    private bool processActionQueued;
    private bool mixedSlotsAccepted;
    private bool mixedSlotsChecking;
    private DuelCapabilitySelection? duelCapabilitySelection;
    private int mixedSlotsRemaining;
    private int acceptedShotDebits;
    private bool shotFireRequested;
    private bool shotCloseRequested;
    private bool mixedProcessActive;
    private bool processCancelling;
    private bool angelWing;
    private bool angelWingCast;
    private bool angelWingFallback;
    public string? ProcessFailure { get; private set; }
    public void ClearProcessFailure() => ProcessFailure = null;
    private byte? sourceShotFlags;
    private byte sourceBattleFlags;
    private ushort processButtons;
    private ushort previousProcessButtons;
    private readonly Queue<(ushort Pulse, ushort Held)> pendingDuelPulses = new();
    private long lastDuelInputTick = -1;
    private long processClock;
    private long processRemainder;

    private sealed record DuelCapabilitySelection(BattleNativeDuelChoice Choice, BattleNativeDuelState Before, BattleNativeDuelState Selected);

    public bool ProcessActive => mixedProcessActive || GuardianCharge is not null;
    public bool ProcessCancelling => processCancelling;
    public bool OwnsProcessInput => mixedProcessActive && (mixedDuel is not null || mixedShot is not null || SlotsChoosing || mixedSlotsDeal is not null || ProcessFailure is not null);
    private bool HasActiveAngelWing => angelWing && host.Actors.Any(actor => actor.Actor.Slot == ActorSlot && actor.Actor.HitPoints > 0);

    public ulong AbsoluteOriginAddStatusImmunities
    {
        get
        {
            return HasActiveAngelWing && encounter.AngelWingRules?.Tactics is { } tactic ? ((ulong)tactic.BlockedBattleStatusMask << 16) | tactic.BlockedSavedStatusMask : 0;
        }
    }

    public uint AbsoluteAddStatusImmunities
    {
        get
        {
            if (!HasActiveAngelWing)
            {
                return 0;
            }
            AngelWingPolicy? tactic = encounter.AngelWingRules?.Tactics;
            return Ff7GuestBattleStatuses.ToHostStatuses((ushort)(0x30 | (tactic?.BlockedSavedStatusMask ?? 0)), 0x4000 | (tactic?.BlockedBattleStatusMask ?? 0));
        }
    }
    public bool ProcessOwnsReadyTurn => angelWing;
    public BattleNativeDuelState? DuelProcess => mixedDuel;
    public BattleNativeShotState? ShotProcess => mixedShot;
    public BattleNativeSlotsRoll? SlotsProcess => mixedSlots;
    public BattleNativeSlotsDeal? SlotsDeal => mixedSlotsDeal;
    public string ProcessSlotsName => mixedSlots is { } slots ? assets.NativeActions.Single(action => action.Command == 16 && action.ActionId == slots.MagicId).Name ?? "Slots" : "Slots";
    public string? SlotsCastUnsupportedReason
    {
        get
        {
            if (mixedSlots is not { } slots)
            {
                return null;
            }
            return ProcessActionUnsupportedReason(SlotsCastAction(slots), processUi: true);
        }
    }
    public bool IsProcessCapabilityChecking(string? reason) => reason == CapabilityPreparing;
    public string? ProcessCapabilityStatus(string? reason) => reason switch
    {
        CapabilityPreparing => "Checking presentation",
        RetainedCapabilityOnSelection => RetainedCapabilityOnSelection,
        _ => null
    };
    public bool SlotsChoosing => mixedProcessActive && mixedSlots is not null && !mixedSlotsAccepted;
    public IReadOnlyList<BattleNativeDuelChoice> DuelProcessChoices => mixedDuel is { Phase: BattleNativeDuelPhase.Ready } duel ? NativeBattleDuelRules.Choices(kit.ReadLimitFamily(BattleLimitFamily.Duel)!, duel.MoveSetId, originLimitProgress!.DuelFlags, assets.NativeActions) : [];
    private bool IsProcessInvocation(ushort ability)
    {
        return (ability >> 8) is 11 or 14 or 16 or 19 &&
            ProcessAbilities(ReadNativeAbilities()).Any(choice => choice.Key == ability && choice.RuleUnsupportedReason is null && choice.NativeAction is null && choice.Command is 11 or 14 or 16 or 19);
    }

    public bool StartsLimitSelectionWithoutTarget(ushort ability) => (ability >> 8) is 16 or 19 && IsProcessInvocation(ability);

    private bool ProcessInvocationTargetIsLegal(ushort ability, int target) => !StartsLimitSelectionWithoutTarget(ability) || target == ActorSlot;

    public void BindLimitProcessOwners(byte? shotFlags, byte battleFlags)
    {
        sourceShotFlags = shotFlags;
        encounter.LimitLearning = encounter.LimitLearning.Bind(shotFlags, originLimitProgress?.SpecialMagicFlags);
        sourceBattleFlags = battleFlags;
        capabilityVersion++;
    }

    public void SetProcessButtons(ushort buttons)
    {
        ushort pulse = (ushort)(buttons & ~processButtons);
        processButtons = buttons;
        if (pulse != 0 && !processCancelling && duelCapabilitySelection is null && mixedDuel is { Phase: BattleNativeDuelPhase.Ready, WidgetPhase: 4 } && lastDuelInputTick != host.Tick)
        {
            pendingDuelPulses.Enqueue((pulse, buttons));
            lastDuelInputTick = host.Tick;
        }
    }

    private IReadOnlyList<CrossoverGuestAbility> ProcessAbilities(IReadOnlyList<CrossoverGuestAbility> original)
    {
        bool shotChoices = limitSelection is { Crisis: > 0 } && CanUseLimitFamily(BattleLimitFamily.Shot);
        bool rinoaChoices = limitSelection is { Crisis: > 0 } && (kit.HasLimitFamily(BattleLimitFamily.Combine) || kit.HasLimitFamily(BattleLimitFamily.AngelWing));
        if (!shotChoices && !rinoaChoices && processAction is null)
        {
            return original;
        }

        List<CrossoverGuestAbility> result = original.ToList();
        if (shotChoices)
        {
            result.RemoveAll(choice => choice.Command == 14);
            foreach (BattleNativeAction shot in assets.NativeActions.Where(action => action.Command == 14 && action.ActionId < 8))
            {
                bool ammo = encounter.Items?.Slots.Any(stock => stock.ItemId == shot.ActionId + 101 && stock.Count != 0) == true;
                if (ammo || encounter.LimitLearning.CurrentShot is byte learned && (learned & (1 << shot.ActionId)) != 0)
                {
                    result.Add(new(CrossoverGuestAbilityCatalog.Key(14, shot.ActionId), 14, "Shot", shot.Name ?? "Shot", null, 1, null));
                }
            }
        }
        if (rinoaChoices && limitSelection is { } rinoa)
        {
            result.RemoveAll(choice => choice.Command == 19);
            if (kit.ReadLimitFamily(BattleLimitFamily.Combine) is { } combine && (sourceBattleFlags & 0x10) == 0 && originLimitProgress is { } learned)
            {
                ushort id = NativeBattleLimitRules.AngeloActionId(rinoa.Crisis, (byte)(learned.AngeloFlags >> 4));
                result.Add(new(CrossoverGuestAbilityCatalog.Key(19, id), 19, "Limit", combine.InvocationChoices[0].Name, null, 1, familyResourceFailures.GetValueOrDefault(BattleLimitFamily.Combine)));
            }
            if (kit.ReadLimitFamily(BattleLimitFamily.AngelWing) is { } wing && (sourceBattleFlags & 0x20) != 0)
            {
                result.Add(new(CrossoverGuestAbilityCatalog.Key(19, 4), 19, "Limit", wing.InvocationChoices[1].Name, null, 1, familyResourceFailures.GetValueOrDefault(BattleLimitFamily.AngelWing) ?? AngelWingUnavailableReason()));
            }
        }
        if (processAction is { } action)
        {
            ushort key = ProcessKey(action);
            result.RemoveAll(choice => choice.Key == key);
            result.Add(new(key, action.Command, "Limit", action.Name ?? "Limit", action, 1, null));
        }
        return result;
    }

    private string? ProcessInvocationUnsupportedReason(CrossoverGuestAbility choice)
    {
        if (mixedProcessActive)
        {
            return "Another native Limit process already owns this actor.";
        }
        if (originLimitProgress is null || limitSelection is not { Crisis: > 0 })
        {
            return "The native Limit selection is no longer available.";
        }
        if (choice.Command == 11 && (limitOptions is null || (limitOptions & 2) != 0 && limitUiRandom is null))
        {
            return "Duel requires its source input options and automatic input random owner.";
        }
        if (choice.Command == 14 && encounter.LimitLearning.ShotBefore is null)
        {
            return "Shot requires the original source learned-ammunition flags.";
        }
        if (choice.Command == 14 && (encounter.Items?.Slots.Any(stock => stock.ItemId == 101 + (choice.Key & 255) && stock.Count != 0) != true))
        {
            return "No ammunition remains for this Shot selection.";
        }
        return null;
    }

    private string StartProcess(ushort ability, int target)
    {
        CrossoverGuestAbility choice = ProcessAbilities(ReadNativeAbilities()).Single(choice => choice.Key == ability);
        if (ProcessInvocationUnsupportedReason(choice) is { } reason)
        {
            return reason;
        }
        byte crisis = limitSelection!.Crisis;
        retainedProcessCrisis = crisis;
        processTarget = checked((ushort)(1 << target));
        CaptureProcessParticipants(target);
        mixedProcessActive = true;
        processClock = host.Tick;
        processRemainder = 0;
        processActionQueued = false;
        previousProcessButtons = processButtons;
        if (choice.Command == 11)
        {
            BattleNativeLimitDefinition duel = kit.ReadLimitFamily(BattleLimitFamily.Duel)!;
            byte moveSet = NativeBattleDuelRules.InitialMoveSet(duel, crisis);
            short timer = NativeBattleDuelRules.Timer(duel, crisis);
            mixedDuel = new(moveSet, ReadMixedLimitTarget(target), timer, timer, BattleNativeDuelPhase.Opening) { Ui = new(BattleTimedInputUiPhase.Opening) };
            byte opening = NativeBattleDuelRules.ActionId(duel, moveSet);
            pendingDuelOpening = opening;
            BattleNativeAction first = assets.NativeActions.Single(action => action.Command == 241 && action.ActionId == opening);
            QueueProcessAction(first with { Command = 11, ActionId = 0, AttackType = 0, Power = 0, HitCount = 1, AttackFlags = 3, DamagePresentation = 0, Element = 0, Statuses0 = 0, Statuses1 = 0, CrisisLevel = crisis, Name = choice.Name }, true);
        }
        else if (choice.Command == 14)
        {
            byte id = checked((byte)(ability & 255));
            short timer = checked((short)(4 * kit.ReadLimitFamily(BattleLimitFamily.Shot)!.ShotTimers[crisis - 1]));
            byte ammo = encounter.Items!.Slots.First(stock => stock.ItemId == 101 + id && stock.Count != 0).Count;
            mixedShot = new(id, ReadMixedLimitTarget(target), timer, timer, ammo, BattleNativeShotPhase.Opening) { Ui = new(BattleTimedInputUiPhase.Opening) };
            SelectProcessAction(14, id);
        }
        else if (choice.Command == 16 && encounter.Preferences.SelphieCardSlots)
        {
            BeginProcessSlotsDeal(crisis);
        }
        else if (choice.Command == 16)
        {
            RerollProcessSlots();
        }
        else
        {
            SelectProcessAction(19, checked((byte)(ability & 255)));
        }
        if (choice.Command != 16 || mixedSlotsDeal is not null)
        {
            limitSelection = limitSelection with { Crisis = 0, ReadyTick = null };
        }
        capabilityVersion++;
        return choice.Name;
    }

    private BattleTargetRequest ReadMixedLimitTarget(int slot)
    {
        BattleForeignEnemyModel enemy = ReadPresentationOwner(slot) as BattleForeignEnemyModel ?? throw new InvalidDataException("The mixed Limit requires its selected host enemy.");
        BattleTargetSelection selection = new BattleTargetSelection.Explicit([new BattleEnemyActorReference(enemy.Presentation.Key)]);
        return new(selection, BattleTargetEligibility.Living, false, BattleTargetReplacement.None);
    }

    private void CaptureProcessParticipants(int target)
    {
        processParticipantBindings = CrossoverNativeMagicParticipant.Bind(new[] { target }.Concat(ReadSceneParticipants()).Where(slot => slot != ActorSlot), ReadPresentationOwner);
    }

    private ImmutableArray<CrossoverNativeMagicParticipant> ProcessParticipantBindings
    {
        get
        {
            if (!restoredAngelWingParticipantSlots.IsEmpty)
            {
                processParticipantBindings = CrossoverNativeMagicParticipant.Bind(restoredAngelWingParticipantSlots, ReadPresentationOwner);
                restoredAngelWingParticipantSlots = [];
            }
            return mixedProcessActive ? processParticipantBindings : [];
        }
    }

    private BattleModelOwner ReadProcessParticipantOwner(int slot)
    {
        if (slot == ActorSlot)
        {
            return ReadPresentationOwner(slot);
        }
        return ProcessParticipantBindings.SingleOrDefault(binding => binding.HostSlot == slot)?.Owner ?? throw new NotSupportedException("The retained native process has no binding for this host actor.");
    }

    private ImmutableArray<CrossoverNativeMagicTarget> BindPresentationTargets(IReadOnlyList<int> slots, Func<int, BattleModelOwner, NativeBattleContactHalf> createContact)
    {
        if (slots.Count == 0 || slots.Distinct().Count() != slots.Count)
        {
            throw new InvalidDataException("The native action requires a nonempty set of distinct host recipients.");
        }
        Func<int, BattleModelOwner> readOwner = mixedProcessActive ? ReadProcessParticipantOwner : ReadPresentationOwner;
        return slots.Select(slot => new CrossoverNativeMagicTarget(slot, createContact(slot, readOwner(slot)))).ToImmutableArray();
    }

    private void SelectProcessAction(byte command, ushort id)
    {
        BattleNativeAction action = assets.NativeActions.Single(action => action.Command == command && action.ActionId == id && (action.CrisisLevel is null || action.CrisisLevel == retainedProcessCrisis));
        QueueProcessAction(action, command is 14 or 238);
    }

    private static ushort ProcessKey(BattleNativeAction action) => action.ActionId <= byte.MaxValue ? CrossoverGuestAbilityCatalog.Key(action.Command, action.ActionId) : action.ActionId == 65530 ? (ushort)0xBFFE : action.ActionId == 65532 ? (ushort)0xBFFF : throw new NotSupportedException("The source Limit control has no invocation identifier.");

    private void QueueProcessAction(BattleNativeAction action, bool presentationOnly = false)
    {
        action = action with { DispatchCommand = action.Command };
        if (presentationOnly || action.AttackType == 0 && (action.Statuses1 & ~0x2000000u) == 0 && action.Statuses0 == 0)
        {
            action = action with { PresentationOnly = true };
        }
        if (processActionQueued || action.Command == 238 && processAction is { Command: 237 })
        {
            nextProcessAction = action;
            return;
        }
        processAction = action;
        processActionQueued = false;
        capabilityVersion++;
    }

    public void RerollProcessSlots()
    {
        if (!mixedProcessActive || !kit.HasLimitFamily(BattleLimitFamily.Slot) || mixedSlotsAccepted || mixedSlotsDeal is not null)
        {
            throw new InvalidOperationException("Do over requires the active native Slots selection.");
        }
        NativeBattleRandomState random = limitSelection!.Random;
        mixedSlots = RollProcessSlots(retainedProcessCrisis, ref random);
        limitSelection = limitSelection with { Random = random };
        mixedSlotsRemaining = mixedSlots.Repetitions;
        mixedSlotsChecking = false;
        capabilityVersion++;
    }

    private BattleNativeSlotsRoll RollProcessSlots(byte crisis, ref NativeBattleRandomState random)
    {
        BattleNativeSlotsRoll roll = NativeBattleSlotsRules.Roll(kit.ReadLimitFamily(BattleLimitFamily.Slot)!, kit.Level, crisis, random, out NativeBattleRandomState next, encounter.Tuning.Slots, kit.Weapon);
        _ = SlotsCastAction(roll);
        random = next;
        return roll;
    }

    private void BeginProcessSlotsDeal(byte crisis)
    {
        ImmutableArray<BattleNativeSlotsRoll>.Builder candidates = ImmutableArray.CreateBuilder<BattleNativeSlotsRoll>(2 * crisis + 1);
        NativeBattleRandomState random = limitSelection!.Random;
        for (int index = 0; index < candidates.Capacity; index++)
        {
            candidates.Add(RollProcessSlots(crisis, ref random));
        }
        NativeGlobalRandomState global = encounter.GlobalRandom.Draw(out ushort reveal);
        int revealMask = reveal & ((1 << candidates.Count) - 1);
        mixedSlotsDeal = new(Guid.NewGuid(), $"guest-{ActorSlot}", crisis, candidates.MoveToImmutable(), revealMask, null) { CharacterLevel = kit.Level };
        limitSelection = limitSelection with { Random = random };
        encounter.GlobalRandom = global;
    }

    public string SlotsCardLabel(BattleNativeSlotsRoll roll)
    {
        BattleNativeAction action = SlotsCastAction(roll);
        string name = action.Name ?? "Slots";
        return ProcessActionRuleReason(action) is null && ProcessActionTarget(action) >= 0 ? name : $"{name} (Unavailable)";
    }

    public bool SelectSlotsCard(Guid identity, int index)
    {
        if (mixedSlotsDeal is not { SelectedIndex: null } deal || deal.Id != identity || (uint)index >= deal.Candidates.Length)
        {
            return false;
        }
        mixedSlotsDeal = deal with { SelectedIndex = index };
        return true;
    }

    public void SubmitSlotsCard(Guid identity)
    {
        if (mixedSlotsDeal is not { SelectedIndex: int index } deal || deal.Id != identity || mixedSlots is not null)
        {
            return;
        }
        mixedSlots = deal.Candidates[index];
        mixedSlotsRemaining = mixedSlots.Repetitions;
        capabilityVersion++;
        AcceptProcessSlots();
    }

    private byte retainedProcessCrisis;

    public void AcceptProcessSlots()
    {
        if (!SlotsChoosing)
        {
            return;
        }
        if (ProcessActionUnsupportedReason(SlotsCastAction(mixedSlots!), processUi: true, prioritize: true) is { } unsupported)
        {
            if (IsProcessCapabilityChecking(unsupported))
            {
                mixedSlotsChecking = true;
                return;
            }
            mixedSlotsChecking = false;
            ProcessFailure = unsupported;
            return;
        }
        mixedSlotsChecking = false;
        mixedSlotsAccepted = true;
        mixedSlotsDeal = null;
        limitSelection = limitSelection! with { Crisis = 0, ReadyTick = null };
        SelectProcessAction(16, mixedSlots!.MagicId);
    }

    public void FinishProcessShot()
    {
        if (mixedShot is { Phase: BattleNativeShotPhase.Ready or BattleNativeShotPhase.AwaitingEffect })
        {
            shotCloseRequested = true;
        }
    }

    public void AdvanceProcess(long hostTick)
    {
        if (GuardianCharge is { } charge)
        {
            AdvanceGuardianCharge(charge, hostTick);
            return;
        }
        if (!mixedProcessActive || processCancelling && mixedShot?.Widget is null && mixedDuel is null)
        {
            return;
        }
        long before = processClock;
        if (hostTick < before)
        {
            throw new InvalidDataException("The native Limit input clock moved backwards.");
        }
        processClock = hostTick;
        if (mixedSlotsChecking && SlotsChoosing && !IsProcessCapabilityChecking(SlotsCastUnsupportedReason))
        {
            AcceptProcessSlots();
        }
        if (mixedShot is not null)
        {
            AdvanceProcessShot(before, hostTick);
        }
        else if (mixedDuel is { Phase: not BattleNativeDuelPhase.Opening })
        {
            AdvanceProcessDuel(before, hostTick);
        }
    }

    private long AdvanceSourceWidgetClock(long before, long now)
    {
        TimeSpan elapsed = TimeSpan.FromTicks(HostTime(now) - HostTime(before));
        BattlePresentationCallbackStep clock = BattlePresentationTiming.Advance(processRemainder / 2, (processRemainder & 1) != 0, elapsed);
        processRemainder = 2 * clock.Subticks + (clock.HalfSubtick ? 1 : 0);
        return clock.Callbacks;
    }

    private void AdvanceProcessDuel(long before, long now)
    {
        if (duelCapabilitySelection is { } pendingChoice)
        {
            if (IsProcessCapabilityChecking(ProcessActionUnsupportedReason(DuelChoiceAction(pendingChoice.Choice), processUi: true, prioritize: true)))
            {
                return;
            }
            duelCapabilitySelection = null;
            mixedDuel = TryQueueProcessDuelChoice(pendingChoice.Choice) ? pendingChoice.Selected : ReopenDuelChoice(pendingChoice.Before, pendingChoice.Selected);
        }
        long callbacks = AdvanceSourceWidgetClock(before, now);
        const int polls = BattlePresentationTiming.NativeUiServicePollsPerCallback;
        bool automatic = (limitOptions!.Value & 2) != 0;
        for (long callback = 0; callback < callbacks; callback++)
        {
            for (int poll = 0; poll < polls && mixedDuel is { WidgetClosed: false } duel; poll++)
            {
                IReadOnlyList<BattleNativeDuelChoice> choices = DuelProcessChoices;
                (ushort rawPulse, ushort held) = pendingDuelPulses.TryDequeue(out var pending) ? pending : ((ushort)0, processButtons);
                BattleNativeDuelState next = NativeBattleDuelRules.AdvanceWidget(duel with { PreviousButtons = held }, poll == polls - 1, rawPulse, automatic, choices, DrawDuelUiRandom, encounter.Tuning.DuelManualLearnedMask, encounter.Tuning.DuelChordWindowPolls);
                if (!processCancelling && duel.Selection1D28DEF == 254 && next.Selection1D28DEF is byte selection && selection != 254)
                {
                    if (selection == 255)
                    {
                        QueueProcessAction(NativeBattleDuelRules.Control(65532, 0), true);
                    }
                    else
                    {
                        BattleNativeDuelChoice choice = choices.First(candidate => candidate.MoveSetId == selection);
                        BattleNativeAction action = DuelChoiceAction(choice);
                        if (ProcessCapabilityStatus(ProcessActionUnsupportedReason(action, processUi: true, prioritize: true)) is not null)
                        {
                            duelCapabilitySelection = new(choice, duel, next);
                            CaptureConfirmedDuelProbe(action);
                            return;
                        }
                        if (!TryQueueProcessDuelChoice(choice))
                        {
                            next = ReopenDuelChoice(duel, next);
                        }
                    }
                }
                mixedDuel = next;
                if (next.WidgetClosed && processAction is null)
                {
                    CancelProcess();
                }
            }
        }
    }

    private static BattleNativeDuelState ReopenDuelChoice(BattleNativeDuelState before, BattleNativeDuelState selected)
    {
        return selected with { MoveSetId = before.MoveSetId, Selection1D28DEF = 254, Phase = BattleNativeDuelPhase.Ready, WidgetPhase = 4, WidgetRevealQ12 = before.WidgetRevealQ12, InputRing = before.InputRing, InputCursor = before.InputCursor, InputAgePolls = before.InputAgePolls, Ui = before.Ui };
    }

    private ushort DrawDuelUiRandom()
    {
        limitUiRandom = limitUiRandom!.Draw(out ushort roll);
        return roll;
    }

    private bool TryQueueProcessDuelChoice(BattleNativeDuelChoice choice)
    {
        BattleNativeAction action = DuelChoiceAction(choice);
        if (ProcessActionUnsupportedReason(action) is { } unsupported)
        {
            ProcessFailure = unsupported;
            return false;
        }
        if (choice.Finisher)
        {
            pendingDuelFinisher = choice.ActionId;
            QueueProcessAction(NativeBattleDuelRules.Control(65530, choice.ActionId), true);
        }
        else
        {
            QueueProcessAction(action);
        }
        return true;
    }

    public void TriggerProcessShot()
    {
        if (!processCancelling && mixedShot is { Phase: BattleNativeShotPhase.Ready, RemainingAmmo: > 0, RemainingTimer: > 0 })
        {
            shotFireRequested = true;
        }
    }

    private void AdvanceProcessShot(long before, long now)
    {
        if (mixedShot?.Widget is not { Closed: false })
        {
            return;
        }
        long callbacks = AdvanceSourceWidgetClock(before, now);
        if (callbacks == 0)
        {
            return;
        }

        ushort pulse = (ushort)(processButtons & ~previousProcessButtons);
        bool requestFire = !processCancelling && (shotFireRequested || (pulse & 8) != 0);
        bool requestClose = processCancelling || shotCloseRequested || (pulse & 0x10) != 0;
        previousProcessButtons = processButtons;
        shotFireRequested = false;
        shotCloseRequested = false;
        const int polls = BattlePresentationTiming.NativeUiServicePollsPerCallback;
        for (long callback = 0; callback < callbacks; callback++)
        {
            for (int poll = 0; poll < polls && mixedShot is { Widget: { Closed: false } widget } shot; poll++)
            {
                bool frame33 = poll == polls - 1;
                byte availableAmmo = ReadProcessShotAmmunition(shot.ActionId);
                shot = shot with { RemainingAmmo = availableAmmo };
                bool fired = callback == 0 && poll == 0 && requestFire && availableAmmo > 0;
                bool close = availableAmmo == 0 || processCancelling || (callback == 0 && poll == 0 && requestClose);
                byte ammunition = fired ? checked((byte)(shot.RemainingAmmo - 1)) : shot.RemainingAmmo;
                NativeBattleShotWidgetStep step = widget.Advance(frame33, fired, close, ammunition);
                if (step.Fired)
                {
                    if (TryCommitProcessShot(shot.ActionId))
                    {
                        shot = shot with { RemainingAmmo = ammunition, Phase = BattleNativeShotPhase.AwaitingEffect };
                    }
                    else
                    {
                        step = widget.Advance(frame33, fired: false, close, shot.RemainingAmmo);
                    }
                }
                PublishProcessShotWidget(shot, step);
            }
        }
    }

    private byte ReadProcessShotAmmunition(byte actionId)
    {
        return encounter.Items?.Slots.FirstOrDefault(stock => stock.ItemId == 101 + actionId)?.Count ?? 0;
    }

    private bool TryCommitProcessShot(byte actionId)
    {
        if (ReadProcessShotAmmunition(actionId) == 0)
        {
            ProcessFailure = "No ammunition remains for this Shot selection.";
            return false;
        }
        BattleNativeAction action = assets.NativeActions.Single(action => action.Command == 237 && action.ActionId == actionId);
        if (ProcessActionUnsupportedReason(action) is { } unsupported)
        {
            ProcessFailure = unsupported;
            return false;
        }
        int target = System.Numerics.BitOperations.TrailingZeroCount((uint)processTarget);
        ushort ammo = checked((ushort)(101 + actionId));
        Ff7BattleGuestItemSelection selection = new(host.RequestId, host.Tick, ActorSlot, target, ammo);
        encounter.Items = encounter.Items!.Reserve(selection).Complete(ActorSlot, target, ammo, false);
        acceptedShotDebits++;
        QueueProcessAction(action);
        return true;
    }

    private void PublishProcessShotWidget(BattleNativeShotState shot, NativeBattleShotWidgetStep step)
    {
        NativeBattleShotWidgetState widget = step.Widget;
        BattleNativeShotPhase phase = widget.Closing || widget.Closed ? BattleNativeShotPhase.Ending : step.Ready ? BattleNativeShotPhase.Ready : shot.Phase;
        BattleTimedInputUiPhase ui = widget.Closed ? BattleTimedInputUiPhase.Closed : widget.Closing ? BattleTimedInputUiPhase.Closing : widget.Visible ? BattleTimedInputUiPhase.Active : BattleTimedInputUiPhase.Opening;
        mixedShot = shot with { Widget = widget, RemainingTimer = widget.RemainingTimer, Phase = phase, Ui = new(ui) };
        if (step.QueueClosingCommand)
        {
            SelectProcessAction(238, shot.ActionId);
        }
        if (step.Unregistered && processAction is null)
        {
            CancelProcess();
        }
    }

    public Ff7BattleGuestProcessAction? PollProcess(long hostTick, Func<byte> nextRandomByte)
    {
        if (GuardianCharge is { } charge)
        {
            return PollGuardianCharge(charge, nextRandomByte);
        }
        if (!mixedProcessActive && angelWing)
        {
            BeginAngelWingTurn();
        }
        if (!mixedProcessActive)
        {
            return null;
        }
        if (angelWingFallback)
        {
            if (processActionQueued)
            {
                return null;
            }
            processActionQueued = true;
            return new(0, processTarget) { Command = Ff7BattleCommand.Attack };
        }
        if (processActionQueued)
        {
            CancelProcess();
            return null;
        }
        if (processAction is not { } action)
        {
            return null;
        }
        CrossoverAngelWingCast? tactic = angelWingCurrent;
        ushort targets = tactic is null ? SelectProcessTargets(action) : ReadAngelWingTargets(action, tactic.Anchor);
        if (targets == 0)
        {
            CancelProcess();
            return null;
        }
        processActionQueued = true;
        bool repeatsOrdinaryMagic = action.Command == 2 && (!angelWingCast || encounter.AngelWingRules is null);
        return new(ProcessKey(action), targets, System.Numerics.BitOperations.PopCount((uint)targets) > 1) { OrdinaryMagic = repeatsOrdinaryMagic, FreeMagic = angelWingCast };
    }

    public string? DuelProcessChoiceUnsupportedReason(BattleNativeDuelChoice choice)
    {
        return ProcessActionUnsupportedReason(DuelChoiceAction(choice), processUi: true);
    }

    private BattleNativeAction DuelChoiceAction(BattleNativeDuelChoice choice) => assets.NativeActions.Single(action => action.Command == (choice.Finisher ? 239 : 241) && action.ActionId == choice.ActionId);
    private BattleNativeAction SlotsCastAction(BattleNativeSlotsRoll slots) => assets.NativeActions.Single(action => action.Command == 16 && action.ActionId == slots.MagicId);

    private string? ProcessActionUnsupportedReason(BattleNativeAction action, bool processUi = false, bool prioritize = false)
    {
        action = action with { DispatchCommand = action.Command };
        if (ProcessActionRuleReason(action) is { } reason)
        {
            return reason;
        }
        int target = ProcessActionTarget(action);
        if (target < 0)
        {
            return "No valid target is available for this native Limit phase.";
        }
        if (HasOpenRetainedAction(action))
        {
            return null;
        }
        if (processUi && capabilityPreparation is not null)
        {
            if (preparationProcess != CurrentProcessCapabilityInput())
            {
                return CapabilityPreparing;
            }
            if (RetainedProcessState(action) is not null)
            {
                var key = AbilityCapabilityKey(ProcessKey(action), target, AbilityTargetMask(action, target));
                return abilityCapabilities.TryGetValue(key, out string? proven) ? proven :
                    duelCapabilitySelection?.Choice.ActionId == action.ActionId ? CapabilityPreparing : RetainedCapabilityOnSelection;
            }
        }
        return PresentationUnsupportedReason(action, ProcessKey(action), target, prioritize, processUi);
    }

    private string? ProcessActionRuleReason(BattleNativeAction action)
    {
        if (NativeBattleLimitLearningRules.SlotsMask(action) != 0 && encounter.LimitLearning.SlotsBefore is null)
        {
            return "Special Slots magic requires the original source learned-spell flags.";
        }
        return CrossoverBattleAbilityRules.UnsupportedReason(action with { Statuses1 = action.Statuses1 & ~0x2000000u });
    }

    private bool HasOpenRetainedAction(BattleNativeAction action) => action.Command is 237 or 238 or 241 && PresentedFire?.Presentation.Effect is { ServiceComplete: false };

    private int ProcessActionTarget(BattleNativeAction action)
    {
        if (angelWingCurrent is { } tactic)
        {
            ushort targets = ReadAngelWingTargets(action, tactic.Anchor);
            return targets == 0 ? -1 : System.Numerics.BitOperations.TrailingZeroCount((uint)targets);
        }

        byte flags = action.TargetFlags.GetValueOrDefault();
        if (NativeBattleLimitRules.IsFixedAllyTarget(flags))
        {
            return ActorSlot;
        }
        if (action.PresentationOnly || !SelectsProcessTargetAutomatically(action, flags))
        {
            int selected = System.Numerics.BitOperations.TrailingZeroCount((uint)processTarget);
            return selected < 10 && (action.PresentationOnly || AbilityTargetMask(action, selected) != 0) ? selected : -1;
        }
        return host.Actors.FirstOrDefault(actor => AbilityTargetIsLegal(flags, actor.Actor, host.GetOriginSavedStatuses(actor.Actor.Slot)) && ((flags & 0x30) == 0x20 || (actor.Actor.Slot >= 4) == ((flags & 0x40) != 0)))?.Actor.Slot ?? -1;
    }

    private bool SelectsProcessTargetAutomatically(BattleNativeAction action, byte flags)
    {
        return mixedSlots is not null || angelWingCast || action.Command == 19 || mixedDuel is { Phase: BattleNativeDuelPhase.Finisher } && (flags & 0x30) != 0x10;
    }

    private ushort SelectProcessTargets(BattleNativeAction action)
    {
        byte flags = action.TargetFlags.GetValueOrDefault();
        if (NativeBattleLimitRules.IsFixedAllyTarget(flags))
        {
            return checked((ushort)(1 << ActorSlot));
        }
        if (action.PresentationOnly)
        {
            return processTarget;
        }
        int target = System.Numerics.BitOperations.TrailingZeroCount((uint)processTarget);
        if (!SelectsProcessTargetAutomatically(action, flags))
        {
            return AbilityTargetMask(action, target);
        }
        bool enemy = (flags & 0x40) != 0;
        var candidates = host.Actors.Where(actor => (flags & 0x30) == 0x20 || (actor.Actor.Slot >= 4) == enemy).Where(actor => AbilityTargetIsLegal(flags, actor.Actor, host.GetOriginSavedStatuses(actor.Actor.Slot))).ToArray();
        if (candidates.Length == 0)
        {
            return 0;
        }
        if ((flags & 0x30) != 0x10)
        {
            return checked((ushort)candidates.Aggregate(0, (mask, actor) => mask | (1 << actor.Actor.Slot)));
        }
        Ff7BattleActorState preferred = candidates[ProcessRandomByte() % candidates.Length];
        if (mixedSlots is null)
        {
            return checked((ushort)(1 << preferred.Actor.Slot));
        }
        Ff7BattleActorState chosen = NativeBattleSlotsRules.SelectPriorityTarget(action, enemy, preferred, candidates,
            actor => ProcessTargetAbsorbs(action, actor.Actor.Slot),
            actor => ProcessSlotsStatusPriority(action, actor.Actor, enemy),
            actor => actor.Actor.HitPoints,
            actor => actor.Actor.Slot);
        return checked((ushort)(1 << chosen.Actor.Slot));
    }

    private bool ProcessTargetAbsorbs(BattleNativeAction action, int slot)
    {
        ushort hostElement = Ff7GuestBattleElements.ToHost((byte)(action.Element & -action.Element));
        return host.GuestAbilityTarget(slot).Native?.Affinities.Any(affinity => affinity.Rate == 6 && (hostElement & (1 << affinity.Type)) != 0) == true;
    }

    private int ProcessSlotsStatusPriority(BattleNativeAction action, Ff7BattleAiActor target, bool considerImmunity)
    {
        ushort saved = Ff7GuestBattleStatuses.ToOrigin(target.Statuses, host.GetOriginSavedStatuses(target.Slot));
        uint battle = Ff7GuestBattleStatuses.ToOriginBattle(target.Statuses) | host.GetOriginBattleStatuses(target.Slot);
        return NativeBattleSlotsRules.StatusPriority(action, considerImmunity, saved, battle, (requestedSaved, requestedBattle) => ProcessSlotsHasSusceptibleStatus(requestedSaved, requestedBattle, target));
    }

    private bool ProcessSlotsHasSusceptibleStatus(ushort saved, uint battle, Ff7BattleAiActor target)
    {
        uint mapped = Ff7GuestBattleStatuses.ToHostStatuses(saved, battle);
        uint immunity = host.GuestAbilityTarget(target.Slot).Native is { } native ? ~native.NativeStatusMask : 0;
        return (mapped & ~immunity) != 0 || (battle & Ff7GuestBattleStatuses.SupportedOwnedOriginBattle) != 0;
    }

    public void ProcessActionCompleted(ushort ability)
    {
        if (GuardianCharge is { Queued: true } charge && charge.Ability == ability)
        {
            encounter.GuardianCharge = charge.Following(GuardianAbility(ability).GuardianSummon);
            return;
        }
        if (angelWingFallback && ability == 0)
        {
            CancelProcess();
            return;
        }
        BattleNativeAction action = processAction ?? throw new InvalidDataException("The native Limit process lost its source phase.");
        if (ability != ProcessKey(action))
        {
            throw new InvalidDataException("The completed action belongs to a different native Limit phase.");
        }
        if (processCancelling && mixedShot?.Widget is null)
        {
            processAction = null;
            nextProcessAction = null;
            processActionQueued = false;
            if (action.Command == 238 || action.ActionId == 65532)
            {
                if (mixedDuel is null || mixedDuel.WidgetClosed)
                {
                    CancelProcess();
                }
            }
            else
            {
                PrepareProcessCancellation();
            }
            return;
        }
        processAction = nextProcessAction;
        nextProcessAction = null;
        processActionQueued = false;
        if (mixedDuel is { } duel)
        {
            if (action.Command == 11 && pendingDuelOpening is byte opening)
            {
                pendingDuelOpening = null;
                SelectProcessAction(241, opening);
            }
            else if (action.ActionId == 65530 && pendingDuelFinisher is byte finisher)
            {
                pendingDuelFinisher = null;
                SelectProcessAction(239, finisher);
            }
            else if (action.ActionId == 65532 || action.Command == 239)
            {
                if (duel.WidgetClosed)
                {
                    CancelProcess();
                }
            }
            else if (processAction is null && duel.Phase != BattleNativeDuelPhase.Ready)
            {
                throw new InvalidDataException("The native Duel phase completed before its source invocation acknowledgement.");
            }
        }
        else if (mixedShot is { } shot)
        {
            if (action.Command == 238 && shot.Widget is not { Closed: false })
            {
                CancelProcess();
            }
            else if (action.Command == 14 && shot.Widget is null)
            {
                throw new InvalidDataException("The native Shot phase completed before its widget registration.");
            }
        }
        else if (mixedSlots is { } slots && --mixedSlotsRemaining > 0)
        {
            SelectProcessAction(16, slots.MagicId);
        }
        else if (angelWingCurrent is not null && encounter.AngelWingRules?.Tactics is { } policy)
        {
            angelWingCurrent = null;
            if (!AdvanceAngelWingTactics(policy))
            {
                CancelProcess();
            }
        }
        else
        {
            CancelProcess();
        }
        capabilityVersion++;
    }

    public void ApplyProcessOperation(ushort ability, int targetSlot, Ff7BattleGuestProcessOperation operation)
    {
        if (!ProcessActive || processAction is not { } action || ProcessKey(action) != ability || targetSlot != ActorSlot || operation.SourceBattleStatuses != (action.Statuses1 & 0x2000000) || operation.StatusAttack != action.StatusAttack || !operation.Supported)
        {
            throw new InvalidDataException("The source execution status contradicts its active native Limit receipt.");
        }
        angelWing = true;
    }

    public void RequestProcessCancellation()
    {
        if (!ProcessActive || processCancelling)
        {
            return;
        }
        processCancelling = true;
        mixedSlotsChecking = false;
        duelCapabilitySelection = null;
        StopRetainedDuelProbe();
        if (mixedShot is { Widget: { } })
        {
            shotCloseRequested = true;
            if (nextProcessAction?.Command != 238)
            {
                nextProcessAction = null;
            }
            if (Invocation is null && processAction?.Command != 238)
            {
                processAction = nextProcessAction;
                nextProcessAction = null;
                processActionQueued = false;
            }
            return;
        }
        nextProcessAction = null;
        pendingDuelFinisher = null;
        pendingDuelOpening = null;
        ProcessFailure = null;
        if (mixedDuel is { } duel)
        {
            mixedDuel = NativeBattleDuelRules.RequestWidgetClose(duel);
            pendingDuelPulses.Clear();
        }
        if (mixedShot is { } shot)
        {
            mixedShot = shot with { Phase = BattleNativeShotPhase.Ending, Ui = new(BattleTimedInputUiPhase.Closing) };
        }
        if (Invocation is null)
        {
            processAction = null;
            processActionQueued = false;
            PrepareProcessCancellation();
        }
    }

    private void PrepareProcessCancellation()
    {
        if (processBackground?.Presentation.Effect is null)
        {
            CancelProcess();
            return;
        }
        if (mixedDuel is not null)
        {
            QueueProcessAction(NativeBattleDuelRules.Control(65532, 0), true);
        }
        else if (mixedShot is { } shot)
        {
            SelectProcessAction(238, shot.ActionId);
        }
        else
        {
            CancelProcess();
        }
    }

    public void CancelProcess()
    {
        if (GuardianCharge is not null)
        {
            encounter.GuardianCharge = null;
        }
        mixedProcessActive = false;
        processCancelling = false;
        mixedDuel = null;
        pendingDuelPulses.Clear();
        lastDuelInputTick = -1;
        mixedShot = null;
        acceptedShotDebits = 0;
        shotFireRequested = false;
        shotCloseRequested = false;
        mixedSlots = null;
        mixedSlotsDeal = null;
        mixedSlotsAccepted = false;
        mixedSlotsChecking = false;
        duelCapabilitySelection = null;
        StopRetainedDuelProbe();
        angelWingCast = false;
        angelWingFallback = false;
        angelWingCurrent = null;
        angelWingPending = [];
        restoredAngelWingParticipantSlots = [];
        processAction = null;
        nextProcessAction = null;
        pendingDuelFinisher = null;
        pendingDuelOpening = null;
        processParticipantBindings = [];
        if (processBackground is { } background)
        {
            background.Presentation.Effect?.Dispose();
            processBackground = null;
        }
        processActionQueued = false;
        ProcessFailure = null;
        capabilityVersion++;
    }

    private void AcknowledgeProcessInvocation()
    {
        if (mixedDuel is { Phase: BattleNativeDuelPhase.Opening or BattleNativeDuelPhase.AwaitingEffect } duel && processAction?.Command == 241 && processAction.ActionId <= byte.MaxValue)
        {
            if (duel.Phase == BattleNativeDuelPhase.Opening)
            {
                BattlePresentationCallbackStep clock = BattlePresentationTiming.Advance(0, false, TimeSpan.FromTicks(HostTime(host.Tick)));
                processClock = host.Tick;
                processRemainder = 2 * clock.Subticks + (clock.HalfSubtick ? 1 : 0);
            }
            pendingDuelPulses.Clear();
            lastDuelInputTick = -1;
            mixedDuel = NativeBattleDuelRules.AcknowledgeWidgetReady(duel);
        }
    }

    private void AcknowledgeProcessServiceCompletion()
    {
        if (mixedShot is { Widget: null } shot && processAction?.Command == 14)
        {
            BattlePresentationCallbackStep clock = BattlePresentationTiming.Advance(0, false, TimeSpan.FromTicks(HostTime(host.Tick)));
            processClock = host.Tick;
            processRemainder = 2 * clock.Subticks + (clock.HalfSubtick ? 1 : 0);
            NativeBattleShotWidgetState widget = NativeBattleShotWidgetState.Register(shot.InitialTimer);
            PublishProcessShotWidget(shot, widget.Advance(frame33: false, fired: false, closeRequested: false, shot.RemainingAmmo));
        }
        else if (mixedShot is { Phase: BattleNativeShotPhase.AwaitingEffect, Widget: { } widget } active && processAction?.Command == 237)
        {
            mixedShot = active with { Widget = widget.Rearm() };
        }
    }

    private CrossoverNativeMagicPresentationState? RetainedProcessState(BattleNativeAction action) => ProcessActive && action.Command is 237 or 238 or 241 ? PresentedFire?.Presentation : null;
    private NativeBattleEffectPresentation? RetainedProcessOwner(BattleNativeAction action) => RetainedProcessState(action)?.Effect;

    private byte ProcessRandomByte()
    {
        limitSelection = limitSelection! with { Random = limitSelection!.Random.Draw(out byte result) };
        return result;
    }

    private void BeginAngelWingTurn()
    {
        int[] enemies = host.Actors.Where(actor => actor.Actor.Slot >= 4 && actor.Actor.HitPoints > 0 && (actor.Actor.Conditions & 8) != 0).Select(actor => actor.Actor.Slot).ToArray();
        if (enemies.Length == 0)
        {
            return;
        }
        mixedProcessActive = true;
        CaptureProcessParticipants(enemies[0]);
        processClock = host.Tick;
        processRemainder = 0;
        if (encounter.AngelWingRules?.Tactics is { } tactics)
        {
            angelWingPending = PlanAngelWingTactics(tactics);
            if (AdvanceAngelWingTactics(tactics, recheckTargets: false))
            {
                angelWingCast = true;
                return;
            }
            SelectAngelWingFallback(enemies);
            return;
        }

        NativeCharacterVitals owner = encounter.Working;
        (NativeMagicStock[] inventory, bool logical) = NativeBattleAngelWingRules.ReadStock(owner.Records[kit.RecordRow].MagicInventory, owner, kit.RecordRow);
        byte? selected = encounter.AngelWingRules?.Weapons is { } weapons ? weapons.SelectSpell(kit.Weapon, () => ProcessRandomByte()) :
            NativeBattleAngelWingRules.SelectStockSpell(inventory, logical, spell => NativeBattleAngelWingRules.IsStockSpellEligible(spell, owner, kit.RecordRow, id => ReadAngelWingSpell((ushort)id)?.TargetFlags ?? 0), () => ProcessRandomByte());
        if (selected is not byte spellId)
        {
            SelectAngelWingFallback(enemies);
            return;
        }
        SelectProcessAction(2, spellId);
        angelWingCast = true;
        processTarget = checked((ushort)(1 << enemies[0]));
    }

    private void SelectAngelWingFallback(int[] enemies)
    {
        angelWingFallback = true;
        processTarget = checked((ushort)(1 << enemies[ProcessRandomByte() % enemies.Length]));
    }

    private void CommitProcessCost(BattleNativeAction action, int target)
    {
        if (mixedShot is null || action.Command != 237)
        {
            return;
        }
        if (acceptedShotDebits <= 0)
        {
            throw new InvalidDataException("The source Shot phase has no accepted ammunition debit.");
        }
        acceptedShotDebits--;
    }

    public bool IsPresentationOnly(ushort ability) => ability == ScanMagicId || IsDrawStock(ability) || IsMonsterOperation(ability) || processAction is { PresentationOnly: true } action && ProcessKey(action) == ability;

    public string? PresentationOnlyUnsupportedReason(ushort ability, int targetSlot)
    {
        if (attack.Visual is not { } visual)
        {
            return "The native source actor is not ready.";
        }
        if (ability == ScanMagicId)
        {
            if (!OperationAvailable(ability, targetSlot) || readForeignGeometry is null)
            {
                return "Scan requires a living enemy with posed battle geometry.";
            }
            return null;
        }
        if (IsDrawStock(ability) && !OperationAvailable(ability, targetSlot))
        {
            return "The Draw source is no longer available.";
        }
        if (IsMonsterOperation(ability))
        {
            return MonsterOperationAvailable(ability, targetSlot) ? null : "The selected monster is no longer available.";
        }
        try
        {
            BattleNativeAction action = IsDrawStock(ability) ? DrawStockPresentation(ability) : NativeAbility(ability);
            var source = host.VisualPlacement(ActorSlot);
            CrossoverGunbladeHostPlacement placement = new(Ff7BattlePosition.FromVector(source.Position), source.Yaw);
            BattleModelOwner owner = ProcessActive ? ReadProcessParticipantOwner(targetSlot) : ReadPresentationOwner(targetSlot);
            NativeBattleContactHalf contact = NativeBattleContactHalf.FromScratch(owner, 0, 1, 0, 0, 0, 0);
            CrossoverNativeMagicPresentationState state = fireProgram.Begin(visual.Model, targetSlot, encounter.CrtRandom, contact, action, encounter.GlobalRandom, CreateArena(placement), RetainedProcessOwner(action), ProcessParticipantBindings, RetainedProcessState(action), hostCameraPose: CrossoverBattleCamera.CaptureSummonPose(action, host.RenderCameraOutput, placement), sourceLimitFamily: RetainedCastFamily(action));
            return fireProgram.TryPreflight(state, () => ReadAbilityAnchor(placement, targetSlot), () => ReadAbilityTransform(placement, targetSlot), CrossoverNativeSpriteRenderer.Camera(host.RenderCameraOutput, placement.Matrix), readForeignGeometry is null && encounter.GuestAt(targetSlot) is null ? null : () => ReadAbilityForeign(placement, targetSlot), out string? reason, readGroupForeign: readForeignGeometry is null ? null : slot => ReadAbilityForeign(placement, slot)) ? null : reason;
        }
        catch (Exception error) when (error is NotSupportedException or InvalidDataException or InvalidOperationException or ArgumentException or OverflowException)
        {
            return error.Message;
        }
    }

    public void BeginPresentationOnly(Ff7BattleGuestInvocation invocation, Ff7BattlePlacement source, Ff7BattleGuestAttackTarget target)
    {
        fire = PreparePresentationOnly(invocation, source, target, NativeAbility(invocation.GuestAbility));
        processBackground = null;
    }

    public string? TryBeginPresentationOnly(Ff7BattleGuestInvocation invocation, Ff7BattlePlacement source, Ff7BattleGuestAttackTarget target, Func<byte> nextRandomByte)
    {
        if (IsMonsterOperation(invocation.GuestAbility))
        {
            BattleNativeAction action = NativeAbility(invocation.GuestAbility) with { PresentationOnly = true };
            bool? preparedCard = null;
            if (action.Command == 29)
            {
                preparedCard = PrepareMonsterCard(target.Actor, nextRandomByte, out string? refusal);
                if (refusal is not null)
                {
                    return refusal;
                }
            }
            fire = PreparePresentationOnly(invocation, source, target, action, cardResult: preparedCard) with { PreparedMonsterCard = preparedCard };
            return null;
        }
        if (invocation.GuestAbility == ScanMagicId)
        {
            return BeginScan(invocation, source, target);
        }
        if (!IsDrawStock(invocation.GuestAbility))
        {
            BeginPresentationOnly(invocation, source, target);
            return null;
        }
        CrossoverGuestFireHostState pending = PreparePresentationOnly(invocation, source, target, DrawStockPresentation(invocation.GuestAbility));
        string result = ExecuteOperation(invocation.GuestAbility, target.Slot, nextRandomByte);
        if (completedDrawStock != invocation.GuestAbility)
        {
            return result;
        }
        fire = pending with { CompletionMessage = result };
        return null;
    }

    private CrossoverGuestFireHostState PreparePresentationOnly(Ff7BattleGuestInvocation invocation, Ff7BattlePlacement source, Ff7BattleGuestAttackTarget target, BattleNativeAction action, bool hostedScan = false, bool? cardResult = null)
    {
        if (!action.PresentationOnly || Invocation is not null || attack.Visual is not { } visual)
        {
            throw new InvalidOperationException("The native presentation-only phase has no ready source owner.");
        }
        CrossoverGunbladeHostPlacement placement = new(Ff7BattlePosition.FromVector(source.Position), source.Yaw);
        BattleModelOwner owner = ProcessActive ? ReadProcessParticipantOwner(target.Slot) : ReadPresentationOwner(target.Slot);
        NativeBattleContactHalf contact = NativeBattleContactHalf.FromScratch(owner, 0, cardResult == false ? (byte)0 : (byte)1, cardResult == false ? (byte)4 : (byte)0, 0, 0, 0);
        NativeBattleCameraPose? camera = hostedScan ? CrossoverBattleCamera.CaptureHostPose(host.RenderCameraOutput, placement) : CrossoverBattleCamera.CaptureSummonPose(action, host.RenderCameraOutput, placement);
        CrossoverNativeMagicPresentationState presentation = fireProgram.Begin(visual.Model, target.Slot, encounter.CrtRandom, contact, action, encounter.GlobalRandom, CreateArena(placement), RetainedProcessOwner(action), ProcessParticipantBindings, RetainedProcessState(action), hostCameraPose: camera, sourceLimitFamily: RetainedCastFamily(action)) with { HostedScan = hostedScan };
        BattlePresentationCallbackStep clock = BattlePresentationTiming.Advance(0, false, TimeSpan.FromTicks(HostTime(invocation.StartedAt)));
        return new(invocation, invocation.StartedAt, clock.Subticks, clock.HalfSubtick, placement, target.CollisionRadius, new(CrossoverGunbladeHostAttack.ProjectPhysicalSource(kit), new(0, 0, 0), 0), null, presentation, false);
    }
}
