using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverGuestGuardianCharge(int Caster, ushort Ability, ushort Targets, bool Group, ushort Remaining, ushort Initial, long Tick, bool Queued = false);

internal sealed record CrossoverGuestDrawnGuardian(int Id, int OriginRow, int FormationId, int SourceSlot);

internal sealed record CrossoverGuestGuardianProgress(ImmutableArray<BattleGuardianForceCompatibilityChange> Affinity, ImmutableArray<BattleGuardianForceChange> HitPoints, ImmutableArray<BattleGuardianForceCounterChange> Counters, uint Summoned = 0)
{
    public static CrossoverGuestGuardianProgress Empty { get; } = new([], [], []);
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<CrossoverGuestDrawnGuardian> Drawn { get; init; }

    public bool HasChanges => !Affinity.IsEmpty || !HitPoints.IsEmpty || !Counters.IsEmpty || Summoned != 0 || !Drawn.IsDefaultOrEmpty;

    public NativeCharacterVitals Apply(NativeCharacterVitals vitals, IReadOnlyCollection<int> guestRows)
    {
        foreach (CrossoverGuestDrawnGuardian draw in Drawn.IsDefault ? [] : Drawn)
        {
            if (draw is null || vitals.IsGuardianRemoved(draw.Id) || !guestRows.Contains(draw.OriginRow) || draw.FormationId < 0 || draw.SourceSlot is < 4 or > 9 || (vitals.GuardianForces[draw.Id].Flags & 1) != 0)
            {
                throw new InvalidDataException("A mixed battle Guardian Force Draw requires an unacquired original row, a guest, and an enemy source.");
            }
            vitals = vitals.AcquireGuardianForce(draw.Id);
        }
        NativeCharacterVital[] characters = vitals.Records.ToArray();
        NativeGuardianForceVital[] guardians = vitals.GuardianForces.ToArray();
        foreach (BattleGuardianForceCompatibilityChange change in Affinity)
        {
            if (!guestRows.Contains(change.Row) || change.After.Length != guardians.Length || characters[change.Row].GuardianForceCompatibility is not { } before || !before.SequenceEqual(change.Before))
            {
                throw new InvalidDataException("Mixed battle compatibility has a different saved character owner.");
            }
            characters[change.Row] = characters[change.Row] with { GuardianForceCompatibility = change.After.ToArray() };
        }
        foreach (BattleGuardianForceChange change in HitPoints)
        {
            if ((uint)change.Id >= guardians.Length || guardians[change.Id].HitPoints != change.HitPointsBefore || change.HitPointsAfter > vitals.Definitions.GuardianForceMaximum(change.Id, guardians[change.Id]))
            {
                throw new InvalidDataException("Mixed battle GF HP changes require their original HP owner and bounds.");
            }
            guardians[change.Id] = guardians[change.Id] with { HitPoints = change.HitPointsAfter };
        }
        foreach (BattleGuardianForceCounterChange change in Counters)
        {
            change.Validate();
            if (vitals.IsGuardianRemoved(change.Id))
            {
                throw new InvalidDataException("A mixed battle Guardian Force counter has no saved owner.");
            }
            NativeGuardianForceVital gf = guardians[change.Id];
            if (gf.KillCount != change.KillsBefore || gf.DeathCount != change.DeathsBefore)
            {
                throw new InvalidDataException("Mixed battle GF counters have a different saved owner.");
            }
            guardians[change.Id] = gf with { KillCount = change.KillsAfter, DeathCount = change.DeathsAfter };
        }
        return vitals with { Records = characters, GuardianForces = guardians };
    }

    public ushort[]? Compatibility(NativeCharacterVitals vitals, int row)
    {
        return Affinity.SingleOrDefault(change => change.Row == row)?.After ?? vitals.Records[row].GuardianForceCompatibility;
    }

    public ushort GuardianHp(NativeCharacterVitals vitals, int id)
    {
        return HitPoints.SingleOrDefault(change => change.Id == id)?.HitPointsAfter ?? vitals.GuardianForces[id].HitPoints;
    }

    public bool GuardianAcquired(NativeCharacterVitals vitals, int id)
    {
        return vitals.IsGuardianAvailable(id) || !vitals.IsGuardianRemoved(id) && !Drawn.IsDefaultOrEmpty && Drawn.Any(draw => draw.Id == id);
    }

    public bool AllowsAutomaticSummon(NativeCharacterVitals vitals, GuardianAutoSummon kind)
    {
        return vitals.GetAutomaticGuardianId(kind) is not int id ||
            GuardianAcquired(vitals, id) && GuardianHp(vitals, id) != 0 && !vitals.GuardianForces[id].AutoSummonDisabled;
    }

    public CrossoverGuestGuardianProgress WithDrawnGuardian(CrossoverGuestDrawnGuardian draw)
    {
        return this with { Drawn = Drawn.IsDefault ? [draw] : Drawn.Add(draw) };
    }

    public CrossoverGuestGuardianProgress WithGuardianHp(NativeCharacterVitals vitals, int id, ushort hp)
    {
        ushort before = vitals.GuardianForces[id].HitPoints;
        ImmutableArray<BattleGuardianForceChange> changes = HitPoints.RemoveAll(change => change.Id == id);
        return this with { HitPoints = hp == before ? changes : changes.Add(new(id, before, hp)) };
    }
}

internal sealed partial class CrossoverGuestHostActions : IFf7BattleGuestGuardian
{
    private readonly byte guardianBattleSpeed;
    private CrossoverGuestGuardianCharge? GuardianCharge => encounter.GuardianCharge is { } charge && charge.Caster == ActorSlot ? charge : null;
    public bool ChargingGuardianForce => GuardianCharge is { Queued: false };
    internal NativeBattleGuardianBoost? GuardianBoostWidget => fire?.Presentation.GuardianBoost?.Widget;

    internal (int Id, ushort Hp, ushort MaximumHp, float Gauge)? ReadGuardianChargeVitals()
    {
        if (GuardianCharge is not { Queued: false } charge)
        {
            return null;
        }
        int id = GuardianId(charge.Ability);
        NativeCharacterVitals vitals = encounter.Working;
        ushort hp = encounter.GuardianProgress.GuardianHp(vitals, id);
        ushort maximum = vitals.Definitions.GuardianForceMaximum(id, vitals.GuardianForces[id]);
        float remaining = charge.Initial == 0 ? 0 : charge.Remaining / (float)charge.Initial;
        return (id, hp, maximum, remaining);
    }

    private CrossoverGuestGuardianBoost ReadGuardianBoost(BattleNativeAction action)
    {
        ushort key = CrossoverGuestAbilityCatalog.Key(action.Command, action.ActionId);
        CrossoverGuestAbility definition = ReadNativeAbilities().Single(choice => choice.Key == key);
        if (action.RawRecord.Length < 130 || definition.NativeGuardianBoostAvailable is not bool learned)
        {
            throw new InvalidDataException("Guardian Force Boost requires its original resource timing and learned flags.");
        }
        return new(action.RawRecord[128], action.RawRecord[129], learned, limitUiRandom ?? NativePlaytimeState.FromColdProcess().CreateBattleUiRandom(), NativeBattleUiServices.Initialize()) { Profile = guardianBoostProfile };
    }

    internal void SetGuardianBoostButtons(ushort buttons, bool pressed)
    {
        if (fire is not { Presentation.GuardianBoost: { } state } current)
        {
            return;
        }
        NativeBattleGuardianBoost? widget = state.Widget;
        if (pressed && widget is { Enabled: true, Phase: 4, PendingPress: false })
        {
            widget = widget with { PendingPress = true };
        }
        if (buttons == state.HeldButtons && ReferenceEquals(widget, state.Widget))
        {
            return;
        }
        fire = current with { Presentation = current.Presentation with { GuardianBoost = state with { HeldButtons = buttons, Widget = widget } } };
    }

    public bool IsGuardianForceAbility(ushort ability)
    {
        return ability >= 0xFE40 && ability - 0xFE40 < encounter.Working.GuardianForces.Length;
    }

    public bool TriggersPhoenixRevival(ushort ability)
    {
        return IsGuardianForceAbility(ability) && encounter.Working.GetGuardianDefinition(GuardianId(ability))?.Effects is [{ Kind: GuardianEffectKind.Phoenix }];
    }

    private static int GuardianId(ushort ability) => (ability & 255) - 64;

    private string? GuardianUnavailableReason(ushort ability)
    {
        int id = GuardianId(ability);
        if (encounter.GuardianProgress.GuardianHp(encounter.Working, id) == 0)
        {
            return "This Guardian Force is knocked out.";
        }
        if (encounter.GuardianCharge is { } charge && (charge.Caster != ActorSlot || charge.Ability != ability))
        {
            return "A Guardian Force is already being summoned.";
        }
        if ((encounter.GuardianProgress.Summoned & (1u << id)) != 0)
        {
            return "This Guardian Force has already been summoned in this battle.";
        }
        return encounter.GuardianProgress.Compatibility(encounter.Working, kit.RecordRow)?.Length == encounter.Working.GuardianForces.Length ? null : "Summoning requires this character's saved Guardian Force compatibility.";
    }

    public bool StartGuardianForceCharge(ushort ability, ushort targets, bool group)
    {
        if (!IsGuardianForceAbility(ability) || encounter.GuardianCharge is not null || host.IsGuestAutomaticSummonOccupied || ProcessActive ||
            ReadNativeAbilities().SingleOrDefault(choice => choice.Key == ability) is not { RuleUnsupportedReason: null, Command: 254 } ||
            GuardianUnavailableReason(ability) is not null)
        {
            return false;
        }
        int id = GuardianId(ability);
        ushort[] compatibility = encounter.GuardianProgress.Compatibility(encounter.Working, kit.RecordRow)!;
        ushort ticks = NativeBattleGuardianForceRules.ChargeTicks(guardianBattleSpeed, compatibility[id], encounter.GuardianTiming);
        encounter.GuardianCharge = new(ActorSlot, ability, targets, group, ticks, ticks, host.Tick);
        return true;
    }

    private void AdvanceGuardianCharge(CrossoverGuestGuardianCharge charge, long tick)
    {
        uint battle = host.GetOriginBattleStatuses(ActorSlot);
        ushort saved = host.GetOriginSavedStatuses(ActorSlot);
        if ((saved & 0x35) != 0 || (battle & 0x14000) != 0 || encounter.GuardianProgress.GuardianHp(encounter.Working, GuardianId(charge.Ability)) == 0 ||
            host.Actors.Single(actor => actor.Actor.Slot == ActorSlot).Actor.HitPoints == 0)
        {
            encounter.GuardianCharge = null;
            return;
        }
        if (charge.Queued)
        {
            return;
        }
        long before = BattlePresentationTiming.Advance(0, false, TimeSpan.FromTicks(HostTime(charge.Tick))).Callbacks;
        long now = BattlePresentationTiming.Advance(0, false, TimeSpan.FromTicks(HostTime(tick))).Callbacks;
        int decrement = (battle & 9) != 0 ? 0 : checked((int)(now - before) * BattlePresentationTiming.NativeUiServicePollsPerCallback * NativeBattleGuardianForceRules.ChargeDecrement(battle));
        encounter.GuardianCharge = charge with { Remaining = (ushort)Math.Max(0, charge.Remaining - decrement), Tick = tick };
    }

    private Ff7BattleGuestProcessAction? PollGuardianCharge(CrossoverGuestGuardianCharge charge)
    {
        if (charge.Remaining != 0)
        {
            return null;
        }
        if (charge.Queued || (host.GetOriginBattleStatuses(ActorSlot) & 9) != 0)
        {
            if (charge.Queued)
            {
                encounter.GuardianCharge = null;
            }
            return null;
        }
        BattleNativeAction action = NativeAbility(charge.Ability);
        byte flags = action.TargetFlags ?? throw new InvalidDataException("A Guardian Force has no original target selection.");
        bool enemy = (charge.Targets & 0x3F0) != 0;
        ushort targets = 0;
        foreach (Ff7BattleActorState target in host.Actors)
        {
            int slot = target.Actor.Slot;
            if (((flags & 0x30) == 0x20 || (slot >= 4) == enemy) && AbilityTargetIsLegal(flags, target.Actor, host.GetOriginSavedStatuses(slot)))
            {
                targets |= (ushort)(1 << slot);
            }
        }
        if (!charge.Group)
        {
            targets = NativeBattleGuardianForceRules.ReplaceTarget(charge.Targets, targets);
        }
        if (targets == 0)
        {
            encounter.GuardianCharge = null;
            return null;
        }
        encounter.GuardianCharge = charge with { Queued = true };
        return new(charge.Ability, targets, charge.Group);
    }

    public bool AbsorbGuardianForceDamage(int damage)
    {
        if (GuardianCharge is not { Queued: false, Remaining: > 0 } charge)
        {
            return false;
        }
        int id = GuardianId(charge.Ability);
        NativeGuardianForceVital original = encounter.Working.GuardianForces[id];
        CrossoverGuestGuardianProgress progress = encounter.GuardianProgress;
        ushort previous = progress.GuardianHp(encounter.Working, id);
        if (previous == 0)
        {
            return false;
        }
        ushort hp = (ushort)Math.Max(0, previous - damage);
        ImmutableArray<BattleGuardianForceCounterChange> counters = progress.Counters;
        if (hp == 0)
        {
            BattleGuardianForceCounterChange? existing = counters.SingleOrDefault(change => change.Id == id);
            ushort deaths = existing?.DeathsAfter ?? original.DeathCount ?? throw new NotSupportedException("Guardian Force defeat requires the saved death counter.");
            counters = counters.RemoveAll(change => change.Id == id).Add(new(id, original.KillCount, existing?.KillsAfter ?? original.KillCount, original.DeathCount, unchecked((ushort)(deaths + 1))));
        }
        encounter.GuardianProgress = progress.WithGuardianHp(encounter.Working, id, hp) with { Counters = counters };
        return true;
    }

    public void CreditGuardianForceKill(ushort ability)
    {
        int id = GuardianId(ability);
        NativeGuardianForceVital original = encounter.Working.GuardianForces[id];
        CrossoverGuestGuardianProgress progress = encounter.GuardianProgress;
        BattleGuardianForceCounterChange? existing = progress.Counters.SingleOrDefault(change => change.Id == id);
        ushort kills = existing?.KillsAfter ?? original.KillCount ?? throw new NotSupportedException("Guardian Force defeat credit requires the saved kill counter.");
        BattleGuardianForceCounterChange updated = new(id, original.KillCount, unchecked((ushort)(kills + 1)), original.DeathCount, existing?.DeathsAfter ?? original.DeathCount);
        encounter.GuardianProgress = progress with { Counters = progress.Counters.RemoveAll(change => change.Id == id).Add(updated) };
    }

    private void CompleteGuardianAffinity(BattleNativeAction? action, bool drawn)
    {
        if (action is null || action.Command is not (2 or 6 or 254) || action.Command == 6 && !drawn)
        {
            return;
        }
        CrossoverGuestGuardianProgress progress = encounter.GuardianProgress;
        int[] acquired = Enumerable.Range(0, encounter.Working.GuardianForces.Length).Where(id => progress.GuardianAcquired(encounter.Working, id)).ToArray();
        if (acquired.Length != 0 && progress.Compatibility(encounter.Working, kit.RecordRow) is { } before)
        {
            ushort[] after = before.ToArray();
            NativeBattleGuardianForceRules.ApplyAffinity(action, after, acquired);
            if (!after.SequenceEqual(before))
            {
                byte row = checked((byte)kit.RecordRow);
                ImmutableArray<BattleGuardianForceCompatibilityChange> affinity = progress.Affinity.RemoveAll(change => change.Row == row);
                ushort[] origin = encounter.Working.Records[row].GuardianForceCompatibility!;
                progress = progress with { Affinity = origin.SequenceEqual(after) ? affinity : affinity.Add(new(row, origin.ToArray(), after)) };
            }
        }
        if (action.Command == 254 && encounter.GuardianOncePerBattle)
        {
            progress = progress with { Summoned = progress.Summoned | (1u << (action.ActionId - 64)) };
        }
        encounter.GuardianProgress = progress;
    }
}
