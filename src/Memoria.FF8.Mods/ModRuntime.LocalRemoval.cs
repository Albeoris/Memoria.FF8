using Memoria.FF8.Platform;

namespace Memoria.FF8.Mods;

public sealed partial class ModRuntime
{
    public bool CanDeleteLocalPackage(ModPackage package) => LocalRemovalRoot(package) is not null;

    public void DeleteLocalPackage(ModPackage package)
    {
        string modsDirectory;
        lock (gate)
        {
            ThrowIfDisposed();
            if (!installedPackages.Contains(package) || LocalRemovalRoot(package) is not { } root)
            {
                throw new InvalidOperationException("The selected mod is no longer available for local deletion.");
            }
            modsDirectory = root;
        }

        ModPackageInstaller.EnsureNoLinks(modsDirectory);
        using ModDirectoryResourceLease lease = ModDirectoryResourceLease.Acquire(modsDirectory, requestWriter: false, retainStartupForReader: true, generationReader: true);
        using FileStream? legacy = ModDirectoryResourceLease.TryAcquireExclusiveFile(Path.Combine(ModDirectoryResourceLease.StateDirectory(modsDirectory), "runtime.lock"));
        if (legacy is null)
        {
            throw new InvalidOperationException("An older game or launcher is still reading this mod directory. Close it before deleting this mod.");
        }
        if ((package.DirectBacking is { } direct && direct.Revision != ModPackageReadGenerations.ReadRevision(modsDirectory, package.RootDirectory)) ||
            (readGenerations is not null && package.ResourceRoot != package.RootDirectory &&
                !ApplicationInstallation.ModPathComparer.Equals(package.ResourceRoot, readGenerations.Resolve(modsDirectory, package.RootDirectory, allowCreate: false))))
        {
            throw new InvalidOperationException("The selected mod changed on disk. Refresh the mod list and try again.");
        }
        ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(modsDirectory), modsDirectory, "");
        installer.DeleteLocalPayload(package);
        RequestRefresh();
    }

    private string? LocalRemovalRoot(ModPackage package)
    {
        if (package.IsBundled || package.IsSettingsGroup || package.Official is not null)
        {
            return null;
        }
        string path = Path.GetFullPath(package.RootDirectory);
        string? directory = Path.GetDirectoryName(path);
        bool junction = package.Format.IsCatalogPackage();
        bool junctionArchive = junction && path.EndsWith(package.Format.ArchiveExtension(), StringComparison.OrdinalIgnoreCase);
        foreach (string root in ModsDirectories)
        {
            if (ApplicationInstallation.ModPathComparer.Equals(root, bundledModsRoot))
            {
                continue;
            }
            string formatDirectory = Path.Combine(root, package.Format.ToString());
            bool direct = ApplicationInstallation.ModPathComparer.Equals(directory, formatDirectory) ||
                package.Format == ModFormat.Demaster && ApplicationInstallation.ModPathComparer.Equals(directory, Path.Combine(root, "Demastered"));
            bool wrapped = junctionArchive && directory is not null && ApplicationInstallation.ModPathComparer.Equals(Path.GetDirectoryName(directory), formatDirectory);
            if (direct || wrapped)
            {
                string? name = Path.GetFileName(direct ? path : directory);
                return junction && name?.StartsWith("managed-", StringComparison.OrdinalIgnoreCase) == true ? null : root;
            }
        }
        return null;
    }
}
