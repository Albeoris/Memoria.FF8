using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public readonly record struct PartyLearning(int Ability, int Points, int Required)
{
    public bool Mastered => Required > 0 && Points >= Required;
}

public sealed class PartyMember
{
    internal static ReadOnlySpan<int> EquipmentTypes => [128, 32, 64, 16, 8];
    public int Slot { get; set; }
    public int CharacterId { get; set; }
    public int MenuType { get; set; }
    public int SerialId { get; set; }
    public int Category { get; set; }
    public bool Available { get; set; }
    public int Row { get; set; }
    public byte VictoryPose { get; set; } = 1;
    public int Level { get; set; } = 1;
    public int Experience { get; set; }
    public int Hp { get; set; }
    public int Mp { get; set; }
    public int MaxHp { get; set; }
    public int MaxMp { get; set; }
    public int Capacity { get; set; }
    public int MaxCapacity { get; set; }
    public int Status { get; set; }
    public int Trance { get; set; }
    public int Dexterity { get; set; }
    public int Strength { get; set; }
    public int Magic { get; set; }
    public int Spirit { get; set; }
    public int Attack { get; set; }
    public int Defense { get; set; }
    public int Evasion { get; set; }
    public int MagicDefense { get; set; }
    public int MagicEvasion { get; set; }
    public int[] Equipment { get; set; } = [];
    public int[] Commands { get; set; } = [];
    public int[] Abilities { get; set; } = [];
    public int[] AbilityPoints { get; set; } = [];
    public ulong EquippedSupport { get; set; }
    public int BaseCharacterId { get; set; }
    public ushort DexterityGrowth { get; set; }
    public ushort StrengthGrowth { get; set; }
    public ushort MagicGrowth { get; set; }
    public ushort SpiritGrowth { get; set; }
    public ushort CapacityGrowth { get; set; }

    public bool UsesAbilityPoints => (Category & 16) == 0 && MenuType < 8;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsGuest { get; private set; }

    // Event identities, model mounts and formation positions stay with the host.
    internal void UseRole(PartyMember story)
    {
        IsGuest = true;
        Slot = story.Slot;
        CharacterId = story.CharacterId;
        SerialId = story.SerialId;
        MenuType = story.MenuType;
        Category = story.Category;
        VictoryPose = story.VictoryPose;
        Row = story.Row;
        Available = story.Available;
    }

    public PartyLearning? Learning(PartyCatalog catalog, int ability)
    {
        int index = AbilityIndex(catalog, ability);
        if (index < 0)
        {
            return null;
        }
        int required = UsesAbilityPoints ? catalog.Learnable[MenuType][index].MaxAp : 0;
        int points = Math.Min(required, AbilityPoints.ElementAtOrDefault(index));
        return new PartyLearning(ability, points, required);
    }

    internal int AbilityIndex(PartyCatalog catalog, int ability)
    {
        if (ability == 0 || (uint)MenuType >= catalog.Learnable.Length)
        {
            return -1;
        }
        PartyAbility[] skills = catalog.Learnable[MenuType];
        for (int i = 0; i < skills.Length; i++)
        {
            if (skills[i].Id == ability)
            {
                return i;
            }
        }
        return -1;
    }

    public bool HasSupport(SupportAbility ability)
    {
        return (uint)ability < 64 && (EquippedSupport & (1UL << (int)ability)) != 0;
    }

    public bool ToggleSupport(PartyCatalog catalog, SupportAbility ability)
    {
        int index = (int)ability;
        if ((uint)index >= catalog.Support.Length || !Abilities.Contains(catalog.Abilities.Length + index))
        {
            return false;
        }
        int cost = catalog.Support[index].Cost;
        if (!HasSupport(ability) && cost > Capacity)
        {
            return false;
        }
        EquippedSupport ^= 1UL << index;
        Capacity += HasSupport(ability) ? -cost : cost;
        UpdateLimits(catalog, false);
        return true;
    }

    private (ulong Equipped, int Free) ResolveSupport(PartyCatalog catalog)
    {
        int free = MaxCapacity;
        ulong accepted = 0;
        ulong pending = EquippedSupport;
        while (pending != 0)
        {
            int index = System.Numerics.BitOperations.TrailingZeroCount(pending);
            int cost = catalog.Support[index].Cost;
            if (cost <= free && Abilities.Contains(catalog.Abilities.Length + index))
            {
                accepted |= 1UL << index;
                free -= cost;
            }
            pending &= pending - 1;
        }
        return (accepted, free);
    }

    internal void Validate(PartyCatalog catalog)
    {
        if ((uint)MenuType >= catalog.CharacterIds.Length || CharacterId != catalog.CharacterIds[MenuType] || SerialId is < 0 or > 18 || Category is < 0 or > 255 || Row is < 0 or > 1)
        {
            throw new InvalidDataException($"Invalid character identity or row for party member {Slot}.");
        }
        if (Level < 1 || Level > catalog.Levels.Length || Experience < 0 || Status is < 0 or > 255 || Trance is < 0 or > 255)
        {
            throw new InvalidDataException($"Invalid level, experience or status for party member {Slot}.");
        }
        if (MaxHp is < 1 or > 9999 || (uint)Hp > MaxHp || MaxMp is < 0 or > 999 || (uint)Mp > MaxMp || MaxCapacity is < 0 or > 99 || (uint)Capacity > MaxCapacity)
        {
            throw new InvalidDataException($"Invalid health, magic or capacity for party member {Slot}.");
        }
        if ((uint)Dexterity > catalog.StatLimits[0] || (uint)Strength > catalog.StatLimits[1] || (uint)Magic > catalog.StatLimits[2] || (uint)Spirit > catalog.StatLimits[3])
        {
            throw new InvalidDataException($"Invalid base stats for party member {Slot}.");
        }
        if (Attack is < 0 or > 999 || Defense is < 0 or > 999 || Evasion is < 0 or > 999 || MagicDefense is < 0 or > 999 || MagicEvasion is < 0 or > 999)
        {
            throw new InvalidDataException($"Invalid equipment stats for party member {Slot}.");
        }
        ReadOnlySpan<int> parts = EquipmentTypes;
        if (Equipment is null || Equipment.Length != parts.Length)
        {
            throw new InvalidDataException($"Invalid equipment slot count for party member {Slot}.");
        }
        for (int i = 0; i < Equipment.Length; i++)
        {
            int id = Equipment[i];
            if (id != 255 && ((uint)id >= catalog.Items.Length || (catalog.Items[id].Type & parts[i]) == 0 || i == 0 && id >= catalog.Weapons.Length))
            {
                throw new InvalidDataException($"Invalid item {id} in equipment slot {i} for party member {Slot}.");
            }
        }
        if (Commands is not { Length: 4 } || Commands.Any(id => (uint)id >= catalog.Commands.Length) || Abilities is null || Abilities.Any(id => id <= 0 || id >= catalog.Abilities.Length + catalog.Support.Length))
        {
            throw new InvalidDataException($"Invalid command or ability for party member {Slot}.");
        }
        int abilityCount = catalog.Learnable[catalog.Profiles[Slot].MenuType].Length;
        if (AbilityPoints is null || AbilityPoints.Length != 0 && (AbilityPoints.Length != abilityCount || AbilityPoints.Any(ap => (uint)ap > byte.MaxValue) || (uint)BaseCharacterId >= catalog.BaseStats.Length))
        {
            throw new InvalidDataException($"Invalid ability progress or base character for party member {Slot}.");
        }
        if (EquippedSupport != 0 && ResolveSupport(catalog) != (EquippedSupport, Capacity))
        {
            throw new InvalidDataException($"Invalid equipped support abilities for party member {Slot}.");
        }
    }

    internal void LevelUp(PartyCatalog catalog, int scenario)
    {
        // The level rebuild starts with zero free stones and restores the allocation afterwards.
        // These increments are in units of 1/32, in addition to the equipped bonuses.
        StrengthGrowth += 3;
        MagicGrowth += 3;
        SpiritGrowth++;
        CapacityGrowth += 5;

        foreach (int id in Equipment)
        {
            if (id == byte.MaxValue)
            {
                continue;
            }

            ItemBonus bonus = catalog.Bonuses[catalog.Items[id].Bonus];
            DexterityGrowth += (ushort)bonus.Dexterity;
            StrengthGrowth += (ushort)bonus.Strength;
            MagicGrowth += (ushort)bonus.Magic;
            SpiritGrowth += (ushort)bonus.Spirit;
        }

        Level++;
        Update(catalog, initialize: false, rebuild: true, scenario);
    }

    public PartyMember PreviewEquipment(PartyCatalog catalog, int slot, int item, int scenario)
    {
        PartyMember preview = (PartyMember)MemberwiseClone();
        preview.Equipment = [..Equipment];
        preview.Equipment[slot] = item;
        preview.Update(catalog, initialize: false, rebuild: false, scenario);
        return preview;
    }

    internal void Update(PartyCatalog catalog, bool initialize, bool rebuild, int scenario)
    {
        CharacterId = catalog.CharacterIds[MenuType];
        if (rebuild)
        {
            BaseCharacterId = CharacterId;
        }
        PartyBaseStats stats = catalog.BaseStats[BaseCharacterId];
        Dexterity = stats.Dexterity + Level / 10 + DexterityGrowth / 32;
        Strength = BasePower(stats.Strength, StrengthGrowth);
        Magic = BasePower(stats.Magic, MagicGrowth);
        Spirit = stats.Spirit + Level * 3 / 20 + SpiritGrowth / 32;
        // A maximum of 99 stones survives scripted changes of level and party membership.
        if (rebuild && MaxCapacity != 99)
        {
            MaxCapacity = Math.Min(99, stats.Capacity + Level * 4 / 10 + CapacityGrowth / 32);
        }
        int weapon = Equipment[0];
        Attack = weapon == 255 ? 0 : catalog.Weapons[weapon].Power;
        Defense = 0;
        Evasion = 0;
        MagicDefense = 0;
        MagicEvasion = 0;
        HashSet<int> abilities = [];
        foreach (int id in Equipment)
        {
            if (id == 255)
            {
                continue;
            }
            int armor = id - catalog.Weapons.Length;
            if ((uint)armor < catalog.Armor.Length)
            {
                ItemArmor protection = catalog.Armor[armor];
                Defense += protection.Defense;
                Evasion += protection.Evasion;
                MagicDefense += protection.MagicDefense;
                MagicEvasion += protection.MagicEvasion;
            }
            ItemData item = catalog.Items[id];
            ItemBonus bonus = catalog.Bonuses[item.Bonus];
            Dexterity += bonus.Dexterity;
            Strength += bonus.Strength;
            Magic += bonus.Magic;
            Spirit += bonus.Spirit;
            abilities.UnionWith(item.Abilities);
        }
        Dexterity = Math.Min(Dexterity, catalog.StatLimits[0]);
        Strength = Math.Min(Strength, catalog.StatLimits[1]);
        Magic = Math.Min(Magic, catalog.StatLimits[2]);
        Spirit = Math.Min(Spirit, catalog.StatLimits[3]);
        Commands = [1, ..catalog.Menus[MenuType], 14];
        Abilities = MenuType < catalog.Learnable.Length
            ? catalog.Learnable[MenuType].Where((row, i) => row.Id != 0 && (abilities.Contains(row.Id) || row.MaxAp > 0 && AbilityPoints[i] >= row.MaxAp)).Select(row => row.Id).ToArray()
            : [];
        (EquippedSupport, Capacity) = ResolveSupport(catalog);
        UpdateLimits(catalog, initialize);
        int shape = catalog.Items[weapon].Shape;
        SerialId = catalog.SlotCharacters[Slot][(Category >> 4) & 1] switch
        {
            0 => shape == 1 ? 0 : 1,
            2 => (scenario >= catalog.Appearance.ShortHairScenario ? 5 : 3) + (shape == 7 ? 1 : 0),
            5 => 9,
            6 => shape == 7 ? 11 : 10,
            7 => 13,
            10 when scenario is >= 1500 and < 1600 => 17,
            _ => catalog.Profiles[Slot].SerialId
        };
    }

    private int BasePower(int value, int growth) => value + Level * 3 / 10 + growth / 32;

    private void UpdateLimits(PartyCatalog catalog, bool initialize)
    {
        PartyBaseStats stats = catalog.BaseStats[BaseCharacterId];
        PartyLevel growth = catalog.Levels[Level - 1];
        int strength = Math.Min(BasePower(stats.Strength, StrengthGrowth), catalog.StatLimits[1]);
        int magic = Math.Min(BasePower(stats.Magic, MagicGrowth), catalog.StatLimits[2]);
        MaxHp = Math.Min(9999, Increase(growth.HpFactor * strength / 50, SupportAbility.Hp10, SupportAbility.Hp20));
        MaxMp = Math.Min(999, Increase(growth.MpFactor * magic / 100, SupportAbility.Mp10, SupportAbility.Mp20));
        Hp = initialize ? MaxHp : Math.Min(Hp, MaxHp);
        Mp = initialize ? MaxMp : Math.Min(Mp, MaxMp);

        int Increase(int value, SupportAbility ten, SupportAbility twenty)
        {
            if (HasSupport(ten))
            {
                value += value / 10;
            }
            return HasSupport(twenty) ? value + value / 5 : value;
        }
    }
}
