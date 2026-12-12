using System.Numerics;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;
using static Albeoris.Games.FF8.Jsm.Jsm.Opcode;

namespace Memoria.FF8;

internal sealed record AutoPlayPurchaseSalaryPlan(ulong MovementUnits, int Payments);

internal readonly record struct AutoPlayPurchaseRequestEligibility(int FlagRead, int Mask, int PreviousFieldRead, int PreviousField, int LocalRead, int LocalValue)
{
    internal bool Admits(int? flags, int? previous, int? local) => flags is int bits && (bits & Mask) == 0 && (previous == PreviousField || local == LocalValue);

    internal static AutoPlayPurchaseRequestEligibility? Read(JsmProgram program, EventScript caller, int request)
    {
        int gate = caller.Start + 1;
        IReadOnlyList<JsmOperation> code = program.Operations;
        if (!Enumerable.Range(gate, 16).All(caller.ContainsOperation) || !caller.ContainsOperation(request) || !caller.ContainsOperation(request - 2) || !caller.ContainsOperation(request - 1) ||
            code[gate].Opcode != PSHM_B || code[gate + 1].Opcode != PSHN_L || !Has(gate + 2, CAL, 12) || !Has(gate + 3, PSHN_L, 0) || !Has(gate + 4, CAL, 6) || !Returns(gate + 5) ||
            !Has(gate + 6, PSHM_W, 84) || code[gate + 7].Opcode != PSHN_L || !Has(gate + 8, CAL, 6) || !Has(gate + 9, JPF) || JsmProgram.JumpTarget(gate + 9, code[gate + 9].Parameter) != gate + 12 ||
            code[gate + 10].Opcode != PSHN_L || code[gate + 10].Parameter is < 0 or > 255 || code[gate + 11].Opcode != POPM_B || code[gate + 11].Parameter is < 1024 or >= 1280 ||
            !Has(gate + 12, PSHM_B, code[gate + 11].Parameter) || !Has(gate + 13, PSHN_L, code[gate + 10].Parameter) || !Has(gate + 14, CAL, 6) || !Returns(gate + 15) ||
            !Has(gate + 16, UCOFF) || code[request - 2].Opcode != PSHN_L || code[request - 1].Opcode != PSHN_L || code[request].Opcode != REQEW ||
            !Enumerable.Range(gate + 17, Math.Max(0, request - 2 - gate - 17)).All(index => Has(index, IDLOCK)) || request - 2 < gate + 17 || !Has(request + 1, UCON) || !Has(request + 2, RET))
        {
            return null;
        }
        return new(gate, code[gate + 1].Parameter, gate + 6, code[gate + 7].Parameter, gate + 12, unchecked((byte)code[gate + 10].Parameter));

        bool Has(int index, Jsm.Opcode opcode, int? value = null) => caller.ContainsOperation(index) && code[index].Opcode == opcode && (value is null || code[index].Parameter == value);
        bool Returns(int index) => Has(index, JPF) && Has(JsmProgram.JumpTarget(index, code[index].Parameter), RET);
    }
}

internal sealed partial class GameWorld
{
    private sealed record PurchaseOffer(AutoPlayPurchaseChoice Proof, int Actor, int Script, int Prompt, int Message, int First, int Last, AutoPlayPurchaseRequestEligibility Eligibility);
    private (JsmProgram Program, int Caller, int First, int Second, int Third)? autoPlayPurchaseOfferKey;
    private PurchaseOffer? autoPlayPurchaseOffer;

    internal AutoPlayPurchaseChoice? ReadAutoPlayPurchaseChoice(string visit, string eventId, DialogueState? dialogue = null)
    {
        if (Field is null || !HasCurrentFieldAllocation || !AutoPlayTraversalPolicy.IsRequiredPurchaseInteraction(visit, eventId) || !int.TryParse(eventId.AsSpan(eventId.LastIndexOf(':') + 1), out int caller))
        {
            return null;
        }
        // The allocated source owns execution; a field resource reload replaces it.
        EnsureAutoPlayConditionSource();
        JsmProgram program = autoPlayConditionProgram!;
        int firstActor = NativeFieldPartyBinding.TryGetObjectId(Events.Scene, 0, out int a) ? a : -1;
        int secondActor = NativeFieldPartyBinding.TryGetObjectId(Events.Scene, 1, out int b) ? b : -1;
        int thirdActor = NativeFieldPartyBinding.TryGetObjectId(Events.Scene, 2, out int c) ? c : -1;
        var key = (program, caller, firstActor, secondActor, thirdActor);
        if (autoPlayPurchaseOfferKey != key)
        {
            autoPlayPurchaseOfferKey = key;
            autoPlayPurchaseOffer = FindAutoPlayPurchaseOffer(program, caller, [firstActor, secondActor, thirdActor]);
        }
        PurchaseOffer? offer = autoPlayPurchaseOffer;
        if (offer is null || Events.ReadPersistentPredicateValue(offer.Proof.Predicate) is not int flags || (flags & offer.Proof.Mask) != 0 ||
            dialogue is not null && (dialogue.ObjectId != offer.Actor || dialogue.ScriptId != offer.Script || dialogue.Operation != offer.Prompt || dialogue.MessageId != offer.Message || dialogue.FirstChoice != offer.First || dialogue.LastChoice != offer.Last))
        {
            return null;
        }
        NativeScalarValue local = ReadWalkRejectionTemporary(Events, program.Operations[offer.Eligibility.LocalRead], 1);
        if (!offer.Eligibility.Admits(flags, Events.Scene.PreviousFieldWord84, local.IsExact ? local.RequireExact() : null))
        {
            return null;
        }
        return offer.Proof;
    }

    private static PurchaseOffer? FindAutoPlayPurchaseOffer(JsmProgram program, int caller, int[] party)
    {
        if ((uint)caller >= program.Objects.Count)
        {
            return null;
        }
        foreach (EventScript root in program.Objects[caller].Scripts.Skip(3).Take(5))
        {
            foreach (int request in root.ReachableOperations.Where(index => program.Operations[index].Opcode == REQEW))
            {
                if (!root.ContainsOperation(request - 2) || !root.ContainsOperation(request - 1) || program.Operations[request - 2].Opcode != PSHN_L || program.Operations[request - 1].Opcode != PSHN_L ||
                    (uint)program.Operations[request].Parameter >= program.NativeObjects.Count)
                {
                    continue;
                }
                int actor = program.NativeObjects[program.Operations[request].Parameter];
                if ((uint)actor >= program.Objects.Count)
                {
                    continue;
                }
                EventScript? script = program.Objects[actor].Scripts.SingleOrDefault(item => item.Id == program.Operations[request - 1].Parameter);
                if (script is null)
                {
                    continue;
                }
                foreach (int prompt in script.ReachableOperations.Where(index => program.Operations[index].Opcode is ASK or AASK))
                {
                    int args = program.Operations[prompt].Opcode == ASK ? 6 : 8;
                    if (!Enumerable.Range(prompt - args, args).All(script.ContainsOperation))
                    {
                        continue;
                    }
                    int message = program.Operations[prompt - args + 1].Parameter;
                    int first = program.Operations[prompt - args + 2].Parameter;
                    int last = program.Operations[prompt - args + 3].Parameter;
                    AutoPlayPurchaseChoice? proof = AutoPlayPurchaseChoice.Read(program, actor, script.Id, prompt, message, first, last);
                    if (proof is not { } purchase)
                    {
                        continue;
                    }
                    // The native caller must guard this request with the purchased bit.
                    int gate = root.Start + 1;
                    if (!Enumerable.Range(gate, 6).All(root.ContainsOperation) || program.Operations[gate] is not { Opcode: PSHM_B } read || read.Parameter != purchase.Predicate.Address ||
                        program.Operations[gate + 1] is not { Opcode: PSHN_L } mask || mask.Parameter != purchase.Mask ||
                        program.Operations[gate + 2] is not { Opcode: CAL, Parameter: 12 } || program.Operations[gate + 3] is not { Opcode: PSHN_L, Parameter: 0 } ||
                        program.Operations[gate + 4] is not { Opcode: CAL, Parameter: 6 } || program.Operations[gate + 5].Opcode != JPF ||
                        JsmProgram.JumpTarget(gate + 5, program.Operations[gate + 5].Parameter) <= request)
                    {
                        continue;
                    }
                    if (!PurchasePartyRequestsArePresentation(program, script, party))
                    {
                        continue;
                    }
                    if (AutoPlayPurchaseRequestEligibility.Read(program, root, request) is { } eligibility)
                    {
                        return new(purchase, actor, script.Id, prompt, message, first, last, eligibility);
                    }
                }
            }
        }
        return null;
    }

    internal static bool IsAutoPlayPurchaseRequestEligible(JsmProgram program, EventScript caller, int request, Func<int, int?> read)
    {
        return AutoPlayPurchaseRequestEligibility.Read(program, caller, request) is { } proof && proof.Admits(read(proof.FlagRead), read(proof.PreviousFieldRead), read(proof.LocalRead));
    }

    private static bool PurchasePartyRequestsArePresentation(JsmProgram program, EventScript script, int[] party)
    {
        foreach (int index in script.ReachableOperations.Where(index => program.Operations[index].Opcode == PREQEW))
        {
            if (!script.ContainsOperation(index - 2) || !script.ContainsOperation(index - 1) || program.Operations[index - 2].Opcode != PSHN_L || program.Operations[index - 1].Opcode != PSHN_L ||
                (uint)program.Operations[index].Parameter >= party.Length)
            {
                return false;
            }
            int actor = party[program.Operations[index].Parameter];
            if ((uint)actor >= program.Objects.Count)
            {
                return false;
            }
            EventScript callee;
            try
            {
                callee = program.ResolveNativeRequestPointer(actor, program.Operations[index - 1].Parameter, party.Where(id => id >= 0).ToArray()).Script;
            }
            catch (NotSupportedException)
            {
                return false;
            }
            foreach (int operation in callee.ReachableOperations)
            {
                if (program.Operations[operation].Opcode is not (LBL or PSHN_L or PUSHRADIUS or THROUGHON or THROUGHOFF or RET))
                {
                    return false;
                }
            }
        }
        return true;
    }

    internal bool WalkForAutoPlaySalary(Action onProgress, AutoPlayIdleDeadline? deadline, out bool moved)
    {
        moved = false;
        if (Field is null || Events.PlayerActor is not { } player)
        {
            return false;
        }
        float minimum = Events.AutoPlayMovementStepDistance * 4;
        Vector2 start = new(player.X, player.Y);
        var candidates = AutoPlayReachableTriangles(Field.Walkmesh, player.WalkmeshTriangle, Events.Scene.LockedTriangles)
            .Select(index => new { Triangle = index, Point = (Field.Walkmesh.Triangles[index].A + Field.Walkmesh.Triangles[index].B + Field.Walkmesh.Triangles[index].C) / 3 })
            .Where(item => Vector2.DistanceSquared(start, new(item.Point.X, item.Point.Y)) > minimum * minimum)
            .OrderBy(item => Vector2.DistanceSquared(start, new(item.Point.X, item.Point.Y))).Take(8);
        foreach (var candidate in candidates)
        {
            AutoPlayTarget target = new("salary-walk", AutoPlayTargetKind.Talk, candidate.Point.X, candidate.Point.Y, candidate.Point.Z, candidate.Triangle);
            if (TryFindAutoPlayWalkingRoute(target, out AutoPlayWalkingRoute route, deadline))
            {
                if (route.Waypoints.FirstOrDefault(point => Vector2.DistanceSquared(start, new(point.Position.X, point.Position.Y)) > 1) is not { } waypoint)
                {
                    continue;
                }
                Vector2 delta = new(waypoint.Position.X - player.X, waypoint.Position.Y - player.Y);
                AutoPlayWalkResult result = StepAutoPlayWalking(delta, Events.FieldId, [], -1, null, out moved, allowFast: false);
                if (moved)
                {
                    onProgress();
                }
                return moved || result.Interrupted;
            }
        }
        return false;
    }
}

internal sealed partial class AutoPlayController
{
    private (string Event, int Price, ulong Remaining)? purchaseSalaryBudget;

    private bool TryContinueRequiredPurchaseSalary(GameWorld world)
    {
        if (purchaseSalaryBudget is not { } budget || !run.ForwardOnlyDialogue || run.ActiveEvent is not null || run.PendingWalkInterruption is not null)
        {
            return false;
        }
        string visit = VisitKey();
        if (!AutoPlayTraversalPolicy.IsRequiredPurchaseInteraction(visit, budget.Event) || world.ReadAutoPlayPurchaseChoice(visit, budget.Event) is not { } proof || proof.Price != budget.Price)
        {
            purchaseSalaryBudget = null;
            return false;
        }
        return TryWalkRequiredPurchaseSalary(world, budget.Event, proof.Price);
    }

    private bool TryEarnRequiredPurchase(GameWorld world, string visit, IReadOnlyList<AutoPlayTarget> targets, out AutoPlayPlanStep? purchaseStep)
    {
        purchaseStep = null;
        // Consult the authored required owner before allocating field target scans.
        if (!run.ForwardOnlyDialogue || AutoPlayTraversalPolicy.RequiredPurchaseInteraction(visit) is null)
        {
            return false;
        }
        foreach (AutoPlayTarget target in targets.DistinctBy(item => item.CoverageId))
        {
            if (AvailableProgressionPassage(visit, target.CoverageId) is not { } step || world.ReadAutoPlayPurchaseChoice(visit, target.CoverageId) is not { } proof || session.State.Economy is not { } economy)
            {
                continue;
            }
            if (economy.Gil >= proof.Price)
            {
                purchaseSalaryBudget = null;
                purchaseStep = step;
                return false;
            }
            if (TryWalkRequiredPurchaseSalary(world, target.CoverageId, proof.Price))
            {
                return true;
            }
        }
        return false;
    }

    private bool TryWalkRequiredPurchaseSalary(GameWorld world, string eventId, int price)
    {
        AutoPlayPurchaseSalaryPlan? forecast = ForecastPurchaseSalary(session.State, world.Events.SelectedSalaryTable, price, world.Events.ResolveNativeMenuRules?.Invoke().SeeDRankPointCap ?? NativeMenuRules.OriginalSeeDRankPointCap);
        if (forecast is null)
        {
            purchaseSalaryBudget = null;
            return false;
        }
        if (purchaseSalaryBudget is not { } budget || budget.Event != eventId || budget.Price != price)
        {
            // Salary consumes the preceding accepted movement sample (at most five units).
            budget = (eventId, price, forecast.MovementUnits + 5);
            purchaseSalaryBudget = budget;
        }
        if (budget.Remaining == 0)
        {
            return false;
        }
        uint before = session.State.SeeD!.SalaryMovementCounter;
        uint beforeGil = session.State.Economy!.Gil;
        bool walking = world.WalkForAutoPlaySalary(() =>
        {
            if (session.State.SeeD?.SalaryMovementCounter != before || session.State.Economy?.Gil > beforeGil)
            {
                ResetIdleDeadline();
            }
        }, idleDeadline, out bool moved);
        bool earned = session.State.SeeD?.SalaryMovementCounter != before || session.State.Economy?.Gil > beforeGil;
        uint committed = moved ? world.Events.Scene.NativeSalaryMovementUnits ?? 0u : 0u;
        if (committed != 0)
        {
            purchaseSalaryBudget = budget with { Remaining = budget.Remaining - Math.Min(budget.Remaining, committed) };
        }
        if (walking && (earned || committed != 0 || world.NextTrigger.Kind != PlayerTriggerKind.Playable || !world.Events.CanAcceptMovementInput))
        {
            RecordRecentAction($"Walk for earned salary toward {eventId}: gil={session.State.Economy?.Gil}; price={price}");
            return true;
        }
        return false;
    }

    internal static AutoPlayPurchaseSalaryPlan? ForecastPurchaseSalary(GameState state, NativeSalaryTable? table, int price, int maximumRankPoints = NativeMenuRules.OriginalSeeDRankPointCap)
    {
        if (state.SeeD is not { } seed || state.Economy is not { } economy || state.WorldControls is not { } controls || (controls.EventFlags104 & 8) != 0 || state.CharacterVitals is not { DreamEnabled: false })
        {
            return null;
        }
        if (price <= economy.Gil || price > NativeEconomy.GilCeiling)
        {
            return null;
        }
        ulong units = 0;
        int payments = 0;
        // Each payment has a strictly positive gil delta. Once rank and physical kill
        // baseline settle, the remaining identical periods have an exact finite count.
        while (economy.Gil < price)
        {
            uint remaining = NativeSalaryCalculator.MovementPeriod - Math.Min(seed.SalaryMovementCounter, NativeSalaryCalculator.MovementPeriod);
            NativeSalaryResult result = NativeSalaryCalculator.Sample(seed, economy, state.CharacterVitals, remaining, controls.EventFlags104, table, maximumRankPoints);
            if (result.Economy is not { } paid || paid.Gil <= economy.Gil)
            {
                return null;
            }
            units += remaining;
            payments++;
            if (paid.Gil < price && result.SeeD.RankPoints == seed.RankPoints && result.SeeD.KillBaseline18 == seed.KillBaseline18)
            {
                uint pay = paid.Gil - economy.Gil;
                int periods = checked((int)(((long)price - paid.Gil + pay - 1) / pay));
                return new(units + (ulong)periods * NativeSalaryCalculator.MovementPeriod, payments + periods);
            }
            seed = result.SeeD;
            economy = paid;
        }
        return new(units, payments);
    }

    private int? SelectRequiredPurchaseChoice(GameWorld world, DialogueState dialogue)
    {
        string visit = VisitKey();
        if (AutoPlayTraversalPolicy.RequiredPurchaseInteraction(visit) is null)
        {
            return null;
        }
        foreach (AutoPlayEventCoverage item in run.Coverage.Visits.FirstOrDefault(item => item.Visit.Key == visit)?.Events ?? [])
        {
            if (world.ReadAutoPlayPurchaseChoice(visit, item.Event.Id, dialogue) is { } proof && session.State.Economy is { } economy)
            {
                return economy.Gil >= proof.Price ? proof.Selection : proof.Decline;
            }
        }
        return null;
    }
}
