using Memoria.FF8.Platform;

namespace Memoria.FF8.Mods;

internal static class CatalogPackageFormat
{
    internal static bool IsCatalogPackage(this ModFormat format) => format is ModFormat.Junction or ModFormat.SeventhHeaven or ModFormat.MemoriaIX;

    internal static ModFormat FormatFor(string sourceId) => sourceId switch
    {
        SeventhHeavenCatalog.SourceId => ModFormat.SeventhHeaven,
        Ff9ModCatalog.SourceId => ModFormat.MemoriaIX,
        _ => ModFormat.Junction
    };

    internal static string CatalogSource(this ModFormat format) => format switch
    {
        ModFormat.SeventhHeaven => SeventhHeavenCatalog.SourceId,
        ModFormat.MemoriaIX => Ff9ModCatalog.SourceId,
        _ => RemoteModCatalogAdapter.SourceId
    };

    internal static string ArchiveExtension(this ModFormat format) => format switch
    {
        ModFormat.SeventhHeaven => ".iro",
        ModFormat.MemoriaIX => ".zip",
        _ => ".iroj"
    };

    internal static string ArchiveExtension(string sourceId) => FormatFor(sourceId).ArchiveExtension();

    internal static bool IsArchive(string path) => path.EndsWith(".iro", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".iroj", StringComparison.OrdinalIgnoreCase);

    internal static bool IsPackageDirectory(string root, string? directory)
    {
        return ApplicationInstallation.ModPathComparer.Equals(directory, Path.Combine(root, nameof(ModFormat.MemoriaIX)))
            || ApplicationInstallation.ModPathComparer.Equals(directory, Path.Combine(root, nameof(ModFormat.Junction)))
            || ApplicationInstallation.ModPathComparer.Equals(directory, Path.Combine(root, nameof(ModFormat.SeventhHeaven)));
    }

    internal static JunctionModPackage Open(this ModFormat format, string path, IReadOnlyDictionary<string, int>? options = null, string language = "en")
    {
        return format switch
        {
            ModFormat.MemoriaIX => Ff9PackageImporter.Open(path, options),
            ModFormat.SeventhHeaven => SeventhHeavenModImporter.Open(path, options),
            ModFormat.Junction => JunctionModImporter.OpenForDiscovery(path, options, language),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
    }
}
