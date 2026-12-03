using System.Diagnostics;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class AutoPlayController
{
    private readonly AutoPlayCaptureQueue backgroundCapture = new();
    private readonly Dictionary<string, GameState> pendingCheckpointStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> pendingBundleManifests = new(StringComparer.OrdinalIgnoreCase);
    private bool waitingForCaptureStop;
    private bool backgroundCollectionQueued;
    private long captureEpoch;
    private ValueTask pendingAdvance;
    private AutoPlayStopBoundary? requestedCaptureStop;
    private const int CaptureBackpressureDepth = 3;

    internal bool BackgroundCaptureEnabled { get; set; }
    private bool UseBackgroundCapture => BackgroundCaptureEnabled && campaignStore is not null;
    internal bool CapturePending => backgroundCapture.Count != 0 || !pendingAdvance.IsCompleted;
    internal Action<DiagnosticHostPhase, long>? ObserveCapturePhase { get; init; }
    internal double MaximumSynchronousCaptureMilliseconds { get; private set; }
    internal double MaximumCurrentCheckpointVerificationMilliseconds { get; private set; }

    internal void PollBackgroundCapture() => backgroundCapture.Poll();

    private bool CaptureBackpressure => UseBackgroundCapture && (waitingForCaptureStop || backgroundCapture.Count >= CaptureBackpressureDepth);

    private void QueueOwnedBundle(string name, string snapshot, string manifest, GameState state, OwnedCaptureConfiguration configuration)
    {
        string directory = runDirectory!;
        AutoPlayCampaignStore store = campaignStore!;
        long start = Stopwatch.GetTimestamp();
        string? previousSnapshot = run.Snapshot;
        string? previousChecksum = run.SnapshotIndexSha256;
        byte[] manifestJson;
        CaptureRootSet roots;
        try
        {
            run.Snapshot = snapshot;
            run.SnapshotIndexSha256 = null;
            RetireClosedSearchSnapshots(run);
            roots = FreezeCaptureRoots(run);
            manifestJson = JsonSerializer.SerializeToUtf8Bytes(run, BeforeSnapshotJsonOptions);
        }
        finally
        {
            run.Snapshot = previousSnapshot;
            run.SnapshotIndexSha256 = previousChecksum;
            ObserveSynchronousCapture(start, DiagnosticHostPhase.AutoPlayFreezeManifest);
        }

        pendingLocationCheckpoint = false;
        long step = run.Steps;
        CaptureCollection collection = PrepareCaptureCollection();
        string manifestName = Path.GetFileName(manifest);
        pendingBundleManifests.Add(manifestName);
        if (name.StartsWith("anchor-", StringComparison.Ordinal))
        {
            preparationCaptureRoots.Add(manifestName, roots);
        }
        string? checksum = null;
        CaptureWriteBudget? budget = null;
        double verify = 0;
        backgroundCapture.Enqueue(() =>
        {
            AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(manifestJson, BeforeSnapshotJsonOptions)!;
            budget = WriteWithBudgetRetry(store, configuration, collection, available => WriteOwnedBundle(directory, snapshot, manifest, state, available, store, configuration.Ceiling, sha256 =>
            {
                checksum = sha256;
                saved.SnapshotIndexSha256 = sha256;
                return AutoPlayCampaignManifest.Encode(JsonSerializer.SerializeToUtf8Bytes(saved, BeforeSnapshotJsonOptions));
            }, milliseconds => verify = Math.Max(verify, milliseconds)));
        }, error =>
        {
            pendingBundleManifests.Remove(manifestName);
            if (error is not null)
            {
                FailBackgroundCapture(error);
                return;
            }
            run.Snapshot = snapshot;
            run.SnapshotIndexSha256 = checksum;
            campaignWriteBudget = budget;
            ObserveCheckpointVerification(verify);
            PublishBundleReceipt(name, manifest, state, roots, step);
            if (name.StartsWith("stopped-", StringComparison.Ordinal) || name.StartsWith("ending-", StringComparison.Ordinal))
            {
                ReproductionPath = manifest;
                waitingForCaptureStop = false;
                Stop();
            }
            captureDirty = true;
        });
    }

    private void QueueOwnedCheckpoint(string path, GameState state, OwnedCaptureConfiguration configuration, TaskCompletionSource<string>? identity = null)
    {
        AutoPlayCampaignStore store = campaignStore!;
        CaptureCollection collection = PrepareCaptureCollection();
        pendingCheckpointStates.Add(path, state);
        CaptureWriteBudget? budget = null;
        string? sha256 = null;
        double verify = 0;
        backgroundCapture.Enqueue(() =>
        {
            budget = WriteWithBudgetRetry(store, configuration, collection, available => AutoPlayCheckpointStore.WriteStagedState(state, path, available, configuration.Ceiling, milliseconds => verify = Math.Max(verify, milliseconds)));
            if (identity is not null)
            {
                sha256 = CheckpointHash(path);
            }
        }, error =>
        {
            pendingCheckpointStates.Remove(path);
            if (error is not null)
            {
                FailBackgroundCapture(error);
                identity?.TrySetCanceled();
                return;
            }
            campaignWriteBudget = budget;
            ObserveCheckpointVerification(verify);
            captureDirty = true;
            identity?.TrySetResult(sha256!);
        }, identity is null ? null : () => identity.TrySetCanceled());
    }

    private async ValueTask<GameState> ReadCheckpointForStep(string path)
    {
        if (!UseBackgroundCapture || pendingCheckpointStates.ContainsKey(path) || stagedAttempt is { } attempt && Path.GetFileName(path) == attempt.Name)
        {
            return ReadCheckpoint(path);
        }
        double verify = 0;
        GameState state = await ReadCaptureInBackground(() => AutoPlayCheckpointStore.Load(path, milliseconds => verify = milliseconds));
        ObserveCheckpointVerification(verify);
        return state;
    }

    private async ValueTask<T> ReadCaptureInBackground<T>(Func<T> read)
    {
        if (!UseBackgroundCapture)
        {
            return read();
        }
        using IDisposable suspended = idleDeadline.Suspend();
        long epoch = captureEpoch;
        T value = await Task.Run(read);
        if (epoch != captureEpoch)
        {
            throw new OperationCanceledException("The automatic play recovery session has closed.");
        }
        return value;
    }

    private string QueueNamedBoundary(string name, GameState state, OwnedCaptureConfiguration configuration, bool interrupted, Action<string, Exception?> complete)
    {
        AutoPlayCampaignStore store = campaignStore!;
        string snapshot = NewCaptureName(name + ".json");
        string manifest = Path.ChangeExtension(snapshot, ".run.json");
        string path = Path.Combine(store.Directory, manifest);
        string[] dependencies = CaptureDependencies(run).ToArray();
        var attempt = stagedAttempt;
        CaptureCollection collection = PrepareCaptureCollection();
        string? previousSnapshot = run.Snapshot;
        string? previousChecksum = run.SnapshotIndexSha256;
        string? priorInterrupted = run.InterruptedFieldCallbackEntry;
        long start = Stopwatch.GetTimestamp();
        byte[] manifestJson;
        try
        {
            run.Snapshot = snapshot;
            run.SnapshotIndexSha256 = null;
            if (interrupted)
            {
                run.InterruptedFieldCallbackEntry = Path.GetFileName(latestBundleManifest) ?? CaptureAlias;
            }
            manifestJson = JsonSerializer.SerializeToUtf8Bytes(run, BeforeSnapshotJsonOptions);
        }
        finally
        {
            run.Snapshot = previousSnapshot;
            run.SnapshotIndexSha256 = previousChecksum;
            run.InterruptedFieldCallbackEntry = priorInterrupted;
            ObserveSynchronousCapture(start, DiagnosticHostPhase.AutoPlayFreezeManifest);
        }

        CaptureWriteBudget? budget = null;
        double verify = 0;
        backgroundCapture.Enqueue(() =>
        {
            AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(manifestJson, BeforeSnapshotJsonOptions)!;
            if (saved.BattleLossRecoveryManifest is { } recovery && !File.Exists(Path.Combine(store.Directory, recovery)))
            {
                saved.BattleLossRecoveryManifest = null;
                collection.Manifests.Remove(recovery);
            }
            budget = WriteWithBudgetRetry(store, configuration, collection, available => WriteNamedBoundaryBundle(store.Directory, snapshot, manifest, state, available, shared: true, configuration.Ceiling, dependencies, attempt, checksum =>
            {
                saved.SnapshotIndexSha256 = checksum;
                return AutoPlayCampaignManifest.Encode(JsonSerializer.SerializeToUtf8Bytes(saved, BeforeSnapshotJsonOptions));
            }, milliseconds => verify = Math.Max(verify, milliseconds)));
        }, error =>
        {
            if (error is null)
            {
                campaignWriteBudget = budget;
                ObserveCheckpointVerification(verify);
                captureDirty = true;
            }
            complete(path, error);
        });
        return path;
    }

    private void QueueFailureDiagnostic(string directory, string details, OwnedCaptureConfiguration configuration)
    {
        string path = Path.Combine(directory, NewCaptureName("failure.txt"));
        backgroundCapture.Enqueue(() =>
        {
            CaptureWriteBudget budget = CreateOwnedCaptureBudget(directory, configuration, shared: true);
            if (System.Text.Encoding.UTF8.GetByteCount(details) <= budget.Remaining)
            {
                AtomicWrite(path, details);
            }
        }, _ => { });
    }

    private static CaptureWriteBudget WriteWithBudgetRetry(AutoPlayCampaignStore store, OwnedCaptureConfiguration configuration, CaptureCollection collection, Action<CaptureWriteBudget> write)
    {
        CaptureWriteBudget budget = CreateOwnedCaptureBudget(store.Directory, configuration, shared: true);
        try
        {
            write(budget);
        }
        catch (IOException) when (budget.Exhausted)
        {
            CollectBackground(store, collection);
            budget = CreateOwnedCaptureBudget(store.Directory, configuration, shared: true);
            write(budget);
        }
        return budget;
    }

    private void MaintainBackgroundCapture(bool deferWhileHeadroom)
    {
        if (backgroundCollectionQueued || backgroundCapture.Count != 0)
        {
            return;
        }
        if (deferWhileHeadroom && campaignWriteBudget is { Remaining: >= CampaignCollectionWorkingHeadroom })
        {
            captureDirty = false;
            campaignCollectionDeferred = true;
            return;
        }
        AutoPlayCampaignStore store = campaignStore!;
        CaptureCollection collection = PrepareCaptureCollection();
        backgroundCollectionQueued = true;
        captureDirty = false;
        campaignCollectionDeferred = false;
        backgroundCapture.Enqueue(() => CollectBackground(store, collection), error =>
        {
            backgroundCollectionQueued = false;
            if (error is not null)
            {
                FailBackgroundCapture(error);
            }
        });
    }

    private static void CollectBackground(AutoPlayCampaignStore store, CaptureCollection collection)
    {
        HashSet<string> retained = new(collection.Retained, StringComparer.OrdinalIgnoreCase);
        if (collection.UnpublishedAttempt is { } staged && !File.Exists(Path.Combine(store.Directory, staged)))
        {
            retained.Remove(staged);
        }
        store.Collect(retained, new(collection.Manifests, StringComparer.OrdinalIgnoreCase), collection.Source, collection.HasPublished);
    }

    private void ObserveSynchronousCapture(long started, DiagnosticHostPhase phase)
    {
        long elapsed = Stopwatch.GetTimestamp() - started;
        MaximumSynchronousCaptureMilliseconds = Math.Max(MaximumSynchronousCaptureMilliseconds, elapsed * (1000d / Stopwatch.Frequency));
        ObserveCapturePhase?.Invoke(phase, elapsed);
    }

    internal void ObserveCheckpointVerification(double milliseconds)
    {
        MaximumCurrentCheckpointVerificationMilliseconds = Math.Max(MaximumCurrentCheckpointVerificationMilliseconds, milliseconds);
    }

    private void FailBackgroundCapture(Exception error)
    {
        waitingForCaptureStop = false;
        Running = false;
        Paused = false;
        stopAfterCurrentBattle = false;
        Error = error.ToString();
        run.Error = Error;
        Status = StatusFormat("failed", "Failed at step {0}: {1}", run.Steps, error.Message);
        ReproductionPath = latestBundleManifest ?? ReproductionPath;
        pendingCheckpointStates.Clear();
        Dispose();
    }
}
