using System.Reflection.PortableExecutable;
using Memoria.FF9.Formats;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed record PartyProfile(int Slot, int SerialId, int Row, int VictoryPose, int MenuType);
public readonly record struct NamingEntry(int Character, int Slot);
public sealed record PartyBaseStats(int Dexterity, int Strength, int Magic, int Spirit, int Capacity);
public sealed record PartyLevel(int HpFactor, int MpFactor);
public sealed record PartyAbility(int Id, int MaxAp);
public sealed record BattleStatusData(int Priority, int Interval, int Duration, uint Clear, uint Block);
public sealed record PartySupport(int Category, int Cost, int Name, int Help, int HelpSize);
public sealed record PartyCommand(int Type, int Count, int Ability, int[] Abilities);
public sealed record ItemData(int Name, int Help, int Price, int EquipMask, int Shape, int Color, int Level, int Bonus, int[] Abilities, int Type, int Sort)
{
    public int? SellingPrice { get; init; }
}
public sealed record ItemWeapon(int Category, int AddedStatus, string? Model, int Program, int Power, int Element, int Rate, int[] Offset);
public sealed record ItemArmor(int Defense, int Evasion, int MagicDefense, int MagicEvasion);
public sealed record ItemBonus(int Dexterity, int Strength, int Magic, int Spirit, BattleElementDefense Elements, int ElementBoost);
public sealed record ItemEffect(uint Command, int Program, int Power, int Element, int Rate, uint Status);
public sealed record ShopRecipe(int Price, int[] Ingredients, int Product, int Shops);

/// <summary>Party, equipment and ability data for the selected PC player.</summary>
public sealed class PartyCatalog
{
    public PartyProfile[] Profiles { get; }
    public int[] CharacterIds { get; }
    public NamingEntry[] NamingEntries { get; }
    public int[] Categories { get; }
    public int[][] SlotCharacters { get; }
    public int[] StatLimits { get; }
    public int[][] DefaultEquipment { get; }
    public PartyBaseStats[] BaseStats { get; }
    public PartyLevel[] Levels { get; }
    public int[] Experience { get; }
    public bool[] Available { get; }
    public int[] InitialSlots { get; }
    public int InitialGil { get; }
    public IReadOnlyDictionary<int, int> InitialInventory { get; }
    public ItemData[] Items { get; }
    public ItemEffect[] ItemEffects { get; }
    public ItemWeapon[] Weapons { get; }
    public ItemArmor[] Armor { get; }
    public ItemBonus[] Bonuses { get; }
    public PartyAbility[][] Learnable { get; }
    public PartySupport[] Support { get; }
    public BattleAttack[] Abilities { get; }
    public uint[] AddedStatuses { get; }
    public BattleStatusData[] Statuses { get; }
    public PartyCommand[] Commands { get; }
    public int[][] Menus { get; }
    public int[][] TranceMenus { get; }
    public int[][] Shops { get; }
    public ShopRecipe[] Recipes { get; }
    public CharacterAppearance Appearance { get; }

    public static PartyCatalog Read(Stream stream)
    {
        using PEReader pe = new(stream, PEStreamOptions.LeaveOpen);
        return new PartyCatalog(new PartyTableReader(pe));
    }

    private PartyCatalog(PartyTableReader reader)
    {
        Appearance = reader.ReadCharacterAppearance();
        reader.Open("ff9play", "FF9Play_New");
        reader.Method(Call, "get_Common");
        reader.Field(Ldfld, "FF9");
        reader.Expect(Stloc_0, Ldloc_0);
        reader.Field(Ldfld, "player");
        reader.Expect(Ldarg_0, Ldelem_ref, Stloc_1);
        Profiles = reader.Rows("PLAYER_INFO", () =>
        {
            int slot = reader.Number();
            int serial = reader.Number();
            int row = reader.Number();
            int victory = reader.Number();
            reader.Expect(Ldc_i4_0);
            return new PartyProfile(slot, serial, row, victory, reader.Number());
        });
        CharacterIds = reader.CharacterIds();
        NamingEntries = reader.NamingEntries(Profiles.Length);
        reader.Open("ff9play", "FF9Play_GetCategory");
        Categories = reader.Values();
        reader.Open("ff9play", "FF9Play_GetCharID2");
        SlotCharacters = reader.Rows(null, () => reader.Values());
        reader.Open("ff9play", "FF9Play_GetSkill");
        reader.Values();
        reader.Expect(Stloc_s);
        reader.ExpectLocal(5);
        StatLimits = reader.Values();
        reader.Open("ff9play", "FF9Play_SetDefEquips");
        DefaultEquipment = reader.Rows(null, () => reader.Values());
        Available = new bool[Profiles.Length];
        InitialSlots = [-1, -1, -1, -1];
        reader.PartySetup(Available, InitialSlots, out int gil);
        InitialGil = gil;

        reader.Open("ff9level");
        BaseStats = reader.Rows("FF9LEVEL_BASE", () => new PartyBaseStats(reader.Number(), reader.Number(), reader.Number(), reader.Number(), reader.Number()));
        reader.Field(Stsfld, "_FF9Level_Base");
        Levels = reader.Rows("FF9LEVEL_HPMP", () => new PartyLevel(reader.Number(), reader.Number()));
        reader.Field(Stsfld, "_FF9Level_HpMp");
        Experience = reader.Values("UInt64");
        reader.Field(Stsfld, "_FF9Level_Exp");

        reader.Open("ff9item", "FF9Item_Init");
        (int Id, int Count)[] items = reader.Rows("FF9ITEM", () => (reader.Number(), reader.Number()));
        if (items.Length == 0 || items[^1].Id != 255 || items[..^1].Any(item => item.Id is < 0 or >= 255 || item.Count is < 1 or > 99))
        {
            throw new InvalidDataException("Invalid starting item list.");
        }
        InitialInventory = items[..^1].ToDictionary(item => item.Id, item => item.Count);
        reader.Open("ff9item");
        Items = reader.Rows("FF9ITEM_DATA", () =>
        {
            ItemData item = new(reader.Number(), reader.Number(), reader.Number(), reader.Number(), reader.Number(), reader.Number(), reader.Number(), reader.Number(), reader.Values(), reader.Number(), reader.Number());
            reader.Number(); // Padding
            return item;
        });
        reader.Field(Stsfld, "_FF9Item_Data");
        ItemEffects = reader.Rows("ITEM_DATA", () =>
        {
            uint command = ReadTargeting(reader);
            ItemEffect effect = new(command, reader.Number(), reader.Number(), reader.Number(), reader.Number(), 0);
            reader.Constructor("BTL_REF");
            return effect with { Status = (uint)reader.Number() };
        });
        reader.Field(Stsfld, "_FF9Item_Info");

        reader.Open("ff9weap");
        Weapons = reader.Rows("WEAPON", () =>
        {
            ItemWeapon weapon = new(reader.Number(), reader.Number(), reader.Text(), reader.Number(), reader.Number(), reader.Number(), reader.Number(), []);
            reader.Constructor("BTL_REF");
            return weapon with { Offset = reader.Values("Int16") };
        });
        reader.Field(Stsfld, "_FF9Weapon_Data");

        reader.Open("ff9armor");
        Armor = reader.Rows("DEF_PARAMS", () => new ItemArmor(reader.Number(), reader.Number(), reader.Number(), reader.Number()));
        reader.Field(Stsfld, "_FF9Armor_Data");
        reader.Open("ff9equip");
        Bonuses = reader.Rows("EQUIP_PRIVILEGE", () =>
        {
            int dexterity = reader.Number();
            int strength = reader.Number();
            int magic = reader.Number();
            int spirit = reader.Number();
            BattleElementDefense elements = new(Byte(reader), Byte(reader), Byte(reader), Byte(reader));
            reader.Constructor("DEF_ATTR");
            return new ItemBonus(dexterity, strength, magic, spirit, elements, reader.Number());
        });
        reader.Field(Stsfld, "_FF9EquipBonus_Data");

        reader.Open("ff9abil");
        Learnable = reader.Rows(null, () => reader.Rows("PA_DATA", () => new PartyAbility(reader.Number(), reader.Number())));
        reader.Field(Stsfld, "_FF9Abil_PaData");
        Support = reader.Rows("SA_DATA", () => new PartySupport(reader.Number(), reader.Number(), reader.Number(), reader.Number(), reader.Number()));
        reader.Field(Stsfld, "_FF9Abil_SaData");

        reader.Open("FF9BattleDB", afterField: "SceneData");
        Abilities = reader.Rows("AA_DATA", () =>
        {
            uint command = ReadTargeting(reader);
            byte program = Byte(reader);
            byte power = Byte(reader);
            byte element = Byte(reader);
            byte rate = Byte(reader);
            reader.Constructor("BTL_REF");
            return new BattleAttack(command, program, power, element, rate, Byte(reader), Byte(reader), Byte(reader), Byte(reader), reader.Number(), reader.Number());
        });
        reader.Field(Stsfld, "aa_data");

        Statuses = reader.Rows("STAT_DATA", () => new BattleStatusData(reader.Number(), reader.Number(), reader.Number(), unchecked((uint)reader.Number()), unchecked((uint)reader.Number())));
        reader.Field(Stsfld, "status_data");
        AddedStatuses = Array.ConvertAll(reader.Values("UInt32"), value => unchecked((uint)value));
        reader.Field(Stsfld, "add_status");

        reader.Open("ff9com");
        int tranceNone = reader.Number();
        reader.Field(Stsfld, "FF9COMMAND_TRANCE_NONE");
        reader.Open("rdata");
        Menus = reader.Menu(tranceNone);
        reader.Field(Stsfld, "_FF9BMenu_MenuNormal");
        TranceMenus = reader.Menu(tranceNone);
        reader.Field(Stsfld, "_FF9BMenu_MenuTrance");
        (int Type, int Count, int Ability)[] commands = reader.Rows("FF9COMMAND", () =>
        {
            reader.Number(); // Name
            reader.Number(); // Help
            reader.Number(); // Help size
            var command = (reader.Number(), reader.Number(), reader.Number());
            reader.Expect(Conv_i8);
            return command;
        });
        reader.Field(Stsfld, "_FF9FAbil_ComData");
        reader.Field(Ldsfld, "_FF9FAbil_ComData");
        reader.Field(Stsfld, "_FF9BMenu_ComData");
        int[] abilities = reader.Values("Int32");
        reader.Field(Stsfld, "_FF9BMenu_ComAbil");
        Commands = new PartyCommand[commands.Length];
        for (int i = 0; i < commands.Length; i++)
        {
            (int type, int count, int ability) = commands[i];
            // Only ability menus use a slice of the ability list. Item and throw counts describe inventory ranges.
            if (count < 0 || ability < 0 || type == 1 && ability > abilities.Length - count)
            {
                throw new InvalidDataException($"Invalid command ability range at {i}.");
            }
            Commands[i] = new PartyCommand(type, count, ability, type == 1 ? abilities.AsSpan(ability, count).ToArray() : []);
        }
        reader.Open("ff9buy");
        Shops = reader.Rows(null, () => reader.Values().TakeWhile(item => item != byte.MaxValue).ToArray());
        reader.Field(Stsfld, "_FF9Buy_Data");
        reader.Open("ff9mix", afterField: "FF9MIX_SRC_MAX");
        Recipes = reader.Rows("FF9MIX_DATA", () => new ShopRecipe(reader.Number(), reader.Values().Where(item => item != byte.MaxValue).ToArray(), reader.Number(), reader.Number()));
        reader.Field(Stsfld, "_FF9MIX_DATA");
    }

    private static byte Byte(PartyTableReader reader)
    {
        return checked((byte)reader.Number());
    }

    private static uint ReadTargeting(PartyTableReader reader)
    {
        uint value = Targeting(reader.Number(), reader.Number(), reader.Number(), reader.Number(), reader.Number(), reader.Number(), reader.Number(), reader.Number());
        reader.Constructor("CMD_INFO");
        return value;
    }

    public static uint Targeting(int cursor, int ally, int display, int visual, int sound, int dead, int camera, int defaultDead)
    {
        ReadOnlySpan<int> widths = [4, 1, 3, 9, 12, 1, 1, 1];
        ReadOnlySpan<int> fields = [cursor, ally, display, visual, sound, dead, camera, defaultDead];
        int index = 0;
        uint command = 0;
        int offset = 0;
        foreach (int width in widths)
        {
            uint value = (uint)fields[index++];
            if (value >= 1u << width)
            {
                throw new InvalidDataException("Ability command field exceeds its packed width.");
            }
            command |= value << offset;
            offset += width;
        }
        return command;
    }
}
