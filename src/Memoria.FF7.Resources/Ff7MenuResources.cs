using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed record Ff7MenuResources(IReadOnlyDictionary<string, PcTexture> Textures)
{
    private static readonly string[] PortraitNames = ["cloud.tex", "barre.tex", "tifa.tex", "earith.tex", "red.tex", "yufi.tex", "ketc.tex", "bins.tex", "cido.tex", "pcloud.tex", "pcefi.tex"];
    private static readonly string[] PortraitTextures = [.. PortraitNames, "choco.tex"];

    public PcTexture GetPortrait(int characterId)
    {
        string name = PortraitName(characterId);
        return Textures.TryGetValue(name, out PcTexture? texture) ? texture : throw MissingPortrait(name);
    }

    internal static string PortraitName(int characterId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(characterId);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(characterId, PortraitNames.Length);
        return PortraitNames[characterId];
    }

    internal static bool IsPortraitTexture(string name) => PortraitTextures.Contains(name, StringComparer.OrdinalIgnoreCase);

    internal static IReadOnlyDictionary<string, Lazy<Ff7MenuPortrait>> PreparePortraits(Ff7Installation installation)
    {
        // A single archive selection keeps the portrait set consistent if the file is replaced.
        Dictionary<string, byte[]> source = LoadTextures(installation, PortraitTextures, static (_, bytes) => bytes);
        return PortraitTextures.ToDictionary(name => name, name => PreparePortrait(name, source.GetValueOrDefault(name)), StringComparer.OrdinalIgnoreCase);
    }

    private static Lazy<Ff7MenuPortrait> PreparePortrait(string name, byte[]? bytes) => new(() => Ff7MenuPortrait.Decode(PcTexture.Read(bytes ?? throw MissingPortrait(name))));

    private static InvalidDataException MissingPortrait(string name) => new($"FF7 menu portrait '{name}' is absent.");

    public PcTexture GetRequiredTexture(string memberName)
    {
        return Textures.TryGetValue(memberName, out PcTexture? texture) ? texture : throw new InvalidDataException($"FF7 menu texture '{memberName}' is absent.");
    }

    public static Ff7MenuResources LoadPortraits(Ff7Installation installation)
    {
        return Load(installation, portraitsOnly: true);
    }

    public static Ff7MenuResources Load(Ff7Installation installation)
    {
        return Load(installation, portraitsOnly: false);
    }

    private static Ff7MenuResources Load(Ff7Installation installation, bool portraitsOnly)
    {
        Dictionary<string, PcTexture> textures = LoadTextures(installation, portraitsOnly ? PortraitNames : null, (name, bytes) => installation.BindTexture(PcTexture.Read(bytes), "menu/" + name));
        return new Ff7MenuResources(new System.Collections.ObjectModel.ReadOnlyDictionary<string, PcTexture>(textures));
    }

    private static Dictionary<string, T> LoadTextures<T>(Ff7Installation installation, string[]? names, Func<string, byte[], T> select)
    {
        using LgpArchive archive = installation.OpenArchive(Ff7ResourceRole.MenuArchive);
        Dictionary<string, T> textures = new(StringComparer.OrdinalIgnoreCase);
        foreach (LgpEntry entry in archive.Entries)
        {
            if (!entry.Name.EndsWith(".tex", StringComparison.OrdinalIgnoreCase) || names is not null && !names.Contains(entry.FullPath, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }
            if (!textures.TryAdd(entry.FullPath, select(entry.FullPath, archive.ReadEntry(entry))))
            {
                throw new InvalidDataException($"FF7 menu texture '{entry.FullPath}' is ambiguous.");
            }
        }
        return textures;
    }
}
