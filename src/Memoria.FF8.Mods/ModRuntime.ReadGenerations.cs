using Memoria.FF8.Platform;

namespace Memoria.FF8.Mods;

public sealed partial class ModRuntime
{
    private readonly ModPackageReadGenerations? readGenerations;
    private readonly bool observePackagePublications;
    private IReadOnlySet<string>? maintenanceCaptureRoots;
    private readonly Func<string, bool>? ownsDiscoveryCapture;
    private readonly Dictionary<string, string?> discoveredPublications = new(ApplicationInstallation.ModPathComparer);
    private DateTime nextPublicationPoll;
    private readonly HashSet<string> uncapturedRoots = new(ApplicationInstallation.ModPathComparer);
    private Task<bool>? generationCapture;
    private CancellationTokenSource? generationCaptureCancellation;
    private long generationCaptureRevision;
    private long backingValidationRevision;
    private long capturedBackingValidationRevision;
    private bool validateBacking;
    private Dictionary<string, (string Path, List<ModDiagnostic> Diagnostics)>? discoveryBackings;
    private bool canCreateBacking = true;
    private ModDiagnostic? publicationBoundary;

    public void ObservePackagePublications(string? boundaryReason)
    {
        lock (gate)
        {
            ThrowIfDisposed();
            PollPackagePublications(DateTime.UtcNow);
            publicationBoundary = boundaryReason is null ? null : new("library-publication-boundary", boundaryReason);
        }
    }

    private IEnumerable<string> CaptureRoots()
    {
        return ModsDirectories.Where(root => !ApplicationInstallation.ModPathComparer.Equals(root, bundledModsRoot)
            && Path.GetDirectoryName(root) is not null
            && nativeRootUnavailable?.Invoke(root) is null
            && (Directory.Exists(root) || Directory.Exists(ModDirectoryResourceLease.StateDirectory(root))))
            .OrderBy(root => root, StringComparer.OrdinalIgnoreCase).ThenBy(root => root, StringComparer.Ordinal);
    }

    private bool OwnsCapture(string root) => ownsDiscoveryCapture?.Invoke(root) == true || maintenanceCaptureRoots?.Contains(root) == true;

    private sealed class CatalogReads : IDisposable
    {
        private readonly List<IDisposable> captures = [];

        public void Add(IDisposable capture) => captures.Add(capture);

        public void Dispose()
        {
            foreach (IDisposable capture in captures)
            {
                capture.Dispose();
            }
        }
    }

    private bool TryAcquireCatalogReads(CatalogReads captures, bool observeChanges = true)
    {
        uncapturedRoots.Clear();
        foreach (string root in CaptureRoots())
        {
            if (!OwnsCapture(root))
            {
                try
                {
                    IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(root);
                    if (capture is null)
                    {
                        return false;
                    }
                    captures.Add(capture);
                }
                catch (Exception exception) when (IsReadOnlyCaptureRoot(root, exception))
                {
                    uncapturedRoots.Add(root);
                    continue;
                }
            }
            if (!observeChanges)
            {
                continue;
            }
            string? publication = ReadPublicationMarker(root);
            if (publication != discoveredPublications.GetValueOrDefault(root))
            {
                // A replacement may have the same size, timestamps and relative paths.
                forceRevalidate = true;
                RequestRefreshCore(DateTime.MinValue);
            }
            discoveredPublications[root] = publication;
        }
        return true;
    }

    private (string ModsRoot, string Revision)? DirectPackageBacking(string? root, string path)
    {
        if (!observePackagePublications || readGenerations is not null || root is null || uncapturedRoots.Contains(root) ||
            ApplicationInstallation.ModPathComparer.Equals(root, bundledModsRoot) ||
            ApplicationInstallation.ModPathComparer.Equals(path, installedDemasterRoot) || nativeRootUnavailable?.Invoke(root) is not null ||
            !ModsDirectories.Contains(root, ApplicationInstallation.ModPathComparer))
        {
            return null;
        }
        return (root, ModPackageReadGenerations.ReadRevision(root, path));
    }

    private string ResolveResourceRoot(string modsDirectory, string packagePath, string? packageId = null, List<ModDiagnostic>? diagnostics = null)
    {
        if (readGenerations is null || uncapturedRoots.Contains(modsDirectory) || ApplicationInstallation.ModPathComparer.Equals(modsDirectory, bundledModsRoot)
            || ApplicationInstallation.ModPathComparer.Equals(packagePath, installedDemasterRoot)
            || nativeRootUnavailable?.Invoke(modsDirectory) is not null || !ModsDirectories.Contains(modsDirectory, ApplicationInstallation.ModPathComparer))
        {
            return packagePath;
        }
        if (discoveryBackings is null)
        {
            return readGenerations.Resolve(modsDirectory, packagePath, packageId: packageId, diagnostics: diagnostics);
        }
        if (!discoveryBackings.TryGetValue(packagePath, out var backing))
        {
            List<ModDiagnostic> notices = [];
            string path = readGenerations.Resolve(modsDirectory, packagePath, diagnostics: notices, allowCreate: canCreateBacking, revalidate: validateBacking);
            backing = (path, notices);
            discoveryBackings.Add(packagePath, backing);
        }
        if (diagnostics is not null)
        {
            foreach (ModDiagnostic notice in backing.Diagnostics)
            {
                diagnostics.Add(notice with { PackageId = packageId ?? notice.PackageId });
            }
        }
        return backing.Path;
    }

    private bool TryDiscover(out ModCatalogSnapshot candidate, out bool nextAutoEnable, out CatalogIdentity identity, bool captureInBackground = false)
    {
        if (readGenerations is null)
        {
            candidate = Discover(out nextAutoEnable, out identity);
            return true;
        }

        candidate = null!;
        nextAutoEnable = false;
        identity = null!;
        string[] roots = CaptureRoots().ToArray();
        bool background = captureInBackground && roots.All(root => !OwnsCapture(root));
        if (background && !PrepareGenerationCapture(roots))
        {
            return false;
        }
        List<IDisposable> captures = [];
        uncapturedRoots.Clear();
        canCreateBacking = !background;
        validateBacking = !background && backingValidationRevision != capturedBackingValidationRevision;
        discoveryBackings = new(ApplicationInstallation.ModPathComparer);
        try
        {
            foreach (string root in roots)
            {
                if (OwnsCapture(root))
                {
                    continue;
                }
                try
                {
                    IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(root);
                    if (capture is null)
                    {
                        return false;
                    }
                    captures.Add(capture);
                }
                catch (Exception exception) when (IsReadOnlyCaptureRoot(root, exception))
                {
                    uncapturedRoots.Add(root);
                }
            }
            foreach (string root in roots)
            {
                if (!uncapturedRoots.Contains(root))
                {
                    discoveredPublications[root] = ReadPublicationMarker(root);
                }
            }
            candidate = Discover(out nextAutoEnable, out identity);
            capturedBackingValidationRevision = backingValidationRevision;
            return true;
        }
        catch (ModPackageCaptureRequiredException) when (background)
        {
            return false;
        }
        finally
        {
            canCreateBacking = true;
            validateBacking = false;
            discoveryBackings = null;
            foreach (IDisposable capture in captures)
            {
                capture.Dispose();
            }
        }
    }

    private bool PrepareGenerationCapture(string[] roots)
    {
        if (roots.Length == 0)
        {
            return true;
        }
        if (generationCapture is null)
        {
            ModPackageReadGenerations generations = readGenerations!;
            generationCaptureRevision = backingValidationRevision;
            bool revalidate = generationCaptureRevision != capturedBackingValidationRevision;
            generationCaptureCancellation ??= new CancellationTokenSource();
            CancellationToken cancellation = generationCaptureCancellation.Token;
            generationCapture = Task.Run(() => CapturePackageBackings(roots, generations, revalidate, cancellation), cancellation);
            return false;
        }
        if (!generationCapture.IsCompleted)
        {
            return false;
        }
        Task<bool> finished = generationCapture;
        generationCapture = null;
        if (!finished.GetAwaiter().GetResult())
        {
            return false;
        }
        capturedBackingValidationRevision = Math.Max(capturedBackingValidationRevision, generationCaptureRevision);
        return capturedBackingValidationRevision == backingValidationRevision;
    }

    private static bool CapturePackageBackings(string[] roots, ModPackageReadGenerations generations, bool revalidate, CancellationToken cancellation)
    {
        foreach (string root in roots)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                using IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(root);
                if (capture is null)
                {
                    return false;
                }
                foreach (string package in EnumerateCapturablePackages(root))
                {
                    cancellation.ThrowIfCancellationRequested();
                    if ((File.GetAttributes(package) & FileAttributes.ReparsePoint) == 0)
                    {
                        generations.Resolve(root, package, revalidate: revalidate);
                    }
                }
            }
            catch (Exception exception) when (IsReadOnlyCaptureRoot(root, exception))
            {
                // Optional, read-only local roots can be read through their logical paths.
            }
            catch (Exception exception) when (IsFileError(exception) || exception is NotSupportedException)
            {
                // Discovery reports the specific package error.
            }
        }
        return true;
    }

    private static IEnumerable<string> EnumerateCapturablePackages(string root)
    {
        foreach (string format in Enum.GetNames<ModFormat>().Append("Demastered"))
        {
            string directory = Path.Combine(root, format);
            if (!Directory.Exists(directory))
            {
                continue;
            }
            IEnumerable<string> packages = format is nameof(ModFormat.Junction) or nameof(ModFormat.SeventhHeaven) ? EnumerateCatalogRoots(directory, Enum.Parse<ModFormat>(format)) : Directory.EnumerateDirectories(directory);
            foreach (string package in packages)
            {
                yield return package;
            }
        }
    }

    private static bool IsReadOnlyCaptureRoot(string root, Exception exception)
    {
        return exception is UnauthorizedAccessException or IOException && !Directory.Exists(ModDirectoryResourceLease.StateDirectory(root));
    }

    private void DisposeGenerationCapture()
    {
        generationCaptureCancellation?.Cancel();
        try
        {
            generationCapture?.GetAwaiter().GetResult();
        }
        catch (Exception exception) when (exception is OperationCanceledException || IsFileError(exception))
        {
            // The runtime has already stopped accepting discoveries.
        }
        finally
        {
            generationCaptureCancellation?.Dispose();
            readGenerations?.Dispose();
        }
    }

    private void PollPackagePublications(DateTime now)
    {
        if (!observePackagePublications || now < nextPublicationPoll)
        {
            return;
        }
        nextPublicationPoll = now + TimeSpan.FromMilliseconds(500);
        foreach (string root in CaptureRoots())
        {
            try
            {
                if (ReadPublicationMarker(root) != discoveredPublications.GetValueOrDefault(root))
                {
                    RequestRefreshCore(DateTime.MinValue);
                    return;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Publication may have replaced the marker during this poll. The next poll retries.
            }
        }
    }

    public string? GetObservedPackagePublication(string root)
    {
        lock (gate)
        {
            return discoveredPublications.GetValueOrDefault(root);
        }
    }

    public static string? ReadPublicationMarker(string modsDirectory) => ReadPublicationMarkerFile(ModPackageInstaller.PublicationMarkerFor(modsDirectory));

    public static string? ReadPublicationMarkerFile(string path) => ReadMarkerFile(path, firstLineOnly: true);

    internal static string? ReadTransactionMarkerFile(string path) => ReadMarkerFile(path, firstLineOnly: false);

    private static string? ReadMarkerFile(string path, bool firstLineOnly)
    {
        // Missing markers are the normal idle state. Attributes reports -1 for an absent path
        // without hiding access errors. A concurrent removal can still race the open below.
        if (new FileInfo(path).Attributes == (FileAttributes)(-1))
        {
            return null;
        }
        try
        {
            FileShare share = firstLineOnly ? FileShare.ReadWrite | FileShare.Delete : FileShare.Read | FileShare.Delete;
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, share);
            using StreamReader reader = new(stream);
            return firstLineOnly ? reader.ReadLine() : reader.ReadToEnd();
        }
        catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
