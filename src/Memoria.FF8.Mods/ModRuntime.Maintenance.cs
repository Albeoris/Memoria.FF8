using Memoria.FF8.Platform;

namespace Memoria.FF8.Mods;

public sealed partial class ModRuntime
{
    /// <summary>Identifies an installed package that can be removed through its existing owner.</summary>
    public bool TryDescribeInstalledRemoval(ModPackage package, out bool managed)
    {
        var removal = FindInstalledRemoval(package);
        managed = removal?.Entry is not null;
        return removal is not null;
    }

    /// <summary>Names installed dependencies that currently prevent a package from being removed.</summary>
    public string? InstalledRemovalBlocker(ModPackage package)
    {
        string[] dependents = FindInstalledDependents(package, InstalledPackages).ToArray();
        return dependents.Length == 0 ? null : DescribeDependents(dependents);
    }

    /// <summary>Removes an explicitly selected mod using the existing managed or local removal contract.</summary>
    public void RemoveInstalledPackage(ModPackage package, Action<IReadOnlyCollection<string>> validateSelection)
    {
        List<ModDirectoryResourceLease> leases = [];
        try
        {
            foreach (string root in ModsDirectories.Where(root => Directory.Exists(root) && !ApplicationInstallation.ModPathComparer.Equals(root, bundledModsRoot))
                .Order(ApplicationInstallation.ModPathComparer))
            {
                ModPackageInstaller.EnsureNoLinks(root);
                ModDirectoryResourceLease lease = ModDirectoryResourceLease.Acquire(root, requestWriter: true);
                leases.Add(lease);
                if (!lease.IsWriter)
                {
                    throw new InvalidOperationException("Close the game before removing installed mods.");
                }
            }

            RequestRefresh();
            PreparePending(force: true);
            CommitPending();
            ModPackage current = InstalledPackages.SingleOrDefault(item => item.Id == package.Id && ApplicationInstallation.ModPathComparer.Equals(item.RootDirectory, package.RootDirectory))
                ?? throw new InvalidOperationException("The selected mod is no longer installed.");
            if (FindInstalledRemoval(current) is not { } removal)
            {
                throw new InvalidOperationException("This mod is protected or already has a pending change.");
            }
            RequireNoInstalledDependents(current);
            validateSelection(ModPackageInstaller.InstalledFilesForMaintenance(current.RootDirectory, removal.Entry is not null));
            if (removal.Entry is { } entry)
            {
                removal.Installer.ApplyMaintenanceRemoval(entry);
            }
            else
            {
                removal.Installer.DeleteLocalPayload(current);
            }
        }
        finally
        {
            foreach (ModDirectoryResourceLease lease in leases)
            {
                lease.Dispose();
            }
        }
    }

    private void RequireNoInstalledDependents(ModPackage package)
    {
        string? identity = package.Descriptor?.Id ?? package.Official?.Id;
        HashSet<string> dependents = new(FindInstalledDependents(package, InstalledPackages), StringComparer.OrdinalIgnoreCase);
        if (identity is not null)
        {
            FindNativeDependents(identity);
        }
        if (dependents.Count > 0)
        {
            throw new InvalidOperationException(DescribeDependents(dependents));
        }

        void FindNativeDependents(string identityToFind)
        {
            foreach (string root in ModsDirectories)
            {
                string native = Path.Combine(root, nameof(ModFormat.Memoria));
                ModPackageInstaller.EnsureNoLinks(native);
                if (!Directory.Exists(native))
                {
                    continue;
                }
                foreach (string candidate in Directory.EnumerateDirectories(native))
                {
                    string descriptor = Path.Combine(candidate, NativeModDescriptor.FileName);
                    ModPackageInstaller.EnsureNoLinks(descriptor);
                    if (!ApplicationInstallation.ModPathComparer.Equals(candidate, package.RootDirectory) && File.Exists(descriptor))
                    {
                        NativeModDescriptor declaration = NativeModDescriptor.Read(descriptor);
                        if (declaration.Dependencies.Contains(identityToFind, StringComparer.OrdinalIgnoreCase))
                        {
                            dependents.Add(declaration.Name);
                        }
                    }
                }
            }
        }
    }

    internal static IEnumerable<string> FindInstalledDependents(ModPackage package, IEnumerable<ModPackage> installed)
    {
        string? native = package.Descriptor?.Id ?? package.Official?.Id;
        Guid? junction = package.JunctionMetadata?.Id;
        return installed.Where(candidate => !ApplicationInstallation.ModPathComparer.Equals(candidate.RootDirectory, package.RootDirectory) &&
            (native is not null && (candidate.Descriptor?.Dependencies.Contains(native, StringComparer.OrdinalIgnoreCase) == true ||
                candidate.Official?.Dependencies?.Any(dependency => dependency.Id.Equals(native, StringComparison.OrdinalIgnoreCase)) == true) ||
             junction is Guid id && candidate.JunctionMetadata?.RequiredMods.Contains(id) == true))
            .Select(candidate => candidate.Name).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static string DescribeDependents(IEnumerable<string> dependents)
    {
        return $"Required by installed mods: {string.Join(", ", dependents.Order(StringComparer.CurrentCulture))}. Remove those mods first.";
    }

    private (ModPackageInstaller Installer, RemoteModEntry? Entry)? FindInstalledRemoval(ModPackage package)
    {
        if (package.IsBundled || package.IsSettingsGroup || LanguagePackages.IsLanguage(package) && package.Status == ModEffectiveStatus.Active)
        {
            return null;
        }
        foreach (string root in ModsDirectories.Where(root => !ApplicationInstallation.ModPathComparer.Equals(root, bundledModsRoot)))
        {
            if (!IsWithin(root, package.RootDirectory))
            {
                continue;
            }
            string state = ModPackageInstaller.StateDirectoryFor(root);
            ModPackageInstaller installer = new(state, root, "", preferenceRoot: preferenceRoot);
            if (installer.FindReceiptForRemoval(package) is { } receipt)
            {
                if (receipt.Entry is not { } entry)
                {
                    return null;
                }
                return (new(state, root, receipt.Target, preferenceRoot: preferenceRoot), entry);
            }
            if (LocalRemovalRoot(package) is { } local && ApplicationInstallation.ModPathComparer.Equals(root, local))
            {
                return (installer, null);
            }
        }
        return null;
    }
}
