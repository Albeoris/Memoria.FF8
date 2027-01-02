namespace Memoria.FF7.Formats;

/// <summary>Loose members selected for one archive. The caller keeps the files stable for the readers' lifetime.</summary>
public sealed class LgpReplacements
{
    private readonly Dictionary<string, (string Path, int Length)> files = new(StringComparer.OrdinalIgnoreCase);

    public LgpReplacements(IReadOnlyDictionary<string, string> members, IReadOnlyDictionary<string, string>? sidecars = null)
    {
        ArgumentNullException.ThrowIfNull(members);
        foreach ((string name, string path) in members)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            FileInfo file = new(path);
            if (file.Length > int.MaxValue)
            {
                throw new InvalidDataException($"LGP replacement '{name}' exceeds the member size limit.");
            }
            files.Add(name.Replace('\\', '/'), (file.FullName, (int)file.Length));
        }
        Sidecars = sidecars is null ? null : new Dictionary<string, string>(sidecars, StringComparer.OrdinalIgnoreCase);
    }

    internal IReadOnlyDictionary<string, string>? Sidecars { get; }
    public Func<PcTexture, string, PcTexture>? TextureBinding { get; init; }
    public IReadOnlyDictionary<string, PcFieldTextureSet>? FieldTextures { get; init; }

    internal IReadOnlyList<LgpEntry> Apply(IReadOnlyList<LgpEntry> entries, int maximumEntries)
    {
        if (files.Count == 0)
        {
            return entries;
        }
        List<LgpEntry> result = new(entries.Count);
        HashSet<string> replaced = new(StringComparer.OrdinalIgnoreCase);
        foreach (LgpEntry entry in entries)
        {
            string name = entry.FullPath;
            if (files.TryGetValue(name, out var file))
            {
                replaced.Add(name);
                result.Add(entry with { HeaderOffset = -1, Length = file.Length, ReplacementPath = file.Path });
            }
            else
            {
                result.Add(entry);
            }
        }

        // Keep native indices and conflict groups intact. A model can also reference new parts.
        foreach ((string name, var file) in files)
        {
            if (replaced.Contains(name))
            {
                continue;
            }
            if (result.Count >= maximumEntries)
            {
                throw new InvalidDataException("Loose LGP members exceed the configured directory limit.");
            }
            int slash = name.LastIndexOf('/');
            string directory = slash < 0 ? "" : name[..slash];
            result.Add(new LgpEntry(result.Count, name[(slash + 1)..], directory, -1, file.Length, 0, 0) { ReplacementPath = file.Path });
        }
        return result.AsReadOnly();
    }
}
