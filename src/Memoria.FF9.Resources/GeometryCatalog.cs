namespace Memoria.FF9.Resources;

/// <summary>Maps logical script models and installed visual aliases to the Unity files shared by all scene types.</summary>
public sealed class GeometryCatalog
{
    private readonly Dictionary<string, int> ids = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyDictionary<string, string> aliases;
    private readonly IReadOnlyDictionary<string, string> files;

    internal GeometryCatalog(IReadOnlyDictionary<int, string> names, IReadOnlyDictionary<string, string> aliases, IReadOnlyDictionary<string, string> files)
    {
        Names = names;
        this.aliases = aliases;
        this.files = files;
        foreach ((int id, string name) in names)
        {
            // Different script IDs can name the same geometry. The database order chooses the file.
            ids.TryAdd(name, id);
        }
    }

    public IReadOnlyDictionary<int, string> Names { get; }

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
