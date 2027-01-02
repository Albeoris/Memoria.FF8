using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial record NativeCharacterVitals
{
    public byte GetReservedBattleCommand(int row)
    {
        byte ability = (byte)(Records[row].Junction.Commands >> 24);
        return MenuDefinitions.CommandForAbility(ability);
    }

    /// <summary>Projects learned and enabled party abilities from living, acquired GFs.</summary>
    public byte GetEncounterAbilityFlags()
    {
        Validate();
        byte flags = 0;
        for (int ability = FirstPartyAbility; ability <= LastPartyAbility; ability++)
        {
            if (HasLivingGuardianForceWithPassive(ability))
            {
                flags |= MenuDefinitions.PartyAbilityFlags[ability - FirstPartyAbility];
            }
        }
        return flags;
    }

    /// <summary>Managed abilities by identity, with native display sorting and no original row capacity limit.</summary>
    public IReadOnlyList<NativeGuardianForceAbility> GuardianForceAbilities(int id)
    {
        Validate();
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)id, (uint)GuardianForces.Length);
        NativeGuardianForceVital gf = GuardianForces[id];
        SortedDictionary<int, NativeGuardianForceAbility> result = [];
        ImmutableArray<GuardianForceAbilityTemplate> templates = ResolveGuardianForceTemplates()[id];
        Dictionary<int, GuardianForceAbilityProgress>? ledger = gf.Progression?.Abilities.ToDictionary(entry => entry.Ability);
        HashSet<int> active = templates.Select(entry => entry.Ability).ToHashSet();
        foreach (int ability in GuardianForceLearnedAbilities(id, gf, ledger, active))
        {
            result.Add(ability, new(ability, true, -1, 0, 0));
        }
        int level = NativeStatDefinitions.Level(gf.Experience, Definitions.GuardianForces[id]);
        for (int index = 0; index < templates.Length; index++)
        {
            GuardianForceAbilityTemplate entry = templates[index];
            int nativeIndex = Array.FindIndex(MenuDefinitions.ResolveLearning(id).ToArray(), rule => rule.Ability == entry.Ability);
            GuardianForceAbilityProgress? progress = ledger?.GetValueOrDefault(entry.Ability);
            int selectedIndex = entry.NativeLearningSlots != 0 ? SelectNativeGuardianForceLearningIndex(id, entry, level, result) : nativeIndex;
            bool forgotten = entry.NativeLearningSlots != 0 ? selectedIndex < 0 : ledger is null ? nativeIndex >= 0 && (gf.ForgottenAbilities & (1u << nativeIndex)) != 0 : progress?.Forgotten == true;
            bool eligible = entry.SupportedCondition && (entry.NativeLearningSlots != 0 ? selectedIndex >= 0 : level >= entry.RequiredLevel && (entry.PrerequisiteAbility is null || result.TryGetValue(entry.PrerequisiteAbility.Value, out NativeGuardianForceAbility? prerequisite) && prerequisite.Learned) && (entry.ExcludedAbility is null || !result.TryGetValue(entry.ExcludedAbility.Value, out NativeGuardianForceAbility? excluded) || !excluded.Learned));
            if (eligible && !forgotten && !result.ContainsKey(entry.Ability))
            {
                int points = entry.NativeLearningSlots != 0 ? gf.AbilityProgress[selectedIndex] : ledger is null ? nativeIndex >= 0 ? gf.AbilityProgress[nativeIndex] : 0 : progress?.EarnedPoints ?? 0;
                int requiredPoints = MenuDefinitions.ResolveAbilityPointCost(entry.Ability, entry.RequiredPoints);
                result.Add(entry.Ability, new(entry.Ability, false, entry.NativeLearningSlots != 0 ? selectedIndex : index, points, requiredPoints));
            }
        }
        List<NativeGuardianForceAbility> display = templates.Where(entry => result.ContainsKey(entry.Ability)).Select(entry => result[entry.Ability]).ToList();
        foreach (NativeGuardianForceAbility extra in result.Values.Where(entry => !active.Contains(entry.Ability)))
        {
            int position = display.FindIndex(entry => entry.Ability > extra.Ability);
            display.Insert(position < 0 ? display.Count : position, extra);
        }
        if (GetGuardianDefinition(id) is { PassiveAbility: > 0 } guardian)
        {
            display.Add(new(guardian.PassiveAbility, true, -1, 0, 0));
        }
        return display;
    }

    private IEnumerable<int> GuardianForceLearnedAbilities(int id, NativeGuardianForceVital gf, IReadOnlyDictionary<int, GuardianForceAbilityProgress>? ledger, IReadOnlySet<int>? active)
    {
        for (int ability = 1; ability < MenuDefinitions.AbilityCount; ability++)
        {
            if (!MenuDefinitions.IsAvailableAbility(ability) && !IsInheritedInitialAbility(id, ability))
            {
                continue;
            }
            bool learned = ledger is null ? gf.LearnedBank.Has(ability) : ledger.TryGetValue(ability, out GuardianForceAbilityProgress? progress) && progress.Learned && !progress.Forgotten && (active!.Contains(ability) || progress.ItemTaught);
            if (learned)
            {
                yield return ability;
            }
        }
    }

    private int SelectNativeGuardianForceLearningIndex(int id, GuardianForceAbilityTemplate template, int level, IReadOnlyDictionary<int, NativeGuardianForceAbility> abilities)
    {
        ImmutableArray<NativeGuardianForceLearningRule> rules = MenuDefinitions.ResolveLearning(id);
        for (int pass = 0; pass < 2; pass++)
        {
            for (int index = 0; index < rules.Length; index++)
            {
                if ((template.NativeLearningSlots & (1u << index)) == 0 || (GuardianForces[id].ForgottenAbilities & (1u << index)) != 0)
                {
                    continue;
                }
                NativeGuardianForceLearningRule rule = rules[index];
                bool eligible;
                if (pass == 0)
                {
                    eligible = rule.Requirement <= 100 && level >= rule.Requirement;
                }
                else
                {
                    eligible = rule.Requirement is >= 101 and <= 121 && abilities.TryGetValue(rules[rule.Requirement - 101].Ability, out NativeGuardianForceAbility? prerequisite) && prerequisite.Learned && (rule.Exclusion == 255 || !abilities.TryGetValue(rules[rule.Exclusion].Ability, out NativeGuardianForceAbility? excluded) || !excluded.Learned);
                }
                if (eligible)
                {
                    return index;
                }
            }
        }
        return -1;
    }

    public NativeCharacterVitals SelectGuardianForceLearning(int id, int ability)
    {
        Validate();
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)id, (uint)GuardianForces.Length);
        if ((GuardianForces[id].Flags & 1) == 0 || !GuardianForceAbilities(id).Any(entry => entry.Ability == ability && !entry.Learned))
        {
            throw new InvalidOperationException("Only an acquired GF's available unlearned ability can be selected.");
        }
        NativeGuardianForceVital[] next = GuardianForces.ToArray();
        NativeGuardianForceVital gf = next[id];
        next[id] = gf with { Learning = checked((byte)ability), LastProjection = gf.LastProjection is null ? null : gf.LastProjection with { Learning = checked((byte)ability) } };
        return this with { GuardianForces = next };
    }

    /// <summary>497010 saturates the active target's progress byte;4A6680 learns it and selects the first available kernel learning entry.</summary>
    public NativeCharacterVitals AwardGuardianForceAbilityPoints(int id, ushort points)
    {
        Validate();
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)id, (uint)GuardianForces.Length);
        if (points == 0 || (GuardianForces[id].Flags & 1) == 0)
        {
            return this;
        }
        NativeCharacterVitals result = ApplyGuardianForceTemplates(ResolveGuardianForceTemplates());
        NativeGuardianForceVital gf = result.GuardianForces[id];
        NativeGuardianForceAbility? target = result.GuardianForceAbilities(id).FirstOrDefault(entry => entry.Ability == gf.Learning && !entry.Learned);
        if ((gf.Flags & 1) == 0 || points == 0 || target is null || gf.Learning == 0)
        {
            return result;
        }
        GuardianForceAbilityProgress[] ledger = gf.Progression!.Abilities.ToArray();
        int index = Array.FindIndex(ledger, entry => entry.Ability == target.Ability);
        int earned = Math.Min(255, ledger[index].EarnedPoints + points);
        ledger[index] = ledger[index] with { EarnedPoints = earned, Learned = earned >= target.RequiredPoints };
        result.GuardianForces[id] = gf with
        {
            AlertDisabled = gf.AlertDisabled && (target.Ability != 78 || !ledger[index].Learned),
            RareItemDisabled = gf.RareItemDisabled && (target.Ability != 82 || !ledger[index].Learned),
            MoveFindDisabled = gf.MoveFindDisabled && (target.Ability != 79 || !ledger[index].Learned),
            EncHalfDisabled = gf.EncHalfDisabled && (target.Ability != 80 || !ledger[index].Learned),
            EncNoneDisabled = gf.EncNoneDisabled && (target.Ability != 81 || !ledger[index].Learned),
            Progression = gf.Progression with { Abilities = ledger.ToImmutableArray() }
        };
        result.GuardianForces[id] = result.SynchronizeGuardianForce(id);
        return result.RebuildParty();
    }

    public IReadOnlySet<int> JunctionLearnedAbilities(int row)
    {
        Validate();
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)row, (uint)Records.Length);
        ImmutableArray<ImmutableArray<GuardianForceAbilityTemplate>> templates = default;
        return ReadJunctionLearnedAbilities(row, ref templates);
    }

    private IReadOnlySet<int> ReadJunctionLearnedAbilities(int row, ref ImmutableArray<ImmutableArray<GuardianForceAbilityTemplate>> templates)
    {
        HashSet<int> learned = [];
        foreach (int id in Records[row].Junction.GuardianForceAssignments)
        {
            NativeGuardianForceVital gf = GuardianForces[id];
            Dictionary<int, GuardianForceAbilityProgress>? ledger = gf.Progression?.Abilities.ToDictionary(entry => entry.Ability);
            HashSet<int>? active = null;
            if (ledger is not null)
            {
                if (templates.IsDefault)
                {
                    templates = ResolveGuardianForceTemplates();
                }
                active = templates[id].Select(entry => entry.Ability).ToHashSet();
            }
            learned.UnionWith(GuardianForceLearnedAbilities(id, gf, ledger, active));
        }
        return learned;
    }

    public int JunctionAbilitySlots(int row)
        => JunctionAbilitySlots(JunctionLearnedAbilities(row));

    private int JunctionAbilitySlots(IReadOnlySet<int> learned)
    {
        uint flags = LearnedJunctionFlags(learned);
        return (flags & (1u << 18)) != 0 ? 4 : (flags & (1u << 17)) != 0 ? 3 : 2;
    }

    public bool JunctionMagicSlotAvailable(int row, int slot)
    {
        return JunctionMagicSlotAvailable(JunctionLearnedAbilities(row), slot);
    }

    /// <summary>Temporary defense limits affect projection while preserving native slot ownership and assignments.</summary>
    public bool IsJunctionSlotEffective(int row, int slot)
    {
        return JunctionMagicSlotAvailable(row, slot) && (Definitions.FindStatPolicy(Records[row].CharacterId)?.AllowsJunctionSlot(slot) ?? true);
    }

    private bool JunctionMagicSlotAvailable(IReadOnlySet<int> learned, int slot)
    {
        uint flags = LearnedJunctionFlags(learned);
        bool Has(int bit) => (flags & (1u << bit)) != 0;
        return slot switch
        {
            >= 0 and < 11 => Has(slot),
            >= 11 and < 15 => slot - 11 < (Has(14) ? 4 : Has(13) ? 2 : Has(11) ? 1 : 0),
            >= 15 and < 19 => slot - 15 < (Has(16) ? 4 : Has(15) ? 2 : Has(12) ? 1 : 0),
            _ => false
        };
    }

    private uint LearnedJunctionFlags(IReadOnlySet<int> learned)
    {
        uint flags = 0;
        foreach (int ability in learned)
        {
            flags |= MenuDefinitions.JunctionFlagsForAbility(ability);
        }
        return flags;
    }

    public NativeCharacterVitals SetJunctionAbility(int row, int slot, int ability, bool command)
    {
        IReadOnlySet<int> learned = JunctionLearnedAbilities(row);
        int count = command ? 3 : JunctionAbilitySlots(row);
        if ((uint)slot >= count || ability != 0 && (!learned.Contains(ability) || (command ? !MenuDefinitions.IsEquippableCommand(ability) : !MenuDefinitions.IsEquippablePassive(ability))))
        {
            throw new InvalidOperationException("Junction choice requires an unlocked slot and a learned ability from an assigned GF.");
        }
        NativeCharacterVital[] records = Records.ToArray();
        NativeCharacterJunction junction = records[row].Junction;
        uint packed = command ? junction.Commands : junction.Abilities;
        for (int index = 0; index < 4; index++)
        {
            int previous = (byte)(packed >> (8 * index));
            if (ability != 0 && (previous == ability || command && MenuDefinitions.MutuallyExclusiveCommands(ability, previous)))
            {
                packed &= ~(255u << (8 * index));
            }
        }
        packed = (packed & ~(255u << (8 * slot))) | ((uint)ability << (8 * slot));
        junction = command ? junction with { Commands = packed } : junction with { Abilities = packed };
        records[row] = records[row] with { Junction = junction };
        records[row] = records[row] with { HitPoints = ClampHitPoints(records[row].HitPoints, MagicMaximumHitPoints(records[row])) };
        return this with { Records = records };
    }

    public NativeCharacterVitals SetJunctionMagic(int row, int slot, int spell, bool reassign = false)
    {
        Validate();
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)row, (uint)Records.Length);
        if ((uint)slot >= 19 || (uint)spell >= Definitions.MagicHitPoints.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(slot), "Magic junction requires one of the nineteen native slots and an actual kernel spell.");
        }
        if (spell != 0 && Definitions.FindStatPolicy(Records[row].CharacterId) is { } policy && !policy.AllowsJunctionSlot(slot))
        {
            throw new InvalidOperationException("The selected defense slot is unavailable with the current equipment.");
        }
        if (!JunctionMagicSlotAvailable(row, slot) || spell != 0 && GetMagicCount(row, spell) == 0)
        {
            throw new InvalidOperationException("Magic junction requires its learned GF slot ability and a stocked spell.");
        }
        NativeCharacterVitals result = MagicJunctionPolicy.Assign(this, row, slot, spell, reassign);
        return result.RebuildMenuRow(row);
    }

    public NativeCharacterVitals ReassignGuardianForceJunction(int row, int id, int expectedOwner)
    {
        Validate();
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)row, (uint)Records.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)id, (uint)GuardianForces.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)expectedOwner, (uint)Records.Length);
        uint mask = 1u << id;
        if (row == expectedOwner || (Records[expectedOwner].Junction.GuardianForces & mask) == 0 || Records.Where((record, index) => index != expectedOwner).Any(record => (record.Junction.GuardianForces & mask) != 0))
        {
            throw new InvalidOperationException("GF reassignment requires the confirmed current owner and a different destination character.");
        }
        return ToggleGuardianForceJunction(expectedOwner, id).ToggleGuardianForceJunction(row, id);
    }

    public NativeCharacterVitals ToggleGuardianForceJunction(int row, int id)
    {
        Validate();
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)row, (uint)Records.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)id, (uint)GuardianForces.Length);
        if (!CanAssignGuardian(row, id))
        {
            throw new InvalidOperationException("The selected GF is unavailable to this character.");
        }
        uint mask = 1u << id;
        bool remove = (Records[row].Junction.GuardianForces & mask) != 0;
        if (Records.Where((record, index) => index != row).Any(record => (record.Junction.GuardianForces & mask) != 0))
        {
            throw new InvalidOperationException("Remove this GF from its current character before junctioning it to another character.");
        }
        NativeCharacterVital[] records = Records.ToArray();
        records[row] = records[row] with { Junction = records[row].Junction with { GuardianForces = remove ? records[row].Junction.GuardianForces & ~mask : records[row].Junction.GuardianForces | mask } };
        NativeCharacterVitals result = this with { Records = records };
        IReadOnlySet<int> learned = result.JunctionLearnedAbilities(row);
        NativeCharacterJunction junction = records[row].Junction;
        uint commands = junction.Commands;
        uint abilities = junction.Abilities;
        for (int slot = 0; slot < 4; slot++)
        {
            if (!learned.Contains((byte)(commands >> (8 * slot))))
            {
                commands &= ~(255u << (8 * slot));
            }
            if (slot >= result.JunctionAbilitySlots(row) || !learned.Contains((byte)(abilities >> (8 * slot))))
            {
                abilities &= ~(255u << (8 * slot));
            }
        }
        // Magic junction removal depends on the same learned GF junction abilities.
        // Retaining inaccessible assignments would leave a saved bonus after its GF was removed.
        byte[] magic = junction.MagicJunctions.ToArray();
        for (int slot = 0; slot < 19; slot++)
        {
            if (!result.JunctionMagicSlotAvailable(row, slot))
            {
                magic[slot] = 0;
            }
        }
        if (remove && junction.GuardianForces == 0)
        {
            Array.Clear(magic);
        }
        records[row] = records[row] with { Junction = junction with { Commands = commands, Abilities = abilities, MagicJunctions = magic } };
        records[row] = records[row] with { HitPoints = ClampHitPoints(records[row].HitPoints, MagicMaximumHitPoints(records[row])) };
        return result.RebuildParty();
    }
}
