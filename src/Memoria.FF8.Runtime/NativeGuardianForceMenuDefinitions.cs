using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeGuardianForceLearningRule([property: JsonRequired] byte Requirement, [property: JsonRequired] byte Exclusion, [property: JsonRequired] byte Ability);
public sealed record NativeGuardianForceAbility(int Ability, bool Learned, int LearningIndex, int Progress, int RequiredPoints);
public sealed record NativeGuardianForceInitialState(NativeGuardianForceLearnedBank LearnedBank, ImmutableArray<byte> AbilityProgress, byte Learning, uint ForgottenAbilities);

/// <summary>Native4ACB70's twenty-one four-byte GF learning entries and kernel11..17 ability AP bytes.</summary>
public sealed record NativeGuardianForceMenuDefinitions([property: JsonRequired] ImmutableArray<ImmutableArray<NativeGuardianForceLearningRule>> Learning, [property: JsonRequired] ImmutableArray<byte> AbilityPoints, [property: JsonRequired] ImmutableArray<byte> CommandAbilityCommands, [property: JsonRequired] ImmutableArray<byte> PartyAbilityFlags)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<NativeGuardianForceAbilityExtension> Extensions { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<byte> RemovedAbilities { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<byte> CanonicalInitializationGuardianForces { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<uint> CanonicalAbilityDefinitionWords { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<string> BattleCommandDefinitionFingerprints { get; init; }
    [JsonIgnore]
    public ImmutableDictionary<int, string> AbilityBehaviorFingerprints { get; init; } = ImmutableDictionary<int, string>.Empty;
    [JsonIgnore]
    public bool AbilityBehaviorBound { get; init; }
    [JsonIgnore]
    internal BattleDrawPolicy? DrawPolicy { get; init; }
    [JsonIgnore]
    public int AbilityCount => Extensions.IsDefaultOrEmpty ? AbilityPoints.Length : Extensions.Max(extension => extension.Ability) + 1;

    public NativeGuardianForceAbilityExtension? FindExtension(int ability) => Extensions.IsDefaultOrEmpty ? null : Extensions.FirstOrDefault(extension => extension.Ability == ability);

    public bool IsAvailableAbility(int ability)
    {
        return ability > 0 && (ability < AbilityPoints.Length ? RemovedAbilities.IsDefaultOrEmpty || !RemovedAbilities.Contains((byte)ability) : FindExtension(ability) is not null);
    }

    public int AbilityPointsFor(int ability)
    {
        return (uint)ability < AbilityPoints.Length ? AbilityPoints[ability] : FindExtension(ability)?.AbilityPoints ?? 0;
    }

    public byte CommandForAbility(int ability)
    {
        return ability is >= 20 and < 39 ? CommandAbilityCommands[ability - 20] : FindExtension(ability) is { Kind: NativeGuardianForceAbilityKind.Command } extension ? extension.Parameter : (byte)0;
    }

    public bool IsEquippablePassive(int ability)
    {
        return ability is >= 39 and < 78 || FindExtension(ability) is { Kind: NativeGuardianForceAbilityKind.Stat or NativeGuardianForceAbilityKind.Character };
    }

    public bool MutuallyExclusiveCommands(int first, int second)
    {
        return first == 20 && FindExtension(second)?.Id == EngineGuardianAbilities.BloodMagic ||
            second == 20 && FindExtension(first)?.Id == EngineGuardianAbilities.BloodMagic;
    }

    public bool IsEquippableCommand(int ability)
    {
        return ability is >= 20 and < 39 || FindExtension(ability) is { Kind: NativeGuardianForceAbilityKind.Command, Parameter: > 0 };
    }

    internal uint JunctionFlagsForAbility(int ability)
    {
        return ability is >= 1 and <= 19 ? 1u << (ability - 1) : FindExtension(ability) is { Kind: NativeGuardianForceAbilityKind.Junction } extension ? extension.Flags : 0;
    }

    private bool IsInheritedLearningTarget(int guardianForce, int ability)
    {
        return ability is > 0 and < 116 && !InitialStates.IsDefault && !CanonicalInitializationGuardianForces.IsDefaultOrEmpty && CanonicalInitializationGuardianForces.Contains((byte)guardianForce) && InitialStates[guardianForce].Learning == ability;
    }

    // These definitions contain only immutable arrays and sealed records of immutable values.
    // Cache by identity so record copies and resource replacements always validate independently.
    private static readonly ConditionalWeakTable<NativeGuardianForceMenuDefinitions, object> validatedDefinitions = new();
    private static readonly ConditionalWeakTable<NativeGuardianForceMenuDefinitions, ConditionalWeakTable<object, object>> validatedTemplateSources = new();
    private static readonly object validationCompleted = new();

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<ImmutableArray<GuardianForceAbilityTemplate>> Templates { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<ImmutableArray<GuardianForceAbilityTemplate>> SourceTemplates { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<NativeGuardianForceInitialState> InitialStates { get; init; }
    [JsonIgnore]
    internal ImmutableDictionary<int, byte> AbilityPointCosts { get; init; } = ImmutableDictionary<int, byte>.Empty;

    internal int ResolveAbilityPointCost(int ability, int fallback)
    {
        return AbilityPointCosts.TryGetValue(ability, out byte points) ? points : fallback;
    }

    public ImmutableArray<NativeGuardianForceLearningRule> ResolveLearning(int id)
    {
        ImmutableArray<NativeGuardianForceLearningRule> rules = Learning[id];
        if (Templates.IsDefault)
        {
            return rules;
        }
        foreach (GuardianForceAbilityTemplate entry in Templates[id])
        {
            for (int index = 0; index < rules.Length; index++)
            {
                if ((entry.NativeLearningSlots & (1u << index)) != 0 && rules[index].Ability != entry.Ability)
                {
                    rules = rules.SetItem(index, rules[index] with { Ability = checked((byte)entry.Ability) });
                }
            }
        }
        return rules;
    }

    public void Validate()
    {
        validatedDefinitions.GetValue(this, static definitions =>
        {
            definitions.ValidateCore();
            return validationCompleted;
        });
    }

    internal void ValidateTemplates(ImmutableArray<ImmutableArray<GuardianForceAbilityTemplate>> templates)
    {
        if (templates == Templates)
        {
            Validate();
            return;
        }
        // Read the immutable backing array only for identity; weak keys let replaced mod sources expire.
        object? source = ImmutableCollectionsMarshal.AsArray(templates);
        if (source is null)
        {
            (this with { Templates = templates }).Validate();
            return;
        }
        ConditionalWeakTable<object, object> sources = validatedTemplateSources.GetValue(this, static _ => new());
        if (!sources.TryGetValue(source, out _))
        {
            // Cache by the profile's immutable source, before constructing the expanded view.
            if (templates.Length == 16 && Learning.Length > 16)
            {
                templates = templates.AddRange(Templates.AsSpan(16, Templates.Length - 16));
            }
            (this with { Templates = templates }).Validate();
            sources.GetValue(source, static _ => validationCompleted);
        }
    }

    private void ValidateCore()
    {
        NativeGuardianForceAbilityExtension.Validate(Extensions);
        if (!CanonicalAbilityDefinitionWords.IsDefault && CanonicalAbilityDefinitionWords.Length != AbilityPoints.Length
            || !BattleCommandDefinitionFingerprints.IsDefault && BattleCommandDefinitionFingerprints.Any(fingerprint => !NativeInitialData.IsFingerprint(fingerprint))
            || AbilityBehaviorFingerprints.Any(entry => !IsAvailableAbility(entry.Key) || !NativeInitialData.IsFingerprint(entry.Value)))
        {
            throw new InvalidDataException("GF ability definition fingerprints require complete canonical records and any associated stock learning bindings.");
        }
        if (!RemovedAbilities.IsDefaultOrEmpty && (RemovedAbilities.Any(ability => ability is 0 or >= 116) || RemovedAbilities.Distinct().Count() != RemovedAbilities.Length))
        {
            throw new InvalidDataException("Unavailable canonical GF ability identities must be distinct and originally defined.");
        }
        if (!CanonicalInitializationGuardianForces.IsDefaultOrEmpty && (CanonicalInitializationGuardianForces.Any(id => id >= 16) || CanonicalInitializationGuardianForces.Distinct().Count() != CanonicalInitializationGuardianForces.Length))
        {
            throw new InvalidDataException("Canonical GF initialization must select distinct original rows.");
        }
        if (!InitialStates.IsDefault && (InitialStates.Length != Learning.Length || InitialStates.Any(entry => entry is null || entry.LearnedBank is null || entry.AbilityProgress.IsDefault || entry.AbilityProgress.Length != 21)))
        {
            throw new InvalidDataException("GF initialization baselines require sixteen complete original states.");
        }
        if (!Templates.IsDefault)
        {
            if (Templates.Length != Learning.Length || Templates.Select((row, id) => (row, id)).Any(group => group.row.IsDefault || group.row.Select(entry => entry.Ability).Distinct().Count() != group.row.Length || group.row.Any(entry => entry is null || entry.Ability <= 0 || entry.Ability >= NativeGuardianForceAbilityExtension.EndAbility || entry.SupportedCondition && !IsAvailableAbility(entry.Ability) && !IsInheritedLearningTarget(group.id, entry.Ability) || entry.RequiredPoints < 0 || entry.RequiredLevel is < 1 or > 100 || entry.PrerequisiteAbility == entry.Ability || entry.ExcludedAbility == entry.Ability || entry.PrerequisiteAbility is int prerequisite && !group.row.Any(candidate => candidate.Ability == prerequisite) || entry.ExcludedAbility is int excluded && !group.row.Any(candidate => candidate.Ability == excluded))))
            {
                throw new InvalidDataException("Managed GF templates require unique supported abilities and valid learning references.");
            }
            for (int id = 0; id < Templates.Length; id++)
            {
                uint occupied = 0;
                foreach (GuardianForceAbilityTemplate entry in Templates[id].Where(entry => entry.NativeLearningSlots != 0))
                {
                    if (Learning.IsDefault || Learning.Length is < 16 or > NativeCharacterVitals.MaximumGuardianForceCount || Learning[id].IsDefault || Learning[id].Length != 21 || (entry.NativeLearningSlots & ~0x1FFFFFu) != 0)
                    {
                        throw new InvalidDataException("Native GF learning bindings require their complete source table.");
                    }
                    int first = System.Numerics.BitOperations.TrailingZeroCount(entry.NativeLearningSlots);
                    int sourceAbility = Learning[id][first].Ability;
                    uint slots = 0;
                    for (int index = 0; index < Learning[id].Length; index++)
                    {
                        if (Learning[id][index].Ability == sourceAbility)
                        {
                            slots |= 1u << index;
                        }
                    }
                    if (sourceAbility == 0 || entry.NativeLearningSlots != slots || (occupied & slots) != 0 || entry.RequiredLevel != 1 || entry.PrerequisiteAbility is not null || entry.ExcludedAbility is not null)
                    {
                        throw new InvalidDataException("Native GF learning bindings must preserve every matching source slot.");
                    }
                    occupied |= slots;
                }
                ImmutableArray<NativeGuardianForceLearningRule> resolved = ResolveLearning(id);
                foreach (GuardianForceAbilityTemplate entry in Templates[id].Where(entry => entry.NativeLearningSlots != 0))
                {
                    uint slots = 0;
                    for (int index = 0; index < resolved.Length; index++)
                    {
                        if (resolved[index].Ability == entry.Ability)
                        {
                            slots |= 1u << index;
                        }
                    }
                    if (slots != entry.NativeLearningSlots)
                    {
                        throw new InvalidDataException("Native GF learning bindings cannot alias another source group.");
                    }
                }
            }
            foreach (ImmutableArray<GuardianForceAbilityTemplate> row in Templates)
            {
                foreach (GuardianForceAbilityTemplate entry in row)
                {
                    HashSet<int> visited = [];
                    GuardianForceAbilityTemplate current = entry;
                    while (current.PrerequisiteAbility is int prerequisite)
                    {
                        if (!visited.Add(prerequisite))
                        {
                            throw new InvalidDataException("GF learning prerequisites contain a cycle.");
                        }
                        current = row.First(candidate => candidate.Ability == prerequisite);
                    }
                }
            }
        }
        if (Learning.IsDefault || Learning.Length is < 16 or > NativeCharacterVitals.MaximumGuardianForceCount || Learning.Any(row => row.IsDefault || row.Length != 21 || row.Any(rule => rule is null || rule.Ability >= 128 && !IsAvailableAbility(rule.Ability) || rule.Requirement is >= 101 and <= 121 && rule.Exclusion != 255 && rule.Exclusion >= 21)) || AbilityPoints.IsDefault || AbilityPoints.Length != 116 || CommandAbilityCommands.IsDefault || CommandAbilityCommands.Length != 19 || PartyAbilityFlags.IsDefault || PartyAbilityFlags.Length != 5)
        {
            throw new InvalidDataException("Native GF menu requires the actual sixteen kernel learning tables, AP requirements and command mappings.");
        }
    }
}
