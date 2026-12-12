using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private readonly Dictionary<string, BattleNativeSlotsRoll> nativeSlotsRolls = new(StringComparer.Ordinal);

    public BattleNativeSlotsRoll? GetNativeSlotsRoll(string actorId)
    {
        _ = GetActor(actorId);
        return nativeSlotsRolls.GetValueOrDefault(actorId);
    }

    public BattleNativeSlotsRoll RollNativeSlots(string actorId)
    {
        RequireNoPendingSlotsDeal();
        BattleCombatant actor = GetActor(actorId);
        byte crisis = GetNativeLimitLevel(actorId);
        if (Outcome != BattleOutcome.Active || !actor.IsPlayer || !IsReadyForCommand(actor) || actor.NativeLimit is not { Command: 16 } rules || crisis == 0)
        {
            throw new InvalidOperationException("Slots roll requires Selphie's ready owned Limit selection.");
        }
        if (rules.SlotsSelectionBytes.IsDefaultOrEmpty || rules.SlotsSpellBytes.IsDefaultOrEmpty)
        {
            throw new NotSupportedException("Native Slots roll requires its actual contiguous kernel26/27 tables.");
        }
        BattleNativeSlotsRoll roll = GenerateNativeSlotsRoll(rules, actor, crisis);
        nativeSlotsRolls[actorId] = roll;
        return roll;
    }

    private BattleNativeSlotsRoll GenerateNativeSlotsRoll(BattleNativeLimitDefinition rules, BattleCombatant actor, byte crisis)
    {
        NativeBattleRandomState nextTable = random;
        NativeCrtRandomState? nextCrt = nativeCrtRandom;
        bool useCrt = definition.Tuning.UseCrtBattleRandom;
        byte levelRoll = NativeBattleRandomState.DrawBattleByte(ref nextTable, ref nextCrt, useCrt);
        byte bucketRoll = NativeBattleRandomState.DrawBattleByte(ref nextTable, ref nextCrt, useCrt);
        byte spellRoll = NativeBattleRandomState.DrawBattleByte(ref nextTable, ref nextCrt, useCrt);
        byte repeatRoll = NativeBattleRandomState.DrawBattleByte(ref nextTable, ref nextCrt, useCrt);
        BattleNativeSlotsRoll roll = NativeBattleSlotsRules.Roll(rules, actor.Level, crisis, levelRoll, bucketRoll, spellRoll, repeatRoll, definition.Tuning.Slots, actor.WeaponId);
        _ = FindInstalledNativeAction(16, roll.MagicId);
        random = nextTable;
        nativeCrtRandom = nextCrt;
        return roll;
    }

    private static bool SupportsSlotsAction(BattleNativeAction action)
    {
        return action is { Command: 16, KernelSection: 1, HitCount: > 0, TargetFlags: byte flags, PresentationOnly: false, CrisisLevel: null } &&
            (flags & 0x30) != 0x30;
    }

    private bool CanCastSlots(BattleNativeAction action, BattleNativeSlotsRoll roll)
    {
        return SupportsSlotsAction(action) && roll.Repetitions is >= 1 and <= NativeBattleSlotsRules.MaxQueuedRepetitions && roll.MagicId == action.ActionId &&
            (NativeBattleLimitLearningRules.SlotsMask(action) == 0 || definition.LimitProgress?.SpecialMagicFlags is not null);
    }

    private void QueueSlots(BattleCombatant actor, BattleNativeAction action, byte sequence, BattleNativeSlotsRoll roll, bool strategicEmergencyCure = false, bool strategicRecovery = false)
    {
        if (!CanCastSlots(action, roll) || roll.PreflightSelection is not null)
        {
            throw new NotSupportedException("Slots requires its installed spell, supported repetition count and any applicable saved learning flags.");
        }
        ValidateNativeActionContract(action);
        byte nativeSequence = NativeBattleActionGraphics.ResolvePlayerSequence(16, sequence, action.ActionId, definition.NativeCommandSequences);
        byte flags = action.TargetFlags!.Value;
        BattleSide side = (flags & 0x40) == 0 ? BattleSide.Allies : BattleSide.Enemies;
        BattleTargetSide sideGroup = (flags & 0x30) == 0x20 ? BattleTargetSide.Both :
            side == BattleSide.Allies ? BattleTargetSide.Allies : BattleTargetSide.Enemies;
        BattleTargetRequest group = new(new BattleTargetSelection.SideGroup(sideGroup), BattleTargetEligibility.SavedStatus, (flags & 1) != 0, BattleTargetReplacement.UseCurrentBattlePolicy);
        BattleCombatant anchor = ResolveBattleTargets(group, sampleRandom: false).FirstOrDefault() ??
            throw new InvalidOperationException("Slots has no eligible occupied target on its installed side.");
        bool single = (flags & 0x30) == 0x10;
        ImmutableArray<BattleMagicCastInvocation>.Builder casts = ImmutableArray.CreateBuilder<BattleMagicCastInvocation>(roll.Repetitions);
        NativeBattleRandomState before = random;
        NativeCrtRandomState? crtBefore = nativeCrtRandom;
        try
        {
            for (int index = 0; index < roll.Repetitions; index++)
            {
                BattleCombatant selected = single ? ReadNativeRandomActionTarget(side) ?? anchor : anchor;
                BattleActorReference reference = TargetActorReference(selected);
                BattleTargetSelection preflight = new BattleTargetSelection.Explicit([reference]);
                BattleTargetRequest targets = single ? new(preflight, group.Eligibility, group.AllowsKnockedOutAllies, group.Replacement) : group;
                if ((flags & 2) != 0)
                {
                    BattleSide randomSide = sideGroup == BattleTargetSide.Both ? BattleSide.Enemies : side;
                    targets = new(new BattleTargetSelection.RandomOnSide(randomSide, samplesOriginalSlots: true), group.Eligibility, group.AllowsKnockedOutAllies, group.Replacement);
                }
                BattleRosterSlot slot = selected.Slot ?? throw new InvalidDataException("Slots sampled an unoccupied participant.");
                casts.Add(new(targets, preflight, reference) { PreflightSlot = slot });
            }
            if (strategicRecovery)
            {
                BattleActionDefinition choice = ExpandedLimitDefinition(actor, action);
                RequireStrategicRecoveryAllowance(actor, choice, casts[0].Targets, casts.Count);
            }
        }
        catch
        {
            random = before;
            nativeCrtRandom = crtBefore;
            throw;
        }

        ImmutableArray<BattleMagicCastInvocation> invocations = casts.MoveToImmutable();
        BattleMagicCastInvocation first = invocations[0];
        OnNativePlayerCommandSubmitted(actor, 16);
        actions.Enqueue(new(actor.Id, first.FallbackAnchor.ActorId, first.Targets, BattleAbility.LimitBreak, 16 << 16 | action.ActionId)
        {
            NativeQueuedCommand = 16,
            NativeAction = action,
            NativeSlots = roll with { PreflightSelection = single ? first.PreflightSelection : null },
            NativeSequence = nativeSequence,
            MagicCasts = invocations,
            StrategicEmergencyCure = strategicEmergencyCure
        });
        actor.Atb = 0;
        actor.IsBusy = true;
        nativeLimitLevels.Remove(actor.Id);
        nativeSlotsRolls.Remove(actor.Id);
        Log("Queued", actor.Id, first.FallbackAnchor.ActorId, 0, $"{actor.Name}: {action.Name} queued.");
    }

    private void ValidateSlotsGroup(BattleCombatant actor, string targetId, BattleAbility ability, int actionId, ImmutableArray<BattleMagicCastInvocation> casts, int mode, BattleNativeAction? action, BattleNativeSlotsRoll roll)
    {
        if (ability != BattleAbility.LimitBreak || actor.NativeLimit?.Command != 16 || action is null || !CanCastSlots(action, roll) ||
            actionId != (16 << 16 | action.ActionId) || casts.IsDefault || casts.Length != roll.Repetitions || mode != 0 || casts[0]?.FallbackAnchor.ActorId != targetId)
        {
            throw new InvalidDataException("Saved Slots lacks its accepted installed spell and repeated target requests.");
        }
        byte flags = action.TargetFlags!.Value;
        bool single = (flags & 0x30) == 0x10;
        BattleSide side = (flags & 0x40) == 0 ? BattleSide.Allies : BattleSide.Enemies;
        BattleTargetSide sideGroup = (flags & 0x30) == 0x20 ? BattleTargetSide.Both :
            side == BattleSide.Allies ? BattleTargetSide.Allies : BattleTargetSide.Enemies;
        BattleSide randomSide = sideGroup == BattleTargetSide.Both ? BattleSide.Enemies : side;
        if (single ? roll.PreflightSelection is not BattleTargetSelection.Explicit { Actors: [var first] } || first != casts[0].FallbackAnchor : roll.PreflightSelection is not null)
        {
            throw new InvalidDataException("Saved Slots contradicts its first admitted target selection.");
        }
        foreach (BattleMagicCastInvocation cast in casts)
        {
            if (cast is null || !HasValidMagicPreflightSlot(cast) || cast.PreflightSelection is not BattleTargetSelection.Explicit { Actors: [var selected] } || selected != cast.FallbackAnchor ||
                FindTargetActor(selected) is not { } target || sideGroup != BattleTargetSide.Both && target.Side != side ||
                cast.Targets.Eligibility != BattleTargetEligibility.SavedStatus || cast.Targets.AllowsKnockedOutAllies != ((flags & 1) != 0) ||
                cast.Targets.Replacement != BattleTargetReplacement.UseCurrentBattlePolicy || cast.Targets.DeathCallbackSelf is not null)
            {
                throw new InvalidDataException("Saved Slots cast contradicts its installed targeting contract.");
            }
            bool valid = (flags & 2) != 0 ? cast.Targets.Selection is BattleTargetSelection.RandomOnSide { SamplesOriginalSlots: true } randomTarget && randomTarget.Side == randomSide :
                single ? cast.Targets.Selection is BattleTargetSelection.Explicit { Actors: [var exact] } && exact == selected :
                cast.Targets.Selection is BattleTargetSelection.SideGroup group && group.Side == sideGroup;
            if (!valid)
            {
                throw new InvalidDataException("Saved Slots cast changed its installed target mode.");
            }
        }
    }

    private BattleCombatant SelectSlotsPriorityTarget(BattleNativeAction action, BattleTargetRequest targets, BattleCombatant preferred)
    {
        bool enemy = !preferred.IsPlayer;
        IEnumerable<BattleCombatant> candidates = Roster(preferred.Side).Where(candidate => candidate.Slot is not null && IsBattleTargetEligible(candidate, targets));
        return NativeBattleSlotsRules.SelectPriorityTarget(action, enemy, preferred, candidates,
            candidate => ApplySharedMagicTargetDefense(candidate, action, 100, NativeBattleStatusBits(candidate)) < 0,
            candidate => NativeBattleSlotsRules.StatusPriority(action, enemy, NativeSavedStatusBits(candidate), NativeBattleStatusBits(candidate), (saved, battle) => NativeSlotsHasSusceptibleStatus(candidate, saved, battle)),
            candidate => candidate.CurrentHp,
            candidate => candidate.Slot!.Value.Position);
    }

    private static bool NativeSlotsHasSusceptibleStatus(BattleCombatant candidate, ushort saved, uint battle)
    {
        for (int bit = 0; bit < 40; bit++)
        {
            bool included = bit < 7 ? (saved & (1 << bit)) != 0 : bit >= 8 && (battle & (1u << (bit - 8))) != 0;
            if (included && GetNativeStatusResistance(candidate, bit) < 200)
            {
                return true;
            }
        }
        return false;
    }
}
