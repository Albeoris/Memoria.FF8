using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed partial record NativeCharacterVitals
{
    public const int MaximumGuardianForceCount = 32;
    private const int OriginalGuardianCount = 16;

    // Extra definitions come first, in slot order. Native overrides retain their original indices.
    public ImmutableArray<GuardianDefinition> GuardianDefinitions { get; init; } = [];
    public ImmutableArray<AdditionalGuardianForceProgress> InactiveGuardians { get; init; } = [];
    public ushort RemovedGuardianOwnership { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<NativeStatCurve> OriginalGuardianCurves { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<ImmutableArray<GuardianForceAbilityTemplate>> OriginalGuardianTemplates { get; init; }

    private bool HasValidGuardianRosterShape()
    {
        if (GuardianDefinitions.IsDefault || InactiveGuardians.IsDefault)
        {
            return false;
        }
        int additional = GuardianForces.Length - OriginalGuardianCount;
        if (GuardianDefinitions.IsEmpty)
        {
            return additional == 0 && RemovedGuardianOwnership == 0;
        }
        if (GuardianDefinitions.Length < additional || GuardianDefinitions.Length > MaximumGuardianForceCount ||
            OriginalGuardianCurves.IsDefault || OriginalGuardianCurves.Length != OriginalGuardianCount ||
            OriginalGuardianTemplates.IsDefault || OriginalGuardianTemplates.Length != OriginalGuardianCount)
        {
            return false;
        }
        uint native = 0;
        uint removed = 0;
        for (int index = 0; index < GuardianDefinitions.Length; index++)
        {
            GuardianDefinition definition = GuardianDefinitions[index];
            if (definition is null || definition.NativeId.HasValue != (index >= additional))
            {
                return false;
            }
            if (definition.NativeId is int target)
            {
                if ((uint)target >= OriginalGuardianCount || (native & (1u << target)) != 0)
                {
                    return false;
                }
                native |= 1u << target;
                if (definition.Removed)
                {
                    removed |= 1u << target;
                }
            }
        }
        return (RemovedGuardianOwnership & ~removed) == 0;
    }

    public GuardianDefinition? GetGuardianDefinition(int id)
    {
        if (GuardianDefinitions.IsDefaultOrEmpty || (uint)id >= GuardianForces.Length)
        {
            return null;
        }
        return id >= OriginalGuardianCount ? GuardianDefinitions[id - OriginalGuardianCount] : GuardianDefinitions.FirstOrDefault(entry => entry.NativeId == id);
    }

    public bool IsGuardianRemoved(int id)
    {
        return (uint)id >= GuardianForces.Length || GetGuardianDefinition(id) is { Removed: true };
    }

    public bool IsGuardianAvailable(int id)
    {
        return !IsGuardianRemoved(id) && (GuardianForces[id].Flags & 1) != 0;
    }

    public bool CanAssignGuardian(int row, int id)
    {
        return (uint)row < Records.Length && IsGuardianAvailable(id) &&
            (GetGuardianDefinition(id)?.Character is not int owner || Records[row].CharacterId == owner);
    }

    public int? GetAutomaticGuardianId(GuardianAutoSummon kind)
    {
        if (kind != GuardianAutoSummon.None)
        {
            for (int index = 0; index < GuardianDefinitions.Length; index++)
            {
                if (GuardianDefinitions[index].AutoSummon == kind)
                {
                    return GuardianDefinitions[index].NativeId ?? index + OriginalGuardianCount;
                }
            }
        }
        return null;
    }

    public bool AllowsAutomaticSummon(GuardianAutoSummon kind)
    {
        return GetAutomaticGuardianId(kind) is not int id || IsGuardianAvailable(id) && GuardianForces[id].HitPoints != 0 && !GuardianForces[id].AutoSummonDisabled;
    }

    public string GuardianPassiveName(int ability)
    {
        GuardianDefinition? entry = GuardianDefinitions.FirstOrDefault(definition => definition.PassiveAbility == ability);
        return "Auto-" + (entry?.Name ?? entry?.AutoSummon.ToString() ?? throw new ArgumentOutOfRangeException(nameof(ability)));
    }

    public AdditionalGuardianForceProgress[] CaptureAdditionalGuardianForces()
    {
        List<AdditionalGuardianForceProgress> progress = [];
        for (int id = 0; id < GuardianForces.Length; id++)
        {
            if (GetGuardianDefinition(id) is not { } entry)
            {
                continue;
            }
            NativeGuardianForceVital gf = GuardianForces[id];
            if (entry.Removed && (RemovedGuardianOwnership & (1u << id)) != 0)
            {
                gf = gf with { Flags = (byte)(gf.Flags | 1) };
            }
            int owner = Array.FindIndex(Records, record => (record.Junction.GuardianForces & (1u << id)) != 0);
            ushort[] compatibility = Records.Select(record => record.GuardianForceCompatibility?[id] ?? checked((ushort)entry.Compatibility)).ToArray();
            progress.Add(new(entry.Id, GameplaySaveGuardianForce.Capture(gf), owner < 0 ? null : owner, compatibility)
            {
                Definition = entry,
                AbilityKeys = MenuDefinitions.Extensions.IsDefaultOrEmpty ? default : MenuDefinitions.Extensions
                    .Where(skill => EngineGuardianAbilities.IsKnown(skill.Id) && (entry.AbilityKeys.Contains(skill.Id) || gf.Progression?.Abilities.Any(progress => progress.Ability == skill.Ability) == true))
                    .Select(skill => new GameplaySaveGuardianForceIdentityBinding(skill.Ability, skill.Id)).ToImmutableArray(),
                NativeId = entry.NativeId,
                CustomName = gf.CustomName,
                AwaitingName = gf.AwaitingName,
                AutoDisabled = gf.AutoSummonDisabled
            });
        }
        foreach (AdditionalGuardianForceProgress saved in InactiveGuardians)
        {
            ushort[] compatibility = Enumerable.Range(0, Records.Length).Select(row => row < saved.Compatibility.Length ? saved.Compatibility[row] : (ushort)3000).ToArray();
            progress.Add(saved with { Compatibility = compatibility, AssignedRow = saved.AssignedRow >= Records.Length ? null : saved.AssignedRow });
        }
        return progress.ToArray();
    }

    public NativeCharacterVitals WithoutAdditionalGuardianForces(bool forExport = false)
    {
        if (GuardianDefinitions.IsEmpty)
        {
            return InactiveGuardians.IsEmpty ? this : this with { InactiveGuardians = [] };
        }

        NativeGuardianForceVital[] originals = GuardianForces.Take(OriginalGuardianCount).ToArray();
        for (int id = 0; id < originals.Length; id++)
        {
            NativeGuardianForceVital gf = originals[id];
            originals[id] = gf with
            {
                Flags = (byte)(gf.Flags | ((RemovedGuardianOwnership >> id) & 1)),
                AutoSummonDisabled = false
            };
        }
        NativeCharacterVitals result = this with
        {
            Records = Records.Select(record => record with
            {
                Junction = record.Junction with { GuardianForces = record.Junction.GuardianForces & 0xFFFFu },
                GuardianForceCompatibility = record.GuardianForceCompatibility?.Take(OriginalGuardianCount).ToArray()
            }).ToArray(),
            GuardianForces = originals,
            Definitions = Definitions with { GuardianForces = OriginalGuardianCurves },
            MenuDefinitions = MenuDefinitions with
            {
                Learning = MenuDefinitions.Learning.Take(OriginalGuardianCount).ToImmutableArray(),
                InitialStates = MenuDefinitions.InitialStates.IsDefault ? default : MenuDefinitions.InitialStates.Take(OriginalGuardianCount).ToImmutableArray(),
                Templates = OriginalGuardianTemplates
            },
            GuardianDefinitions = [],
            InactiveGuardians = [],
            RemovedGuardianOwnership = 0,
            OriginalGuardianCurves = default,
            OriginalGuardianTemplates = default
        };
        foreach (GuardianDefinition entry in GuardianDefinitions)
        {
            if (entry.NativeId is int native && (!entry.Learned.IsEmpty || !entry.Abilities.IsEmpty || !entry.AbilityKeys.IsEmpty))
            {
                result.ApplyGuardianForceTemplate(native, MenuDefinitions.Templates[native], OriginalGuardianTemplates[native]);
                if (!entry.AbilityKeys.IsEmpty && result.GuardianForces[native].Progression is { } ledger)
                {
                    NativeGuardianForceVital gf = result.GuardianForces[native];
                    result.GuardianForces[native] = gf with
                    {
                        Progression = ledger with { Abilities = ledger.Abilities.Where(progress => !EngineGuardianAbilities.IsKnown(MenuDefinitions.FindExtension(progress.Ability)?.Id)).ToImmutableArray() }
                    };
                }
            }
        }
        return forExport ? result.ReconcileGuardianForceJunctions(this) : result;
    }

    public NativeCharacterVitals RestoreAdditionalGuardianForces(NativeCharacterVitals installed, AdditionalGuardianForceProgress[] saved)
    {
        ImmutableArray<GuardianDefinition> definitions = installed.GuardianDefinitions.IsEmpty
            ? saved.Where(entry => entry.Definition is not null).Select(entry => entry.Definition!).ToImmutableArray()
            : installed.GuardianDefinitions;
        return WithGuardianRoster(definitions, saved);
    }

    public NativeCharacterVitals WithGuardianRoster(ImmutableArray<GuardianDefinition> definitions)
    {
        return WithoutAdditionalGuardianForces().WithGuardianRoster(definitions, CaptureAdditionalGuardianForces(), this);
    }

    private NativeCharacterVitals WithGuardianRoster(ImmutableArray<GuardianDefinition> definitions, AdditionalGuardianForceProgress[] saved, NativeCharacterVitals? prior = null)
    {
        GuardianDefinition.ValidateRoster(definitions);
        if (definitions.IsEmpty && saved.Length == 0)
        {
            return this;
        }
        IEnumerable<string> retained = saved.Where(row => !row.AbilityKeys.IsDefaultOrEmpty && definitions.Any(entry => entry.Id == row.Id)).SelectMany(row => row.AbilityKeys).Select(binding => binding.Id);
        ImmutableArray<NativeGuardianForceAbilityExtension> extensions = EngineGuardianAbilities.Bind(MenuDefinitions.Extensions, definitions.SelectMany(entry => entry.AbilityKeys).Concat(retained));
        NativeGuardianForceMenuDefinitions menu = MenuDefinitions with { Extensions = extensions };
        Dictionary<string, int> slots = extensions.IsDefault ? [] : extensions.ToDictionary(extension => extension.Id, extension => extension.Ability, StringComparer.Ordinal);
        Dictionary<string, AdditionalGuardianForceProgress> previous = saved.ToDictionary(entry => entry.Id, StringComparer.Ordinal);
        ImmutableArray<GuardianDefinition> ordered = definitions.OrderBy(entry => entry.NativeId.HasValue).ToImmutableArray();
        var curves = Definitions.GuardianForces.ToBuilder();
        var original = ResolveGuardianForceTemplates();
        var templates = original.ToBuilder();
        var learning = MenuDefinitions.Learning.ToBuilder();
        var initial = MenuDefinitions.InitialStates.IsDefault ? null : MenuDefinitions.InitialStates.ToBuilder();
        List<NativeGuardianForceVital> guardians = [.. GuardianForces];
        NativeCharacterVital[] characters = Records.ToArray();
        if (prior is not null && !prior.MenuDefinitions.Extensions.IsDefaultOrEmpty)
        {
            for (int row = 0; row < characters.Length; row++)
            {
                NativeCharacterJunction junction = characters[row].Junction;
                characters[row] = characters[row] with { Junction = junction with { Commands = Rebind(junction.Commands), Abilities = Rebind(junction.Abilities) } };
            }

            uint Rebind(uint packed)
            {
                uint updated = 0;
                for (int shift = 0; shift < 32; shift += 8)
                {
                    int ability = (byte)(packed >> shift);
                    string? key = prior.MenuDefinitions.FindExtension(ability)?.Id;
                    int target = key is null ? ability : slots.GetValueOrDefault(key);
                    updated |= (uint)target << shift;
                }
                return updated;
            }
        }
        ushort suppressed = 0;
        foreach (GuardianDefinition entry in ordered)
        {
            int id = entry.NativeId ?? guardians.Count;
            previous.Remove(entry.Id, out AdditionalGuardianForceProgress? savedRow);
            if (savedRow?.NativeId != entry.NativeId)
            {
                savedRow = null;
            }
            NativeStatCurve curve = entry.Growth ?? Definitions.GuardianForces[entry.GrowthSource ?? entry.NativeId ?? 0];
            ImmutableArray<int> learned = entry.Learned;
            if (entry.NativeId is null && learned.IsEmpty)
            {
                learned = GuardianDefinition.DefaultLearned;
            }
            ImmutableArray<GuardianForceAbilityTemplate> authored = learned.Concat(entry.Abilities).Concat(entry.AbilityKeys.Select(key => slots[key])).Distinct().Select((ability, index) =>
            {
                if (!menu.IsAvailableAbility(ability))
                {
                    throw new InvalidDataException($"Guardian Force '{entry.Id}' requires unavailable ability {ability}.");
                }
                return new GuardianForceAbilityTemplate(ability, learned.Contains(ability), menu.AbilityPointsFor(ability), LearningPriority: index);
            }).ToImmutableArray();

            if (entry.NativeId is null)
            {
                NativeGuardianForceVital guardian = savedRow?.Guardian.Restore() ?? new(0, 0, 0, new(0, 0), null, new byte[21].ToImmutableArray(), 0, 0)
                {
                    DeathCount = 0,
                    KillCount = 0,
                    Progression = new(false, [])
                };
                if (savedRow is { AbilityKeys.IsDefaultOrEmpty: false } && guardian.Progression is { } ledger)
                {
                    Dictionary<int, int> changes = savedRow.AbilityKeys.ToDictionary(binding => binding.Ability, binding => slots[binding.Id]);
                    guardian = guardian with
                    {
                        Progression = ledger with { Abilities = ledger.Abilities.Select(progress => progress with { Ability = changes.GetValueOrDefault(progress.Ability, progress.Ability) }).OrderBy(progress => progress.Ability).ToImmutableArray() },
                        Learning = checked((byte)changes.GetValueOrDefault(guardian.Learning, guardian.Learning))
                    };
                }
                guardians.Add(guardian with { AutoSummonDisabled = savedRow?.AutoDisabled == true, CustomName = savedRow?.CustomName, AwaitingName = savedRow?.AwaitingName == true });
                curves.Add(curve);
                templates.Add(authored);
                learning.Add(Enumerable.Repeat(new NativeGuardianForceLearningRule(0, 255, 0), 21).ToImmutableArray());
                initial?.Add(new(new(0, 0), new byte[21].ToImmutableArray(), 0, 0));
            }
            else
            {
                NativeGuardianForceVital gf = guardians[id];
                if (learned.IsEmpty && entry.Abilities.IsEmpty && !entry.AbilityKeys.IsEmpty)
                {
                    int start = original[id].Length;
                    authored = original[id].AddRange(authored.Select((template, index) => template with { LearningPriority = start + index }));
                }
                if (savedRow is { AbilityKeys.IsDefaultOrEmpty: false, Guardian.Progression: { } source })
                {
                    Dictionary<int, int> mapping = savedRow.AbilityKeys.ToDictionary(binding => binding.Ability, binding => slots[binding.Id]);
                    GuardianForceProgression ledger = gf.Progression ?? ImportGuardianForceProgression(id, original[id]);
                    IEnumerable<GuardianForceAbilityProgress> added = source.Abilities.Where(progress => mapping.ContainsKey(progress.Ability)).Select(progress => progress with { Ability = mapping[progress.Ability] });
                    gf = gf with
                    {
                        Progression = ledger with { Abilities = ledger.Abilities.AddRange(added) },
                        Learning = checked((byte)mapping.GetValueOrDefault(savedRow.Guardian.Learning, gf.Learning)),
                        ChronoGuardDisabled = savedRow.Guardian.ChronoGuardDisabled,
                        DeathGuardDisabled = savedRow.Guardian.DeathGuardDisabled
                    };
                }
                if (entry.Removed && (gf.Flags & 1) != 0)
                {
                    suppressed |= (ushort)(1 << id);
                    gf = gf with { Flags = (byte)(gf.Flags & ~1) };
                }
                guardians[id] = gf with { AutoSummonDisabled = savedRow?.AutoDisabled == true };
                curves[id] = curve;
                if (!authored.IsEmpty)
                {
                    templates[id] = authored;
                }
            }

            for (int row = 0; row < characters.Length; row++)
            {
                NativeCharacterVital character = characters[row];
                ushort[]? compatibility = character.GuardianForceCompatibility;
                uint assignment = character.Junction.GuardianForces;
                if (entry.NativeId is null)
                {
                    ushort value = savedRow is not null && savedRow.Compatibility.Length > row ? savedRow.Compatibility[row] : checked((ushort)entry.Compatibility);
                    compatibility = [.. compatibility ?? new ushort[id], value];
                    if (savedRow?.AssignedRow == row)
                    {
                        assignment |= 1u << id;
                    }
                }
                if ((guardians[id].Flags & 1) == 0 || entry.Character is int owner && owner != character.CharacterId)
                {
                    assignment &= ~(1u << id);
                }
                characters[row] = character with { GuardianForceCompatibility = compatibility, Junction = character.Junction with { GuardianForces = assignment } };
            }
        }

        NativeCharacterVitals result = this with
        {
            GuardianDefinitions = ordered,
            OriginalGuardianCurves = ordered.IsEmpty ? default : Definitions.GuardianForces,
            OriginalGuardianTemplates = ordered.IsEmpty ? default : original,
            RemovedGuardianOwnership = suppressed,
            Records = characters,
            GuardianForces = guardians.ToArray(),
            Definitions = Definitions with { GuardianForces = curves.ToImmutable(), AbilityExtensions = extensions },
            MenuDefinitions = menu with { Templates = templates.ToImmutable(), Learning = learning.ToImmutable(), InitialStates = initial?.ToImmutable() ?? default },
            InactiveGuardians = previous.Values.Where(row => row.NativeId is null || !row.AbilityKeys.IsDefaultOrEmpty).Select(row => row with { Definition = null, AutoDisabled = false }).ToImmutableArray()
        };
        for (int id = 0; id < result.GuardianForces.Length; id++)
        {
            if (result.GetGuardianDefinition(id) is not { } entry)
            {
                continue;
            }
            if (entry.NativeId is null || !entry.Learned.IsEmpty || !entry.Abilities.IsEmpty || !entry.AbilityKeys.IsEmpty)
            {
                result.ApplyGuardianForceTemplate(id, id < original.Length ? original[id] : templates[id], templates[id]);
            }
            NativeGuardianForceVital gf = result.GuardianForces[id];
            ushort maximum = result.Definitions.GuardianForceMaximum(id, gf);
            result.GuardianForces[id] = gf with { MaximumHitPoints = maximum, HitPoints = Math.Min(gf.HitPoints, maximum) };
        }
        HashSet<int>? restoredRows = prior is null
            ? saved.Where(entry => entry.Definition is not null && entry.AssignedRow.HasValue).Select(entry => entry.AssignedRow!.Value).ToHashSet()
            : null;
        return result.ReconcileGuardianForceJunctions(prior ?? this, restoredRows);
    }
}
