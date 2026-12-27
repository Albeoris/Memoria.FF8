using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Memoria.Battle.Profiles;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed record Ff7BattleGuestProjection(ushort MaximumHp, ushort Level, byte Luck, ushort Defense, ushort MagicDefense)
{
    public byte? Dexterity { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public byte? Evasion { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<int>? OriginElementDefenses { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff8ElementRule? OriginElementRule { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<byte>? OriginStatusResistances { get; init; }

    internal void Validate()
    {
        if (MaximumHp is 0 or > 9999 || Level > Ff7EnemyLevelRules.HighestLevel || Defense > 999 || MagicDefense > 999 || OriginElementDefenses is { } elements && (elements.IsDefault || elements.Length != 8 || elements.Any(value => value is < 800 or > 1000)) || OriginStatusResistances is { } statuses && (statuses.IsDefault || statuses.Length != 40 || statuses.Any(value => value is < 100 or > 200)))
        {
            throw new InvalidDataException("The current guest stat projection exceeds its admitted native caps.");
        }
    }

    internal static Ff7BattleGuestProjection From(Ff7BattleGuestVitalsBinding source) => new(source.MaximumHp, source.Level, source.Luck, source.Defense, source.MagicDefense);

    public bool Equals(Ff7BattleGuestProjection? other)
        => ReferenceEquals(this, other) || other is not null && MaximumHp == other.MaximumHp && Level == other.Level && Luck == other.Luck && Defense == other.Defense && MagicDefense == other.MagicDefense && Dexterity == other.Dexterity && Evasion == other.Evasion && OriginElementRule == other.OriginElementRule && SameValues(OriginElementDefenses, other.OriginElementDefenses) && SameValues(OriginStatusResistances, other.OriginStatusResistances);

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(MaximumHp);
        hash.Add(Level);
        hash.Add(Luck);
        hash.Add(Defense);
        hash.Add(MagicDefense);
        hash.Add(Dexterity);
        hash.Add(Evasion);
        hash.Add(OriginElementRule);
        AddValues(ref hash, OriginElementDefenses);
        AddValues(ref hash, OriginStatusResistances);
        return hash.ToHashCode();
    }

    private static bool SameValues<T>(ImmutableArray<T>? left, ImmutableArray<T>? right) where T : IEquatable<T>
        => left.HasValue == right.HasValue && left.GetValueOrDefault().AsSpan().SequenceEqual(right.GetValueOrDefault().AsSpan());

    private static void AddValues<T>(ref HashCode hash, ImmutableArray<T>? values)
    {
        hash.Add(values.HasValue);
        foreach (T value in values.GetValueOrDefault().AsSpan())
        {
            hash.Add(value);
        }
    }
}

public sealed record Ff7BattleGuestVitalsBinding(Guid EncounterId, string SourcePayloadSha256, int HostSlot, int StoryCharacter, int OriginCharacter, int OriginRow, ushort InitialHp, ushort MaximumHp, ushort Level, byte Luck, ushort Defense, ushort MagicDefense)
{
    public ushort OriginStatuses { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public uint OriginBattleStatuses { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ChronoGuard { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DeathGuard { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AutoRegen { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AutoRevive { get; init; }
    /// <summary>The admitted weapon for maximum HP. Older encounters used the physical record's base weapon.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? MaximumHpWeapon { get; init; }
    public string OriginName { get; init; } = "Squall";

    internal void Validate()
    {
        if (EncounterId == Guid.Empty || SourcePayloadSha256 is not { Length: 64 } || !SourcePayloadSha256.All(Uri.IsHexDigit) || HostSlot is < 0 or > 2 || StoryCharacter is < 0 or > 8 || OriginCharacter is < 0 or > 10 || OriginRow is < 0 or > 10 || OriginRow >= 8 && OriginRow != OriginCharacter || InitialHp > MaximumHp || MaximumHp == 0 || MaximumHp > 9999 || Level > Ff7EnemyLevelRules.HighestLevel || string.IsNullOrWhiteSpace(OriginName))
        {
            throw new InvalidDataException("Guest vitals lack their original save and host slot binding.");
        }
    }
}

public readonly record struct Ff7BattleGuestSlotState(Ff7BattleGuestVitalsBinding Binding, Ff7BattleGuestProjection? Projection = null, byte? BaseDexterity = null, long? LimitReadyAt = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ushort KillsObserved { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ushort DeathsObserved { get; init; }
}

public sealed partial class Ff7BattleSession
{
    private Ff7NativeGrowth? characterGrowth;
    public Ff7NativeGrowth CharacterGrowth => characterGrowth ??= new(KernelGrowthTables.Read(kernel[2].Data.Span));

    public Ff7BattleGuestVitalsBinding? GuestVitals => state.GuestVitals;
    public Ff7BattleGuestProjection? GuestProjection => GuestVitals is { } binding ? GetGuestProjection(binding.HostSlot) : null;
    public IReadOnlyList<Ff7BattleGuestVitalsBinding> GuestVitalsBindings => state.GetGuestSlotStates().Select(guest => guest.Binding).ToArray();

    private void ObserveMixedKnockout(Ff7BattleActorState previous, Ff7BattleActorState current, Ff7BattleQueuedCommand? source = null)
    {
        if (previous.Actor.HitPoints == 0 || current.Actor.HitPoints != 0)
        {
            return;
        }
        int slot = current.Actor.Slot;
        if (slot >= 4)
        {
            ObserveEnemyDefeatForGuest(source, slot);
        }
        else if (GetGuestSlotState(slot) is { } guest)
        {
            if (guest is { Binding.AutoRevive: true, DeathsObserved: 0 })
            {
                state.Actors[ActorIndex(slot)] = current with { PendingGuestAutoRevive = true };
            }
            SetGuestSlotState(guest with { DeathsObserved = unchecked((ushort)(guest.DeathsObserved + 1)) });
        }
    }

    private void ObserveEnemyDefeatForGuest(Ff7BattleQueuedCommand? command, int targetSlot)
    {
        ushort slotBit = checked((ushort)(1 << targetSlot));
        if ((state.GuestObservedEnemyDefeats & slotBit) != 0 || state.GetGuestSlotStates().Count == 0)
        {
            return;
        }
        state = state with { GuestObservedEnemyDefeats = (ushort)(state.GuestObservedEnemyDefeats | slotBit) };
        if (command is not { GuestAttack: true } || GetGuestSlotState(command.ActorSlot) is not { } guest)
        {
            return;
        }
        if (GetGuestAttack(command.ActorSlot) is IFf7BattleGuestGuardian guardian && guardian.IsGuardianForceAbility(command.GuestAbility))
        {
            guardian.CreditGuardianForceKill(command.GuestAbility);
        }
        else
        {
            SetGuestSlotState(guest with { KillsObserved = unchecked((ushort)(guest.KillsObserved + 1)) });
        }
    }

    public Ff7BattleGuestProjection? GetGuestProjection(int slot)
    {
        return GetGuestSlotState(slot) is { } guest ? guest.Projection ?? Ff7BattleGuestProjection.From(guest.Binding) : null;
    }

    public long? GetGuestLimitReadyAt(int slot) => GetGuestSlotState(slot)?.LimitReadyAt;

    public void ReprojectGuestVitals(Ff7BattleGuestProjection projection)
        => ReprojectGuestVitals((GuestVitals ?? throw new InvalidOperationException("A guest stat update requires an explicit source slot.")).HostSlot, projection);

    public void ReprojectGuestVitals(int slot, Ff7BattleGuestProjection projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        projection.Validate();
        Ff7BattleGuestSlotState guest = GetGuestSlotState(slot) ?? throw new InvalidOperationException("A guest stat update requires its immutable source binding.");
        Ff7BattleActorState actor = Actor(slot);
        Ff7BattleAiActor current = actor.Actor with { HitPoints = Math.Min(actor.Actor.HitPoints, projection.MaximumHp), MaxHitPoints = projection.MaximumHp, Defense = projection.Defense, MagicDefense = projection.MagicDefense };
        Replace(actor with { Actor = current });
        SetGuestSlotState(guest with { Projection = projection });
    }

    public void BindGuestSpeed(byte initialDexterity)
        => BindGuestSpeed((GuestVitals ?? throw new InvalidOperationException("Guest speed requires an explicit source slot.")).HostSlot, initialDexterity);

    public void BindGuestSpeed(int slot, byte initialDexterity)
    {
        Ff7BattleGuestSlotState guest = GetGuestSlotState(slot) ?? throw new InvalidOperationException("Guest speed requires its source identity binding.");
        if (guest.BaseDexterity is byte saved && saved != initialDexterity)
        {
            throw new InvalidDataException("Guest speed disagrees with its original encounter projection.");
        }
        if (guest.BaseDexterity is null)
        {
            SetGuestSlotState(guest with { BaseDexterity = initialDexterity });
            RefreshGuestSpeedDenominator();
        }
    }

    private void RefreshGuestSpeedDenominator()
    {
        Span<byte> dexterity = stackalloc byte[3];
        int count = 0;
        for (int index = 0; index < characters.Length; index++)
        {
            if (characters[index] is { } character)
            {
                dexterity[count++] = GetGuestSlotState(index)?.BaseDexterity ?? character.NativeRecord[6];
            }
        }
        speedDenominator = Ff7NativeAtb.SpeedDenominator(dexterity[..count]);
    }

    public void BindGuestVitals(Ff7BattleGuestVitalsBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        binding.Validate();
        if (GetGuestBinding(binding.HostSlot) is { } existing)
        {
            if (existing != binding)
            {
                throw new InvalidDataException("Guest vitals disagree with the saved encounter binding.");
            }
            return;
        }
        if (Tick != 0 || !state.Actors.Any(actor => actor.Actor.Slot == binding.HostSlot && actor.Identity == binding.StoryCharacter) || GetGuestAttack(binding.HostSlot) is { } guest && guest.EncounterId != binding.EncounterId)
        {
            throw new NotSupportedException("The guest vitals profile requires an occupied story slot before the first encounter tick.");
        }
        if (state.GetGuestSlotStates().Any(current => !SharesGuestEncounter(current.Binding, binding) || current.Binding.OriginCharacter == binding.OriginCharacter || current.Binding.OriginRow == binding.OriginRow))
        {
            throw new InvalidDataException("Guest slots disagree about the source encounter or reuse an origin character.");
        }
        Ff7BattleActorState actor = Actor(binding.HostSlot);
        uint statuses = Ff7GuestBattleStatuses.ToHostStatuses(binding.OriginStatuses, binding.OriginBattleStatuses) | (actor.Actor.Statuses & Ff7GuestBattleStatuses.SupportedNativeOnly) | (binding.InitialHp == 0 ? 1u : 0u);
        Ff7BattleAiActor projected = actor.Actor with { HitPoints = binding.InitialHp, MaxHitPoints = binding.MaximumHp, MagicPoints = 0, MaxMagicPoints = 0, Statuses = statuses, Defense = binding.Defense, MagicDefense = binding.MagicDefense };
        Ff7BattleParameterOperation? parameter = (binding.OriginBattleStatuses & Ff7GuestBattleStatuses.OriginDefenseReduction) != 0 ? new(Ff7GuestBattleStatuses.OriginDefenseReduction, 32, 100, 100) : null;
        Replace(actor with { Actor = projected, LimitGauge = 0, AllUses = null, Timers = Ff7NativeBattleStatusClock.Apply(default, 0, statuses), ParameterStatus = parameter, ParameterStatusInitialized = true, OriginSavedStatuses = (ushort)(binding.OriginStatuses & Ff7OriginSavedStatusRules.Supported) });
        SetGuestSlotState(new(binding));
        if (binding.ChronoGuard || binding.DeathGuard || binding.AutoRegen)
        {
            foreach (Ff7BattleActorState participant in state.Actors)
            {
                state.Actors[ActorIndex(participant.Actor.Slot)] = ApplyGuestPassiveStatuses(participant);
            }
        }
        if ((statuses & Ff7NativeBattleActionResolver.Death) != 0)
        {
            Replace(Actor(binding.HostSlot));
        }
    }

    public bool IsGuestVitalsSlot(int slot) => GetGuestBinding(slot) is not null;

    private Ff7BattleGuestVitalsBinding? GetGuestBinding(int slot)
    {
        return FindGuestSlotState(slot)?.Binding ?? (state.GuestVitals is { } binding && binding.HostSlot == slot ? binding : null);
    }

    private Ff7BattleGuestSlotState? GetGuestSlotState(int slot)
    {
        return FindGuestSlotState(slot) ?? (state.GuestVitals is { } binding && binding.HostSlot == slot ? state.GetSingleGuestSlotState(binding) : null);
    }

    private Ff7BattleGuestSlotState? FindGuestSlotState(int slot)
    {
        if (state.GuestSlots is { } guests)
        {
            foreach (Ff7BattleGuestSlotState guest in guests)
            {
                if (guest.Binding.HostSlot == slot)
                {
                    return guest;
                }
            }
        }
        return null;
    }

    private void SetGuestSlotState(Ff7BattleGuestSlotState guest)
    {
        if (state.GuestSlots is null && (state.GuestVitals is null || state.GuestVitals.HostSlot == guest.Binding.HostSlot))
        {
            state = state with { GuestVitals = guest.Binding, GuestProjection = guest.Projection, GuestBaseDexterity = guest.BaseDexterity, GuestLimitReadyAt = guest.LimitReadyAt, GuestKillsObserved = guest.KillsObserved, GuestDeathsObserved = guest.DeathsObserved };
            return;
        }
        IEnumerable<Ff7BattleGuestSlotState> otherGuests = state.GetGuestSlotStates().Where(current => current.Binding.HostSlot != guest.Binding.HostSlot);
        Ff7BattleGuestSlotState[] guests = otherGuests.Append(guest).OrderBy(current => current.Binding.HostSlot).ToArray();
        state = state with { GuestSlots = guests, GuestVitals = null, GuestProjection = null, GuestBaseDexterity = null, GuestLimitReadyAt = null, GuestKillsObserved = 0, GuestDeathsObserved = 0 };
    }

    private static bool SharesGuestEncounter(Ff7BattleGuestVitalsBinding first, Ff7BattleGuestVitalsBinding second)
        => first.EncounterId == second.EncounterId && string.Equals(first.SourcePayloadSha256, second.SourcePayloadSha256, StringComparison.OrdinalIgnoreCase);

    private Ff7BattleDamageActor ProjectGuestDefense(Ff7BattleActorState actor, Ff7BattleDamageActor stats)
    {
        return GetGuestProjection(actor.Actor.Slot) is { } projection
            ? stats with { Level = projection.Level, Luck = projection.Luck, Evade = projection.Evasion.GetValueOrDefault(), MagicEvade = 0, DefenseModifier = 0, EvadeModifier = 0, MagicDefenseModifier = 0 }
            : stats;
    }

    private bool SupportsResidentCommandOnGuest(Ff7BattleCommand command, ushort argument, Ff7BattleAttack? resolved = null)
    {
        if (command == Ff7BattleCommand.Magic && (argument < 0x36 || resolved != null) || command == Ff7BattleCommand.EnemySkill && argument < 24 || command == Ff7BattleCommand.Limit && (uint)(argument - 0x80) < limits.Count)
        {
            Ff7BattleAttack record = command switch
            {
                Ff7BattleCommand.Limit => limits[argument - 0x80],
                Ff7BattleCommand.Magic when resolved != null => resolved,
                _ => ReadKernelAttack(command == Ff7BattleCommand.EnemySkill ? 0x48 + argument : argument)
            };
            if (record.AdditionalEffect == 0x0F && resolved is not null)
            {
                record = resolved;
            }
            // Repeat attacks consume the raw effect marker before applying ordinary damage contacts.
            bool ordinaryContacts = SupportsGuestIncomingRecord(record) || record is { AdditionalEffect: 0, AdditionalEffectModifier: > 0 };
            return ordinaryContacts && Ff7NativeBattleActionResolver.SupportsResidentAttack(record) && (Ff7NativeBattleStatuses.ReadRecordMask(record) & ~Ff7GuestBattleStatuses.SupportedBattleStatuses) == 0;
        }
        return command == Ff7BattleCommand.Item && ReadBattleItem(argument) is not null;
    }

    private void ValidateGuestIncoming(Ff7BattleQueuedCommand command, int targetSlot, Ff7BattleAttack? record)
    {
        if (!IsGuestVitalsSlot(targetSlot))
        {
            return;
        }
        bool residentCommand = command.ActorSlot < 3 && SupportsResidentCommandOnGuest((Ff7BattleCommand)command.CommandId, command.Argument, record);
        bool enemy = command.ActorSlot >= 4 && (command.CommandId is 0x20 or 2 or (byte)Ff7BattleCommand.EnemySkill) || command.CommandId == 0x23;
        bool countdown = command.StatusCountdown && command.ActorSlot == targetSlot;
        bool nativePhysical = command.ActorSlot is >= 0 and < 3 && command.CommandId == (byte)Ff7BattleCommand.Attack && !command.GuestAttack && record is null;
        if (!(enemy || residentCommand || countdown || nativePhysical || command.Reflected) || !SupportsGuestIncomingRecord(record))
        {
            throw new NotSupportedException($"Native command 0x{command.CommandId:X2}/0x{command.Argument:X4} from slot {command.ActorSlot} has no admitted effect on guest slot {targetSlot}.");
        }
    }

    private static bool SupportsGuestIncomingRecord(Ff7BattleAttack? record)
        => record is null or { AdditionalEffect: byte.MaxValue or 0x06 or 0x07 or 0x09 or 0x11 or 0x12 or 0x15 or 0x16 or 0x17 or 0x19 or 0x1C };

    internal static void ValidateGuestVitalsSnapshot(Ff7BattleSnapshot snapshot)
    {
        ValidateGuestOriginStatuses(snapshot);
        if (snapshot.GuestSlots is { } slots && (slots.Length is < 2 or > 3 || snapshot.GuestVitals is not null) || snapshot.GuestVitals is null && (snapshot.GuestProjection is not null || snapshot.GuestBaseDexterity is not null || snapshot.GuestLimitReadyAt is not null || snapshot.GuestKillsObserved != 0 || snapshot.GuestDeathsObserved != 0))
        {
            throw new InvalidDataException("The saved guest projections have inconsistent source identity bindings.");
        }
        IReadOnlyList<Ff7BattleGuestSlotState> guests = snapshot.GetGuestSlotStates();
        if (guests.Count == 0)
        {
            if (snapshot.GuestObservedEnemyDefeats != 0)
            {
                throw new InvalidDataException("Saved guest defeat credits require their source encounter.");
            }
            return;
        }
        if (snapshot.Actors is null || snapshot.Actors.Any(actor => actor?.Actor is null) || snapshot.Queue?.Ready is null || snapshot.Queue.Slots is null || snapshot.Action is { Command: null })
        {
            throw new InvalidDataException("Saved guest vitals require their host actors and action queue.");
        }
        int enemySlots = snapshot.Actors.Where(actor => actor.Actor.Slot >= 4).Aggregate(0, (mask, actor) => mask | 1 << actor.Actor.Slot);
        if ((snapshot.GuestObservedEnemyDefeats & ~enemySlots) != 0)
        {
            throw new InvalidDataException("Saved guest defeat credits refer to an unoccupied enemy slot.");
        }
        HashSet<int> hostSlots = [];
        HashSet<int> storyCharacters = [];
        HashSet<int> originCharacters = [];
        HashSet<int> originRows = [];
        for (int index = 0; index < guests.Count; index++)
        {
            Ff7BattleGuestSlotState guest = guests[index];
            Ff7BattleGuestVitalsBinding binding = guest.Binding ?? throw new InvalidDataException("A saved guest projection is missing its source identity.");
            if (!hostSlots.Add(binding.HostSlot) || !storyCharacters.Add(binding.StoryCharacter) || !originCharacters.Add(binding.OriginCharacter) || !originRows.Add(binding.OriginRow) || index != 0 && !SharesGuestEncounter(guests[0].Binding, binding))
            {
                throw new InvalidDataException("Saved guest slots disagree about the source encounter or reuse a character.");
            }
            ValidateGuestSlotSnapshot(snapshot, guest);
        }
        if (snapshot.Action is { Command.GuestAttack: true } action && !hostSlots.Contains(action.Command.ActorSlot) || snapshot.Queue.Ready.Any(command => command is { GuestAttack: true } && !hostSlots.Contains(command.ActorSlot)) || snapshot.Queue.Slots.Any(entry => entry?.Command is { GuestAttack: true } command && !hostSlots.Contains(command.ActorSlot)))
        {
            throw new InvalidDataException("A saved guest action has no projected host slot.");
        }
    }

    private static void ValidateGuestSlotSnapshot(Ff7BattleSnapshot snapshot, Ff7BattleGuestSlotState guest)
    {
        Ff7BattleGuestVitalsBinding binding = guest.Binding;
        binding.Validate();
        if (guest.LimitReadyAt is long readyAt && (readyAt < 0 || readyAt > snapshot.Tick))
        {
            throw new InvalidDataException("The saved guest Limit readiness contradicts the host clock.");
        }
        Ff7BattleGuestProjection projection = guest.Projection ?? Ff7BattleGuestProjection.From(binding);
        projection.Validate();
        Ff7BattleActorState actor = snapshot.Actors.SingleOrDefault(candidate => candidate.Actor.Slot == binding.HostSlot && candidate.Identity == binding.StoryCharacter)
            ?? throw new InvalidDataException("Saved guest vitals do not identify the occupied story slot.");
        Ff7BattleAiActor native = actor.Actor;
        bool invalidStatuses = actor.RemovedFromParty
            ? native.Statuses != 0
            : (native.Statuses & ~Ff7GuestBattleStatuses.SupportedBattleStatuses) != 0 || (native.HitPoints == 0) != ((native.Statuses & 1) != 0);
        if (native.HitPoints > projection.MaximumHp || native.MaxHitPoints != projection.MaximumHp || native.Defense != projection.Defense || native.MagicDefense != projection.MagicDefense || native.MagicPoints != 0 || native.MaxMagicPoints != 0 || invalidStatuses || actor.LimitGauge != 0 || actor.AllUses is not null)
        {
            throw new InvalidDataException("Saved guest vitals contain an unsupported host projection.");
        }
    }
}
