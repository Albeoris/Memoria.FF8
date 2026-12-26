namespace Memoria.FF9.Resources;

public readonly record struct GeometryDimensions(int Height, int Radius, int NeckBone);

/// <summary>Maps logical script models and installed visual aliases to the Unity files shared by all scene types.</summary>
public sealed class GeometryCatalog
{
    private readonly Dictionary<string, int> ids = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyDictionary<string, string> aliases;
    private readonly IReadOnlyDictionary<string, string> files;
    private readonly Dictionary<int, GeometryDimensions> dimensions = [];

    internal GeometryCatalog(IReadOnlyDictionary<int, string> names, IReadOnlyDictionary<string, string> aliases, IReadOnlyDictionary<string, string> files, PartyTableReader reader)
    {
        Names = names;
        this.aliases = aliases;
        this.files = files;
        foreach ((int id, string name) in names)
        {
            // Different script IDs can name the same geometry. The database order chooses the file.
            ids.TryAdd(name, id);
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
