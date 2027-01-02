using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverMixedBattleGuardianGrowth(GuardianForceGrowthRule? Rule);

internal sealed record CrossoverGuardianDamageLimits(int? Default, ImmutableDictionary<int, int> Learned)
{
    internal void Validate()
    {
        if (Default is <= 0 || Learned is null || Learned.Any(pair => pair.Key is < 0 or > 115 || pair.Value <= 0))
        {
            throw new InvalidDataException("Mixed Guardian Force damage limits require positive original ability rules.");
        }
    }
}

internal record CrossoverMixedBattleProfile
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<NativeCharacterStatPolicy> StatPolicies { get; init; }
    public ImmutableArray<StatusStatModifier>? StatusStatModifiers { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeEquipmentStatBonuses? EquipmentStatBonuses { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GameplayTuning? RewardTuning { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverMixedBattleGuardianGrowth? RewardGrowth { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7GuestExperienceCurve? ExperienceCurve { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7GuardianExperienceCurve? GuardianExperienceCurve { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverAngelWingRules? AngelWingRules { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BattleSummonTimingRule? GuardianTiming { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuardianDamageLimits? GuardianDamageLimits { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableArray<int>? AutoPotionHighMissingHpItems { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool InclusiveLowHitPointThreshold { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GuardianOncePerBattle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public uint? CardImmunityMask { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public uint? DevourImmunityMask { get; init; }

    // The base record's copy constructor retains the rules without retaining snapshot payloads.
    public CrossoverMixedBattleProfile Copy()
    {
        return new(this);
    }

    public NativeCharacterVitals ReadInstalled(GameAssets game)
    {
        EquipmentStatBonuses?.Validate();
        GuardianDamageLimits?.Validate();
        NativeCharacterVitals installed = game.ReadNewGameCharacterVitals();
        return installed with { Definitions = installed.Definitions with { EquipmentStatBonuses = EquipmentStatBonuses, StatPolicies = StatPolicies } };
    }
}

internal abstract record CrossoverMixedBattleSnapshotMetadata : CrossoverMixedBattleProfile
{
    protected CrossoverMixedBattleSnapshotMetadata(CrossoverMixedBattleProfile profile) : base(profile)
    {
    }

    // Scan followed the common profile fields in both flat formats.
    [JsonPropertyOrder(1)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestScanWindow? GuestScan { get; init; }

    public static CrossoverMixedBattleSnapshotMetadata Read(ReadOnlyMemory<byte> payload)
    {
        using JsonDocument json = JsonDocument.Parse(payload);
        JsonElement root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(nameof(CrossoverMixedBattleSnapshot.Version), out JsonElement version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int format))
        {
            throw new InvalidDataException("The saved mixed encounter lacks an execution version.");
        }
        return format switch
        {
            1 => ReadSingle(root),
            2 => ReadParty(root),
            _ => throw new InvalidDataException($"Mixed encounter snapshot version {format} is unsupported.")
        };
    }

    private static CrossoverMixedBattleSnapshot ReadSingle(JsonElement root)
    {
        CrossoverMixedBattleSnapshot? saved = root.Deserialize<CrossoverMixedBattleSnapshot>();
        if (saved is not { Roster: not null, Vitals: not null, Attack: not null } || saved.Actions is { Stock: null })
        {
            throw new InvalidDataException("The saved mixed encounter lacks its guest owners or shared state.");
        }
        return saved;
    }

    private static CrossoverMixedBattlePartySnapshot ReadParty(JsonElement root)
    {
        CrossoverMixedBattlePartySnapshot? saved = root.Deserialize<CrossoverMixedBattlePartySnapshot>();
        if (saved is not { Roster: not null, Guests.Length: >= 2 and <= 3, SharedActions.Stock: not null }
            || saved.Guests.Any(guest => guest is not { Vitals: not null, Attack: not null, Actions: not null })
            || saved.Guests.Select(guest => guest.Vitals.HostSlot).Distinct().Count() != saved.Guests.Length)
        {
            throw new InvalidDataException("The saved mixed encounter lacks its guest owners or shared state.");
        }
        return saved;
    }
}

internal sealed record CrossoverMixedBattleSnapshot : CrossoverMixedBattleSnapshotMetadata
{
    public int Version { get; init; }
    public CrossoverBattleRoster Roster { get; init; }
    public Ff7BattleGuestVitalsBinding Vitals { get; init; }
    public CrossoverGunbladeHostSnapshot Attack { get; init; }
    public CrossoverGuestHostActionsSnapshot? Actions { get; init; }

    [JsonConstructor]
    public CrossoverMixedBattleSnapshot(int version, CrossoverBattleRoster roster, Ff7BattleGuestVitalsBinding vitals, CrossoverGunbladeHostSnapshot attack)
        : this(version, roster, vitals, attack, new())
    {
    }

    internal CrossoverMixedBattleSnapshot(int version, CrossoverBattleRoster roster, Ff7BattleGuestVitalsBinding vitals, CrossoverGunbladeHostSnapshot attack, CrossoverMixedBattleProfile profile) : base(profile)
    {
        Version = version;
        Roster = roster;
        Vitals = vitals;
        Attack = attack;
    }
}

internal sealed record CrossoverMixedBattleGuestSnapshot(Ff7BattleGuestVitalsBinding Vitals, CrossoverGunbladeHostSnapshot Attack, CrossoverGuestActorSnapshot Actions);

internal sealed record CrossoverMixedBattlePartySnapshot : CrossoverMixedBattleSnapshotMetadata
{
    public int Version { get; init; }
    public CrossoverBattleRoster Roster { get; init; }
    public CrossoverMixedBattleGuestSnapshot[] Guests { get; init; }
    public CrossoverGuestEncounterSnapshot SharedActions { get; init; }

    [JsonConstructor]
    public CrossoverMixedBattlePartySnapshot(int version, CrossoverBattleRoster roster, CrossoverMixedBattleGuestSnapshot[] guests, CrossoverGuestEncounterSnapshot sharedActions)
        : this(version, roster, guests, sharedActions, new())
    {
    }

    internal CrossoverMixedBattlePartySnapshot(int version, CrossoverBattleRoster roster, CrossoverMixedBattleGuestSnapshot[] guests, CrossoverGuestEncounterSnapshot sharedActions, CrossoverMixedBattleProfile profile) : base(profile)
    {
        Version = version;
        Roster = roster;
        Guests = guests;
        SharedActions = sharedActions;
    }
}
