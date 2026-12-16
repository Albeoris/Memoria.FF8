using System.Globalization;
using System.IO.Enumeration;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record AutoPlayRecentAction(long Step, int Field, string Scene, string Action);

internal sealed partial class AutoPlayRunState
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InterruptedFieldCallbackEntry { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BattleLossRecoveryManifest { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HashSet<string>? RetainedPreparationCheckpoints { get; set; }
}

internal sealed partial class AutoPlayController
{
    internal string? DiagnosticFailurePath { get; private set; }

    private bool captureDirty;
    private bool campaignCollectionDeferred;
    private CaptureWriteBudget? campaignWriteBudget;
    private const long CampaignCollectionWorkingHeadroom = 16L * 1024 * 1024;
    private bool pendingLocationCheckpoint;
    internal const int DefaultCaptureBudgetMiB = 128;
    internal int CaptureBudgetMiB { get; init; } = DefaultCaptureBudgetMiB;
    internal bool RetainPreparationCheckpoints { get; init; }
    private sealed record CaptureRootSet(string[] Dependencies, string? Snapshot);
    private CaptureRootSet? bundleCaptureRoots;
    private CaptureRootSet? combatRecoveryRoots;
    private (string Occurrence, long Step, long? Frame)? latestBattleSource;
    private readonly Dictionary<string, CaptureRootSet> preparationCaptureRoots = new(StringComparer.OrdinalIgnoreCase);
    private string? fireCavernPreTrialManifest;
    private string? fireCavernHighWaterManifest;
    private int fireCavernHighWaterRank;
    private (string Name, GameState State)? stagedAttempt;
    private readonly record struct OwnedCaptureConfiguration(long Ceiling, string Root, string Grant);
    private AutoPlayCampaignStore? campaignStore;
    private string? campaignSource;
    private long campaignSourceStep;
    private string[] campaignSourceResults = [];
    private string CaptureAlias => campaignStore?.Alias ?? "latest.run.json";

    private string NewCaptureName(string name) => campaignStore?.NextName(name) ?? name;

    public void Dispose()
    {
        captureEpoch++;
        Task? audit = captureClosureAudit?.Cancel();
        captureClosureAudit = null;
        backgroundCapture.Close(campaignStore, audit);
        pendingCheckpointStates.Clear();
        pendingBundleManifests.Clear();
        campaignStore = null;
    }

    private void BeginCaptureSession(string defaultName, string? source = null, string? sourceJson = null, string? standaloneSnapshot = null, AutoPlayRunState? resume = null)
    {
        Dispose();
        campaignSource = null;
        campaignSourceStep = 0;
        campaignSourceResults = [];
        string? shared = Environment.GetEnvironmentVariable("MEMORIA_FF8_AUTOPLAY_CAMPAIGN_STORE");
        if (shared is null)
        {
            runDirectory = Path.Combine(outputDirectory, defaultName);
            Directory.CreateDirectory(runDirectory);
            return;
        }
        OwnedCaptureConfiguration owned = ReadOwnedCaptureConfiguration() ?? throw new IOException("Campaign checkpoint reuse requires a bounded owner grant.");
        string lineage = Environment.GetEnvironmentVariable("MEMORIA_FF8_AUTOPLAY_CAMPAIGN_LINEAGE") ?? throw new IOException("Campaign checkpoint reuse requires an owner lineage.");
        AutoPlayCampaignStore store = AutoPlayCampaignStore.Open(shared, owned.Root, lineage);
        campaignStore = store;
        try
        {
            string? pin = Environment.GetEnvironmentVariable("MEMORIA_FF8_AUTOPLAY_CAMPAIGN_PIN");
            if (standaloneSnapshot is not null && store.Contains(standaloneSnapshot))
            {
                string owner = store.RequireLocalName(pin ?? throw new IOException("A campaign snapshot requires its owning manifest pin."));
                string ownerPath = Path.Combine(store.Directory, owner);
                var (resolved, json) = AutoPlayCampaignStore.ReadManifest(ownerPath);
                AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(json, JsonOptions) ?? throw new InvalidDataException("Empty snapshot owner manifest.");
                string name = store.RequireLocalName(Path.GetFileName(standaloneSnapshot));
                if (resolved != ownerPath || !CaptureDependencies(saved).Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("The owning manifest does not reference the selected campaign snapshot.");
                }
                campaignSource = store.RequireSource(ownerPath, json);
            }
            else if (source is not null && store.Contains(source))
            {
                campaignSource = store.RequireSource(source, sourceJson ?? throw new InvalidDataException("The campaign source manifest is missing."));
            }
            else if (store.HasHistory)
            {
                throw new IOException("An existing campaign store must resume from one of its local manifests.");
            }
            if (campaignSource is not null && pin is null && resume?.SnapshotIndexSha256 is not null &&
                ReadOwnedCaptureBudget(store.Directory, owned).Remaining >= CampaignCollectionWorkingHeadroom)
            {
                // Resume streams and verifies the selected state. Keep every other root until
                // collection is needed and the entire retained closure can be verified before deletion.
                foreach (string dependency in CaptureDependencies(resume))
                {
                    store.RequireLocalName(dependency);
                }
                if (resume.InterruptedFieldCallbackEntry is { } fallback)
                {
                    store.RequireLocalName(fallback);
                }
                campaignCollectionDeferred = true;
                runDirectory = store.Directory;
                return;
            }
            HashSet<string> manifests = new(StringComparer.OrdinalIgnoreCase);
            if (pin is not null)
            {
                manifests.Add(pin);
            }
            store.Collect(new(StringComparer.OrdinalIgnoreCase), manifests, campaignSource, hasPublished: false);
            if (pin is not null)
            {
                store.Pin(pin);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
        runDirectory = store.Directory;
    }

    internal static long? ReadOwnedCaptureCeiling(string? ceiling, string? ownerRoot, string? grantedBytes)
    {
        if (ceiling is null)
        {
            return null;
        }
        if (ownerRoot is null || !Path.IsPathFullyQualified(ownerRoot) ||
            !long.TryParse(ceiling, NumberStyles.None, CultureInfo.InvariantCulture, out long limit) || limit <= 0 ||
            !long.TryParse(grantedBytes, NumberStyles.None, CultureInfo.InvariantCulture, out long grant) || limit > grant)
        {
            throw new IOException("The automatic exploration capture budget requires a positive byte ceiling within its explicit owner grant.");
        }
        return limit;
    }

    private static OwnedCaptureConfiguration? ReadOwnedCaptureConfiguration()
    {
        string? ceiling = Environment.GetEnvironmentVariable("MEMORIA_FF8_AUTOPLAY_CAPTURE_BUDGET_BYTES");
        string? owner = Environment.GetEnvironmentVariable("MEMORIA_FF8_AUTOPLAY_CAPTURE_OWNER_ROOT");
        string? grant = Environment.GetEnvironmentVariable("MEMORIA_FF8_AUTOPLAY_FAILURE_CAPTURE_HEADROOM_BYTES");
        return ReadOwnedCaptureCeiling(ceiling, owner, grant) is long bytes ? new(bytes, owner!, grant!) : null;
    }

    private CaptureWriteBudget ReadOwnedCaptureBudget(string directory, OwnedCaptureConfiguration configuration, string? additionalDestination = null)
    {
        CaptureWriteBudget budget = CreateOwnedCaptureBudget(directory, configuration, campaignStore is not null, additionalDestination);
        if (campaignStore is not null && additionalDestination is null)
        {
            campaignWriteBudget = budget;
        }
        return budget;
    }

    private static CaptureWriteBudget CreateOwnedCaptureBudget(string directory, OwnedCaptureConfiguration configuration, bool shared, string? additionalDestination = null)
    {
        // A reusable store's local ceiling is independent of the aggregate owner grant.
        string grant = shared ? configuration.Grant : configuration.Ceiling.ToString(CultureInfo.InvariantCulture);
        return new(LimitFailureCaptureBytes(additionalDestination ?? directory, configuration.Ceiling, configuration.Root, grant, allowOwnerDirectory: additionalDestination is not null, campaignDirectory: shared ? directory : null));
    }

    internal void SaveOwnedBundle(string directory, string snapshot, string manifest, GameState state, CaptureWriteBudget budget)
    {
        string? previousSnapshot = run.Snapshot;
        string? previousIndexSha256 = run.SnapshotIndexSha256;
        try
        {
            run.Snapshot = snapshot;
            RetireClosedSearchSnapshots(run);
            WriteOwnedBundle(directory, snapshot, manifest, state, budget, campaignStore, ReadOwnedCaptureConfiguration()?.Ceiling, checksum =>
            {
                run.SnapshotIndexSha256 = checksum;
                return SerializeOwnedManifest();
            });
        }
        catch
        {
            run.Snapshot = previousSnapshot;
            run.SnapshotIndexSha256 = previousIndexSha256;
            throw;
        }
    }

    private static void WriteOwnedBundle(string directory, string snapshot, string manifest, GameState state, CaptureWriteBudget budget, AutoPlayCampaignStore? store, long? ceiling, Func<string?, byte[]> encodeManifest, Action<double>? recordVerification = null)
    {
        string stage = Path.Combine(directory, ".bundle-" + Guid.NewGuid().ToString("N"));
        string statePath = Path.Combine(directory, snapshot);
        string latestName = store?.Alias ?? "latest.run.json";
        bool statePublished = false;
        bool manifestPublished = false;
        List<string> publishedBlocks = [];
        Directory.CreateDirectory(stage);
        try
        {
            string? snapshotChecksum = null;
            string stagedSnapshot = Path.Combine(stage, snapshot);
            if (store is not null)
            {
                AutoPlayCheckpointStore.StageState(state, stagedSnapshot, directory, budget, ceiling!.Value, recordVerification);
                snapshotChecksum = AutoPlayCheckpointStore.IndexSha256(stagedSnapshot);
            }
            else
            {
                using FileStream file = new(stagedSnapshot, FileMode.CreateNew, FileAccess.ReadWrite);
                using Stream bounded = budget.Limit(file);
                new GameSession(state).SaveCompactSnapshot(bounded);
                file.Flush(true);
            }
            byte[] content = encodeManifest(snapshotChecksum);
            byte[] aliasContent = store?.CreateAliasReference(Path.GetFileName(manifest), content) ?? content;
            budget.Reserve((long)content.Length + aliasContent.Length);
            string stagedManifest = Path.Combine(stage, Path.GetFileName(manifest));
            string stagedLatest = Path.Combine(stage, latestName);
            WriteStagedManifest(stagedManifest, content);
            WriteStagedManifest(stagedLatest, aliasContent);
            AutoPlayCheckpointStore.PublishStagedBlocks(stage, directory, publishedBlocks);
            File.Move(stagedSnapshot, statePath);
            statePublished = true;
            File.Move(stagedManifest, manifest);
            manifestPublished = true;
            CommitCheckpointFile(stagedLatest, Path.Combine(directory, latestName));
        }
        catch
        {
            if (manifestPublished)
            {
                File.Delete(manifest);
            }
            if (statePublished)
            {
                File.Delete(statePath);
            }
            foreach (string block in publishedBlocks)
            {
                File.Delete(block);
            }
            throw;
        }
        finally
        {
            try
            {
                Directory.Delete(stage, recursive: true);
            }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
            {
                // A staging cleanup failure cannot invalidate a published manifest.
            }
        }
    }

    private static void WriteStagedManifest(string path, ReadOnlySpan<byte> content)
    {
        using FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write);
        stream.Write(content);
        stream.Flush(true);
    }

    private byte[] SerializeOwnedManifest()
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(run, BeforeSnapshotJsonOptions);
        return campaignStore is null ? json : AutoPlayCampaignManifest.Encode(json);
    }

    private static CaptureRootSet FreezeCaptureRoots(AutoPlayRunState state) => new(CaptureDependencies(state).ToArray(), state.Snapshot);

    private void ResetCaptureRoots()
    {
        campaignCollectionDeferred = false;
        campaignWriteBudget = null;
        bundleCaptureRoots = null;
        preparationCaptureRoots.Clear();
        fireCavernPreTrialManifest = null;
        fireCavernHighWaterManifest = null;
        fireCavernHighWaterRank = 0;
        stagedAttempt = null;
        pendingLocationCheckpoint = false;
        DiagnosticFailurePath = null;
        CombatLossCheckpoint = null;
        battleRecovery = null;
        combatRecoveryRoots = null;
        latestBattleSource = null;
    }

    private static long? ReadBattleRecoveryFrame(GameState state) => state.Scene == SceneKind.WorldMap ? state.World?.Frame : state.EventState?.GetProperty("Frame").GetInt64();

    private void ReleaseCombatRecovery()
    {
        battleRecovery = null;
        combatRecoveryRoots = null;
        captureDirty = true;
    }

    private void RetainCombatRecovery(GameWorld world, BattleEncounterOccurrence occurrence)
    {
        if (battleRecovery is { } prior)
        {
            if (prior.Occurrence == occurrence.OccurrenceId)
            {
                return;
            }
            ReleaseCombatRecovery();
        }

        string directory = runDirectory!;
        long? frame = session.State.Scene == SceneKind.WorldMap ? session.State.World?.Frame : world.Events.Frame;
        if (latestBattleSource == (occurrence.OccurrenceId, run.Steps, frame) && latestBundleManifest is { } latest && bundleCaptureRoots is { } roots)
        {
            battleRecovery = (occurrence.OccurrenceId, latest);
            combatRecoveryRoots = roots;
            return;
        }

        try
        {
            GameState before = CaptureState(world);
            if (before.PendingBattleEncounter != occurrence)
            {
                throw new InvalidDataException("The pending battle no longer matches its native recovery checkpoint.");
            }
            string name = $"before-battle-{run.Steps:D10}";
            string manifest;
            if (UseBackgroundCapture)
            {
                manifest = QueueNamedBoundary(name, before, ReadOwnedCaptureConfiguration()!.Value, interrupted: false, (path, error) =>
                {
                    if (error is not null)
                    {
                        if (battleRecovery?.Path == path)
                        {
                            ReleaseCombatRecovery();
                        }
                        if (ReproductionPath == path)
                        {
                            ReproductionPath = latestBundleManifest;
                            Status += " The pending encounter checkpoint could not be saved.";
                        }
                        RecordRecentAction($"Pending battle checkpoint unavailable: {error.Message}");
                    }
                });
            }
            else
            {
                CaptureWriteBudget budget = ReadFailureCaptureBudget(directory);
                RequireNamedBoundaryBudget(budget);
                manifest = SaveNamedBoundaryBundle(directory, name, before, budget, interrupted: false);
            }
            battleRecovery = (occurrence.OccurrenceId, manifest);
            string snapshot = Path.GetFileName(manifest)[..^".run.json".Length] + ".json";
            combatRecoveryRoots = new(CaptureDependencies(run).Where(path => path != run.Snapshot).ToArray(), snapshot);
            captureDirty = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            RecordRecentAction($"Pending battle checkpoint unavailable: {exception.Message}");
        }
    }

    private void PreserveCombatLoss(string? recovery)
    {
        string directory = runDirectory!;
        try
        {
            GameState terminal = CaptureFailureState(null);
            if (ReadFreshCombatDefeat(terminal) is null || HasInterruptedFieldCallback(terminal.EventState) || HasInterruptedFieldCallback(terminal.DepartingFieldState))
            {
                throw new InvalidDataException("The tactical snapshot does not contain the completed native combat loss boundary.");
            }
            run.BattleLossRecoveryManifest = Path.GetFileName(recovery);
            string name = $"failure-battle-loss-{run.Steps:D10}";
            if (UseBackgroundCapture)
            {
                QueueNamedBoundary(name, terminal, ReadOwnedCaptureConfiguration()!.Value, interrupted: false, (path, error) =>
                {
                    if (error is null)
                    {
                        CombatLossCheckpoint = path;
                    }
                    else
                    {
                        Status += $" The exact loss could not be saved: {error.Message}";
                    }
                });
            }
            else
            {
                CaptureWriteBudget budget = ReadFailureCaptureBudget(directory);
                RequireNamedBoundaryBudget(budget);
                CombatLossCheckpoint = SaveNamedBoundaryBundle(directory, name, terminal, budget, interrupted: false);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            Status += $" The exact loss could not be saved: {exception.Message}";
        }
        finally
        {
            run.BattleLossRecoveryManifest = null;
        }
    }

    private void RetainFireCavernRecovery(string name, string manifest, GameState state, CaptureRootSet roots)
    {
        bool postBattle = name.StartsWith("battle-return-", StringComparison.Ordinal);
        if (!RetainPreparationCheckpoints || !StrategicCombatEnabled || state.Scene != SceneKind.Field || ReadStoryWord(state) is < 17 or >= 30 ||
            state.PendingBattleEncounter is not null || state.RandomEncounters?.Pending is not null ||
            (!postBattle && !name.StartsWith("entry-", StringComparison.Ordinal) && name != "resume-start"))
        {
            return;
        }

        string manifestName = Path.GetFileName(manifest);
        if (state.FieldId == 129 && state.ExamTimer?.DisplayEnabled != true)
        {
            if (fireCavernPreTrialManifest is null)
            {
                fireCavernPreTrialManifest = manifestName;
                preparationCaptureRoots.Add(manifestName, roots);
            }
            return;
        }

        // Preserve ordinary forward progress with time for another battle. Capturing never changes the native countdown.
        const int minimumRecoverySeconds = 180;
        int depth = state.FieldId switch
        {
            >= 131 and <= 135 => state.FieldId - 130,
            130 => 6,
            _ => 0
        };
        int rank = depth * 2 + (postBattle ? 1 : 0);
        if (depth == 0 || rank <= fireCavernHighWaterRank ||
            state.ExamTimer is not { DisplayEnabled: true, Event182Mask4: true } timer ||
            timer.Alternatives.Any(alternative => alternative.Remaining < minimumRecoverySeconds))
        {
            return;
        }

        if (fireCavernHighWaterManifest is not null)
        {
            preparationCaptureRoots.Remove(fireCavernHighWaterManifest);
        }
        fireCavernHighWaterManifest = manifestName;
        fireCavernHighWaterRank = rank;
        preparationCaptureRoots.Add(manifestName, roots);
    }

    internal bool RetainPreparationCheckpoint(string milestone, Func<GameState> capture)
    {
        if (!RetainPreparationCheckpoints || run.RetainedPreparationCheckpoints?.Contains(milestone) == true)
        {
            return false;
        }

        using IDisposable suspended = idleDeadline.Suspend();
        GameState snapshot = capture();
        RequireDurableAutoPlayState(snapshot);
        HashSet<string> checkpoints = run.RetainedPreparationCheckpoints ??= new(StringComparer.Ordinal);
        checkpoints.Add(milestone);
        try
        {
            string manifest = SaveBundle($"anchor-{milestone}-{run.Steps:D10}", snapshot);
            if (!UseBackgroundCapture)
            {
                preparationCaptureRoots.Add(Path.GetFileName(manifest), bundleCaptureRoots!);
            }
        }
        catch
        {
            checkpoints.Remove(milestone);
            throw;
        }
        return true;
    }

    private void RetainClassroomPreparationCheckpoint(GameWorld world)
    {
        GameState state = session.State;
        if (!RetainPreparationCheckpoints || state.Scene != SceneKind.Field || !world.HasCurrentFieldAllocation || world.HasPendingBattle || ReadStoryWord(state) != 14)
        {
            return;
        }
        if (state.FieldId == 232 && world.Events.IsUserControlEnabled)
        {
            RetainPreparationCheckpoint("classroom", () => CaptureState(world));
        }
        else if (state.FieldId == 235 && world.Events.EventMemory.Read(1024, 1).Values is [2] && world.Events.EventMemory.Read(1025, 1).Values is [0])
        {
            RetainPreparationCheckpoint("classroom-terminal", () => CaptureState(world));
        }
    }

    internal static bool EnteredLocation(GameState before, GameState after)
    {
        return after.Scene is SceneKind.Field or SceneKind.WorldMap
            && (before.FieldId != after.FieldId
                || (before.Scene == SceneKind.WorldMap) != (after.Scene == SceneKind.WorldMap)
                || after.Scene == SceneKind.Field && after.EventState is null && !ReferenceEquals(before.FieldLoadContext, after.FieldLoadContext));
    }

    private void SaveLocationEntry()
    {
        if (pendingLocationCheckpoint && (!UseBackgroundCapture || backgroundCapture.Count == 0))
        {
            SaveBundle($"entry-{run.Steps:D10}", CaptureState());
        }
    }

    internal string StageAttempt(string name, GameState state)
    {
        // The rejected variant no longer owns the active attempt. A search that
        // still references its source keeps it through the regular dependencies.
        run.ActiveBeforeCheckpoint = null;
        MaterializeAttempt();
        name = NewCaptureName(name);
        stagedAttempt = (name, state);
        return name;
    }

    private void MaterializeAttempt()
    {
        if (stagedAttempt is { } staged && CaptureDependencies(run).Contains(staged.Name, StringComparer.OrdinalIgnoreCase))
        {
            string path = Path.Combine(runDirectory!, staged.Name);
            if (!pendingCheckpointStates.ContainsKey(path) && !File.Exists(path))
            {
                SaveGame(path, staged.State);
            }
        }
    }

    private void RecordRecentAction(string action)
    {
        Memoria.AutoPlay.AutoPlayRecording.AppendRecent(run.RecentActions, new AutoPlayRecentAction(run.Steps, session.State.FieldId, session.State.Scene.ToString(), Memoria.AutoPlay.AutoPlayRecording.LimitActionText(action)));
    }

    private void PreserveFailureCapture(Exception exception, bool duringBattle)
    {
        if (runDirectory is not string directory)
        {
            return;
        }

        using IDisposable suspended = idleDeadline.Suspend();
        if (UseBackgroundCapture)
        {
            if (duringBattle)
            {
                Status += ReproductionPath is null ? " No durable checkpoint is available." : " Resume from the last saved checkpoint before the battle.";
            }
            else
            {
                try
                {
                    GameState failure = CaptureFailureState(exception);
                    bool interrupted = HasInterruptedFieldCallback(failure.EventState) || HasInterruptedFieldCallback(failure.DepartingFieldState);
                    QueueNamedBoundary($"failure-{run.Steps:D10}", failure, ReadOwnedCaptureConfiguration()!.Value, interrupted, (manifest, error) =>
                    {
                        if (error is not null)
                        {
                            Status += $" Exact failure snapshot unavailable. Location checkpoint: {ReproductionPath ?? "unavailable"}. Capture error: {error.Message}";
                        }
                        else if (interrupted)
                        {
                            DiagnosticFailurePath = manifest;
                            Status += " The exact snapshot records an interrupted field callback. Resume from the location checkpoint.";
                        }
                        else
                        {
                            ReproductionPath = manifest;
                        }
                    });
                }
                catch (Exception captureError)
                {
                    Status += $" Exact failure snapshot unavailable. Location checkpoint: {ReproductionPath ?? "unavailable"}. Capture error: {captureError.Message}";
                }
            }
            QueueFailureDiagnostic(directory, FailureDiagnosticText(exception), ReadOwnedCaptureConfiguration()!.Value);
            return;
        }
        CaptureWriteBudget? budget = null;
        if (duringBattle)
        {
            Status += ReproductionPath is null ? " No durable checkpoint is available." : " Resume from the last saved checkpoint before the battle.";
        }
        else
        {
            try
            {
                budget = ReadFailureCaptureBudget(directory);
                (string manifest, bool interruptedCallback) = SaveFailureBundle(directory, exception, budget);
                if (interruptedCallback)
                {
                    DiagnosticFailurePath = manifest;
                    Status += " The exact snapshot records an interrupted field callback. Resume from the location checkpoint.";
                }
                else
                {
                    ReproductionPath = manifest;
                }
            }
            catch (Exception captureError)
            {
                Status += $" Exact failure snapshot unavailable. Location checkpoint: {ReproductionPath ?? "unavailable"}. Capture error: {captureError.Message}";
            }
        }

        try
        {
            string details = FailureDiagnosticText(exception);
            budget ??= ReadFailureCaptureBudget(directory);
            if (Encoding.UTF8.GetByteCount(details) <= budget.Remaining)
            {
                AtomicWrite(Path.Combine(directory, NewCaptureName("failure.txt")), details);
            }
        }
        catch (Exception saveError) when (saveError is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // The reproduction path still points to the last successfully published bundle.
        }
    }

    private string FailureDiagnosticText(Exception exception)
    {
        const int maximumDiagnosticText = 8192;
        string text = Status + Environment.NewLine + Error;
        return string.Join(Environment.NewLine, text[..Math.Min(text.Length, maximumDiagnosticText)], JsonSerializer.Serialize((exception as EventScriptException)?.FaultContext, BeforeSnapshotJsonOptions), JsonSerializer.Serialize(run.RecentActions, BeforeSnapshotJsonOptions));
    }

    private CaptureWriteBudget ReadFailureCaptureBudget(string directory, string? additionalDestination = null)
    {
        if (ReadOwnedCaptureConfiguration() is { } owned)
        {
            return ReadOwnedCaptureBudget(directory, owned, additionalDestination);
        }
        long remaining = RemainingCaptureBytes(directory, CaptureBudgetMiB * 1024L * 1024L);
        return new CaptureWriteBudget(LimitFailureCaptureBytes(additionalDestination ?? directory, remaining,
            Environment.GetEnvironmentVariable("MEMORIA_FF8_AUTOPLAY_CAPTURE_OWNER_ROOT"),
            Environment.GetEnvironmentVariable("MEMORIA_FF8_AUTOPLAY_FAILURE_CAPTURE_HEADROOM_BYTES"), allowOwnerDirectory: additionalDestination is not null));
    }

    internal static long LimitFailureCaptureBytes(string directory, long localAllowance, string? ownerRoot, string? grantedBytes, bool allowOwnerDirectory = false, string? campaignDirectory = null)
    {
        if (ownerRoot is null && grantedBytes is null)
        {
            return Math.Max(0, localAllowance);
        }
        if (ownerRoot is null || !Path.IsPathFullyQualified(ownerRoot) ||
            !long.TryParse(grantedBytes, NumberStyles.None, CultureInfo.InvariantCulture, out long allowance))
        {
            throw new IOException("Invalid owner or byte allowance for failure capture.");
        }
        ownerRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ownerRoot));
        string relative = Path.GetRelativePath(ownerRoot, directory);
        if (Path.IsPathRooted(relative) || relative == ".." || (relative == "." && !allowOwnerDirectory) || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new IOException("The failure capture is outside its granted owner directory.");
        }
        for (DirectoryInfo? current = new(directory); current is not null && current.FullName.Length >= ownerRoot.Length; current = current.Parent)
        {
            if ((current.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("A failure capture owner path cannot follow a redirected directory.");
            }
        }
        (long used, long campaignUsed) = MeasureCaptureBytes(ownerRoot, owned: true, campaignDirectory);
        return Math.Max(0, Math.Min(localAllowance - campaignUsed, allowance - used));
    }

    private static (long Total, long Campaign) MeasureCaptureBytes(string root, bool owned, string? campaignDirectory = null)
    {
        // Take a fresh measurement for each write. Use the lengths from enumeration so each
        // block contributes to both ceilings without opening a second path or caching usage.
        EnumerationOptions options = new() { AttributesToSkip = 0, IgnoreInaccessible = false };
        (string? Child, long Length) ReadEntry(ref FileSystemEntry entry)
        {
            try
            {
                if (owned && (entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException("A failure capture owner cannot contain redirected entries.");
                }
                return entry.IsDirectory ? (entry.ToFullPath(), 0) : (null, entry.Length);
            }
            catch (FileNotFoundException) when (owned)
            {
                // A consumed control file can disappear while the runner is waiting for the error receipt.
                return default;
            }
        }

        long total = 0;
        long campaign = 0;
        bool foundCampaign = false;
        Stack<(string Path, bool InCampaign)> pending = new();
        pending.Push((root, false));
        while (pending.TryPop(out var folder))
        {
            long bytes = 0;
            foreach ((string? child, long length) in new FileSystemEnumerable<(string?, long)>(folder.Path, ReadEntry, options))
            {
                if (child is not null)
                {
                    bool inCampaign = folder.InCampaign || campaignDirectory is not null && Path.GetRelativePath(campaignDirectory, child) == ".";
                    pending.Push((child, inCampaign));
                }
                else
                {
                    bytes = checked(bytes + length);
                }
            }
            total = checked(total + bytes);
            if (folder.InCampaign)
            {
                foundCampaign = true;
                campaign = checked(campaign + bytes);
            }
        }
        if (campaignDirectory is not null && !foundCampaign)
        {
            throw new IOException("The campaign checkpoint directory is missing from its granted owner root.");
        }
        return (total, campaign);
    }

    private (string Manifest, bool InterruptedCallback) SaveFailureBundle(string directory, Exception exception, CaptureWriteBudget budget)
    {
        RequireNamedBoundaryBudget(budget);
        GameState failure = CaptureFailureState(exception);
        bool interrupted = HasInterruptedFieldCallback(failure.EventState) || HasInterruptedFieldCallback(failure.DepartingFieldState);
        return (SaveNamedBoundaryBundle(directory, $"failure-{run.Steps:D10}", failure, budget, interrupted), interrupted);
    }

    private void RequireNamedBoundaryBudget(CaptureWriteBudget budget)
    {
        if (budget.Remaining <= 0)
        {
            throw new IOException($"Automatic exploration capture has no remaining failure-save byte allowance under its {CaptureBudgetMiB} MiB run budget and any granted owner allowance.");
        }
    }

    internal string SaveNamedBoundaryBundle(string directory, string name, GameState state, CaptureWriteBudget budget, bool interrupted)
    {
        string snapshot = NewCaptureName(name + ".json");
        string manifest = Path.ChangeExtension(snapshot, ".run.json");
        string? previousSnapshot = run.Snapshot;
        string? previousIndexSha256 = run.SnapshotIndexSha256;
        string? previousInterrupted = run.InterruptedFieldCallbackEntry;
        try
        {
            return WriteNamedBoundaryBundle(directory, snapshot, manifest, state, budget, campaignStore is not null, ReadOwnedCaptureConfiguration()?.Ceiling, CaptureDependencies(run), stagedAttempt, checksum =>
            {
                run.Snapshot = snapshot;
                run.SnapshotIndexSha256 = checksum;
                if (interrupted)
                {
                    run.InterruptedFieldCallbackEntry = Path.GetFileName(latestBundleManifest) ?? CaptureAlias;
                }
                return SerializeOwnedManifest();
            });
        }
        finally
        {
            run.Snapshot = previousSnapshot;
            run.SnapshotIndexSha256 = previousIndexSha256;
            run.InterruptedFieldCallbackEntry = previousInterrupted;
        }
    }

    private static string WriteNamedBoundaryBundle(string directory, string snapshot, string manifest, GameState state, CaptureWriteBudget budget, bool shared, long? ceiling, IEnumerable<string> dependencies, (string Name, GameState State)? attempt, Func<string?, byte[]> encodeManifest, Action<double>? recordVerification = null)
    {
        string staging = Path.Combine(directory, ".failure-" + Guid.NewGuid().ToString("N"));
        List<string> files = [];
        List<string> publishedBlocks = [];
        int published = 0;
        void StageFile(string filename, Action<Stream> write)
        {
            string temporary = Path.Combine(staging, filename);
            using FileStream file = new(temporary, FileMode.CreateNew, FileAccess.ReadWrite);
            using Stream bounded = budget.Limit(file);
            write(bounded);
            file.Flush(true);
            files.Add(filename);
        }

        Directory.CreateDirectory(staging);
        try
        {
            foreach (string reference in dependencies)
            {
                if (reference != Path.GetFileName(reference))
                {
                    throw new InvalidDataException("An automatic exploration dependency is outside its run directory");
                }
                if (File.Exists(Path.Combine(directory, reference)))
                {
                    continue;
                }
                if (attempt is not { } staged || reference != staged.Name)
                {
                    throw new InvalidDataException($"Automatic exploration checkpoint dependency '{reference}' is missing");
                }
                AutoPlayCheckpointStore.StageState(staged.State, Path.Combine(staging, reference), directory, budget, ceiling ?? AutoPlayCheckpointStore.MaxBlockBytes, recordVerification);
                files.Add(reference);
            }

            string? snapshotChecksum = null;
            if (shared)
            {
                string stagedSnapshot = Path.Combine(staging, snapshot);
                AutoPlayCheckpointStore.StageState(state, stagedSnapshot, directory, budget, ceiling!.Value, recordVerification);
                snapshotChecksum = AutoPlayCheckpointStore.IndexSha256(stagedSnapshot);
                files.Add(snapshot);
            }
            else
            {
                StageFile(snapshot, stream => new GameSession(state).SaveCompactSnapshot(stream));
            }
            byte[] content = encodeManifest(snapshotChecksum);
            StageFile(manifest, stream => stream.Write(content));
            AutoPlayCheckpointStore.PublishStagedBlocks(staging, directory, publishedBlocks);
            foreach (string file in files)
            {
                File.Move(Path.Combine(staging, file), Path.Combine(directory, file));
                published++;
            }
            return Path.Combine(directory, manifest);
        }
        catch
        {
            foreach (string file in files.Take(published).Reverse())
            {
                File.Delete(Path.Combine(directory, file));
            }
            foreach (string block in publishedBlocks)
            {
                File.Delete(block);
            }
            throw;
        }
        finally
        {
            try
            {
                Directory.Delete(staging, recursive: true);
            }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
            {
                // A staging cleanup failure cannot invalidate a published manifest.
            }
        }
    }

    private GameState CaptureFailureState(Exception? exception)
    {
        bool wasAdvancing = advancing;
        advancing = false;
        try
        {
            GameWorld world = getWorld();
            if (world.Events.LastFault is not null && world.Field?.Id != world.Events.FieldId)
            {
                throw new InvalidOperationException("The fault interrupted native field allocation before its VM could be saved");
            }
            GameState state = CaptureState(world);
            if (exception is EventScriptException { FaultContext: { } fault }
                && !HasFaultedVirtualMachine(state.EventState, fault) && !HasFaultedVirtualMachine(state.DepartingFieldState, fault))
            {
                throw new InvalidOperationException($"The captured state lacks the faulted field {fault.FieldId} VM");
            }
            return state;
        }
        finally
        {
            advancing = wasAdvancing;
        }
    }

    private static bool HasFaultedVirtualMachine(JsonElement? state, EventFaultContext fault) =>
        state is { } vm && vm.GetProperty("FieldId").GetInt32() == fault.FieldId && vm.GetProperty("Frame").GetInt64() == fault.Frame;

    private static bool HasInterruptedFieldCallback(JsonElement? state) =>
        state is { } vm && vm.TryGetProperty("FieldCallbackInterrupted", out JsonElement interrupted) && interrupted.ValueKind == JsonValueKind.True;

    private static void RejectDiagnosticFailureManifest(AutoPlayRunState saved, string manifest)
    {
        if (saved.InterruptedFieldCallbackEntry is string entry)
        {
            string fallback = Path.Combine(Path.GetDirectoryName(manifest)!, Path.GetFileName(entry));
            throw new NotSupportedException($"This failure bundle records an interrupted field callback. Resume from the location checkpoint '{fallback}'.");
        }
    }

    private static long RemainingCaptureBytes(string directory, long ceiling) =>
        ceiling - MeasureCaptureBytes(directory, owned: false).Total;

    internal static void RetireClosedSearchSnapshots(AutoPlayRunState state)
    {
        RetireClosedForwardInputChoiceCheckpoints(state);
        IEnumerable<AutoPlayInputSearch> searches = state.InputSearch is { } active ? state.InputSearchHistory.Append(active) : state.InputSearchHistory;
        foreach (AutoPlayInputSearch search in searches.Where(item => item.Closed))
        {
            search.SnapshotsRetired = true;
            foreach (AutoPlayInputSearchFrame frame in search.Frames)
            {
                frame.Checkpoint = string.Empty;
                frame.Context.BeforeCheckpoint = null;
            }
        }
    }

    internal static IEnumerable<string> CaptureDependencies(AutoPlayRunState state)
    {
        IEnumerable<string?> references = new[] { state.Snapshot, state.PrimaryContinuation, state.ActiveBeforeCheckpoint, state.DirectCodeEntry.TrainRetryCheckpoint, state.DirectCodeEntry.TrainRetryContext?.BeforeCheckpoint };
        foreach (AutoPlayChoiceCoverage choice in state.Coverage.Choices)
        {
            if (!choice.Finished)
            {
                references = references.Concat(new[] { choice.BeforeCheckpoint, choice.ContinuationCheckpoint, choice.BeforeContext?.BeforeCheckpoint });
            }
            references = references.Concat(choice.PolicyCheckpoints.Values.SelectMany(item => new[] { item.BeforeCheckpoint, item.ContinuationCheckpoint, item.BeforeContext?.BeforeCheckpoint }));
        }
        IEnumerable<AutoPlayInputSearch> searches = state.InputSearch is { } active ? state.InputSearchHistory.Append(active) : state.InputSearchHistory;
        references = references.Concat(searches.Where(item => !item.Closed).SelectMany(item => item.Frames).SelectMany(frame => new[] { frame.Checkpoint, frame.Context.BeforeCheckpoint }));
        return references.Where(item => !string.IsNullOrEmpty(item)).Select(item => item!).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    internal void MaintainCapture(bool deferWhileHeadroom = false)
    {
        if (runDirectory is null || !captureDirty && (deferWhileHeadroom || !campaignCollectionDeferred))
        {
            return;
        }
        RetireClosedSearchSnapshots(run);
        if (UseBackgroundCapture)
        {
            MaintainBackgroundCapture(deferWhileHeadroom);
            return;
        }
        if (deferWhileHeadroom && campaignStore is not null && campaignWriteBudget is { Remaining: >= CampaignCollectionWorkingHeadroom })
        {
            // Staging continues to reserve real bytes against both ceilings. The last charged
            // budget determines when to reclaim earlier bundles, without rereading cold roots
            // on each battle return or recounting the whole store on a display callback.
            campaignCollectionDeferred = true;
            captureDirty = false;
            return;
        }
        using IDisposable suspended = idleDeadline.Suspend();
        using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("Capture.Maintain");
        CaptureCollection collection = PrepareCaptureCollection();
        HashSet<string> retained = collection.Retained;
        HashSet<string> manifests = collection.Manifests;
        if (collection.UnpublishedAttempt is { } staged && !File.Exists(Path.Combine(runDirectory, staged)))
        {
            retained.Remove(staged);
        }
        foreach (string reference in retained)
        {
            if (reference != Path.GetFileName(reference) || !File.Exists(Path.Combine(runDirectory, reference)))
            {
                throw new InvalidDataException("Automatic exploration checkpoint dependency is missing or outside its run directory.");
            }
        }
        foreach (string reference in campaignStore is null ? retained.Except(collection.Standalone, StringComparer.OrdinalIgnoreCase) : Enumerable.Empty<string>())
        {
            string path = Path.Combine(runDirectory, reference);
            if (!AutoPlayCheckpointStore.IsStored(path))
            {
                if (ReadOwnedCaptureConfiguration() is { } owned)
                {
                    CaptureWriteBudget budget = ReadOwnedCaptureBudget(runDirectory, owned);
                    using FileStream compact = File.OpenRead(path);
                    AutoPlayCheckpointStore.WriteStaged(compact, path, budget, owned.Ceiling);
                }
                else
                {
                    AutoPlayCheckpointStore.Write(path, path);
                }
            }
        }
        if (campaignStore is { } store)
        {
            store.Collect(retained, manifests, campaignSource, hasPublished: latestBundleManifest is not null);
        }
        else
        {
            AutoPlayCheckpointStore.Collect(runDirectory, retained);
            foreach (string path in Directory.EnumerateFiles(runDirectory, "*.json"))
            {
                string name = Path.GetFileName(path);
                if (!manifests.Contains(name) && !retained.Contains(name))
                {
                    File.Delete(path);
                }
            }
        }
        long ceiling = ReadOwnedCaptureConfiguration()?.Ceiling ?? CaptureBudgetMiB * 1024L * 1024L;
        if (RemainingCaptureBytes(runDirectory, ceiling) < 0)
        {
            throw new IOException($"Automatic exploration capture reached its {ceiling} byte storage budget. The last committed checkpoint remains available; stop and inspect the active search before continuing.");
        }
        captureDirty = false;
        campaignCollectionDeferred = false;
        campaignWriteBudget = null;
    }

    private sealed record CaptureCollection(HashSet<string> Retained, HashSet<string> Standalone, HashSet<string> Manifests, string? UnpublishedAttempt, string? Source, bool HasPublished);

    private CaptureCollection PrepareCaptureCollection()
    {
        HashSet<string> retained = new(CaptureDependencies(run), StringComparer.OrdinalIgnoreCase);
        HashSet<string> standalone = new(StringComparer.OrdinalIgnoreCase);
        void KeepStandalone(CaptureRootSet? roots)
        {
            if (roots is null)
            {
                return;
            }
            retained.UnionWith(roots.Dependencies);
            if (roots.Snapshot is not null)
            {
                standalone.Add(roots.Snapshot);
            }
        }
        if (run.Snapshot is not null)
        {
            standalone.Add(run.Snapshot);
        }
        KeepStandalone(bundleCaptureRoots);
        HashSet<string> manifests = new(StringComparer.OrdinalIgnoreCase) { CaptureAlias };
        manifests.UnionWith(pendingBundleManifests);
        if (battleRecovery is { } recovery)
        {
            manifests.Add(Path.GetFileName(recovery.Path));
            KeepStandalone(combatRecoveryRoots);
        }
        foreach ((string manifest, CaptureRootSet roots) in preparationCaptureRoots)
        {
            manifests.Add(manifest);
            KeepStandalone(roots);
        }
        if (latestBundleManifest is not null)
        {
            manifests.Add(Path.GetFileName(latestBundleManifest));
        }
        return new(retained, standalone, manifests, stagedAttempt?.Name, campaignSource, latestBundleManifest is not null);
    }
}
