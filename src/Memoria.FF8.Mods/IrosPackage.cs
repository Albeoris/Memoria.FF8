using Memoria.FF8.Platform;

namespace Memoria.FF8.Mods;

internal static class IrosPackage
{
    internal static bool IsIros(this ModFormat format) => format is ModFormat.Junction or ModFormat.SeventhHeaven;

    internal static ModFormat FormatFor(string sourceId) => sourceId == SeventhHeavenCatalog.SourceId ? ModFormat.SeventhHeaven : ModFormat.Junction;

    internal static string CatalogSource(this ModFormat format) => format == ModFormat.SeventhHeaven ? SeventhHeavenCatalog.SourceId : RemoteModCatalogAdapter.SourceId;

    internal static string ArchiveExtension(this ModFormat format) => format == ModFormat.SeventhHeaven ? ".iro" : ".iroj";

    internal static string ArchiveExtension(string sourceId) => FormatFor(sourceId).ArchiveExtension();

    internal static bool IsArchive(string path) => path.EndsWith(".iro", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".iroj", StringComparison.OrdinalIgnoreCase);

    internal static bool IsPackageDirectory(string root, string? directory)
    {
        return ApplicationInstallation.ModPathComparer.Equals(directory, Path.Combine(root, nameof(ModFormat.Junction)))
            || ApplicationInstallation.ModPathComparer.Equals(directory, Path.Combine(root, nameof(ModFormat.SeventhHeaven)));
    }

    internal static JunctionModPackage Open(this ModFormat format, string path, IReadOnlyDictionary<string, int>? options = null)
    {
        return format switch
        {
            ModFormat.SeventhHeaven => SeventhHeavenModImporter.Open(path, options),
            ModFormat.Junction => JunctionModImporter.OpenForDiscovery(path, options),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
    }
}
