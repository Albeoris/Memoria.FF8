using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Mods;

public enum ModDownloadPhase { Queued, Resolving, Downloading, Verifying, ReadyToInstall, Paused, WaitingToRetry, NeedsUserAction, Failed, Cancelled }

internal sealed record DownloadInstallationOwner(string ModsRoot, Guid InstallationId, Guid Revision, string Version);
internal sealed record CatalogInstallIntent(string TargetProfile, string DestinationRoot, DownloadInstallationOwner? Owner, ModPackageReplacement? Replacement)
{
    public bool Enable { get; init; }
}

public sealed record DownloadJobSnapshot(Guid JobId, RemoteModEntry Entry, string TargetProfile, bool InstallAfterDownload, ModDownloadPhase Phase)
{
    public int SchemaVersion { get; init; } = 1;
    public long CompletedBytes { get; init; }
    public long? TotalBytes { get; init; }
    public double BytesPerSecond { get; init; }
    public int? HttpStatus { get; init; }
    public string? ErrorCode { get; init; }
    public string? Message { get; init; }
    public string? ArchivePath { get; init; }
    public string? Sha256 { get; init; }
    public string? Details { get; init; }
    [JsonInclude]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal CatalogInstallIntent? CatalogInstall { get; init; }
    internal bool ReusedArchive { get; init; }
}

/// <summary>Application-lifetime queue. Snapshot reads and commands perform no filesystem or network work.</summary>
public sealed class ModDownloadCoordinator : IDisposable
{
    private sealed record PartialMetadata(string Link, string Validator, long? Total);
    private readonly string root;
    private readonly object commandGate = new();
    private readonly HttpClient client;
    private readonly bool ownsClient;
    private readonly ConcurrentDictionary<Guid, DownloadJobSnapshot> jobs = new();
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> running = new();
    private readonly ConcurrentDictionary<Guid, Task> tasks = new();
    private readonly ConcurrentDictionary<Task, byte> storageTasks = new();
    private readonly SemaphoreSlim transferGate = new(1);
    private readonly SemaphoreSlim persistenceGate = new(1);
    private readonly CancellationTokenSource lifetime = new();
    private FileStream? instanceLock;
    private volatile bool initialized;
    private long revision;
    private Task? stopping;
    public long Revision => Interlocked.Read(ref revision);
    public IReadOnlyList<DownloadJobSnapshot> Snapshot => Array.AsReadOnly(jobs.Values.OrderBy(job => job.JobId).ToArray());

    public ModDownloadCoordinator(string downloadRoot, HttpClient? client = null)
    {
        root = Path.GetFullPath(downloadRoot);
        ownsClient = client == null;
        this.client = client ?? ModDownloadTransport.CreateClient();
    }

    public Task InitializeAsync(CancellationToken token = default) => Task.Run(async () =>
    {
        Directory.CreateDirectory(root);
        instanceLock = new FileStream(Path.Combine(root, "queue.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        foreach (string path in Directory.EnumerateDirectories(root).Where(directory => Guid.TryParseExact(Path.GetFileName(directory), "N", out _) && (File.GetAttributes(directory) & FileAttributes.ReparsePoint) == 0).Select(directory => Path.Combine(directory, "job.json")).Where(File.Exists))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (new FileInfo(path).Length > 1024 * 1024)
                {
                    continue;
                }
                DownloadJobSnapshot? job = JsonSerializer.Deserialize<DownloadJobSnapshot>(await File.ReadAllTextAsync(path, token));
                if (job == null || job.SchemaVersion != 1 || Path.GetFullPath(Path.GetDirectoryName(path)!) != JobDirectory(job.JobId))
                {
                    continue;
                }
                string finalArchive = Path.Combine(JobDirectory(job.JobId), "package.download");
                // Maintenance can evict a completed offline archive while retaining its download record.
                if (job.Phase == ModDownloadPhase.ReadyToInstall && !job.InstallAfterDownload && job.ArchivePath == finalArchive &&
                    !File.Exists(finalArchive) && !File.Exists(Path.Combine(JobDirectory(job.JobId), "download.part")))
                {
                    continue;
                }
                bool inspectCached = job.CatalogInstall is null && job.Entry.SourceId == OfficialModCatalog.SourceId && job.Phase == ModDownloadPhase.ReadyToInstall && job.ArchivePath == finalArchive && job.Sha256 is { } hash
                    && File.Exists(finalArchive) && MatchesPublisher(job.Entry, new FileInfo(finalArchive).Length, hash);
                if (job.Phase == ModDownloadPhase.ReadyToInstall && job.CatalogInstall is null)
                {
                    // Legacy completed downloads recover as cache entries.
                    job = job with { InstallAfterDownload = false };
                }
                jobs[job.JobId] = inspectCached ? job : job with
                {
                    Phase = job.Phase == ModDownloadPhase.Cancelled ? ModDownloadPhase.Cancelled : ModDownloadPhase.Paused,
                    Message = "Recovered after restart. Resume to validate and continue."
                };
            }
            catch (Exception error) when (error is IOException or JsonException or ArgumentException)
            {
                // Unknown files never authorize deleting partials or user files.
            }
        }
        initialized = true;
        Interlocked.Increment(ref revision);
    }, token);

    public Guid Enqueue(RemoteModEntry entry, string targetProfile, bool installAfterDownload = false) => Enqueue(entry, targetProfile, installAfterDownload, null);

    internal Guid Enqueue(RemoteModEntry entry, string targetProfile, bool installAfterDownload, CatalogInstallIntent? catalogInstall)
    {
        EnsureInitialized();
        lock (commandGate)
        {
            DownloadJobSnapshot? existing = FindMatchingJob(entry, targetProfile, catalogInstall is not null);
            if (existing != null)
            {
                CatalogInstallIntent? nextIntent = catalogInstall ?? existing.CatalogInstall;
                if (installAfterDownload && catalogInstall is null && nextIntent is not null)
                {
                    nextIntent = nextIntent with { Enable = true };
                }
                if (nextIntent != existing.CatalogInstall || installAfterDownload && !existing.InstallAfterDownload)
                {
                    jobs.AddOrUpdate(existing.JobId, existing, (_, current) => current with { InstallAfterDownload = true, CatalogInstall = nextIntent });
                    ObserveStorage(SaveAsync(existing.JobId));
                    Interlocked.Increment(ref revision);
                }
                return existing.JobId;
            }
            Guid id = Guid.NewGuid();
            RemoteModEntry pinned = entry with { Links = Array.AsReadOnly(entry.Links.ToArray()) };
            jobs[id] = new(id, pinned, targetProfile, installAfterDownload || catalogInstall is not null, ModDownloadPhase.Queued) { CatalogInstall = catalogInstall };
            Start(id);
            return id;
        }
    }

    internal DownloadJobSnapshot? FindMatchingJob(RemoteModEntry entry, string targetProfile, bool exact = false)
    {
        return jobs.Values.FirstOrDefault(job => job.Entry.SourceId == entry.SourceId && job.Entry.Id == entry.Id &&
            (job.Entry.Version == entry.Version || !exact && job.CatalogInstall is null && entry.CompareVersion(job.Entry.Version) == 0) && job.Entry.IsSameDownload(entry) &&
            job.TargetProfile == targetProfile && job.Phase != ModDownloadPhase.Cancelled);
    }

    internal DownloadJobSnapshot GetJobSnapshot(Guid id) => jobs[id];

    public void Pause(Guid id) => Stop(id, ModDownloadPhase.Paused);
    public void Cancel(Guid id) => Stop(id, ModDownloadPhase.Cancelled);
    public void Resume(Guid id) => Retry(id);
    public void Retry(Guid id)
    {
        if (!TryRetry(id) && tasks.TryGetValue(id, out Task? task))
        {
            _ = task.ContinueWith(_ => TryRetry(id), TaskScheduler.Default);
        }
    }

    internal bool TryRetry(Guid id, RemoteModEntry? refreshedEntry = null, bool recheckCompleted = false)
    {
        EnsureInitialized();
        if (jobs.TryGetValue(id, out DownloadJobSnapshot? job) && (job.Phase is ModDownloadPhase.Paused or ModDownloadPhase.Failed or ModDownloadPhase.NeedsUserAction || recheckCompleted && job.Phase == ModDownloadPhase.ReadyToInstall))
        {
            if (tasks.TryGetValue(id, out Task? task) && !task.IsCompleted)
            {
                return false;
            }
            RemoteModEntry entry = refreshedEntry ?? job.Entry;
            if (job.CatalogInstall is not null && !job.Entry.IsSameRelease(entry))
            {
                throw new InvalidOperationException("The selected release has changed. Request installation of the current release from the catalog.");
            }
            // FFIX archive identity comes from the catalog. A newer release may reuse the same URL.
            bool sameDownload = job.Entry.IsSameDownload(entry) && (entry.SourceId != Ff9ModCatalog.SourceId || entry.CompareVersion(job.Entry.Version) == 0);
            jobs[id] = job with
            {
                Entry = entry,
                Phase = ModDownloadPhase.Queued,
                CompletedBytes = sameDownload ? job.CompletedBytes : 0,
                TotalBytes = sameDownload ? job.TotalBytes : null,
                ArchivePath = sameDownload ? job.ArchivePath : null,
                Sha256 = sameDownload ? job.Sha256 : null,
                HttpStatus = null,
                ErrorCode = null,
                Message = null,
                Details = null,
                ReusedArchive = false
            };
            Start(id);
        }
        return true;
    }

    public string? GetCompletedPath(Guid id) => jobs.TryGetValue(id, out DownloadJobSnapshot? job) && job.Phase == ModDownloadPhase.ReadyToInstall ? job.ArchivePath : null;

    internal Task EnsurePersistedAsync(Guid id) => SaveAsync(id);

    internal async Task ClearInstallIntentAsync(Guid id)
    {
        lock (commandGate)
        {
            if (!jobs.TryGetValue(id, out DownloadJobSnapshot? job) || !job.InstallAfterDownload)
            {
                return;
            }
            jobs.AddOrUpdate(id, job, (_, current) => current with { InstallAfterDownload = false, CatalogInstall = null });
            Interlocked.Increment(ref revision);
        }
        await SaveAsync(id).ConfigureAwait(false);
    }

    private void Stop(Guid id, ModDownloadPhase phase)
    {
        if (!jobs.TryGetValue(id, out DownloadJobSnapshot? job) || job.Phase == ModDownloadPhase.ReadyToInstall && phase != ModDownloadPhase.Cancelled)
        {
            return;
        }
        jobs.AddOrUpdate(id, job, (_, current) => current with
        {
            Phase = phase,
            BytesPerSecond = 0,
            InstallAfterDownload = phase != ModDownloadPhase.Cancelled && current.InstallAfterDownload,
            CatalogInstall = phase == ModDownloadPhase.Cancelled ? null : current.CatalogInstall
        });
        Interlocked.Increment(ref revision);
        if (running.TryGetValue(id, out CancellationTokenSource? cancellation))
        {
            cancellation.Cancel();
        }
        ObserveStorage(Task.Run(async () =>
        {
            if (phase == ModDownloadPhase.Cancelled && tasks.TryGetValue(id, out Task? pending))
            {
                await pending.ConfigureAwait(false);
            }
            await SaveAsync(id).ConfigureAwait(false);
            if (phase == ModDownloadPhase.Cancelled)
            {
                string directory = JobDirectory(id);
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) == 0)
                {
                    for (int attempt = 0; attempt < 30; attempt++)
                    {
                        if (jobs[id].Phase != ModDownloadPhase.Cancelled)
                        {
                            break;
                        }
                        try
                        {
                            foreach (string name in new[] { "package.download", "download.part", "partial.json" })
                            {
                                File.Delete(Path.Combine(directory, name));
                            }
                            break;
                        }
                        catch (IOException) when (attempt < 29)
                        {
                            await Task.Delay(100).ConfigureAwait(false);
                        }
                    }
                }
            }
        }));
    }

    private void Start(Guid id)
    {
        CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        running[id] = cancellation;
        Track(id, Task.Run(() => RunAsync(id, cancellation)));
    }

    private void Track(Guid id, Task task)
    {
        tasks[id] = task;
        Interlocked.Increment(ref revision);
        _ = task.ContinueWith(completed =>
        {
            _ = completed.Exception;
        }, TaskContinuationOptions.OnlyOnFaulted);
    }

    private async Task RunAsync(Guid id, CancellationTokenSource cancellation)
    {
        CancellationToken token = cancellation.Token;
        bool entered = false;
        try
        {
            await SaveAsync(id);
            await transferGate.WaitAsync(token);
            entered = true;
            token.ThrowIfCancellationRequested();
            DownloadJobSnapshot job = jobs[id];
            Directory.CreateDirectory(JobDirectory(id));
            string cachedPath = Path.Combine(JobDirectory(id), "package.download");
            if (job.ArchivePath == cachedPath && (job.Entry.SourceId != OfficialModCatalog.SourceId || job.Sha256 is not null) && File.Exists(cachedPath))
            {
                Update(id, state => state with { Phase = ModDownloadPhase.Verifying, ReusedArchive = true }, token);
                (bool recognized, string? digest) = await CheckDownloadAsync(job.Entry, cachedPath, job.CompletedBytes, token);
                bool matchesSize = job.TotalBytes is null || job.TotalBytes == job.CompletedBytes;
                bool matchesDigest = digest is null || string.Equals(digest, job.Sha256, StringComparison.Ordinal);
                if (!recognized || !matchesSize || !matchesDigest || !MatchesPublisher(job.Entry, job.CompletedBytes, digest))
                {
                    Update(id, state => state with { ArchivePath = null, Sha256 = null }, token);
                    throw new InvalidDataException("The downloaded cache changed. Retry to download a fresh copy.");
                }
                Update(id, state => state with { Phase = ModDownloadPhase.ReadyToInstall, Sha256 = digest, Message = "Cached download verified. Package inspection is required before installation." }, token);
                return;
            }
            for (int mirror = 0; mirror < job.Entry.Links.Count; mirror++)
            {
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        Update(id, state => state with { Phase = ModDownloadPhase.Resolving }, token);
                        await TransferAsync(id, job.Entry.Links[mirror], token);
                        return;
                    }
                    catch (Exception error) when (IsTransient(error) && attempt < 2)
                    {
                        Update(id, state => state with { Phase = ModDownloadPhase.WaitingToRetry, Message = "Connection interrupted. Retrying the saved partial download." }, token);
                        await SaveAsync(id);
                        TimeSpan delay = error.Data["RetryAfter"] is TimeSpan retryAfter ? retryAfter : TimeSpan.FromSeconds(Math.Pow(2, attempt) + Random.Shared.NextDouble());
                        await Task.Delay(delay, token);
                    }
                    catch (Exception error) when (!token.IsCancellationRequested && mirror + 1 < job.Entry.Links.Count && CanTryAnotherMirror(job.Entry, error))
                    {
                        break;
                    }
                }
            }
            throw new NotSupportedException("No supported download locations are available.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (jobs[id].Phase is not (ModDownloadPhase.Cancelled or ModDownloadPhase.Paused))
            {
                jobs.AddOrUpdate(id, _ => throw new InvalidOperationException(), (_, current) => current.Phase is ModDownloadPhase.Cancelled or ModDownloadPhase.Paused ? current : current with
                {
                    Phase = ModDownloadPhase.Paused,
                    Message = "Download paused. The partial file has been saved."
                });
            }
        }
        catch (Exception error)
        {
            if (!token.IsCancellationRequested)
            {
                jobs.AddOrUpdate(id, _ => throw new InvalidOperationException(), (_, current) => current.Phase is ModDownloadPhase.Cancelled or ModDownloadPhase.Paused ? current : current with
                {
                    Phase = error is ModDownloadActionException ? ModDownloadPhase.NeedsUserAction : ModDownloadPhase.Failed,
                    HttpStatus = error is HttpRequestException { StatusCode: { } status } ? (int)status : null,
                    ErrorCode = error switch { ModDownloadActionException => "provider-action", InvalidDataException => "invalid-response", NotSupportedException => "unsupported-provider", IOException or UnauthorizedAccessException => "storage-or-transfer", _ => "connection" },
                    Details = $"Failed phase: {jobs[id].Phase}. {DescribeFailure(error)}",
                    Message = error switch { ModDownloadActionException => "The provider requires an action in your browser.", InvalidDataException => "The package response failed validation. Retry or choose another source.", NotSupportedException => "This download provider is unsupported.", IOException => "The download could not be saved or completed. Check storage and retry.", _ => "The connection stopped responding. Your partial download has been saved." }, BytesPerSecond = 0
                });
            }
        }
        finally
        {
            try
            {
                await SaveAsync(id);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                jobs.AddOrUpdate(id, _ => throw new InvalidOperationException(), (_, current) => current.Phase is ModDownloadPhase.Cancelled or ModDownloadPhase.Paused ? current : current with
                {
                    Phase = ModDownloadPhase.Failed,
                    ErrorCode = "queue-persistence",
                    Message = "The queue state could not be saved. Check available storage."
                });
            }
            Interlocked.Increment(ref revision);
            running.TryRemove(id, out _);
            cancellation.Dispose();
            if (entered)
            {
                transferGate.Release();
            }
        }
    }

    private async Task TransferAsync(Guid id, string link, CancellationToken token)
    {
        RemoteModEntry entry = jobs[id].Entry;
        (Uri uri, bool drive) = entry.SourceId == OfficialModCatalog.SourceId
            ? (OfficialArtifactUri(entry, link), false)
            : ModDownloadTransport.DecodeLink(link);
        string directory = JobDirectory(id);
        string partialPath = Path.Combine(directory, "download.part");
        string metadataPath = Path.Combine(directory, "partial.json");
        PartialMetadata? metadata = null;
        if (File.Exists(metadataPath))
        {
            try
            {
                metadata = JsonSerializer.Deserialize<PartialMetadata>(await File.ReadAllTextAsync(metadataPath, token));
            }
            catch (JsonException)
            {
                metadata = null;
            }
        }
        long offset = metadata?.Link == link && !string.IsNullOrEmpty(metadata.Validator) && File.Exists(partialPath) ? new FileInfo(partialPath).Length : 0;
        for (int restart = 0; restart < 2; restart++)
        {
            using HttpResponseMessage response = await ModDownloadTransport.OpenAsync(client, uri, offset, metadata?.Validator, drive, token);
            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && offset > 0)
            {
                offset = 0;
                continue;
            }
            if (!response.IsSuccessStatusCode)
            {
                HttpRequestException failure = new("The download source returned an HTTP error.", null, response.StatusCode);
                TimeSpan? retryAfter = response.Headers.RetryAfter?.Delta ?? (response.Headers.RetryAfter?.Date - DateTimeOffset.UtcNow);
                if (retryAfter != null)
                {
                    failure.Data["RetryAfter"] = TimeSpan.FromSeconds(Math.Clamp(retryAfter.Value.TotalSeconds, 0, 60));
                }
                throw failure;
            }
            if (response.Content.Headers.ContentEncoding.Count > 0)
            {
                throw new InvalidDataException("Encoded responses cannot be safely resumed.");
            }
            string? validator = response.Headers.ETag is { IsWeak: false } etag ? etag.ToString() : null;
            long? total;
            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                var range = response.Content.Headers.ContentRange;
                if (offset == 0 || range == null || range.Unit != "bytes" || range.From != offset || range.To < range.From || range.Length == null || range.To != range.Length - 1 || validator == null || validator != metadata?.Validator || metadata.Total != null && range.Length != metadata.Total || response.Content.Headers.ContentLength != null && response.Content.Headers.ContentLength != range.To - range.From + 1)
                {
                    offset = 0;
                    File.Delete(metadataPath);
                    if (restart == 0)
                    {
                        continue;
                    }
                    throw new InvalidDataException("The server returned an inconsistent byte range.");
                }
                total = range.Length;
            }
            else if (response.StatusCode == HttpStatusCode.OK)
            {
                if (offset > 0)
                {
                    Update(id, state => state with { Message = "This source requires restarting the download from the beginning." }, token);
                }
                offset = 0;
                total = response.Content.Headers.ContentLength;
            }
            else
            {
                throw new InvalidDataException("Unexpected package response status.");
            }
            if (jobs[id].Entry.Official?.Latest?.Artifact is { } publisher && (total is long advertised && advertised != publisher.Size || offset > publisher.Size))
            {
                throw new InvalidDataException("The response size differs from the official catalog.");
            }
            total ??= jobs[id].Entry.Official?.Latest?.Artifact.Size;
            if (total is { } expected)
            {
                long available = new DriveInfo(Path.GetPathRoot(directory)!).AvailableFreeSpace;
                if (expected - offset > available - 64L * 1024 * 1024)
                {
                    throw new IOException("There is not enough free space for the remaining download and storage reserve.");
                }
            }
            await WriteAtomicAsync(metadataPath, new PartialMetadata(link, validator ?? "", total), token);
            Update(id, state => state with { Phase = ModDownloadPhase.Downloading, CompletedBytes = offset, TotalBytes = total }, token);
            using Stream input = await response.Content.ReadAsStreamAsync(token);
            long written = offset;
            Stopwatch stopwatch = Stopwatch.StartNew();
            long? lastPublish = null;
            using (FileStream output = new(partialPath, offset > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 131072, true))
            {
                byte[] buffer = new byte[131072];
                while (true)
                {
                    using CancellationTokenSource inactivity = CancellationTokenSource.CreateLinkedTokenSource(token);
                    inactivity.CancelAfter(TimeSpan.FromSeconds(30));
                    int count = await input.ReadAsync(buffer, inactivity.Token);
                    if (count == 0)
                    {
                        break;
                    }
                    await output.WriteAsync(buffer.AsMemory(0, count), token);
                    written += count;
                    if (total != null && written > total)
                    {
                        throw new InvalidDataException("The response exceeds its declared length.");
                    }
                    long elapsed = stopwatch.ElapsedMilliseconds;
                    if (lastPublish is null || elapsed - lastPublish >= 150)
                    {
                        double speed = (written - offset) / Math.Max(.001, stopwatch.Elapsed.TotalSeconds);
                        Update(id, state => state with { CompletedBytes = written, BytesPerSecond = speed }, token);
                        lastPublish = elapsed;
                    }
                }
                await output.FlushAsync(token);
            }
            if (written == 0 || total != null && written != total)
            {
                throw new HttpRequestException("The response ended before its declared length.");
            }
            Update(id, state => state with { Phase = ModDownloadPhase.Verifying, CompletedBytes = written, BytesPerSecond = 0 }, token);
            (bool recognized, string? digest) = await CheckDownloadAsync(entry, partialPath, written, token);
            if (!recognized)
            {
                File.Delete(metadataPath);
                throw new InvalidDataException("The response is not a recognized mod archive.");
            }
            if (!MatchesPublisher(entry, written, digest))
            {
                File.Delete(metadataPath);
                File.Delete(partialPath);
                throw new InvalidDataException("Official download size or SHA-256 does not match the catalog.");
            }
            token.ThrowIfCancellationRequested();
            string final = Path.Combine(directory, "package.download");
            File.Move(partialPath, final, true);
            Update(id, state => state with { Phase = ModDownloadPhase.ReadyToInstall, ArchivePath = final, Sha256 = digest, Message = "Downloaded. Package inspection is required before installation." }, token);
            return;
        }
        throw new InvalidDataException("The server could not safely restart this download.");
    }

    private static Uri OfficialArtifactUri(RemoteModEntry entry, string link)
    {
        if (entry.Official?.Latest?.Artifact.Url != link || !Uri.TryCreate(link, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0)
        {
            throw new InvalidDataException("Invalid official artifact URL.");
        }
        return uri;
    }

    private static async Task<(bool Recognized, string? Digest)> CheckDownloadAsync(RemoteModEntry entry, string path, long expectedLength, CancellationToken token)
    {
        bool official = entry.SourceId == OfficialModCatalog.SourceId;
        using FileStream input = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, official ? 131072 : 1, true);
        if (input.Length != expectedLength)
        {
            return (false, null);
        }
        byte[] prefix = new byte[256];
        int length = await input.ReadAtLeastAsync(prefix, prefix.Length, throwOnEndOfStream: false, token);
        if (!ModDownloadTransport.MatchesPayload(entry, prefix.AsSpan(0, length)))
        {
            return (false, null);
        }
        if (!official)
        {
            return (true, null);
        }
        input.Position = 0;
        return (true, Convert.ToHexString(await SHA256.HashDataAsync(input, token)).ToLowerInvariant());
    }

    private static bool MatchesPublisher(RemoteModEntry entry, long length, string? hash)
    {
        return entry.SourceId != OfficialModCatalog.SourceId || entry.Official?.Latest?.Artifact is { } artifact && length == artifact.Size && hash is not null && hash.Equals(artifact.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private void Update(Guid id, Func<DownloadJobSnapshot, DownloadJobSnapshot> update, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        jobs.AddOrUpdate(id, _ => throw new InvalidOperationException(), (_, state) => state.Phase is ModDownloadPhase.Paused or ModDownloadPhase.Cancelled ? state : update(state));
        Interlocked.Increment(ref revision);
    }

    private async Task SaveAsync(Guid id)
    {
        await persistenceGate.WaitAsync();
        try
        {
            Directory.CreateDirectory(JobDirectory(id));
            await WriteAtomicAsync(Path.Combine(JobDirectory(id), "job.json"), jobs[id], CancellationToken.None);
        }
        finally
        {
            persistenceGate.Release();
        }
    }

    private void ObserveStorage(Task task)
    {
        storageTasks[task] = 0;
        _ = task.ContinueWith(completed =>
        {
            _ = completed.Exception;
            storageTasks.TryRemove(completed, out _);
        }, TaskScheduler.Default);
    }

    private static async Task WriteAtomicAsync<T>(string path, T value, CancellationToken token)
    {
        string temporary = path + ".tmp";
        using (FileStream output = new(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            await JsonSerializer.SerializeAsync(output, value, cancellationToken: token);
            await output.FlushAsync(token);
            output.Flush(true);
        }
        File.Move(temporary, path, true);
    }

    private string JobDirectory(Guid id) => Path.Combine(root, id.ToString("N"));
    private static string DescribeFailure(Exception error)
    {
        string message = error.Message[..Math.Min(error.Message.Length, 4096)];
        message = System.Text.RegularExpressions.Regex.Replace(message, @"https?://[^\s]+", "[source address]", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));
        return error.GetType().Name + (error is HttpRequestException { StatusCode: { } status } ? $" (HTTP {(int)status})" : "") + ": " + message;
    }
    private static bool CanTryAnotherMirror(RemoteModEntry entry, Exception error) => IsTransient(error)
        || entry.SourceId != OfficialModCatalog.SourceId && error is HttpRequestException or ModDownloadActionException or NotSupportedException or InvalidDataException;

    private static bool IsTransient(Exception error) => error is HttpRequestException request && (request.StatusCode == null || request.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout) || error is OperationCanceledException;
    private void EnsureInitialized()
    {
        if (!initialized)
        {
            throw new InvalidOperationException("Initialize the download queue before issuing commands.");
        }
    }

    /// <summary>Cancels transfers and releases exclusive queue ownership after workers finish.</summary>
    public Task StopAsync()
    {
        lock (commandGate)
        {
            if (stopping is not null)
            {
                return stopping;
            }
            lifetime.Cancel();
            stopping = Task.Run(async () =>
            {
                try
                {
                    await Task.WhenAll(tasks.Values.Concat(storageTasks.Keys).ToArray()).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Each worker records its own durable outcome.
                }
                instanceLock?.Dispose();
                if (ownsClient)
                {
                    client.Dispose();
                }
            });
            return stopping;
        }
    }

    public void Dispose()
    {
        _ = StopAsync();
    }
}
