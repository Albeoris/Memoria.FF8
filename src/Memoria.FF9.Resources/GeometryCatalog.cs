namespace Memoria.FF9.Resources;

public readonly record struct GeometryDimensions(int Height, int Radius, int NeckBone);

/// <summary>Maps logical script models and installed visual aliases to the Unity files shared by all scene types.</summary>
public sealed class GeometryCatalog
{
    private readonly Dictionary<string, int> ids = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyDictionary<string, string> aliases;
    private readonly IReadOnlyDictionary<string, string> files;
    private readonly Dictionary<int, GeometryDimensions> dimensions = [];
    private readonly Dictionary<int, int> fieldCharacters = [];

    internal GeometryCatalog(IReadOnlyDictionary<int, string> names, IReadOnlyDictionary<string, string> aliases, IReadOnlyDictionary<string, string> files, PartyTableReader reader)
    {
        Names = names;
        this.aliases = aliases;
        this.files = files;
        foreach ((int id, string name) in names)
        {
            // Different script IDs can name the same geometry. The database order chooses the file.
            ids.TryAdd(name, id);
            // WMAnimationBank binds its two on-foot models to Zidane and Dagger.
            if (name is "GEO_SUB_W0_001" or "GEO_SUB_W0_002")
            {
                fieldCharacters.Add(id, name == "GEO_SUB_W0_001" ? 0 : 2);
            }
            if (name.StartsWith("GEO_MAIN_F", StringComparison.OrdinalIgnoreCase) || name.StartsWith("GEO_SUB_F", StringComparison.OrdinalIgnoreCase))
            {
                // Costume variants change the number after F.
                int variant = name.LastIndexOf('_') - 1;
                if (char.IsAsciiDigit(name[variant]))
                {
                    string stem = name[4..variant] + "0" + name[(variant + 1)..];
                    int character = Array.FindIndex(PartyFields, field => field.Equals(stem, StringComparison.OrdinalIgnoreCase));
                    if (character >= 0)
                    {
                        fieldCharacters.Add(id, character);
                    }
                }
            }
        }

        reader.Open("FF9BattleDB", afterField: "add_status");
        int[][] rows = reader.Rows(null, () => reader.Values("Int32"), constructed: false);
        reader.Field(System.Reflection.Metadata.ILOpCode.Stsfld, "HeightRadiusData");
        foreach (int[] row in rows)
        {
            if (row.Length != 4)
            {
                throw new InvalidDataException("Invalid geometry dimension record.");
            }
            dimensions.TryAdd(row[0], new GeometryDimensions(row[1], row[2], row[3]));
        }
    }

    public IReadOnlyDictionary<int, string> Names { get; }

    // Measure the logical model before applying file aliases.
    public GeometryDimensions Dimensions(int geometry) => dimensions.GetValueOrDefault(geometry);

    public int LogicalId(string name)
    {
        return ids.TryGetValue(name, out int id) ? id : throw new InvalidDataException($"Missing geometry {name}.");
    }

    // Field geometry and animation names use these stems in FF9PlayerCharacter order.
    // Battle serials instead select numeric banks, sometimes sharing the field model file.
    private static readonly string[] PartyFields =
    [
        "MAIN_F0_ZDN", "MAIN_F0_VIV", "MAIN_F0_GRN", "MAIN_F0_STN", "MAIN_F0_FRJ", "MAIN_F0_KUI",
        "MAIN_F0_EIK", "MAIN_F0_SLM", "SUB_F0_CNA", "SUB_F0_MRC", "SUB_F0_BLN", "SUB_F0_BTX"
    ];

    public bool TryPartyField(int character, out int geometry, out string stem, int? battleGeometry = null, IEnumerable<int>? visibleModels = null)
    {
        if ((uint)character >= PartyFields.Length)
        {
            geometry = -1;
            stem = string.Empty;
            return false;
        }
        stem = PartyFields[character];
        if (visibleModels is not null)
        {
            foreach (int candidate in visibleModels)
            {
                if (fieldCharacters.TryGetValue(candidate, out int actor) && actor == character && !Names[candidate].StartsWith("GEO_SUB_W", StringComparison.OrdinalIgnoreCase))
                {
                    geometry = candidate;
                    return true;
                }
            }
        }
        if (battleGeometry is int equipped)
        {
            int costume = Resolve(equipped);
            if (fieldCharacters.TryGetValue(costume, out int owner) && owner == character)
            {
                geometry = costume;
                return true;
            }
        }
        return ids.TryGetValue("GEO_" + stem, out geometry);
    }

    public int FieldPartySlot(int geometry, PartyCatalog party)
    {
        if (fieldCharacters.TryGetValue(geometry, out int character))
        {
            // Some slots have different playable identities before and after the roster change.
            for (int slot = 0; slot < party.SlotCharacters.Length; slot++)
            {
                if (party.SlotCharacters[slot].Contains(character))
                {
                    return slot;
                }
            }
        }
        return -1;
    }

    public int Resolve(string name)
    {
        string alias = aliases.GetValueOrDefault(name, name);
        return LogicalId(files.GetValueOrDefault(alias, alias));
    }

    public int Resolve(int geometry)
    {
        return Names.TryGetValue(geometry, out string? name) ? Resolve(name) : throw new InvalidDataException($"Missing geometry {geometry}.");
    }
}
