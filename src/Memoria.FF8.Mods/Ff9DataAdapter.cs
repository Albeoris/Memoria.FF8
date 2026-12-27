using System.Globalization;
using System.Text;
using Memoria.FF9.Resources;

namespace Memoria.FF8.Mods;

/// <summary>Reads the semicolon tables at the package boundary. Only typed edits reach the resource provider.</summary>
internal static class Ff9DataAdapter
{
    private static readonly string[] Presets = ["Zidane", "Vivi", "Garnet", "Steiner", "Freya", "Quina", "Eiko", "Amarant", "Cinna1", "Cinna2", "Marcus1", "Marcus2", "Blank1", "Blank2", "Beatrix1", "Beatrix2", "StageZidane", "StageCinna", "StageMarcus", "StageBlank"];
    internal const string Root = "StreamingAssets/Data/";
    private const string Abilities = "characters/abilities/";

    public static bool Apply(PartyChanges party, ModFile file)
    {
        int root = file.RelativePath.LastIndexOf(Root, StringComparison.OrdinalIgnoreCase);
        if (root < 0 || !file.RelativePath.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        string name = file.RelativePath[(root + Root.Length)..^4].ToLowerInvariant();
        List<PartyAbility> skills = [];
        int? skillPreset = null;
        int level = 0;
        string[] lines = Encoding.UTF8.GetString(file.ReadBytes()).TrimStart('\uFEFF').Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool Option(string value) => lines.Contains("#! " + value, StringComparer.OrdinalIgnoreCase);
        bool hasShopList = Option("UseShopList");
        bool includePrice = Option("IncludeSellingPrice");
        bool fullItem = Option("IncludeId") && Option("IncludeAuxiliaryIds");
        bool icons = Option("AppendMode: GraphicsId; ColorId");
        foreach (string line in lines)
        {
            if (line.StartsWith('#'))
            {
                continue;
            }
            string[] cells = line.Split('#', 2)[0].TrimEnd(';', ' ', '\t').Split(';', StringSplitOptions.TrimEntries);
            if (cells.Length == 1 && cells[0].Length == 0)
            {
                continue;
            }
            string Cell(int index)
            {
                if (index >= cells.Length)
                {
                    throw new InvalidDataException($"Missing column {index + 1} in {file.RelativePath}.");
                }
                return cells[index];
            }
            int Value(int index) => Parse(Cell(index));
            byte Byte(int index)
            {
                int value = Value(index);
                return (uint)value <= byte.MaxValue ? (byte)value : throw new NotSupportedException($"{file.RelativePath}: column {index + 1} contains {value}, outside the original byte range.");
            }
            int[] Values(int index) => index < cells.Length ? cells[index].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(Parse).ToArray() : [];
            switch (name)
            {
                case "characters/leveling":
                    int experience = Value(0);
                    if (experience < 0 || (uint)Value(1) > ushort.MaxValue || (uint)Value(2) > ushort.MaxValue)
                    {
                        throw new InvalidDataException($"Invalid growth record at level {level + 1}.");
                    }
                    party.Growth[level++] = new(experience, new PartyLevel(Value(1), Value(2)));
                    break;
                case "characters/basestats":
                    party.BaseStats[Value(1)] = new(Byte(2), Byte(3), Byte(4), Byte(5), Byte(6));
                    break;
                case Abilities + "abilitygems":
                    party.SupportCosts[Value(1)] = Byte(2);
                    break;
                case "battle/actions":
                    int id = Value(1);
                    uint targeting = PartyCatalog.Targeting(Value(3), Value(4), Value(2), Value(8), 0, Value(5), Value(7), Value(6));
                    party.Abilities[id] = new(targeting, Byte(10), Byte(11), Byte(12), Byte(13), Byte(14), Byte(15), Byte(16), Byte(17), Value(9), 0);
                    break;
                case "battle/statussets":
                    party.AddedStatuses[Value(1)] = unchecked((uint)Value(2));
                    break;
                case "items/items" when icons:
                    party.Icons[Value(0)] = (Value(1), Value(2));
                    break;
                case "items/items" when fullItem:
                    int item = Value(0);
                    int start = includePrice ? 6 : 5;
                    if (cells.Length != start + 26)
                    {
                        throw new NotSupportedException($"Unsupported item record {item}.");
                    }
                    int Mask(int offset, int width)
                    {
                        int mask = 0;
                        for (int i = 0; i < width; i++)
                        {
                            int flag = Value(offset + i);
                            if (flag is not (0 or 1))
                            {
                                throw new InvalidDataException($"Invalid item mask bit {flag}.");
                            }
                            mask = (mask << 1) | flag;
                        }
                        return mask;
                    }
                    int[] granted = cells[start + 4].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Ability).ToArray();
                    party.Items[item] = new ItemData(0, 0, Value(4), Mask(start + 14, 12), Value(start), Value(start + 1), Value(start + 2), Value(start + 3), granted, Mask(start + 5, 8), Value(start + 13))
                    {
                        SellingPrice = includePrice ? Value(5) : null
                    };
                    party.Icons.Remove(item);
                    break;
                case "items/shopitems":
                    party.ShopItems[Value(1)] = Values(2).TakeWhile(value => value != 255).ToArray();
                    break;
                case "items/synthesis" when hasShopList:
                    party.Recipes[Value(1)] = new(Values(2), Value(3), Byte(4), Values(5).Where(value => value != 255).ToArray());
                    break;
                case "items/armors":
                    party.Armor[Value(1)] = new(Byte(2), Byte(3), Byte(4), Byte(5));
                    break;
                case "items/weapons":
                    party.Weapons[Value(1)] = new(Byte(2), Byte(3), Cell(4), Byte(5), Byte(6), Byte(7), Byte(8), [Value(9), Value(10)]);
                    break;
                default:
                    if (!name.StartsWith(Abilities, StringComparison.Ordinal))
                    {
                        return false;
                    }
                    int preset = Array.FindIndex(Presets, key => key.Equals(name[Abilities.Length..], StringComparison.OrdinalIgnoreCase));
                    if (preset < 0 && !int.TryParse(name.AsSpan(Abilities.Length), out preset))
                    {
                        return false;
                    }
                    skills.Add(new(Ability(cells[0]), Byte(1)));
                    skillPreset = preset;
                    break;
            }
        }
        if (skillPreset is int selected)
        {
            party.Learnable[selected] = skills.ToArray();
        }
        return true;
    }

    private static int Ability(string text)
    {
        bool support = text.StartsWith("SA:", StringComparison.OrdinalIgnoreCase);
        bool action = text.StartsWith("AA:", StringComparison.OrdinalIgnoreCase);
        int id = Parse(support || action ? text[3..] : text);
        if (id < 0 || id >= (support ? 64 : action ? 192 : 256))
        {
            throw new NotSupportedException($"Unsupported ability {text}.");
        }
        return support ? 192 + id : id;
    }

    private static int Parse(string cell)
    {
        int begin = cell.LastIndexOf('(');
        string text = begin >= 0 && cell.EndsWith(')') ? cell[(begin + 1)..^1] : cell;
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result))
        {
            return result;
        }
        if (uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint mask))
        {
            return unchecked((int)mask);
        }
        throw new InvalidDataException($"Invalid FFIX numeric field '{cell}'.");
    }
}
