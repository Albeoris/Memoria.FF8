using System.Globalization;
using System.Net;
using System.Security.Cryptography;

namespace Memoria.Launcher;

internal static class UpdatePackageCache
{
    internal const string CacheDirectory = ".memoria-download";

    internal static string DirectoryFor(string root) => MacBundleUpdate.IsBundleRoot(root) ? MacBundleUpdate.WorkPath(root) + "-download" : Path.Combine(Path.GetFullPath(root), CacheDirectory);

    internal static bool IsCompletedArchive(string filename, long bytes)
    {
        if (!filename.StartsWith("package-", StringComparison.Ordinal))
        {
            return false;
        }
        int extensionLength = filename.EndsWith(".zip", StringComparison.Ordinal) ? 4 : filename.EndsWith(".tar.gz", StringComparison.Ordinal) ? 7 : 0;
        if (extensionLength == 0 || filename.Length <= 8 + extensionLength)
        {
            return false;
        }
        string[] parts = filename[8..^extensionLength].Split('-');
        return parts.Length == 3
            && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out long assetId) && assetId >= 0
            && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long length) && length == bytes && bytes > 0
            && parts[2].Length == 64 && parts[2].All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');
    }

    internal static bool IsTemporaryDownload(string filename)
    {
        return filename.Length == 45 && filename.StartsWith("download-", StringComparison.Ordinal)
            && filename.EndsWith(".tmp", StringComparison.Ordinal) && Guid.TryParseExact(filename.AsSpan(9, 32), "N", out _);
    }



    internal static async Task<(UpdateRelease Release, string Archive)?> GetArchiveWithNightlyRefreshAsync(string root, ReleaseClient client, UpdateRelease release, Func<UpdateRelease, Task<bool>> confirmChangedBuild, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return (release, await GetArchiveAsync(root, client, release, progress, cancellationToken));
        }
        catch (Exception exception) when (release.Channel == UpdateChannel.Nightly && release.DirectDownloadUri is not null && (exception is InvalidDataException || exception is HttpRequestException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.Gone }))
        {
            using CancellationTokenSource metadataTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            metadataTimeout.CancelAfter(TimeSpan.FromSeconds(30));
            UpdateRelease? latest = release.UpdaterEntry is not null ? await client.GetBootstrapAsync(UpdateChannel.Nightly, metadataTimeout.Token) : await client.GetAsync(UpdateChannel.Nightly, metadataTimeout.Token);
            if (latest?.DirectDownloadUri is null || (latest.Sha256 == release.Sha256 && latest.Size == release.Size))
            {
                throw;
            }
            if (!await confirmChangedBuild(latest))
            {
                return null;
            }
            return (latest, await GetArchiveAsync(root, client, latest, progress, cancellationToken));
        }
    }

    internal static async Task<string> GetArchiveAsync(string root, ReleaseClient client, UpdateRelease release, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(release);
        if (!release.HasArtifact)
        {
            throw new InvalidDataException("The update archive metadata is invalid. Check for updates again.");
        }
        PackageManifest? installed = await Task.Run(() => PackageManifest.LoadOptional(root), cancellationToken).ConfigureAwait(false);
        if (installed is not null)
        {
            installed.ValidateTarget(release.RuntimeIdentifier);
        }
        cancellationToken.ThrowIfCancellationRequested();
        string cache = DirectoryFor(root);
        UpdateInstaller.RejectLinks(cache);
        Directory.CreateDirectory(cache);
        string extension = release.UpdaterEntry is not null || release.RuntimeIdentifier == "win-x64" ? ".zip" : ".tar.gz";
        string filename = string.Create(CultureInfo.InvariantCulture, $"package-{release.AssetId}-{release.Size}-{release.Sha256.ToLowerInvariant()}{extension}");
        string archive = Path.Combine(cache, filename);
        UpdateInstaller.RejectLinks(archive);
        if (await IsVerifiedAsync(archive, release, cancellationToken).ConfigureAwait(false))
        {
            progress?.Report(1);
            return archive;
        }

        string pending = Path.Combine(cache, "download-" + Guid.NewGuid().ToString("N") + ".tmp");
        UpdateInstaller.RejectLinks(pending);
        try
        {
            await client.DownloadAsync(release, pending, progress, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            UpdateInstaller.RejectLinks(archive);
            File.Move(pending, archive, true);
        }
        finally
        {
            UpdateInstaller.RejectLinks(pending);
            File.Delete(pending);
        }
        foreach (string path in Directory.EnumerateFiles(cache))
        {
            string name = Path.GetFileName(path);
            if (!path.Equals(archive, StringComparison.OrdinalIgnoreCase) && ((name.StartsWith("package-", StringComparison.Ordinal) && (name.EndsWith(".zip", StringComparison.Ordinal) || name.EndsWith(".tar.gz", StringComparison.Ordinal))) || (name.StartsWith("download-", StringComparison.Ordinal) && name.EndsWith(".tmp", StringComparison.Ordinal))))
            {
                UpdateInstaller.RejectLinks(path);
                File.Delete(path);
            }
        }
        return archive;
    }

    private static async Task<bool> IsVerifiedAsync(string archive, UpdateRelease release, CancellationToken cancellationToken)
    {
        if (!File.Exists(archive))
        {
            return false;
        }
        await using FileStream stream = new(archive, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length != release.Size)
        {
            return false;
        }
        byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(release.Sha256));
    }
}
