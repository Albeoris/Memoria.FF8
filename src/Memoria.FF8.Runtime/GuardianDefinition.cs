using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public enum GuardianEffectMode
{
    Sequential,
    Random
}

public enum GuardianEffectKind
{
    Native,
    Odin,
    Gilgamesh,
    Phoenix,
    Boko,
    MiniMog,
    Moomba,
    Angelo,
    Howl
}

public enum GuardianUnlock
{
    Always,
    Odin,
    Gilgamesh,
    Phoenix,
    Boko,
    MiniMog,
    Moomba,
    Angelo
}

public enum GuardianAutoSummon
{
    None,
    Odin,
    Gilgamesh,
    Phoenix,
    Angelo
}

public sealed record GuardianEffect(GuardianEffectKind Kind, int Variant = 0);

/// <summary>Stable identity and authored changes. NativeId addresses an original row, never an allocation in another package.</summary>
public sealed record GuardianDefinition
{
    public static ImmutableArray<int> DefaultLearned { get; } = [20, 21, 22, 23, 91];
    public required string Id { get; init; }
    public int? NativeId { get; init; }
    public bool Removed { get; init; }
    public string? Name { get; init; }
    public int? Portrait { get; init; }
    public int? Character { get; init; }
    public int? GrowthSource { get; init; }
    public NativeStatCurve? Growth { get; init; }
    public int SummonAffinity { get; init; } = 100;
    public int Compatibility { get; init; } = 3000;
    public GuardianUnlock Unlock { get; init; }
    public GuardianAutoSummon AutoSummon { get; init; }
    public GuardianEffectMode Mode { get; init; }
    public ImmutableArray<GuardianEffect> Effects { get; init; } = [];
    public ImmutableArray<int> Learned { get; init; } = [];
    public ImmutableArray<int> Abilities { get; init; } = [];
    public ImmutableArray<string> AbilityKeys { get; init; } = [];
    public int? FinishBelowOrEqualPercent { get; init; }
    public bool OncePerBattle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PromptForName { get; init; }
    public bool RequireLearnedLimit { get; init; }
    public bool InheritSharedAbilities { get; init; }
    public int? DamagePower { get; init; }
    [JsonIgnore]
    public int PassiveAbility => AutoSummon == GuardianAutoSummon.None ? 0 : 256 + (int)AutoSummon;

    public void Validate()
    {
        if (!SavedStockIdentity.IsNamespaced(Id) || NativeId is < 0 or >= 16 || Removed && NativeId is null ||
            !Enum.IsDefined(Unlock) || !Enum.IsDefined(AutoSummon) || !Enum.IsDefined(Mode) ||
            GrowthSource is < 0 or >= 16 || Growth is { HitPointDivisor: 0 } or { ExperienceStep: 0, ExperienceFraction: 0 } ||
            GrowthSource.HasValue && Growth is not null || Character is < 0 or > 10 || Compatibility is < 1000 or > 6000 || SummonAffinity is < -5000 or > 5000 ||
            Portrait is < 0 or > 128 || FinishBelowOrEqualPercent is < 1 or > 100 || DamagePower is < 1 or > 255 || NativeId.HasValue && (Unlock != GuardianUnlock.Always || PromptForName))
        {
            throw new InvalidDataException($"Invalid Guardian Force identity, growth, acquisition or presentation in '{Id}'.");
        }
        if (FinishBelowOrEqualPercent.HasValue && DamagePower is null || InheritSharedAbilities && Unlock != GuardianUnlock.Gilgamesh)
        {
            throw new InvalidDataException($"Invalid finishing or inheritance rule for '{Id}'.");
        }
        if (Name is null ? NativeId is null : !GameNames.IsValidDraft(Name) || Name != Name.Trim() || Name.Any(char.IsControl))
        {
            throw new InvalidDataException($"Guardian Force '{Id}' requires a valid name.");
        }
        if (Effects.IsDefault || Effects.Length > 16 || NativeId is null && Effects.IsEmpty || Effects.Any(effect => effect is null || !GuardianEffectRules.IsValid(effect)))
        {
            throw new InvalidDataException($"Invalid summon effect list for '{Id}'.");
        }
        if (AbilityKeys.IsDefault || AbilityKeys.Any(key => !EngineGuardianAbilities.IsKnown(key)) || AbilityKeys.Distinct(StringComparer.Ordinal).Count() != AbilityKeys.Length)
        {
            throw new InvalidDataException($"Guardian Force '{Id}' requires distinct registered ability keys.");
        }
        if (Learned.IsDefault || Abilities.IsDefault || Learned.Concat(Abilities).Any(id => id is <= 0 or >= 116) ||
            Learned.Concat(Abilities).Distinct().Count() != Learned.Length + Abilities.Length)
        {
            throw new InvalidDataException($"Use each installed ability once in '{Id}'.");
        }
    }

    public static void ValidateRoster(ImmutableArray<GuardianDefinition> definitions)
    {
        if (definitions.IsDefault || definitions.Length > NativeCharacterVitals.MaximumGuardianForceCount || definitions.Any(entry => entry is null))
        {
            throw new InvalidDataException("A Guardian Force roster must contain valid definitions.");
        }
        HashSet<string> ids = new(StringComparer.Ordinal);
        HashSet<int> native = [];
        HashSet<GuardianAutoSummon> triggers = [];
        foreach (GuardianDefinition entry in definitions)
        {
            entry.Validate();
            if (!ids.Add(entry.Id) || entry.NativeId is int target && !native.Add(target) ||
                entry.AutoSummon != GuardianAutoSummon.None && !triggers.Add(entry.AutoSummon))
            {
                throw new InvalidDataException($"Duplicate Guardian Force identity, native target or automatic summon for '{entry.Id}'.");
            }
        }
        if (definitions.Length - native.Count > NativeCharacterVitals.MaximumGuardianForceCount - 16)
        {
            throw new InvalidDataException("Too many additional Guardian Forces for the managed roster.");
        }
    }
}
