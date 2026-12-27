namespace Memoria.FF8.Runtime;

public sealed record BattleGuardianForceVital(int Id, ushort HitPoints, ushort MaximumHitPoints, bool Acquired = true)
{
    public ushort? KillCount { get; init; }
    public ushort? DeathCount { get; init; }
}
public sealed record BattleGuardianForceCast(string ActorId, BattleAttackCommand Command, ushort RemainingTicks, ushort InitialTicks);
public sealed record BattleGuardianForceChange(int Id, ushort HitPointsBefore, ushort HitPointsAfter);
public sealed record BattleGuardianForceCompatibilityChange(byte Row, ushort[] Before, ushort[] After);

public static class NativeBattleGuardianForceRules
{
    public static ushort ChargeTicks(byte speed, ushort compatibility, BattleSummonTimingRule? rule = null)
    {
        return rule?.Apply(speed, compatibility) ?? unchecked((ushort)(4 * ((speed + 1) * compatibility / 35)));
    }

    public static int ChargeDecrement(uint battleStatuses)
    {
        return (battleStatuses & 4) != 0 ? 1 : (battleStatuses & 2) != 0 ? 3 : 2;
    }

    /// <summary>
    /// One native charge poll, shared by the battle scheduler and the turn order forecast. Returns null when the charge
    /// is cancelled, 0 while it is held (Sleep, Stop, a paused caster or a suspended actor), otherwise the tick decrement.
    /// </summary>
    public static int? ChargeStep(bool guardianForceAlive, bool actorActive, ushort savedStatuses, uint battleStatuses, uint combatantFlags, bool suspended)
    {
        if (!guardianForceAlive || (savedStatuses & 0x35) != 0 || (battleStatuses & 0x14000) != 0 || !actorActive)
        {
            return null;
        }
        return (combatantFlags & 0x400) != 0 || suspended || (battleStatuses & 9) != 0 ? 0 : ChargeDecrement(battleStatuses);
    }

    public static ushort ReplaceTarget(ushort selected, ushort eligible)
    {
        return (ushort)((selected & eligible) != 0 ? selected & eligible : Memoria.Battle.NativeBattleTargetReplacement.FindShiftedMask(selected, eligible));
    }

    public static void ApplyAffinity(BattleNativeAction action, ushort[] compatibility, IEnumerable<int> acquired)
    {
        if (action.Command == 254 && action.SummonEffect is not null)
        {
            int owner = action.ActionId - 64;
            if (owner >= compatibility.Length)
            {
                throw new InvalidDataException("A summoned GF requires its own affinity slot.");
            }
            if (acquired.Contains(owner))
            {
                compatibility[owner] = (ushort)Math.Clamp(compatibility[owner] - (action.SummonAffinity ?? 100), 1000, 6000);
            }
            return;
        }
        int offset = action.KernelSection == 1 ? 42 : action.KernelSection == 2 ? 112 : throw new InvalidDataException("GF affinity source differs from the original spell/GF invocation owner.");
        if (action.RawRecord.Length < offset + 16 || compatibility.Length is < 16 or > NativeCharacterVitals.MaximumGuardianForceCount)
        {
            throw new NotSupportedException("GF affinity requires its saved compatibility values and original sixteen source bytes.");
        }
        foreach (int id in acquired.Where(id => id < 16))
        {
            ushort updated = unchecked((ushort)(compatibility[id] + action.RawRecord[offset + id] - 100));
            compatibility[id] = Math.Clamp(updated, (ushort)1000, (ushort)6000);
        }
    }
}

public sealed partial class BattleSession
{
    private readonly Dictionary<int, BattleGuardianForceVital> guardianForces = [];
    private readonly Dictionary<string, BattleGuardianForceCast> guardianForceCasts = new(StringComparer.Ordinal);
    private uint summonedGuardianForceMask;
    private BattleNativeAction? nativeAffinityAction;
    public IReadOnlyList<BattleGuardianForceVital> GuardianForces => guardianForces.Values.OrderBy(gf => gf.Id).ToArray();
    public IReadOnlyList<BattleGuardianForceCast> GuardianForceCasts => guardianForceCasts.Values.ToArray();
    public BattleGuardianForceCast? GetGuardianForceCast(string actorId) => guardianForceCasts.GetValueOrDefault(actorId);

    public bool HasUsedGuardianForceSummon(int guardianForceId)
    {
        return (uint)guardianForceId < NativeCharacterVitals.MaximumGuardianForceCount && (summonedGuardianForceMask & 1u << guardianForceId) != 0;
    }

    private int? LimitedGuardian(GuardianAutoSummon kind)
    {
        return definition.MagicVitals?.GetAutomaticGuardianId(kind) is int id && definition.MagicVitals.GetGuardianDefinition(id)?.OncePerBattle == true ? id : null;
    }

    private bool IsLimitedGuardianReserved(int id)
    {
        if (definition.MagicVitals?.GetGuardianDefinition(id) is not { OncePerBattle: true, AutoSummon: not GuardianAutoSummon.None } guardian)
        {
            return false;
        }
        bool Reserved(BattleAbility ability, int action, BattleReservedItemFollowup? followup, BattleNativePlayerReaction? reaction, BattleNativeAction? native)
        {
            if (guardian.AutoSummon == GuardianAutoSummon.Phoenix && (ability == BattleAbility.Item && action == PhoenixPinionItem || followup?.ItemId == PhoenixPinionItem || reaction == BattleNativePlayerReaction.PhoenixRevival))
            {
                return true;
            }
            return reaction == BattleNativePlayerReaction.AutomaticGuardian && GuardianBattleRules.AutomaticKind(native) == guardian.AutoSummon;
        }
        return actions.Any(command => Reserved(command.Ability, command.ActionId, command.NativeItemFollowup, command.NativePlayerReaction, command.NativeAction)) ||
            ActiveAction is { } active && Reserved(active.Ability, active.ActionId, active.NativeItemFollowup, active.NativePlayerReaction, active.NativeAction);
    }

    private void RegisterGuardianForceSummon(BattleCombatant actor, BattleActionPresentation command)
    {
        if (!actor.IsPlayer)
        {
            return;
        }
        int? owner = command switch
        {
            { Ability: BattleAbility.GuardianForce, GuardianFormInvocation: null, NativeQueuedCommand: 254 }
                when definition.GuardianForceOncePerBattle || definition.MagicVitals?.GetGuardianDefinition(command.ActionId)?.OncePerBattle == true => command.ActionId,
            { Ability: BattleAbility.Item, ActionId: PhoenixPinionItem, IndependentGuardian.Action: not null } => LimitedGuardian(GuardianAutoSummon.Phoenix),
            { NativePlayerReaction: BattleNativePlayerReaction.PhoenixRevival } => LimitedGuardian(GuardianAutoSummon.Phoenix),
            { NativePlayerReaction: BattleNativePlayerReaction.AutomaticGuardian } => LimitedGuardian(GuardianBattleRules.AutomaticKind(command.NativeAction)),
            _ => null
        };
        if (owner is not int id)
        {
            return;
        }
        if (HasUsedGuardianForceSummon(id) || command.Ability == BattleAbility.GuardianForce && guardianForces.GetValueOrDefault(id) is not { Acquired: true })
        {
            throw new InvalidDataException("A completed GF summon requires its unused battle owner.");
        }
        summonedGuardianForceMask |= 1u << id;
    }

    // Native automatic support uses this broader guard independently of player command admission.
    public bool IsGuardianSummonOccupied => guardianForms is { Count: > 0 } || guardianForceCasts.Count != 0 ||
        actions.Any(command => command.Ability == BattleAbility.GuardianForce || IsIndependentGuardianSummon(command.Ability, command.ActionId, command.NativeAction)) ||
        ActiveAction is { } active && (active.Ability == BattleAbility.GuardianForce || IsIndependentGuardianSummon(active.Ability, active.ActionId, active.NativeAction));

    private bool IsGuardianForceAvailableForSummon(int guardianForceId)
    {
        return definition.MagicVitals?.IsGuardianRemoved(guardianForceId) != true && guardianForces.GetValueOrDefault(guardianForceId) is { Acquired: true, HitPoints: > 0 } &&
            !HasUsedGuardianForceSummon(guardianForceId) && !IsLimitedGuardianReserved(guardianForceId) &&
            guardianForms?.Values.Any(form => form.GuardianForceId == guardianForceId) != true &&
            !guardianForceCasts.Values.Any(cast => cast.Command.ActionId == guardianForceId) &&
            !actions.Any(command => command.Ability == BattleAbility.GuardianForce && command.ActionId == guardianForceId) &&
            !(ActiveAction is { Ability: BattleAbility.GuardianForce } active && active.ActionId == guardianForceId);
    }

    private void AcquireGuardianForceInBattle(int id)
    {
        BattleGuardianForceVital gf = guardianForces.GetValueOrDefault(id) ?? throw new NotSupportedException("Native GF acquisition requires its original saved HP row.");
        //47E480 changes only the acquisition flag;495D80 belongs to later explicit GF refresh/healing producers.
        guardianForces[id] = gf with { Acquired = true };
    }

    private void QueueGuardianForce(BattleCombatant actor, BattleAttackCommand command)
    {
        BattleGuardianForceVital gf = guardianForces.GetValueOrDefault(command.ActionId) ?? throw new NotSupportedException("Native GF summoning requires its canonical saved HP owner.");
        if (!IsGuardianForceAvailableForSummon(gf.Id) || IsGuardianFormBlockingSummons(actor.Id))
        {
            throw new InvalidOperationException("Summoning requires a living GF available to the caster.");
        }
        IReadOnlyList<ushort> compatibility = actor.GuardianForceCompatibility is { Count: >= 16 and <= NativeCharacterVitals.MaximumGuardianForceCount } bank && gf.Id < bank.Count ? bank : throw new NotSupportedException("GF charge requires the caster's saved compatibility with this Guardian Force.");
        byte speed = definition.NativeBattleSpeed ?? throw new NotSupportedException("Native GF charge requires the saved battle speed BYTE.");
        //48D200 stores the compatibility/speed product as a WORD;4842B0 decrements it by2,3or1.
        ushort ticks = NativeBattleGuardianForceRules.ChargeTicks(speed, compatibility[gf.Id], definition.StatusTimingPolicy?.Summon);
        guardianForceCasts.Add(actor.Id, new(actor.Id, command, diagnosticInstantGuardianForceCharge ? (ushort)0 : ticks, ticks));
        BeginNativePresentedGuardianForce(actor, gf);
        actor.NativeStatus1 |= 0x80000000;
        Log("GuardianForceCharging", actor.Id, actor.Id, ticks, $"{actor.Name}: {ActionName(command.Ability, command.ActionId)} charging.");
        if (diagnosticInstantGuardianForceCharge)
        {
            Log("DiagnosticGuardianForceChargeSkipped", actor.Id, actor.Id, ticks, "Diagnostic scheduling completed only the GF charge wait; native task admission and effect callbacks remain unchanged.");
        }
    }

    private void DispatchGuardianForceCasts()
    {
        foreach (BattleGuardianForceCast cast in guardianForceCasts.Values.ToArray())
        {
            BattleCombatant actor = byId[cast.ActorId];
            BattleGuardianForceVital gf = guardianForces[cast.Command.ActionId];
            int? step = NativeBattleGuardianForceRules.ChargeStep(gf.HitPoints != 0, actor.IsActive, actor.NativeStatus0, actor.NativeStatus1, actor.NativeCombatantFlags, actor.Suspended);
            if (step is not int decrement)
            {
                actor.NativeStatus1 &= 0x7FFFFFFF;
                actor.NativeCombatantFlags &= ~0x400u;
                continue;
            }
            if (decrement == 0)
            {
                continue;
            }
            ushort remaining = (ushort)Math.Max(0, cast.RemainingTicks - decrement);
            guardianForceCasts[actor.Id] = cast with { RemainingTicks = remaining };
        }
    }

    private void CancelGuardianForceCharge(BattleCombatant actor, BattleGuardianForceCast cast)
    {
        if ((actor.NativeStatus0 & 1) == 0)
        {
            actor.Atb = 0;
            actor.NativeCombatantFlags &= ~0xCu;
        }
        actor.IsBusy = false;
        if (cast.Command.GuardianFormInvocation is not null)
        {
            ReturnGuardianForm(actor, !actor.IsAlive);
        }
        Log("GuardianForceCancelled", actor.Id, actor.Id, cast.Command.ActionId, "GF summoning interrupted.");
    }

    private void ReleaseGuardianForceCharge(BattleCombatant actor)
    {
        guardianForceCasts.Remove(actor.Id);
        actor.NativeStatus1 &= 0x7FFFFFFF;
        actor.NativeCombatantFlags &= ~0x400u;
    }

    private bool ApplyGuardianForceShield(BattleCombatant actor, int amount)
    {
        if (!guardianForceCasts.TryGetValue(actor.Id, out BattleGuardianForceCast? cast) || cast.RemainingTicks == 0 || (actor.NativeStatus1 & 0x80000000) == 0 || (actor.NativeStatus0 & 1) != 0)
        {
            return false;
        }
        BattleGuardianForceVital gf = guardianForces[cast.Command.ActionId];
        if (gf.HitPoints == 0)
        {
            return false;
        }
        MarkNativeContactFlags(0, 0x20);
        int hp = Math.Max(0, gf.HitPoints - amount);
        guardianForces[gf.Id] = NativeGuardianForceShieldResult(gf, (ushort)hp);
        Log("GuardianForceDamage", actor.Id, actor.Id, gf.HitPoints - hp, $"Summoning GF: {gf.HitPoints - hp} HP.");
        return true;
    }

    private void ResolveMoogleDance(BattleCombatant actor, BattleCombatant recipient, BattleActionPresentation command)
    {
        if ((recipient.NativeStatus0 & 1) != 0)
        {
            return;
        }
        byte percentage;
        if (command.Ability == BattleAbility.GuardianForce)
        {
            percentage = (byte)Math.Clamp(FindAction(BattleAbility.GuardianForce, command.ActionId).Level, 1, 100);
        }
        else if (command.Ability == BattleAbility.Item && command.IndependentGuardian?.Action is { AttackType: 24 } && definition.Tuning.UseSummonItemPowerForGuardianRecovery)
        {
            percentage = FindInstalledNativeAction(4, checked((ushort)command.ActionId)).Power;
        }
        else
        {
            NativePocketStationState pocketStation = definition.NativePocketStation ?? throw new NotSupportedException("Moogle Dance requires its original PocketStation saved block.");
            pocketStation.Validate();
            percentage = Math.Max((byte)1, pocketStation.Level);
        }
        foreach (int id in recipient.EquipmentIds)
        {
            BattleGuardianForceVital gf = guardianForces.GetValueOrDefault(id) ?? throw new InvalidDataException("Junctioned GF lacks its canonical saved HP owner.");
            ushort hp = NativeBattleMiniMogRules.RecoverGuardianByPercentage(gf.HitPoints, gf.MaximumHitPoints, percentage);
            guardianForces[id] = gf with { HitPoints = hp };
            Log("GuardianForceHealing", actor.Id, recipient.Id, hp - gf.HitPoints, $"Moogle Dance: GF {id} recovers {hp - gf.HitPoints} HP.");
        }
        RecordNativeActionMemory(actor, recipient, command);
    }

    private void CompleteGuardianForceAffinity(BattleCombatant actor, BattleActionPresentation command)
    {
        if (command.GuardianFormInvocation is { Mode: GuardianFormInvocationMode.FinisherWithoutEntry } || actor.MagicPoints is not null || !actor.IsPlayer || !guardianForces.Values.Any(gf => gf.Acquired))
        {
            return;
        }
        BattleNativeAction? action = nativeAffinityAction;
        if (action is null || action.Command is not (2 or 6 or 254))
        {
            return;
        }
        if (actor.MutableGuardianForceCompatibility is not { Length: >= 16 and <= NativeCharacterVitals.MaximumGuardianForceCount } compatibility)
        {
            throw new NotSupportedException("GF affinity requires its saved compatibility values and original sixteen source bytes.");
        }
        NativeBattleGuardianForceRules.ApplyAffinity(action, compatibility, guardianForces.Values.Where(gf => gf.Acquired).Select(gf => gf.Id));
    }

    private void RestoreGuardianForces(BattleSnapshot saved)
    {
        RestoreGuardianForces(saved.GuardianForces, saved.GuardianForceCasts, saved.SummonedGuardianForceMask, saved.NativeScriptState, saved.Outcome);
    }

    private void RestoreGuardianForces(IReadOnlyList<BattleGuardianForceVital>? savedForces, IReadOnlyList<BattleGuardianForceCast>? savedCasts, uint summonedMask, NativeBattleScriptState script, BattleOutcome outcome)
    {
        if (savedForces is null || savedCasts is null || !savedForces.Select(gf => gf.Id).Order().SequenceEqual(definition.GuardianForces.Select(gf => gf.Id).Order()))
        {
            throw new InvalidDataException("Saved GF state differs from its battle entry owners.");
        }
        guardianForces.Clear();
        foreach (BattleGuardianForceVital gf in savedForces)
        {
            BattleGuardianForceVital initial = definition.GuardianForces.Single(entry => entry.Id == gf.Id);
            bool acquired = initial.Acquired || script.AcquiredGuardianForces.Contains((byte)gf.Id);
            if ((gf.KillCount is null) != (initial.KillCount is null) || (gf.DeathCount is null) != (initial.DeathCount is null) || gf.MaximumHitPoints != initial.MaximumHitPoints || gf.Acquired != acquired || gf.HitPoints > Math.Max(initial.HitPoints, initial.MaximumHitPoints) || !guardianForces.TryAdd(gf.Id, gf))
            {
                throw new InvalidDataException("Invalid saved GF HP state.");
            }
        }
        summonedGuardianForceMask = summonedMask;
        uint allowedMask = guardianForces.Values.Where(gf => gf.Acquired && (definition.GuardianForceOncePerBattle || definition.MagicVitals?.GetGuardianDefinition(gf.Id)?.OncePerBattle == true))
            .Aggregate(0u, (mask, gf) => mask | 1u << gf.Id);
        // A Pinion unlocks the GF in the result projection, after recording its use here.
        if (((script.SavedBattleFlagsSetMask & 4) != 0 || definition.GuaranteesPhoenixRecovery) && LimitedGuardian(GuardianAutoSummon.Phoenix) is int phoenix)
        {
            allowedMask |= 1u << phoenix;
        }
        if ((summonedGuardianForceMask & ~allowedMask) != 0)
        {
            throw new InvalidDataException("Saved GF summon history differs from the battle policy or acquired GF owners.");
        }
        guardianForceCasts.Clear();
        foreach (BattleGuardianForceCast cast in savedCasts)
        {
            BattleCombatant actor = GetActor(cast.ActorId);
            //4842B0 decrements the GF charge WORD separately from growing the participant's ATB DWORD.
            //RestoreNativeAtb already checked the raw gauge and its HUD projection. Clockless components retain their zero-gauge invariant.
            bool retainedRawGauge = actor.NativeAtb is not null;
            if (outcome != BattleOutcome.Active || cast.Command.ActorId != actor.Id || cast.Command.Ability != BattleAbility.GuardianForce || !guardianForces.ContainsKey(cast.Command.ActionId) || !actor.EquipmentIds.Contains(cast.Command.ActionId) || HasUsedGuardianForceSummon(cast.Command.ActionId) || cast.RemainingTicks > cast.InitialTicks || !guardianForceCasts.TryAdd(actor.Id, cast) || !retainedRawGauge && actor.Atb != 0)
            {
                throw new InvalidDataException("Invalid saved GF cast owner.");
            }
            ValidateExpandedGuardianForceCharge(actor, cast);
            actor.IsBusy = true;
        }
    }

}
