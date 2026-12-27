using System.Security.Cryptography;
using System.Xml.Linq;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Mods;

public enum SeventhHeavenMarker
{
    OpeningSoundtrack,
    Hardcore,
    NewThreat
}

/// <summary>Compatibility flags for a single FFVII mount. Only the original profile and the selected packages contribute values.</summary>
internal sealed class SeventhHeavenMarkers(Ff7Installation installation)
{
    private sealed record Definition(SeventhHeavenMarker Marker, uint Address, string Sha256);

    private static readonly Definition[] Reviewed =
    [
        new(SeventhHeavenMarker.OpeningSoundtrack, 0x914B20, "2E5355D6FF669162F020ABB1D0B75BF9AF09D5EC2B4688774EC438B8362C9445"),
        new(SeventhHeavenMarker.Hardcore, 0x914B1E, "F9E8B1457BCF1154323A5A3167F00B205595FE08B2F790F920E6750170ACF5EF"),
        new(SeventhHeavenMarker.NewThreat, 0x914B1A, "AEBBF4F6A3466563B01413B6FCC04BA3D630EB05EC4D7E1C814D9CDC90A5BA4B")
    ];

    private readonly HashSet<uint> active = [];

    public static bool CanMatch(uint address, Func<int, bool> matches)
    {
        return matches(Ff7Installation.OriginalModMarker(address)!.Value) || Reviewed.Any(item => item.Address == address) && matches(1);
    }

    public static IReadOnlyList<SeventhHeavenMarker> Select(IReadOnlyDictionary<string, SeventhHeavenMarker> markers, XElement root, IReadOnlyList<string> folders)
    {
        HashSet<string> declared = root.Elements("ModFolder").Select(folder => JunctionModImporter.NormalizePath(folder.Attribute("Folder")!.Value)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        HashSet<SeventhHeavenMarker> enabled = [];
        foreach ((string path, SeventhHeavenMarker marker) in markers)
        {
            // Root HEXT applies independently of resource folders. An option's HEXT belongs to that folder only.
            string directory = path[..path.LastIndexOf('/')];
            if (directory.Equals("hext", StringComparison.OrdinalIgnoreCase))
            {
                enabled.Add(marker);
                continue;
            }
            const string suffix = "/hext";
            if (!directory.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) || !declared.Contains(directory[..^suffix.Length]))
            {
                throw new NotSupportedException($"Unsupported 7th Heaven marker folder '{directory}'.");
            }
            if (folders.Contains(directory[..^suffix.Length], StringComparer.OrdinalIgnoreCase))
            {
                enabled.Add(marker);
            }
        }
        return Array.AsReadOnly(enabled.ToArray());
    }

    public static SeventhHeavenMarker? Recognize(JunctionReplacement file)
    {
        const int limit = 256;
        if (file.Length is <= 0 or > limit || !file.SourcePath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        // Hash the complete, unmodified file. No instruction parsing, text normalization or partial matches.
        using Stream input = file.OpenRead();
        Span<byte> data = stackalloc byte[limit + 1];
        int length = input.ReadAtLeast(data, data.Length, throwOnEndOfStream: false);
        if (length > limit || file.Length is long expected && expected != length)
        {
            return null;
        }
        string digest = Convert.ToHexString(SHA256.HashData(data[..length]));
        return Reviewed.FirstOrDefault(item => item.Sha256 == digest)?.Marker;
    }

    public void Enable(SeventhHeavenMarker marker)
    {
        uint address = Reviewed.Single(item => item.Marker == marker).Address;
        if (active.Add(address))
        {
            // Validate the installed image and the original byte even if no package reads this flag.
            installation.ReadOriginalModMarker(address);
        }
    }

    public byte Read(uint address) => active.Contains(address) ? (byte)1 : installation.ReadOriginalModMarker(address);
}
