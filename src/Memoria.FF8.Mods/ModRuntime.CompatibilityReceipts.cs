using System.Text.Json;
using Memoria.FF8.Platform;

namespace Memoria.FF8.Mods;

public sealed partial class ModRuntime
{
    private sealed record CompatibilityConsumer(string ParentPath, string ModsRoot, string Edition, string Language);

    private void ReconcileCompatibilityReceipts(ModCatalogSnapshot committed)
    {
        OfficialModCatalog.RememberCompatibility(compatibilityCatalogDirectory, committed.Packages.SelectMany(package => package.PinnedCompatibilityReleases));
        var active = committed.Packages.Where(package => package.CompatibilityReceiptRoots.Count > 0)
            .SelectMany(package => package.CompatibilityReceiptRoots.Select(receipt => (Receipt: receipt, Package: package)))
            .ToLookup(item => item.Receipt, item => item.Package, ApplicationInstallation.ModPathComparer);
        var packagePaths = committed.Packages.Where(package => package.Format == ModFormat.Junction)
            .ToLookup(package => package.RootDirectory, ApplicationInstallation.ModPathComparer);
        foreach (string storage in ModsDirectories)
        {
            string root = Path.Combine(storage, CompatibilityPackages.DirectoryName);
            if (!Directory.Exists(root) || ApplicationInstallation.ModPathComparer.Equals(storage, bundledModsRoot))
            {
                continue;
            }

            try
            {
                ModPackageInstaller.EnsureNoLinks(root);
                using ModDirectoryResourceLease? lease = ModDirectoryResourceLease.TryAcquire(storage, requestWriter: true);
                foreach (string adapter in Directory.EnumerateDirectories(root))
                {
                    if (!NativeModDescriptor.IsId(Path.GetFileName(adapter)))
                    {
                        continue;
                    }
                    ModPackageInstaller.EnsureNoLinks(adapter);
                    using FileStream? receiptLock = ModDirectoryResourceLease.TryAcquireExclusiveFile(Path.Combine(adapter, ".install.lock"));
                    if (receiptLock is null)
                    {
                        continue;
                    }
                    foreach (string receipt in Directory.EnumerateDirectories(adapter))
                    {
                        if (!OfficialModCatalog.IsDigest(Path.GetFileName(receipt)))
                        {
                            continue;
                        }
                        ModPackageInstaller.EnsureNoLinks(receipt);
                        string record = Path.Combine(adapter, "." + Path.GetFileName(receipt) + ".consumers.json");
                        ModPackageInstaller.EnsureNoLinks(record);
                        bool recorded = File.Exists(record);
                        CompatibilityConsumer[] previous = recorded ? ReadCompatibilityConsumers(record) : [];
                        List<CompatibilityConsumer> retained = previous.Where(StillReferencesReceipt).ToList();
                        foreach (ModPackage package in active[receipt])
                        {
                            string? parentRoot = ModsDirectories.FirstOrDefault(candidate => IsWithin(Path.Combine(candidate, "Junction"), package.RootDirectory));
                            if (parentRoot is not null && !retained.Any(consumer => SameCompatibilityProfile(consumer)
                                && ApplicationInstallation.ModPathComparer.Equals(consumer.ParentPath, package.RootDirectory)))
                            {
                                retained.Add(new(package.RootDirectory, parentRoot, edition, language));
                            }
                        }
                        if (recorded && retained.Count == 0 && lease?.IsWriter == true)
                        {
                            _ = ModPackageInstaller.SafeFiles(receipt).Count();
                            Directory.Delete(receipt, recursive: true);
                            File.Delete(record);
                        }
                        else if (!retained.SequenceEqual(previous))
                        {
                            ModConfiguration.WriteAtomic(record, JsonSerializer.SerializeToUtf8Bytes(retained, OfficialModCatalog.CompatibilityJson));
                        }

                        bool StillReferencesReceipt(CompatibilityConsumer consumer)
                        {
                            if (SameCompatibilityProfile(consumer) && packagePaths[consumer.ParentPath].FirstOrDefault() is { } package)
                            {
                                return package.Compatibility?.Support == CompatibilitySupport.FailedPreparation
                                    || package.CompatibilityReceiptRoots.Contains(receipt, ApplicationInstallation.ModPathComparer);
                            }
                            if (!ModsDirectories.Contains(consumer.ModsRoot, ApplicationInstallation.ModPathComparer) || !Directory.Exists(consumer.ModsRoot))
                            {
                                return true;
                            }
                            try
                            {
                                _ = File.GetAttributes(consumer.ParentPath);
                                return true;
                            }
                            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
                            {
                                return false;
                            }
                        }
                    }
                }
            }
            catch (Exception exception) when (ModPackageInstaller.IsCompatibilityStorageError(exception))
            {
                // Receipt maintenance may be retried after another process finishes its operation.
            }
        }
    }

    private bool SameCompatibilityProfile(CompatibilityConsumer consumer)
    {
        return consumer.Edition == edition && consumer.Language.Equals(language, StringComparison.OrdinalIgnoreCase);
    }

    private static CompatibilityConsumer[] ReadCompatibilityConsumers(string path)
    {
        using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length > 2 * 1024 * 1024)
        {
            throw new InvalidDataException("The compatibility consumer record is too large.");
        }
        CompatibilityConsumer[]? result = JsonSerializer.Deserialize<CompatibilityConsumer[]>(file, OfficialModCatalog.CompatibilityJson);
        if (result is null || result.Any(consumer => consumer is null || !Path.IsPathFullyQualified(consumer.ParentPath)
            || !Path.IsPathFullyQualified(consumer.ModsRoot) || !IsWithin(Path.Combine(consumer.ModsRoot, "Junction"), consumer.ParentPath)
            || string.IsNullOrEmpty(consumer.Edition) || string.IsNullOrEmpty(consumer.Language)))
        {
            throw new InvalidDataException("The compatibility consumer record is invalid.");
        }
        return result;
    }
}
