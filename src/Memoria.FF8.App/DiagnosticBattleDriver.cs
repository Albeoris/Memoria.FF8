using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;
using Memoria.FF8.BattleEffects;

namespace Memoria.FF8;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record DiagnosticBattleDriverRecipe([property: JsonRequired] BattleInput Input, [property: JsonRequired] ushort ExpectedEffect)
{
    public double BaselineSeconds { get; init; } = 1;
    public double ReadinessTimeoutSeconds { get; init; } = 30;
    public double ActionTimeoutSeconds { get; init; } = 120;
    public double DispatchTimeoutSeconds { get; init; } = 10;
    public double OverallTimeoutSeconds { get; init; } = 300;
    public int TailFrames { get; init; } = 2;
    public string? ProgressPath { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SuppressProgressHeartbeat { get; init; }
    public DiagnosticPresentationDeclaration? Presentation { get; init; }
    public bool RequiresCapabilityAdapter { get; init; }
    public bool RequiresCombatRepairs { get; init; }
    public BattleDiagnosticEnemyAbility? EnemyAbility { get; init; }
    public BattleDiagnosticLimitSelection? LimitSelection { get; init; }
    public DiagnosticShotCycleDeclaration? ShotCycle { get; init; }
    public DiagnosticDuelCycleDeclaration? DuelCycle { get; init; }
    public DiagnosticSlotsDeclaration? SlotsAdmission { get; init; }
    public DiagnosticFreshEntryDeclaration? FreshEntry { get; init; }
    public DiagnosticCounterCycleDeclaration? CounterCycle { get; init; }
    public DiagnosticEnemyTrigger? EnemyTrigger { get; init; }
    public bool IndependentRosterEntry { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PassiveNativeSupport { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DoomExpiration { get; init; }
    public int? ExpectedNativeAction { get; init; }
    public byte? ExpectedNativeCommand { get; init; }
    public ushort[] SupportingEffects { get; init; } = [];
    public BattleDiagnosticSupportingInvocation[] SupportingInvocations { get; init; } = [];
    public BattleDiagnosticCombatRepair[] Repairs { get; init; } = [];
    public BattleDiagnosticTerminalHoldDeclaration? TerminalHold { get; init; }

    internal void Validate()
    {
        if (Input is null)
        {
            throw new InvalidDataException("Diagnostic driver requires a semantic input.");
        }
        Input.Validate();
        Presentation?.Validate();
        if (Presentation?.VisualSignalPath is not null && (Input.Ability != BattleAbility.Magic || ExpectedNativeCommand != 2 || ExpectedNativeAction is null || EnemyAbility is not null || LimitSelection is not null || SupportingEffects is null || SupportingEffects.Length != 0 || SupportingInvocations is null || SupportingInvocations.Length != 0))
        {
            throw new NotSupportedException("Visual presentation currently requires one explicit ordinary native magic command/action without supporting invocations.");
        }
        if (Presentation is not null && (FreshEntry is not null || ShotCycle is not null || CounterCycle is not null || Repairs is null || Repairs.Length != 0 || TerminalHold is not null))
        {
            throw new InvalidDataException("Presentation requires one ordinary invocation without composed cycles, fresh-entry scoring or rearm protocols.");
        }
        FreshEntry?.Validate();
        TerminalHold?.Validate();
        bool deathTrigger = EnemyTrigger is { Callback: 3, AllocatedFocus: null, MaximumAttempts: 1 };
        bool independentVictoryHold = IndependentRosterEntry && TerminalHold is { Candidate: BattleOutcome.Victory } &&
            TerminalHold.PartyActorIds.Length == 1 && TerminalHold.PartyActorIds[0] == Input.ActorId && ExpectedNativeCommand.HasValue && ExpectedNativeAction.HasValue &&
            Repairs is { Length: 0 } && EnemyAbility is null && (EnemyTrigger is null || deathTrigger) && CounterCycle is null && ShotCycle is null && DuelCycle is null;
        bool victoryHold = TerminalHold is { Candidate: BattleOutcome.Victory } && FreshEntry is not null && SlotsAdmission is { MagicAction: 53 or 56 } && Repairs is { Length: 0 } && TerminalHold.PartyActorIds.Length == 1 && TerminalHold.PartyActorIds[0] == Input.ActorId && ExpectedNativeCommand == 16 && ExpectedNativeAction == SlotsAdmission.MagicAction && ExpectedEffect == SlotsAdmission.Effect;
        if (TerminalHold?.Candidate == BattleOutcome.Victory && !victoryHold && !independentVictoryHold)
        {
            throw new InvalidDataException("A victory hold requires one explicitly identified fresh player invocation, its caster and no repairs.");
        }
        if (FreshEntry is not null && (ShotCycle is not null || CounterCycle is not null || EnemyAbility is not null || SupportingEffects is null || SupportingEffects.Length != 0 || SupportingInvocations is null || SupportingInvocations.Length != 0 || Repairs is null || Repairs.Length != 0 || TerminalHold is not null && !victoryHold || ExpectedNativeCommand == 250))
        {
            throw new InvalidDataException("Fresh entry requires one ordinary native invocation without repairs, rearm, hold or composed cycle protocols.");
        }
        EnemyAbility?.Validate();
        EnemyTrigger?.Validate(Input);
        if (EnemyAbility is { MaximumTurnAttempts: > 1 } && !IndependentRosterEntry)
        {
            throw new InvalidDataException("A repeated native turn probe requires an independent original entry for each measured use.");
        }
        if (DoomExpiration && (Input is not { Kind: BattleInputKind.Action, Ability: BattleAbility.NativeCommand, ActionId: (30 << 16) | 4, TargetId: not null } ||
            Input.ActorId == Input.TargetId || ExpectedEffect != 9 || ExpectedNativeAction != 43 || ExpectedNativeCommand != 246 ||
            !IndependentRosterEntry || EnemyAbility is not null || EnemyTrigger is not null || SupportingEffects is not { Length: 0 } || SupportingInvocations is not { Length: 0 }))
        {
            throw new InvalidDataException("Doom expiration requires a genuine equipped Doom submission and its distinct recipient's original 246/43 expiry in one independent entry.");
        }
        if (PassiveNativeSupport && (!IndependentRosterEntry || BaselineSeconds != 0 || Input.Kind != BattleInputKind.Action || Input.Ability != BattleAbility.NativeCommand ||
            Input.ActionId != ExpectedNativeAction || Input.ActorId is null || Input.TargetId is null || !MatchesPassiveSupportInvocation() ||
            EnemyAbility is not null || EnemyTrigger is not null || LimitSelection is not null || DoomExpiration || ShotCycle is not null || CounterCycle is not null || DuelCycle is not null || SlotsAdmission is not null || SupportingEffects is not { Length: 0 } || SupportingInvocations is not { Length: 0 }))
        {
            throw new InvalidDataException("Passive support requires one independent native clock invocation with its exact original effect and owner.");
        }
        if (IndependentRosterEntry && (FreshEntry is not null || Presentation is not null || TerminalHold is not null && !independentVictoryHold || Repairs is not { Length: 0 }))
        {
            throw new InvalidDataException("Independent roster entry requires its own lifetime with no legacy fresh-entry, presentation transfer or between-use repairs.");
        }
        if (EnemyTrigger is not null && (ExpectedNativeAction is null || EnemyAbility is not null || LimitSelection is not null ||
            FreshEntry is not null || ShotCycle is not null || DuelCycle is not null || CounterCycle is not null || SlotsAdmission is not null ||
            Presentation is not null || TerminalHold is not null && !independentVictoryHold || Repairs is not { Length: 0 }))
        {
            throw new InvalidDataException("An enemy trigger preparation uses one independent entry and an explicit native action.");
        }
        LimitSelection?.Validate();
        DuelCycle?.Validate(Input, ExpectedEffect, ExpectedNativeAction, ExpectedNativeCommand);
        if (DuelCycle is not null && (LimitSelection is not { MinimumCrisisLevel: 1, MaximumCrisisLevel: 1 } || ShotCycle is not null || SlotsAdmission is not null || CounterCycle is not null || FreshEntry is not null || EnemyAbility is not null || Presentation is not null || TerminalHold is not null || Repairs is not { Length: 0 } || SupportingEffects is not { Length: 0 } || SupportingInvocations is not { Length: 0 }))
        {
            throw new InvalidDataException("Duel requires its sole ordinary command11 input cycle without supporting dispatch bypasses or repairs.");
        }
        if (Input.Kind == BattleInputKind.Action && Input.Ability == BattleAbility.LimitBreak && Input.ActionId == (11 << 16) && DuelCycle is null)
        {
            throw new InvalidDataException("Ordinary Duel diagnostics require their explicit native input and timer-closure declaration.");
        }
        if (SupportingEffects is null || SupportingEffects.Any(effect => effect == 0 || effect == ExpectedEffect) || SupportingEffects.Distinct().Count() != SupportingEffects.Length || Repairs is null || Repairs.Length > 3 || Repairs.Any(repair => repair is null))
        {
            throw new InvalidDataException("Diagnostic supporting dispatches and between-execution repairs must be explicit and bounded.");
        }
        foreach (BattleDiagnosticCombatRepair repair in Repairs)
        {
            repair.Validate();
        }
        if (SupportingInvocations is null || SupportingInvocations.Length > 32 || SupportingInvocations.Any(invocation => invocation is null) || SupportingInvocations.Distinct().Count() != SupportingInvocations.Length)
        {
            throw new InvalidDataException("Diagnostic supporting invocations require distinct bounded original reaction descriptors.");
        }
        foreach (BattleDiagnosticSupportingInvocation invocation in SupportingInvocations)
        {
            invocation.Validate();
            if (invocation.EffectId == ExpectedEffect || string.Equals(invocation.ActorId, Input.ActorId, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Diagnostic supporting invocations must belong to another actor and preserve the focal effect identity.");
            }
        }
        SlotsAdmission?.Validate(Input, ExpectedEffect, ExpectedNativeAction, ExpectedNativeCommand);
        if (SlotsAdmission is not null && (LimitSelection is null || ShotCycle is not null || CounterCycle is not null || EnemyAbility is not null || SupportingEffects.Length != 0 || SupportingInvocations.Length != 0 || Repairs.Length != 0 || TerminalHold is not null && !victoryHold && !independentVictoryHold))
        {
            throw new InvalidDataException("Slots admission requires its real Limit selection and cannot use other protocols, supporting invocations, repairs or terminal holds.");
        }
        ShotCycle?.Validate(Input, ExpectedEffect, ExpectedNativeAction, ExpectedNativeCommand);
        CounterCycle?.ValidateComposition(Input, ExpectedEffect, ExpectedNativeAction, ExpectedNativeCommand, ShotCycle is not null, EnemyAbility is not null, LimitSelection is not null, SupportingEffects, SupportingInvocations);
        if (ShotCycle is not null && (LimitSelection is null || EnemyAbility is not null || SupportingEffects.Length != 0 || SupportingInvocations.Length != 0 || Repairs.Length != 0 || TerminalHold is not null))
        {
            throw new InvalidDataException("Shot cycles require their real Limit selection and cannot use supporting-effect bypasses, repairs or terminal holds.");
        }
        if (TerminalHold is { Candidate: BattleOutcome.Defeat } && (Repairs.Length == 0 || TerminalHold.PartyActorIds.Any(actorId => !Repairs.Any(repair => string.Equals(repair.ActorId, actorId, StringComparison.Ordinal)))))
        {
            throw new InvalidDataException("Diagnostic terminal hold requires explicit between-execution repairs for every declared party actor.");
        }
        if (ExpectedNativeAction is < 0 or > ushort.MaxValue || ExpectedNativeAction.HasValue != ExpectedNativeCommand.HasValue)
        {
            throw new InvalidDataException("Explicit native invocation identity requires a command/action pair.");
        }
        if (Input.Kind is not (BattleInputKind.Action or BattleInputKind.Attack) || Input.Ability == BattleAbility.LimitBreak && LimitSelection is null || RequiresCapabilityAdapter || RequiresCombatRepairs || EnemyAbility is not null && (Input.Ability != BattleAbility.EnemyAbility || Input.ActionId != EnemyAbility.ActionId) || EnemyAbility is not null && LimitSelection is not null)
        {
            throw new NotSupportedException("The driver requires ordinary semantic input or an explicit native enemy/Limit selection; unresolved capabilities and combat repairs need typed adapters.");
        }
        if (!double.IsFinite(BaselineSeconds) || BaselineSeconds < 0 || !double.IsFinite(ReadinessTimeoutSeconds) || ReadinessTimeoutSeconds <= 0 || !double.IsFinite(ActionTimeoutSeconds) || ActionTimeoutSeconds <= 0 || !double.IsFinite(DispatchTimeoutSeconds) || DispatchTimeoutSeconds <= 0 || !double.IsFinite(OverallTimeoutSeconds) || OverallTimeoutSeconds <= 0 || TailFrames < 2)
        {
            throw new InvalidDataException("Diagnostic driver requires finite positive deadlines, an installed effect identity and at least two presented tail frames.");
        }
    }

    private bool MatchesPassiveSupportInvocation() => (ExpectedNativeCommand, ExpectedNativeAction, ExpectedEffect) switch
    {
        (240, 12, 93) or (240, 13, 94) or (240, 14, 92) => true,
        (245, 0, 187) or (245, 7, 329) or (245, 8, 330) or (245, 9, 328) or (245, 10, 327) => true,
        _ => false
    };
}

internal enum DiagnosticDriverStage
{
    Readiness,
    Baseline,
    AwaitPresentation,
    AwaitVisualPresentation,
    AwaitDispatch,
    Drain,
    Tail,
    PresentationHold,
    Completed,
    Blocked
}

internal sealed record DiagnosticDriverObservation(double Seconds, long Callback, long PresentedFrame, bool Ready, bool Drained, bool Terminal, string[] DrainBlockers, BattleComponentHeldScreenBlendCertificate? HeldScreenBlend = null, BattleDiagnosticAftercareTail? AftercareTail = null);

/// <summary>Ordinary two-use diagnostics, with an explicit fresh-entry single-use protocol; completion is a candidate rather than acceptance.</summary>
internal sealed class DiagnosticBattleDriver
{
    private readonly DiagnosticBattleDriverRecipe recipe;
    private int enemyTriggerAttempts;
    private bool renzokukenPreliminaryDispatched;
    private readonly double started;
    private double stageStarted;
    private double executionStarted;
    private long previousCallback = -1;
    private long tailStarted;
    private long lastDispatchSerial;
    private string? allocatedFocalActor;
    private string? blockedCampaignStage;
    private readonly List<BattleDiagnosticEffectDispatch> dispatches = [];
    private readonly List<BattleDiagnosticEffectDispatch> reflectionDispatches = [];
    private BattleDiagnosticEffectDispatch? currentFocalDispatch;
    internal BattleDiagnosticEffectDispatch? HeldScreenBlendDispatch => Stage == DiagnosticDriverStage.Drain &&
        recipe is { ExpectedEffect: 211, TerminalHold: null, EnemyTrigger: { Model: 112, SceneSlot: 0, Callback: 3, AllocatedFocus: null, MaximumAttempts: 1 } } &&
        currentFocalDispatch is { ActorId: "enemy-0", NativeActorIndex: 3, NativeCommand: 8, ActionId: 317 } ? currentFocalDispatch : null;
    private readonly List<DiagnosticShotCycleDriver> shotCycles = [];
    internal DiagnosticShotCycleDriver? ShotCycle => shotCycles.LastOrDefault();
    internal DiagnosticShotCycleReceipt[] ShotReceipts => shotCycles.Select(cycle => cycle.Receipt).ToArray();
    private readonly List<DiagnosticDuelCycleDriver> duelCycles = [];
    internal DiagnosticDuelCycleDriver? DuelCycle => duelCycles.LastOrDefault();
    internal DiagnosticDuelCycleReceipt[] DuelReceipts => duelCycles.Select(cycle => cycle.Receipt).ToArray();

    internal void BeginDuelCycle(DiagnosticDuelCycleReceipt receipt)
    {
        if (recipe.DuelCycle is null || Stage != DiagnosticDriverStage.AwaitDispatch || receipt.Execution != Execution || duelCycles.Count != Execution - 1 || receipt.Declaration != recipe.DuelCycle || DuelCycle is { Completed: false })
        {
            throw new InvalidDataException("Duel cycle cannot replace an unfinished ordinary invocation.");
        }
        duelCycles.Add(new(receipt));
    }

    internal void ObserveDuelDispatch(BattleDiagnosticEffectDispatch dispatch, DiagnosticDuelDispatchPackets packets)
    {
        if (recipe.DuelCycle is null || DuelCycle is not { } cycle || dispatch.Serial <= lastDispatchSerial || Stage is not (DiagnosticDriverStage.AwaitDispatch or DiagnosticDriverStage.Drain))
        {
            throw new InvalidDataException("Duel dispatch is outside its actual ordinary invocation.");
        }
        lastDispatchSerial = dispatch.Serial;
        if (cycle.ObserveDispatch(dispatch, packets))
        {
            dispatches.Add(dispatch);
            currentFocalDispatch = dispatch;
            Stage = DiagnosticDriverStage.Drain;
        }
    }

    private readonly List<DiagnosticCounterCycleDriver> counterCycles = [];
    internal DiagnosticCounterCycleDriver? CounterCycle => counterCycles.LastOrDefault();
    internal DiagnosticCounterCycleReceipt[] CounterReceipts => counterCycles.Select(cycle => cycle.Receipt).ToArray();

    internal void BeginCounterCycle(DiagnosticCounterCycleReceipt receipt)
    {
        if (recipe.CounterCycle is null || Stage != DiagnosticDriverStage.AwaitDispatch || receipt.Execution != Execution || counterCycles.Count != Execution - 1 || receipt.Declaration != recipe.CounterCycle || CounterCycle is { Completed: false })
        {
            throw new InvalidOperationException("Counter cycle cannot start outside its ordinary execution admission boundary.");
        }
        counterCycles.Add(new(receipt, recipe.Input));
    }

    internal void BeginShotCycle(DiagnosticShotCycleReceipt receipt)
    {
        if (recipe.ShotCycle is null || Stage != DiagnosticDriverStage.AwaitDispatch || receipt.Execution != Execution || shotCycles.Count != Execution - 1 || receipt.Declaration != recipe.ShotCycle || ShotCycle is { Completed: false })
        {
            throw new InvalidOperationException("Shot cycle cannot start outside its independent command admission boundary.");
        }
        shotCycles.Add(new(receipt, recipe.Input));
    }

    internal DiagnosticBattleDriver(DiagnosticBattleDriverRecipe recipe, double seconds)
    {
        recipe.Validate();
        this.recipe = recipe;
        started = stageStarted = seconds;
        if (recipe.PassiveNativeSupport)
        {
            Stage = DiagnosticDriverStage.AwaitDispatch;
            executionStarted = seconds;
        }
    }

    internal DiagnosticDriverStage Stage { get; private set; }
    internal int Execution { get; private set; } = 1;
    internal string? Blocker { get; private set; }

    internal void HoldVisualPresentation()
    {
        if (recipe.Presentation?.VisualSignalPath is null || Stage != DiagnosticDriverStage.AwaitDispatch || dispatches.Count != 0)
        {
            throw new InvalidOperationException("Visual hold requires the undispatched first native invocation.");
        }
        Stage = DiagnosticDriverStage.AwaitVisualPresentation;
    }

    internal void ReleaseVisualPresentation(double seconds)
    {
        if (Stage != DiagnosticDriverStage.AwaitVisualPresentation)
        {
            throw new InvalidOperationException("Visual release requires the held native entry boundary.");
        }
        Stage = DiagnosticDriverStage.AwaitDispatch;
        executionStarted = seconds;
    }
    internal BattleDiagnosticInvocationRelease? FocalRelease { get; private set; }
    internal BattleDiagnosticInvocationFollowupRelease? FocalFollowupRelease { get; private set; }
    internal BattleDiagnosticTerminalHoldReceipt? TerminalTextureAdmission { get; private set; }

    internal void ObserveTerminalTextureAdmission(BattleDiagnosticTerminalHoldReceipt admission)
    {
        if (Stage != DiagnosticDriverStage.Drain || FocalRelease?.TerminalTextures?.Hold.Phase != BattleDiagnosticTerminalHoldPhase.Armed || TerminalTextureAdmission is not null)
        {
            throw new InvalidDataException("Prospective texture admission is outside its sealed single-use main boundary.");
        }
        DiagnosticInvocationReleaseValidation.ValidateTerminalTextureAdmission(FocalRelease, admission);
        TerminalTextureAdmission = admission.CaptureDetached();
    }

    internal void ObserveTerminalTextureAttempt(BattleDiagnosticTerminalTextureAttempt attempt)
    {
        if (recipe.FreshEntry is not null && recipe.TerminalHold?.Candidate == BattleOutcome.Victory && Stage == DiagnosticDriverStage.Drain && FocalRelease is null && currentFocalDispatch is not null && attempt.Result == "unsupported" && attempt.Completion.Dispatch == currentFocalDispatch && attempt.Completion.Dispatch.NativeCommand == 16 && attempt.Completion.Dispatch.ActionId is 53 or 56)
        {
            Fail("FOCAL_TERMINAL_COMPLETION_UNSUPPORTED: " + string.Join(",", attempt.FailedGuards));
        }
    }

    internal void ObserveInvocationRelease(BattleDiagnosticInvocationRelease release)
    {
        if (recipe.FreshEntry is null || Stage != DiagnosticDriverStage.Drain || currentFocalDispatch is null || FocalRelease is not null)
        {
            throw new InvalidDataException("Focal release is outside its single-use invocation.");
        }
        DiagnosticInvocationReleaseValidation.Validate(release, currentFocalDispatch, release.LifecycleId);
        FocalRelease = release;
    }

    internal void ObserveInvocationFollowupRelease(BattleDiagnosticInvocationFollowupRelease release)
    {
        if (recipe.FreshEntry is null || Stage != DiagnosticDriverStage.Drain || currentFocalDispatch is null || FocalRelease is not null)
        {
            throw new InvalidDataException("Follow-up release is outside its single-use invocation.");
        }
        DiagnosticInvocationReleaseValidation.ValidateFollowup(release, currentFocalDispatch, release.FocalRetirement.LifecycleId);
        FocalFollowupRelease = release;
        FocalRelease = release.FocalRetirement;
    }

    internal IReadOnlyList<BattleDiagnosticEffectDispatch> Dispatches => dispatches;
    internal IReadOnlyList<BattleDiagnosticEffectDispatch> ReflectionDispatches => reflectionDispatches;
    internal string[] LastDrainBlockers { get; private set; } = [];
    internal bool Finished => Stage is DiagnosticDriverStage.Completed or DiagnosticDriverStage.Blocked;
    internal string CampaignStage => Stage == DiagnosticDriverStage.Blocked ? blockedCampaignStage ?? "initialization" : Stage == DiagnosticDriverStage.Completed ? "teardown" : Execution == 1 ? Stage is DiagnosticDriverStage.Readiness or DiagnosticDriverStage.Baseline ? "initialization" : "action_one" : Stage is DiagnosticDriverStage.Readiness ? "cleanup_rearm" : "action_two";

    internal void BindAllocatedFocalActor(string actorId)
    {
        if (recipe.EnemyTrigger?.AllocatedFocus is null || Stage != DiagnosticDriverStage.AwaitDispatch || allocatedFocalActor is not null)
        {
            throw new InvalidOperationException("An allocated focal actor must bind once at its actual awaited initialization dispatch.");
        }
        allocatedFocalActor = actorId;
    }

    internal void ObserveDispatch(BattleDiagnosticEffectDispatch dispatch) => ObserveDispatch(dispatch, null);

    internal void ObserveDispatch(BattleDiagnosticEffectDispatch dispatch, DiagnosticShotDispatchPackets? packetProof) => ObserveDispatch(dispatch, packetProof, null);

    internal void ObserveDispatch(BattleDiagnosticEffectDispatch dispatch, DiagnosticShotDispatchPackets? packetProof, DiagnosticCounterDispatchPackets? counterPackets)
    {
        if (Finished || recipe.FreshEntry is not null && FocalRelease is not null || Stage is not (DiagnosticDriverStage.AwaitDispatch or DiagnosticDriverStage.Drain or DiagnosticDriverStage.Tail))
        {
            return;
        }
        if (dispatch.Serial <= lastDispatchSerial)
        {
            Fail("DISPATCH_LINEAGE_REGRESSED");
            return;
        }
        lastDispatchSerial = dispatch.Serial;
        if (recipe.CounterCycle is { } counter)
        {
            if (dispatch.ActorId != counter.Focal.ActorId)
            {
                if (dispatch.RequestedEffect == recipe.ExpectedEffect || dispatch.ExecutedEffect == recipe.ExpectedEffect)
                {
                    Fail("COUNTER_FOCAL_ACTOR_MISMATCH");
                }
                return;
            }
            try
            {
                if (Stage != DiagnosticDriverStage.AwaitDispatch || counterPackets is null || CounterCycle is not { } cycle)
                {
                    throw new InvalidDataException("Counter focal dispatch requires its actual active cycle and packet observation.");
                }
                cycle.ObserveDispatch(dispatch, counterPackets);
                dispatches.Add(dispatch);
                currentFocalDispatch = dispatch;
                Stage = DiagnosticDriverStage.Drain;
            }
            catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException or NotSupportedException)
            {
                Fail("COUNTER_DISPATCH_INVALID: " + exception.Message);
            }
            return;
        }
        string? focalActor = recipe switch
        {
            { DoomExpiration: true } => recipe.Input.TargetId,
            { EnemyTrigger.AllocatedFocus: not null } => allocatedFocalActor,
            { EnemyTrigger: { } reaction } => reaction.ActorId,
            _ => recipe.Input.ActorId
        };
        if (dispatch.ActorId != focalActor)
        {
            return;
        }
        if (recipe.ShotCycle is not null)
        {
            try
            {
                DiagnosticShotCycleDriver cycle = ShotCycle ?? throw new InvalidDataException("Shot dispatched before its real opening admission.");
                cycle.ObserveDispatch(dispatch, packetProof);
                if (dispatch.NativeCommand == 237)
                {
                    if (Stage != DiagnosticDriverStage.AwaitDispatch)
                    {
                        throw new InvalidDataException("Shot focal effect dispatched more than once.");
                    }
                    dispatches.Add(dispatch);
                    currentFocalDispatch = dispatch;
                    Stage = DiagnosticDriverStage.Drain;
                }
            }
            catch (InvalidDataException exception)
            {
                Fail("SHOT_DISPATCH_INVALID: " + exception.Message);
            }
            return;
        }
        if (dispatch.Reflection is not null)
        {
            if (Stage is not (DiagnosticDriverStage.Drain or DiagnosticDriverStage.Tail) || currentFocalDispatch is null || !BattleDiagnosticReflectionLineage.Matches(dispatch, currentFocalDispatch) || reflectionDispatches.Any(previous => previous.HeaderReference == dispatch.HeaderReference && previous.NativeHeaderGeneration == dispatch.NativeHeaderGeneration))
            {
                Fail("REFLECTION_LINEAGE_MISMATCH");
                return;
            }
            reflectionDispatches.Add(dispatch);
            Stage = DiagnosticDriverStage.Drain;
            return;
        }
        if (dispatch.NativeCommand == 247 && recipe.ExpectedNativeCommand != 247)
        {
            Fail("REFLECTION_LINEAGE_UNAVAILABLE");
            return;
        }
        if (recipe.SupportingEffects.Contains(dispatch.RequestedEffect) && dispatch.ExecutedEffect == dispatch.RequestedEffect)
        {
            if (recipe.Input is { Ability: BattleAbility.LimitBreak, ActionId: 5 << 16 } && recipe.ExpectedNativeCommand == 250 &&
                dispatch.NativeCommand == 5 && dispatch.ActionId is 65533 or 65534)
            {
                renzokukenPreliminaryDispatched = true;
            }
            return;
        }
        BattleAbility? ability = recipe.EnemyTrigger is not null || recipe.DoomExpiration ? BattleAbility.EnemyAbility : recipe.Input.Ability;
        bool renzokukenWithFinisher = recipe.Input is { Ability: BattleAbility.LimitBreak, ActionId: 5 << 16 } &&
            recipe.ExpectedNativeCommand == 5 && recipe.ExpectedNativeAction == 65533 && dispatch.NativeCommand == 5 && dispatch.ActionId == 65534;
        if (dispatch.Ability != ability || dispatch.ActionId != (recipe.ExpectedNativeAction ?? recipe.Input.ActionId) && !renzokukenWithFinisher || recipe.ExpectedNativeCommand is byte command && dispatch.NativeCommand != command)
        {
            Fail("ACTION_IDENTITY_UNAVAILABLE_OR_MISMATCH");
            return;
        }
        if (dispatch.RequestedEffect != recipe.ExpectedEffect || dispatch.ExecutedEffect != recipe.ExpectedEffect)
        {
            Fail("REQUESTED_EXECUTED_EFFECT_MISMATCH");
            return;
        }
        if (recipe.EnemyTrigger is { } trigger &&
            (dispatch.NativeAiCallbackStage != (trigger.AllocatedFocus is null ? trigger.Callback : 0) ||
                !(trigger.AllocatedFocus?.ScriptSha256 ?? trigger.ScriptSha256).Equals(dispatch.NativeAiScriptSha256, StringComparison.OrdinalIgnoreCase)))
        {
            Fail("ENEMY_TRIGGER_CALLBACK_IDENTITY_MISMATCH");
            return;
        }
        if (recipe.EnemyAbility?.TurnScriptSha256 is { } turnScript &&
            (dispatch.NativeAiCallbackStage != 1 || !turnScript.Equals(dispatch.NativeAiScriptSha256, StringComparison.OrdinalIgnoreCase)))
        {
            Fail("ENEMY_TURN_SCRIPT_IDENTITY_MISMATCH");
            return;
        }
        if (Stage == DiagnosticDriverStage.AwaitDispatch)
        {
            dispatches.Add(dispatch);
            currentFocalDispatch = dispatch;
            Stage = DiagnosticDriverStage.Drain;
        }
    }

    internal bool Advance(DiagnosticDriverObservation observation, bool presentationReleased = false)
    {
        if (Finished)
        {
            return false;
        }
        bool followupComplete = FocalFollowupRelease?.QuiescentTextures is null && observation.Drained;
        bool drained = recipe.FreshEntry is not null && (Stage is DiagnosticDriverStage.Drain or DiagnosticDriverStage.Tail) ? FocalRelease is not null && (FocalFollowupRelease is not null ? followupComplete : FocalRelease.TerminalTextures is null || observation.Drained && (FocalRelease.TerminalTextures.Hold.Phase != BattleDiagnosticTerminalHoldPhase.Armed || TerminalTextureAdmission is not null)) : observation.Drained;
        LastDrainBlockers = observation.DrainBlockers;
        if (observation.Callback < previousCallback)
        {
            Fail("CALLBACK_LINEAGE_REGRESSED");
            return false;
        }
        previousCallback = observation.Callback;
        bool singleNativeInvocation = recipe.FreshEntry is not null || recipe.IndependentRosterEntry || recipe.EnemyTrigger is not null;
        if (observation.Terminal && (!singleNativeInvocation || Stage is not (DiagnosticDriverStage.Drain or DiagnosticDriverStage.Tail) || currentFocalDispatch is null))
        {
            Fail("REPEAT_PRECONDITION_UNSATISFIED");
            return false;
        }
        if (!CheckDeadlines(observation.Seconds))
        {
            return false;
        }
        if (observation.HeldScreenBlend is { } blend)
        {
            if (HeldScreenBlendDispatch is not { } dispatch || blend.NativeDispatch != dispatch || blend.NativeAdmission is not null ||
                observation.Drained || observation.DrainBlockers is not ["effect-or-auxiliary-task"] ||
                blend.LastPresentedFrame != observation.PresentedFrame || blend.TailPresentedFrames < recipe.TailFrames)
            {
                throw new InvalidDataException("Held screen blend does not close the current authored death invocation.");
            }
            BattleComponentHeldScreenBlendCertificateValidation.Validate(blend, recipe.ExpectedEffect, recipe.EnemyTrigger!.ScriptSha256);
            Stage = DiagnosticDriverStage.Completed;
            Execution = 2;
            return false;
        }
        if (Stage == DiagnosticDriverStage.Readiness)
        {
            if (observation.Seconds - stageStarted > recipe.ReadinessTimeoutSeconds)
            {
                Fail("COMMAND_OR_ENTRY_READINESS_TIMEOUT");
            }
            else if (observation.Ready && observation.Drained)
            {
                Stage = Execution == 1 ? DiagnosticDriverStage.Baseline : DiagnosticDriverStage.AwaitDispatch;
                currentFocalDispatch = null;
                renzokukenPreliminaryDispatched = false;
                stageStarted = observation.Seconds;
                if (Execution == 2)
                {
                    executionStarted = observation.Seconds;
                    return true;
                }
            }
        }
        else if (Stage == DiagnosticDriverStage.Baseline)
        {
            if (!observation.Ready || !observation.Drained)
            {
                Stage = DiagnosticDriverStage.Readiness;
                stageStarted = observation.Seconds;
            }
            else if (observation.Seconds - stageStarted >= recipe.BaselineSeconds)
            {
                Stage = recipe.Presentation is null ? DiagnosticDriverStage.AwaitDispatch : DiagnosticDriverStage.AwaitPresentation;
                executionStarted = observation.Seconds;
                enemyTriggerAttempts = recipe.EnemyTrigger is not null || recipe.EnemyAbility is { MaximumTurnAttempts: > 1 } ? 1 : 0;
                return recipe.Presentation is null;
            }
        }
        else if (Stage == DiagnosticDriverStage.AwaitPresentation)
        {
            if (!observation.Ready || !observation.Drained)
            {
                Fail("PRESENTATION_READINESS_LOST");
            }
            else if (presentationReleased)
            {
                Stage = DiagnosticDriverStage.AwaitDispatch;
                executionStarted = observation.Seconds;
                return true;
            }
        }
        else if (Stage == DiagnosticDriverStage.AwaitDispatch && recipe.EnemyTrigger is { } trigger && observation.Ready && observation.Drained)
        {
            if (enemyTriggerAttempts >= trigger.MaximumAttempts)
            {
                Fail("ENEMY_TRIGGER_ATTEMPTS_EXHAUSTED");
                return false;
            }
            enemyTriggerAttempts++;
            return true;
        }
        else if (Stage == DiagnosticDriverStage.AwaitDispatch && recipe.EnemyAbility is { MaximumTurnAttempts: > 1 } turn && observation.Ready && observation.Drained)
        {
            if (enemyTriggerAttempts >= turn.MaximumTurnAttempts)
            {
                Fail("ENEMY_TURN_ATTEMPTS_EXHAUSTED");
                return false;
            }
            enemyTriggerAttempts++;
            return true;
        }
        else if (Stage == DiagnosticDriverStage.AwaitDispatch && renzokukenPreliminaryDispatched && observation.Drained)
        {
            Fail("RENZOKUKEN_FINISHER_NOT_SELECTED");
        }
        else if (Stage == DiagnosticDriverStage.Drain && FocalFollowupRelease is { QuiescentTextures: not null } resident && observation.AftercareTail is { } aftercare)
        {
            try
            {
                if (aftercare.Last.PresentedFrame != observation.PresentedFrame || aftercare.Last.Boundary.Callback != observation.Callback)
                {
                    throw new InvalidDataException("Aftercare tail is not the current actual presented native boundary.");
                }
                DiagnosticInvocationReleaseValidation.ValidateAftercarePresentationTail(resident, aftercare, recipe.TailFrames);
            }
            catch (InvalidDataException error)
            {
                Fail("AFTERCARE_PRESENTATION_TAIL_INVALID: " + error.Message);
                return false;
            }
            Stage = DiagnosticDriverStage.Completed;
            stageStarted = observation.Seconds;
        }
        else if (Stage == DiagnosticDriverStage.Drain && drained)
        {
            if (recipe.DuelCycle is not null)
            {
                if (DuelCycle is not { Completed: true } duel)
                {
                    Fail("DUEL_CYCLE_INCOMPLETE");
                    return false;
                }
                try
                {
                    DiagnosticDuelCycleValidation.ValidateReceipt(duel.Receipt, recipe.Input, recipe.ExpectedEffect, duel.Receipt.Dispatches, duel.Receipt.BeforeOpening.Callback, observation.Callback);
                    if (Execution == 2)
                    {
                        DiagnosticDuelCycleValidation.ValidateChain(duelCycles[0].Receipt, duel.Receipt);
                    }
                }
                catch (InvalidDataException error)
                {
                    Fail("DUEL_CYCLE_INVALID: " + error.Message);
                    return false;
                }
            }
            if (recipe.ShotCycle is not null)
            {
                if (ShotCycle is not { Completed: true })
                {
                    Fail("SHOT_CYCLE_INCOMPLETE");
                    return false;
                }
                if (Execution == 2)
                {
                    try
                    {
                        DiagnosticShotCycleValidation.ValidateChain(shotCycles[0].Receipt, shotCycles[1].Receipt);
                    }
                    catch (InvalidDataException exception)
                    {
                        Fail("SHOT_CYCLE_CONTINUITY_INVALID: " + exception.Message);
                        return false;
                    }
                }
            }
            if (recipe.CounterCycle is not null)
            {
                try
                {
                    if (CounterCycle is not { Completed: true })
                    {
                        throw new InvalidDataException("Counter cycle has not completed its genuine focal attempt and full drain.");
                    }
                    if (Execution == 2)
                    {
                        DiagnosticCounterCycleValidation.ValidateChain(counterCycles[0].Receipt, counterCycles[1].Receipt, recipe.Input);
                    }
                }
                catch (InvalidDataException exception)
                {
                    Fail("COUNTER_CYCLE_INCOMPLETE: " + exception.Message);
                    return false;
                }
            }
            Stage = DiagnosticDriverStage.Tail;
            tailStarted = observation.PresentedFrame;
        }
        else if (Stage == DiagnosticDriverStage.Tail)
        {
            if (!drained)
            {
                Stage = DiagnosticDriverStage.Drain;
            }
            else if (observation.PresentedFrame - tailStarted >= recipe.TailFrames)
            {
                Stage = recipe.Presentation is not null ? DiagnosticDriverStage.PresentationHold : recipe.FreshEntry is not null || recipe.EnemyTrigger is not null || recipe.IndependentRosterEntry || Execution == 2 ? DiagnosticDriverStage.Completed : DiagnosticDriverStage.Readiness;
                if (recipe.FreshEntry is null && recipe.Presentation is null)
                {
                    Execution = 2;
                }
                stageStarted = observation.Seconds;
            }
        }
        else if (Stage == DiagnosticDriverStage.PresentationHold && observation.Seconds - stageStarted >= recipe.Presentation!.TailSeconds)
        {
            Stage = DiagnosticDriverStage.Completed;
        }
        return false;
    }

    internal bool CounterWorkWithinDeadline(double seconds) => recipe.CounterCycle is null || !Finished && CheckDeadlines(seconds);

    private bool CheckDeadlines(double seconds)
    {
        if (seconds - started > recipe.OverallTimeoutSeconds)
        {
            Fail("OVERALL_TIMEOUT");
            return false;
        }
        if (Stage == DiagnosticDriverStage.AwaitDispatch && seconds - executionStarted >= (recipe.CounterCycle is null && recipe.DuelCycle is null ? Math.Min(recipe.DispatchTimeoutSeconds, recipe.ActionTimeoutSeconds) : recipe.ActionTimeoutSeconds))
        {
            Fail("EXPECTED_EFFECT_DISPATCH_TIMEOUT");
            return false;
        }
        if (Stage is DiagnosticDriverStage.Drain or DiagnosticDriverStage.Tail && seconds - executionStarted > recipe.ActionTimeoutSeconds)
        {
            Fail("ACTION_OR_DRAIN_TIMEOUT");
            return false;
        }
        return true;
    }

    internal void Fail(string blocker)
    {
        blockedCampaignStage = CampaignStage;
        Stage = DiagnosticDriverStage.Blocked;
        Blocker = blocker;
    }
}
