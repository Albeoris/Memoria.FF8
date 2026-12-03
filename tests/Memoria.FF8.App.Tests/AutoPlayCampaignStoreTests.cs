using System.Diagnostics;
using System.Text.Json;
using System.Text;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[CollectionDefinition("Campaign store environment", DisableParallelization = true)]
public sealed class CampaignStoreEnvironmentCollection;

[Collection("Campaign store environment")]
public sealed class AutoPlayCampaignStoreTests(ITestOutputHelper testLog)
{
    [Fact]
    public void CampaignManifestEncodingPreservesContentAndRejectsDamagedHeaders()
    {
        string original = JsonSerializer.Serialize(new { Value = new string('ó', 2048) });
        byte[] plain = Encoding.UTF8.GetBytes(original);
        byte[] encoded = AutoPlayCampaignManifest.Encode(plain);
        Assert.True(AutoPlayCampaignManifest.IsEncoded(encoded));
        Assert.True(encoded.Length < plain.Length / 2);
        Assert.Equal(original, AutoPlayCampaignManifest.Decode(encoded));
        Assert.Equal(original, AutoPlayCampaignManifest.Decode(plain));
        Assert.Equal(original, AutoPlayCampaignManifest.Decode([0xef, 0xbb, 0xbf, .. plain]));

        byte[] damaged = encoded.ToArray();
        damaged[8] = 2;
        Assert.Throws<InvalidDataException>(() => AutoPlayCampaignManifest.Decode(damaged));
        damaged = encoded.ToArray();
        damaged[16] ^= 1;
        Assert.Throws<InvalidDataException>(() => AutoPlayCampaignManifest.Decode(damaged));
        damaged = encoded.ToArray();
        Array.Clear(damaged, 12, 4);
        Assert.Throws<InvalidDataException>(() => AutoPlayCampaignManifest.Decode(damaged));
    }

    [Fact]
    public void NamedBoundaryUsesTheSameCompactManifestAndKeepsTheRollingAlias()
    {
        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        GameState state = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130 };
        using AutoPlayController controller = fixture.Controller(state);
        controller.StartFromCurrentState();
        controller.State.ObservedMessages.UnionWith(Enumerable.Range(0, 160).Select(n => $"{n:D3}-{new string('a', 128)}"));
        string alias = Assert.Single(Directory.GetFiles(fixture.Store, "*-latest.run.json"));
        byte[] originalAlias = File.ReadAllBytes(alias);

        Assert.Throws<IOException>(() => controller.SaveNamedBoundaryBundle(fixture.Store, "failure-0001", state, new CaptureWriteBudget(32), interrupted: false));
        Assert.Empty(Directory.GetFiles(fixture.Store, "*-failure-*.run.json"));

        string boundary = controller.SaveNamedBoundaryBundle(fixture.Store, "before-battle-0001", state, new CaptureWriteBudget(8192), interrupted: false);
        Assert.True(AutoPlayCampaignManifest.IsEncoded(File.ReadAllBytes(boundary)));
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(boundary).Json, AutoPlayController.JsonOptions)!;
        Assert.Equal(controller.State.ObservedMessages, saved.ObservedMessages);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(Path.Combine(fixture.Store, saved.Snapshot!), saved.SnapshotIndexSha256);
        Assert.Equal(originalAlias, File.ReadAllBytes(alias));
        Assert.Empty(Directory.GetDirectories(fixture.Store, ".failure-*"));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void ForwardPublicationReleasesTheUnpinnedSourceOnlyAfterPreservingItsResults(bool advanced, bool preservesResults, bool retainsSource)
    {
        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        GameState source = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130, AppliedBattleResultIds = ["earned-before"] };
        string initial;
        using (AutoPlayController controller = fixture.Controller(source))
        {
            controller.StartFromCurrentState();
            controller.State.ForwardOnlyDialogue = true;
            initial = controller.SaveBundle("entry-initial", source);
            controller.MaintainCapture();
        }

        using AutoPlayController next = fixture.Controller();
        next.ResumeFrom(initial);
        Assert.True(File.Exists(initial));
        Assert.True(AutoPlayCampaignManifest.IsEncoded(File.ReadAllBytes(next.LatestCheckpoint!)));
        if (advanced)
        {
            next.State.Steps++;
        }
        GameState forward = source with { AppliedBattleResultIds = preservesResults ? ["earned-before", "earned-after"] : ["earned-after"] };
        string written = next.SaveBundle("entry-next", forward);
        next.MaintainCapture();

        Assert.Equal(retainsSource, File.Exists(initial));
        Assert.Equal(written, AutoPlayCampaignStore.ReadManifest(Assert.Single(Directory.GetFiles(fixture.Store, "*-latest.run.json"))).Path);
        AutoPlayRunState manifest = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(written).Json, AutoPlayController.JsonOptions)!;
        Assert.Equal(forward.AppliedBattleResultIds, AutoPlayCheckpointStore.Load(Path.Combine(fixture.Store, manifest.Snapshot!)).AppliedBattleResultIds);
    }

    [Fact]
    public async Task PrepareResumeVerifiesTheSelectedPayloadBeforeAnyWorldRestoreOrReceipt()
    {
        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        GameState source = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130, X = 37, AppliedBattleResultIds = ["already-earned"] };
        string manifest;
        using (AutoPlayController previous = fixture.Controller(source))
        {
            previous.StartFromCurrentState();
            previous.State.Steps = 42;
            manifest = previous.SaveBundle("prepared-source", source);
        }

        GameSession session = GameSession.CreateColdProcess();
        int restores = 0;
        using AutoPlayController next = new(session, () => throw new InvalidOperationException("Preparing a resume must not access the world."), restored =>
        {
            restores++;
            session.Restore(restored);
        }, fixture.Store)
        {
            BackgroundCaptureEnabled = true
        };

        AutoPlayController.PreparedResume prepared = await Task.Run(() => next.PrepareResume(manifest));
        Assert.False(next.Running);
        Assert.Null(next.LatestCheckpoint);
        Assert.Equal(0, restores);
        Assert.Equal(SceneKind.Title, session.State.Scene);
        Assert.Equal(37, prepared.State.X);

        next.CompleteResume(prepared);
        Assert.Equal(1, restores);
        Assert.True(next.Running);
        Assert.Equal(42, next.State.Steps);
        Assert.Equal(manifest, next.ReproductionPath);
        Assert.True(next.CapturePending);
        Assert.Null(next.LatestCheckpoint);

        DateTime deadline = DateTime.UtcNow.AddSeconds(15);
        while (next.CapturePending && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
            next.PollBackgroundCapture();
        }
        Assert.False(next.CapturePending);
        Assert.Null(next.Error);
        Assert.NotNull(next.LatestCheckpoint);
        Assert.True(next.MaximumCurrentCheckpointVerificationMilliseconds > 0);
        Assert.Equal(source.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BattleReturnDefersCollectionUntilStoragePressureOrAnExplicitBoundary(bool forceAtBoundary)
    {
        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        GameState state = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130 };
        using AutoPlayController controller = fixture.Controller(state);
        controller.StartFromCurrentState();
        string obsolete = controller.LatestCheckpoint!;
        string newer = controller.SaveBundle("battle-return-0001", state with { AppliedBattleResultIds = ["earned-first"] });
        controller.MaintainCapture(deferWhileHeadroom: true);
        Assert.True(File.Exists(obsolete));
        Assert.True(File.Exists(newer));

        if (forceAtBoundary)
        {
            controller.MaintainCapture();
        }
        else
        {
            fixture.Grant(8 * 1024 * 1024, 20 * 1024 * 1024);
            newer = controller.SaveBundle("battle-return-0002", state with { AppliedBattleResultIds = ["earned-first", "earned-second"] });
            controller.MaintainCapture(deferWhileHeadroom: true);
        }

        Assert.False(File.Exists(obsolete));
        Assert.Equal(newer, AutoPlayCampaignStore.ReadManifest(Assert.Single(Directory.GetFiles(fixture.Store, "*-latest.run.json"))).Path);
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(newer).Json, AutoPlayController.JsonOptions)!;
        Assert.Contains("earned-first", AutoPlayCheckpointStore.Load(Path.Combine(fixture.Store, saved.Snapshot!)).AppliedBattleResultIds);
    }

    [Fact]
    public void AWriteThatOutgrowsDeferredHeadroomRetriesAfterVerifiedCollection()
    {
        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        GameState state = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130 };
        using AutoPlayController controller = fixture.Controller(state);
        controller.StartFromCurrentState();
        string obsolete = controller.LatestCheckpoint!;
        string previous = controller.SaveBundle("battle-return-0001", state with { AppliedBattleResultIds = ["earned-first"] });
        controller.MaintainCapture(deferWhileHeadroom: true);
        Assert.True(File.Exists(obsolete));

        string orphan = Path.Combine(fixture.Blocks, new string('d', 64) + ".br");
        File.WriteAllBytes(orphan, new byte[256 * 1024]);
        long stored = Directory.EnumerateFiles(fixture.Store, "*", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length);
        fixture.Grant(stored + 1, 40_000_000);

        string result = controller.SaveBundle("battle-return-0002", state with { AppliedBattleResultIds = ["earned-first", "earned-second"] });

        Assert.False(File.Exists(orphan));
        Assert.False(File.Exists(obsolete));
        Assert.True(File.Exists(previous));
        Assert.Equal(result, AutoPlayCampaignStore.ReadManifest(Assert.Single(Directory.GetFiles(fixture.Store, "*-latest.run.json"))).Path);
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(result).Json, AutoPlayController.JsonOptions)!;
        Assert.Equal(["earned-first", "earned-second"], AutoPlayCheckpointStore.Load(Path.Combine(fixture.Store, saved.Snapshot!)).AppliedBattleResultIds);
        Assert.Empty(Directory.GetDirectories(fixture.Store, ".bundle-*"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SameStoreResumeKeepsPreviousRootsUntilAFullCollectionIsNeeded(bool ampleHeadroom)
    {
        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        GameState state = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130, X = 17, AppliedBattleResultIds = ["earned-first"] };
        string source;
        using (AutoPlayController previous = fixture.Controller(state))
        {
            previous.StartFromCurrentState();
            source = previous.LatestCheckpoint!;
        }
        string previousAlias = Assert.Single(Directory.GetFiles(fixture.Store, "*-latest.run.json"));
        string orphan = Path.Combine(fixture.Blocks, new string('d', 64) + ".br");
        File.WriteAllBytes(orphan, [0]);
        if (!ampleHeadroom)
        {
            fixture.Grant(8 * 1024 * 1024, 20 * 1024 * 1024);
        }
        using AutoPlayController current = fixture.Controller();
        current.ResumeFrom(source);
        Assert.Equal(ampleHeadroom, File.Exists(orphan));
        Assert.Equal(ampleHeadroom, File.Exists(previousAlias));
        Assert.True(File.Exists(source));
        string manifest = current.LatestCheckpoint!;
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        GameState resumed = AutoPlayCheckpointStore.Load(Path.Combine(fixture.Store, saved.Snapshot!));
        Assert.Equal(17, resumed.X);
        Assert.Equal(["earned-first"], resumed.AppliedBattleResultIds);

        current.MaintainCapture();
        Assert.False(File.Exists(orphan));
        Assert.False(File.Exists(previousAlias));
        Assert.True(File.Exists(manifest));
    }

    [Fact]
    public async Task BackgroundCaptureReclaimsAndPublishesAnOrderedStopUnderTheSameBudget()
    {
        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        GameState state = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130, X = 17 };
        using AutoPlayController controller = fixture.Controller(state);
        controller.BackgroundCaptureEnabled = true;
        controller.StartFromCurrentState();
        Assert.Null(controller.LatestCheckpoint);
        await WaitForCapture(controller);
        string previous = controller.LatestCheckpoint!;
        string alias = Assert.Single(Directory.GetFiles(fixture.Store, "*-latest.run.json"));

        string orphan = Path.Combine(fixture.Blocks, new string('d', 64) + ".br");
        File.WriteAllBytes(orphan, new byte[256 * 1024]);
        long stored = Directory.EnumerateFiles(fixture.Store, "*", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length);
        fixture.Grant(stored + 1, 40_000_000);

        GameState victory = state with { AppliedBattleResultIds = ["earned-first"] };
        controller.SaveBundle("battle-return-0001", victory);
        string stopped = controller.SaveBundle("stopped-0002", victory with { X = 33 });
        Assert.Equal(previous, controller.LatestCheckpoint);
        Assert.True(controller.Running);
        await WaitForCapture(controller);

        Assert.Null(controller.Error);
        Assert.False(controller.Running);
        Assert.Equal(stopped, controller.ReproductionPath);
        Assert.Equal(stopped, AutoPlayCampaignStore.ReadManifest(alias).Path);
        Assert.False(File.Exists(orphan));
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(stopped).Json, AutoPlayController.JsonOptions)!;
        GameState resumed = AutoPlayCheckpointStore.Load(Path.Combine(fixture.Store, saved.Snapshot!));
        Assert.Equal(33, resumed.X);
        Assert.Equal(["earned-first"], resumed.AppliedBattleResultIds);
        Assert.InRange(controller.MaximumSynchronousCaptureMilliseconds, 0, 1999);
        Assert.InRange(controller.MaximumCurrentCheckpointVerificationMilliseconds, 0, 1999);
    }

    [Fact]
    public async Task BackgroundCaptureRejectionLeavesThePreviousAliasAndCheckpointIntact()
    {
        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        GameState state = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130 };
        using AutoPlayController controller = fixture.Controller(state);
        controller.BackgroundCaptureEnabled = true;
        controller.StartFromCurrentState();
        await WaitForCapture(controller);
        string previous = controller.LatestCheckpoint!;
        string alias = Assert.Single(Directory.GetFiles(fixture.Store, "*-latest.run.json"));
        byte[] intact = File.ReadAllBytes(alias);
        long stored = Directory.EnumerateFiles(fixture.Store, "*", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length);
        fixture.Grant(stored + 1, 40_000_000);

        string rejected = controller.SaveBundle("battle-return-0001", state with { AppliedBattleResultIds = ["earned-first"] });
        await WaitForCapture(controller);

        Assert.NotNull(controller.Error);
        Assert.False(controller.Running);
        Assert.Equal(previous, controller.ReproductionPath);
        Assert.Equal(intact, File.ReadAllBytes(alias));
        Assert.True(File.Exists(previous));
        Assert.False(File.Exists(rejected));
        Assert.Empty(Directory.GetDirectories(fixture.Store, ".bundle-*"));
    }

    private static async Task WaitForCapture(AutoPlayController controller)
    {
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(15));
        while (controller.CapturePending)
        {
            await Task.Delay(10, deadline.Token);
            controller.PollBackgroundCapture();
        }
    }

    [Fact]
    public async Task CampaignAuditIsOptionalWhileAnOrdinaryWriteStillFits()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The verification proof retains Windows read-only file handles.");
        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        GameState state = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130 };
        using AutoPlayController controller = fixture.Controller(state);
        controller.BackgroundCaptureEnabled = true;
        controller.StartFromCurrentState();
        await WaitForCapture(controller);

        controller.MaintainCapture(deferWhileHeadroom: true);
        Assert.NotNull(controller.CaptureAuditMilliseconds);
        Assert.False(controller.CapturePending);
        Assert.False(controller.CaptureCapacityPending);
        string victory = controller.SaveBundle("battle-return-0001", state with { AppliedBattleResultIds = ["earned-first"] });
        await WaitForCapture(controller);

        Assert.Null(controller.Error);
        Assert.Equal(victory, controller.LatestCheckpoint);
        Assert.False(controller.CaptureCapacityPending);
        // Strict collection consumes the background proof and releases obsolete handles.
        controller.MaintainCapture();
        await WaitForCapture(controller);
        Assert.Null(controller.Error);
        Assert.Equal(victory, controller.LatestCheckpoint);
    }

    [Fact]
    public async Task IndexedNativeVictoryRemainsRestorableDuringAuditAndAfterCapacityAbort()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The verification proof retains Windows read-only file handles.");
        string source = TestResources.FixturePath("App.Tests.AutoPlayCampaignStoreTests.1");
        long cold = Stopwatch.GetTimestamp();
        double coldVerification = 0;
        GameState state = ReadNativeBundle(source, elapsed => coldVerification = elapsed);
        double coldMilliseconds = Stopwatch.GetElapsedTime(cold).TotalMilliseconds;
        Assert.NotEmpty(state.AppliedBattleResultIds);
        Assert.Equal(4, Assert.IsType<NativeLastBattle>(state.LastNativeBattle).Result);
        Assert.Null(state.Battle);

        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        const long ceiling = 32 * 1024 * 1024;
        fixture.Grant(ceiling, ceiling);
        using AutoPlayController controller = fixture.Controller(state);
        controller.BackgroundCaptureEnabled = true;
        controller.StartFromCurrentState();
        await DrainCapture();
        Assert.Null(controller.Error);
        string previous = Assert.IsType<string>(controller.LatestCheckpoint);
        long occupied = StoredBytes();
        Assert.InRange(ceiling - occupied, 1, 16 * 1024 * 1024 - 1);

        controller.MaintainCapture(deferWhileHeadroom: true);
        Assert.True(controller.CaptureAuditPending);
        Assert.False(controller.CapturePending);
        long victoryStart = Stopwatch.GetTimestamp();
        string victory = controller.SaveBundle("battle-return-0001", state);
        double queuedMilliseconds = Stopwatch.GetElapsedTime(victoryStart).TotalMilliseconds;
        Assert.Equal(previous, controller.LatestCheckpoint);
        await DrainCapture();
        double victoryMilliseconds = Stopwatch.GetElapsedTime(victoryStart).TotalMilliseconds;
        Assert.Null(controller.Error);
        Assert.Equal(victory, controller.LatestCheckpoint);
        Assert.False(controller.CaptureCapacityPending);
        Assert.InRange(StoredBytes(), occupied, ceiling);
        Assert.Equal(state.AppliedBattleResultIds, ReadNativeBundle(victory).AppliedBattleResultIds);

        controller.MaintainCapture();
        await DrainCapture();
        Assert.Null(controller.Error);
        double auditMilliseconds = controller.CaptureAuditMilliseconds!.Value;

        string stopped = controller.SaveBundle("stopped-0001", state);
        await DrainCapture();
        Assert.False(controller.Running);
        Assert.Equal(stopped, controller.LatestCheckpoint);
        Assert.Equal(stopped, controller.ReproductionPath);
        Assert.Equal(state.AppliedBattleResultIds, ReadNativeBundle(stopped).AppliedBattleResultIds);

        string alias = Assert.Single(Directory.GetFiles(fixture.Store, "*-latest.run.json"));
        byte[] intact = File.ReadAllBytes(alias);
        controller.Resume();
        // Exercise the file writer at a strictly exhausted allocation without filling the machine's disk.
        fixture.Grant(1, 1);
        string rejected = controller.SaveBundle("battle-return-0002", state);
        await DrainCapture();
        Assert.NotNull(controller.Error);
        Assert.False(controller.Running);
        Assert.Equal(stopped, controller.ReproductionPath);
        Assert.Equal(intact, File.ReadAllBytes(alias));
        Assert.False(File.Exists(rejected));
        Assert.Equal(state.LastNativeBattle, ReadNativeBundle(stopped).LastNativeBattle);
        Assert.Empty(Directory.GetDirectories(fixture.Store, ".bundle-*"));
        testLog.WriteLine($"Initial store bytes={occupied}; cold verification={coldVerification:F3} ms, with decode={coldMilliseconds:F3} ms; victory queued={queuedMilliseconds:F3} ms; victory durable={victoryMilliseconds:F3} ms; protected audit={auditMilliseconds:F3} ms; current verification max={controller.MaximumCurrentCheckpointVerificationMilliseconds:F3} ms; foreground capture max={controller.MaximumSynchronousCaptureMilliseconds:F3} ms");

        long StoredBytes() => Directory.EnumerateFiles(fixture.Root, "*", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length);

        static GameState ReadNativeBundle(string manifest, Action<double>? verificationMeasured = null)
        {
            AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
            string index = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
            long started = Stopwatch.GetTimestamp();
            AutoPlayCheckpointStore.VerifyBundleSnapshot(index, saved.SnapshotIndexSha256);
            double indexVerification = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return verificationMeasured is null
                ? AutoPlayCheckpointStore.Load(index)
                : AutoPlayCheckpointStore.Load(index, elapsed => verificationMeasured(indexVerification + elapsed));
        }

        async Task DrainCapture()
        {
            using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(60));
            while (controller.CapturePending)
            {
                await Task.Delay(10, deadline.Token);
                controller.PollBackgroundCapture();
            }
        }
    }

    [Fact]
    public async Task TheFirstBattleReturnAnchorReportsSchedulingBeforeItsReceipt()
    {
        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        GameState state = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130 };
        using AutoPlayController controller = fixture.Controller(state, retainPreparation: true);
        controller.BackgroundCaptureEnabled = true;
        controller.StartFromCurrentState();
        await WaitForCapture(controller);
        string previous = controller.LatestCheckpoint!;

        Assert.True(controller.RetainPreparationCheckpoint("after-first-battle", () => state with { AppliedBattleResultIds = ["first-victory"] }));
        Assert.Equal(previous, controller.LatestCheckpoint);
        Assert.False(controller.RetainPreparationCheckpoint("after-first-battle", () => throw new InvalidOperationException("The same return must be captured only once.")));
        await WaitForCapture(controller);

        Assert.Contains("-anchor-after-first-battle-", controller.LatestCheckpoint!);
        Assert.Single(Directory.GetFiles(fixture.Store, "*-anchor-after-first-battle-*.run.json"));
    }

    [Fact]
    public void SameStoreResumeStillVerifiesColdTerminalRootsBeforeDeletion()
    {
        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        string source;
        using (AutoPlayController previous = fixture.Controller(GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130 }))
        {
            previous.StartFromCurrentState();
            source = previous.LatestCheckpoint!;
        }
        string terminal;
        using (AutoPlayCampaignStore store = fixture.Open())
        {
            terminal = Publish(fixture, store, "failure-0001");
        }
        string terminalSnapshot = Path.Combine(fixture.Store, terminal[..^9] + ".json");
        byte[] intact = File.ReadAllBytes(terminalSnapshot);
        File.WriteAllBytes(terminalSnapshot, [0]);
        string orphan = Path.Combine(fixture.Blocks, new string('d', 64) + ".br");
        File.WriteAllBytes(orphan, [0]);

        using AutoPlayController current = fixture.Controller();
        current.ResumeFrom(source);
        string resumed = current.LatestCheckpoint!;
        Assert.True(File.Exists(orphan));
        Exception? error = Record.Exception(() => current.MaintainCapture());
        Assert.True(error is IOException or InvalidDataException, error?.ToString());
        Assert.True(File.Exists(orphan));
        Assert.True(File.Exists(resumed));
        Assert.True(File.Exists(Path.Combine(fixture.Store, terminal)));

        File.WriteAllBytes(terminalSnapshot, intact);
        current.MaintainCapture();
        Assert.False(File.Exists(orphan));
        Assert.True(File.Exists(terminalSnapshot));
        Assert.True(File.Exists(resumed));
    }

    [Fact]
    public void OneWriterOwnsTheFreshDirectoryAndCannotAdoptAnExistingCapture()
    {
        using CaptureFixture fixture = new();
        Directory.CreateDirectory(fixture.Legacy);
        string original = Path.Combine(fixture.Legacy, "original.run.json");
        File.WriteAllText(original, "previous owner");
        Assert.ThrowsAny<IOException>(() => fixture.Open(fixture.Legacy));
        Assert.Equal(new[] { original }, Directory.EnumerateFiles(fixture.Legacy));
        Assert.ThrowsAny<IOException>(() => fixture.Open(fixture.Root));

        string initial;
        using (AutoPlayCampaignStore first = fixture.Open())
        {
            initial = first.NextName("entry.json");
            Assert.NotEqual(initial, first.NextName("entry.json"));
            Assert.ThrowsAny<IOException>(() => fixture.Open());
        }
        Assert.ThrowsAny<IOException>(() => AutoPlayCampaignStore.Open(fixture.Store, fixture.Root, "different-lineage"));
        using AutoPlayCampaignStore next = fixture.Open();
        Assert.NotEqual(initial, next.NextName("entry.json"));
    }

    [Fact]
    public void StoresSharingAnOwnerCannotSpendItsBudgetConcurrently()
    {
        using CaptureFixture fixture = new();
        string sibling = Path.Combine(fixture.Root, "sibling");
        using (AutoPlayCampaignStore first = fixture.Open())
        {
            Assert.ThrowsAny<IOException>(() => fixture.Open(sibling));
            Assert.False(Directory.Exists(sibling));
        }
        using AutoPlayCampaignStore next = fixture.Open(sibling);
        Assert.True(Directory.Exists(sibling));
    }

    [Fact]
    public void RestartAfterRemovingAnObsoleteAliasStillFindsTheNewerRecovery()
    {
        using CaptureFixture fixture = new();
        string obsolete;
        string oldAlias;
        using (AutoPlayCampaignStore previous = fixture.Open())
        {
            obsolete = Publish(fixture, previous, "entry-0001");
            oldAlias = previous.Alias;
            File.Copy(Path.Combine(fixture.Store, obsolete), Path.Combine(fixture.Store, oldAlias));
        }
        string latest;
        string currentAlias;
        string obsoleteSnapshot = obsolete.Replace(".run.json", ".json", StringComparison.Ordinal);
        using (AutoPlayCampaignStore current = fixture.Open())
        {
            latest = Publish(fixture, current, "entry-0002");
            currentAlias = current.Alias;
            WriteAlias(current, latest);
            string[] ordered = AutoPlayCampaignStore.OrderObsoleteNames([obsoleteSnapshot, obsolete, oldAlias]).ToArray();
            Assert.Equal(new[] { oldAlias, obsolete, obsoleteSnapshot }, ordered);
            // Simulate termination after the first unlink, with the new alias already published.
            File.Delete(Path.Combine(fixture.Store, ordered[0]));
        }
        using AutoPlayCampaignStore reopened = fixture.Open();
        reopened.Collect([], [], null, hasPublished: false);
        Assert.True(File.Exists(Path.Combine(fixture.Store, currentAlias)));
        Assert.True(File.Exists(Path.Combine(fixture.Store, latest)));
        Assert.False(File.Exists(Path.Combine(fixture.Store, obsolete)));
        Assert.False(File.Exists(Path.Combine(fixture.Store, obsoleteSnapshot)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestartKeepsTheGenerationNamedByTheLastAtomicAlias(bool replaced)
    {
        using CaptureFixture fixture = new();
        string first;
        string second;
        string alias;
        using (AutoPlayCampaignStore writer = fixture.Open())
        {
            first = Publish(fixture, writer, "entry-0001", indexed: true);
            WriteAlias(writer, first);
            second = Publish(fixture, writer, "entry-0002", indexed: true);
            alias = Path.Combine(fixture.Store, writer.Alias);
            if (replaced)
            {
                WriteAlias(writer, second);
            }
        }
        using AutoPlayCampaignStore reopened = fixture.Open();
        reopened.Collect([], [], null, hasPublished: false);
        Assert.Equal(Path.Combine(fixture.Store, replaced ? second : first), AutoPlayCampaignStore.ReadManifest(alias).Path);
        Assert.False(File.Exists(Path.Combine(fixture.Store, replaced ? first : second)));
    }

    [Theory]
    [InlineData("checksum")]
    [InlineData("cross-session")]
    [InlineData("chain")]
    [InlineData("nonlocal")]
    [InlineData("missing")]
    public void ACorruptAliasCannotCollectItsPreviouslyUsableFallback(string corruption)
    {
        using CaptureFixture fixture = new();
        string fallback;
        string previousAlias;
        using (AutoPlayCampaignStore previous = fixture.Open())
        {
            fallback = Publish(fixture, previous, "entry-0001", indexed: true);
            WriteAlias(previous, fallback);
            previousAlias = Path.Combine(fixture.Store, previous.Alias);
        }
        using AutoPlayCampaignStore current = fixture.Open();
        string active = Publish(fixture, current, "entry-0002", indexed: true);
        string alias = Path.Combine(fixture.Store, current.Alias);
        WriteAlias(current, active);
        string original = File.ReadAllText(alias);
        string modified = corruption switch
        {
            "cross-session" => original.Replace(active, fallback, StringComparison.Ordinal),
            "chain" => original.Replace(active, current.Alias, StringComparison.Ordinal),
            "nonlocal" => original.Replace(active, "../" + active, StringComparison.Ordinal),
            "missing" => original.Replace(active, active.Replace("entry-0002", "entry-0003", StringComparison.Ordinal), StringComparison.Ordinal),
            _ => original.Replace("\"ManifestSha256\":\"", "\"ManifestSha256\":\"0", StringComparison.Ordinal)
        };
        File.WriteAllText(alias, modified);

        Assert.Throws<InvalidDataException>(() => AutoPlayCampaignStore.ReadManifest(alias));
        Assert.Throws<InvalidDataException>(() => current.Collect([], [], null, hasPublished: true));
        Assert.Equal(Path.Combine(fixture.Store, fallback), AutoPlayCampaignStore.ReadManifest(previousAlias).Path);
        Assert.True(File.Exists(Path.Combine(fixture.Store, fallback.Replace(".run.json", ".json", StringComparison.Ordinal))));
        Assert.True(File.Exists(Path.Combine(fixture.Store, active)));
        using AutoPlayController independent = fixture.Controller();
        independent.ResumeFrom(Path.Combine(fixture.Store, fallback));
        Assert.StartsWith(fixture.Root + Path.DirectorySeparatorChar + "unused", independent.LatestCheckpoint);
    }

    [Fact]
    public void AStaleRollingAliasCannotSelectAChangedSourceUnderTheLease()
    {
        using CaptureFixture fixture = new();
        string alias;
        string first;
        string second;
        using (AutoPlayCampaignStore previous = fixture.Open())
        {
            first = Publish(fixture, previous, "first");
            second = Publish(fixture, previous, "second");
            alias = Path.Combine(fixture.Store, previous.Alias);
            File.Copy(Path.Combine(fixture.Store, second), alias);
        }
        using AutoPlayCampaignStore current = fixture.Open();
        Assert.Throws<IOException>(() => current.RequireSource(alias, File.ReadAllText(Path.Combine(fixture.Store, first))));
        Assert.True(File.Exists(Path.Combine(fixture.Store, first)));
        Assert.True(File.Exists(Path.Combine(fixture.Store, second)));
        Assert.Equal(Path.GetFileName(alias), current.RequireSource(alias, File.ReadAllText(Path.Combine(fixture.Store, second))));
    }

    [Fact]
    public void TheControllerReusesItsVerifiedIndexAcrossSequentialResumesAndPins()
    {
        using CaptureFixture fixture = new();
        Directory.CreateDirectory(fixture.Legacy);
        GameState state = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130, X = 17, Y = 29 };
        string seed = Path.Combine(fixture.Legacy, "seed.json");
        string rollback = Path.Combine(fixture.Legacy, "legacy-event.json");
        string source = Path.Combine(fixture.Legacy, "seed.run.json");
        new GameSession(state).Save(seed, compact: true);
        AutoPlayCheckpointStore.Write(seed, rollback);
        WriteManifest(source, new() { Snapshot = Path.GetFileName(seed), PrimaryContinuation = Path.GetFileName(rollback), Steps = 7 });
        byte[] originalManifest = File.ReadAllBytes(source);
        byte[] originalIndex = File.ReadAllBytes(rollback);
        fixture.ConfigureOwner();
        string firstManifest;
        string rollbackName;
        string[] originalBlocks;
        using (AutoPlayController first = fixture.Controller())
        {
            first.ResumeFrom(source);
            firstManifest = first.LatestCheckpoint!;
            rollbackName = first.State.PrimaryContinuation!;
            Assert.Contains("-import-", rollbackName, StringComparison.Ordinal);
            Assert.Equal(7, first.State.Steps);
            Assert.Equal(130, AutoPlayCheckpointStore.Load(Path.Combine(fixture.Store, rollbackName)).FieldId);
            originalBlocks = Directory.GetFiles(fixture.Blocks).Order().ToArray();
        }
        Assert.NotEmpty(originalBlocks);
        string secondManifest;
        fixture.Pin(Path.GetFileName(firstManifest));
        string firstAlias = Assert.Single(Directory.GetFiles(fixture.Store, "*-latest.run.json"));
        using (AutoPlayController second = fixture.Controller())
        {
            second.ResumeFrom(firstAlias);
            secondManifest = second.LatestCheckpoint!;
            Assert.Equal(7, second.State.Steps);
            Assert.Equal(rollbackName, second.State.PrimaryContinuation);
            Assert.NotEqual(firstManifest, secondManifest);
            Assert.Equal(originalBlocks, Directory.GetFiles(fixture.Blocks).Order());
        }
        fixture.Pin(null);
        using (AutoPlayController third = fixture.Controller())
        {
            third.ResumeFrom(secondManifest);
            Assert.NotEqual(secondManifest, third.LatestCheckpoint);
            Assert.Equal(rollbackName, third.State.PrimaryContinuation);
        }

        Assert.True(File.Exists(firstManifest));
        Assert.Equal(originalManifest, File.ReadAllBytes(source));
        Assert.Equal(originalIndex, File.ReadAllBytes(rollback));
        Assert.Equal(originalBlocks, Directory.GetFiles(fixture.Blocks).Order());
        Assert.DoesNotContain(Directory.EnumerateFileSystemEntries(fixture.Store), path => Path.GetFileName(path).Contains(".checkpoint-read-", StringComparison.Ordinal));
    }

    [Fact]
    public void ANewGenerationFitsWhereASecondCompactSnapshotWouldExceedTheGrant()
    {
        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        Random random = new(1399);
        byte[] identifier = new byte[16];
        string[] results = new string[12_000];
        for (int i = 0; i < results.Length; i++)
        {
            random.NextBytes(identifier);
            results[i] = new Guid(identifier).ToString("N");
        }
        GameState state = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130, X = 17, AppliedBattleResultIds = results };
        string source;
        long originalBytes;
        using (AutoPlayController controller = fixture.Controller(state))
        {
            controller.StartFromCurrentState();
            source = controller.LatestCheckpoint!;
            originalBytes = Directory.EnumerateFiles(fixture.Store, "*", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length);
        }

        string compact = Path.Combine(fixture.Root, "portable-legacy.json");
        new GameSession(state).Save(compact, compact: true);
        const int additionalBytes = 96_000;
        Assert.True(new FileInfo(compact).Length > additionalBytes);
        fixture.Pin(Path.GetFileName(source));
        fixture.Grant(originalBytes + additionalBytes, originalBytes + additionalBytes + new FileInfo(compact).Length);
        string next;
        using (AutoPlayController controller = fixture.Controller())
        {
            controller.ResumeFrom(source);
            next = controller.SaveBundle("battle-return-0000000001", state with { X = 18 });
            controller.MaintainCapture();
        }

        AutoPlayRunState bundle = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(next).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(fixture.Store, bundle.Snapshot!);
        Assert.Equal(AutoPlayCheckpointStore.IndexSha256(snapshot), bundle.SnapshotIndexSha256);
        Assert.True(AutoPlayCheckpointStore.IsStored(snapshot));
        Assert.Equal(18f, AutoPlayCheckpointStore.Load(snapshot).X);
        Assert.Equal(results, AutoPlayCheckpointStore.Load(snapshot).AppliedBattleResultIds);
        Assert.True(File.Exists(source));
        Assert.True(Directory.EnumerateFiles(fixture.Store, "*", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length) <= originalBytes + additionalBytes);

        using JsonDocument index = JsonDocument.Parse(File.ReadAllBytes(snapshot));
        long decodedBytes = index.RootElement.GetProperty("Length").GetInt64();
        string exported = Path.Combine(fixture.Root, "exported.json");
        Assert.Throws<IOException>(() => AutoPlayCheckpointStore.ExportIndexedSnapshot(next, exported, decodedBytes - 1));
        Assert.False(File.Exists(exported));
        string alias = Assert.Single(Directory.GetFiles(fixture.Store, "*-latest.run.json"));
        AutoPlayCheckpointStore.ExportIndexedSnapshot(alias, exported, decodedBytes);
        Assert.False(AutoPlayCheckpointStore.IsStored(exported));
        Assert.Equal(decodedBytes, new FileInfo(exported).Length);
        GameState portable = GameSession.Load(exported);
        Assert.Equal(18f, portable.X);
        Assert.Equal(results, portable.AppliedBattleResultIds);
        Assert.Throws<IOException>(() => AutoPlayCheckpointStore.ExportIndexedSnapshot(next, exported, decodedBytes));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnboundNamedIndexCannotCollectThePreviouslyUsableAlias(bool checksumSupplied)
    {
        using CaptureFixture fixture = new();
        string fallback;
        using (AutoPlayCampaignStore previous = fixture.Open())
        {
            string prior = Publish(fixture, previous, "entry");
            fallback = Path.Combine(fixture.Store, previous.Alias);
            File.Copy(Path.Combine(fixture.Store, prior), fallback);
        }

        using AutoPlayCampaignStore store = fixture.Open();
        string active = Publish(fixture, store, "resume-start", indexed: true);
        string activePath = Path.Combine(fixture.Store, active);
        AutoPlayRunState state = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(activePath).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(fixture.Store, state.Snapshot!);
        if (checksumSupplied)
        {
            // This is still a structurally valid index with all of its original blocks.
            File.AppendAllText(snapshot, " ");
        }
        else
        {
            state.SnapshotIndexSha256 = null;
            WriteManifest(activePath, state);
        }
        File.Copy(activePath, Path.Combine(fixture.Store, store.Alias));

        Assert.Throws<InvalidDataException>(() => store.Collect([], [], null, hasPublished: true));
        Assert.True(File.Exists(fallback));
        Assert.NotEmpty(Directory.GetFiles(fixture.Blocks));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AbortedStagingAndPriorRecoveryRemainUntilProtectedIntegrityVerifies(bool corruptStandalone)
    {
        using CaptureFixture fixture = new();
        string fallbackAlias;
        using (AutoPlayCampaignStore previous = fixture.Open())
        {
            string previousManifest = Publish(fixture, previous, "entry-0000");
            fallbackAlias = Path.Combine(fixture.Store, previous.Alias);
            File.Copy(Path.Combine(fixture.Store, previousManifest), fallbackAlias);
        }
        using AutoPlayCampaignStore store = fixture.Open();
        string stem = store.NextName("entry");
        string snapshot = stem + ".json";
        string manifest = stem + ".run.json";
        string indexed = store.NextName("before.json");
        GameSession.CreateColdProcess().Save(Path.Combine(fixture.Store, snapshot), compact: true);
        AutoPlayCheckpointStore.Write(Path.Combine(fixture.Store, snapshot), Path.Combine(fixture.Store, indexed));
        WriteManifest(Path.Combine(fixture.Store, manifest), new() { Snapshot = snapshot, PrimaryContinuation = indexed });
        File.Copy(Path.Combine(fixture.Store, manifest), Path.Combine(fixture.Store, store.Alias));
        store.Pin(manifest);
        string stage = Path.Combine(fixture.Store, ".checkpoint-write-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        File.WriteAllText(Path.Combine(stage, "partial"), "aborted transaction");
        string abandoned = Path.Combine(fixture.Store, store.NextName("abandoned.json"));
        File.WriteAllText(abandoned, "orphan");
        string block = Directory.GetFiles(fixture.Blocks, "*.br")[0];
        string damaged = corruptStandalone ? Path.Combine(fixture.Store, snapshot) : block;
        byte[] bytes = File.ReadAllBytes(damaged);
        byte[] edited = bytes.ToArray();
        edited[^1] ^= 1;
        File.WriteAllBytes(damaged, corruptStandalone ? edited : [0]);
        Exception? error = Record.Exception(() => store.Collect([], [], null, hasPublished: true));
        Assert.True(error is IOException or InvalidDataException, error?.ToString());
        Assert.True(File.Exists(fallbackAlias));
        Assert.True(Directory.Exists(stage));
        Assert.True(File.Exists(abandoned));

        File.WriteAllBytes(damaged, bytes);
        store.Collect([], [], null, hasPublished: true);
        Assert.False(File.Exists(fallbackAlias));
        Assert.False(Directory.Exists(stage));
        Assert.False(File.Exists(abandoned));
        Assert.True(File.Exists(Path.Combine(fixture.Store, manifest)));
        Assert.True(File.Exists(block));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AFailureManifestKeepsItsExactRecoverySourceAfterAnotherSessionPublishes(bool combatLoss, bool indexed)
    {
        using CaptureFixture fixture = new();
        string location;
        string oldAlias;
        using (AutoPlayCampaignStore previous = fixture.Open())
        {
            location = Publish(fixture, previous, "entry-0001", indexed: indexed);
            oldAlias = previous.Alias;
            File.Copy(Path.Combine(fixture.Store, location), Path.Combine(fixture.Store, oldAlias));
            if (combatLoss)
            {
                Publish(fixture, previous, "failure-battle-loss-0002", battleRecovery: location, indexed: indexed);
            }
            else
            {
                Publish(fixture, previous, "failure-0002", fallback: location, indexed: indexed);
            }
        }
        using AutoPlayCampaignStore current = fixture.Open();
        string active = Publish(fixture, current, "resume-start", indexed: indexed);
        WriteAlias(current, active);

        current.Collect([], [active], null, hasPublished: true);

        Assert.True(File.Exists(Path.Combine(fixture.Store, location)));
        Assert.False(File.Exists(Path.Combine(fixture.Store, oldAlias)));
        Assert.True(File.Exists(Path.Combine(fixture.Store, current.Alias)));

    }

    [Fact]
    public void ClosureMarkReleasesRetiredReadLocksAfterTheWriterReplacesItsAlias()
    {
        using CaptureFixture fixture = new();
        using AutoPlayCampaignStore store = AutoPlayCampaignStore.Open(fixture.Store, fixture.Root, "proof");
        string previous = Publish(fixture, store, "entry-previous", indexed: true);
        WriteAlias(store, previous);
        string previousPath = Path.Combine(fixture.Store, previous);
        string block = Directory.EnumerateFiles(Path.Combine(fixture.Store, AutoPlayCheckpointStore.BlockDirectoryName), "*.br").First();
        using AutoPlayCampaignStore.CaptureClosureProof proof = store.MarkProtectedCaptureClosure([], [previous, store.Alias], null, hasPublished: true, TestContext.Current.CancellationToken);

        if (OperatingSystem.IsWindows())
        {
            Assert.Throws<IOException>(() => File.Open(block, FileMode.Open, FileAccess.Write, FileShare.Read));
        }

        string next = Publish(fixture, store, "entry-next");
        WriteAlias(store, next);
        store.Collect([], [next], null, hasPublished: true, verifiedMark: proof);

        Assert.False(File.Exists(previousPath));
        Assert.False(File.Exists(block));
        Assert.Equal(Path.Combine(fixture.Store, next), AutoPlayCampaignStore.ReadManifest(Path.Combine(fixture.Store, store.Alias)).Path);
    }

    [Fact]
    public void ClosureMarkRejectsCorruptNewReachabilityWithoutPruningTheOldFallback()
    {
        using CaptureFixture fixture = new();
        using AutoPlayCampaignStore store = AutoPlayCampaignStore.Open(fixture.Store, fixture.Root, "proof");
        string previous = Publish(fixture, store, "entry-previous");
        WriteAlias(store, previous);
        string previousPath = Path.Combine(fixture.Store, previous);
        byte[] preserved = File.ReadAllBytes(previousPath);
        using AutoPlayCampaignStore.CaptureClosureProof proof = store.MarkProtectedCaptureClosure([], [previous], null, hasPublished: true, TestContext.Current.CancellationToken);

        string next = Publish(fixture, store, "entry-next", indexed: true);
        WriteAlias(store, next);
        string block = Directory.EnumerateFiles(Path.Combine(fixture.Store, AutoPlayCheckpointStore.BlockDirectoryName), "*.br").First();
        File.WriteAllBytes(block, [0]);
        Assert.ThrowsAny<IOException>(() => store.Collect([], [next], null, hasPublished: true, verifiedMark: proof));

        Assert.Equal(preserved, File.ReadAllBytes(previousPath));
        Assert.True(File.Exists(previousPath.Replace(".run.json", ".json", StringComparison.Ordinal)));
    }

    private static void WriteAlias(AutoPlayCampaignStore store, string manifest)
    {
        byte[] content = File.ReadAllBytes(Path.Combine(store.Directory, manifest));
        File.WriteAllBytes(Path.Combine(store.Directory, store.Alias), store.CreateAliasReference(manifest, content));
    }

    private static string Publish(CaptureFixture fixture, AutoPlayCampaignStore store, string name, string? fallback = null, string? battleRecovery = null, bool indexed = false)
    {
        string stem = store.NextName(name);
        string snapshot = stem + ".json";
        string path = Path.Combine(fixture.Store, snapshot);
        string? checksum = null;
        if (indexed)
        {
            string compact = Path.Combine(fixture.Root, "seed-" + Guid.NewGuid().ToString("N") + ".json");
            GameSession.CreateColdProcess().Save(compact, compact: true);
            AutoPlayCheckpointStore.Write(compact, path);
            checksum = AutoPlayCheckpointStore.IndexSha256(path);
            File.Delete(compact);
        }
        else
        {
            GameSession.CreateColdProcess().Save(path, compact: true);
        }
        string manifest = stem + ".run.json";
        WriteManifest(Path.Combine(fixture.Store, manifest), new() { Snapshot = snapshot, SnapshotIndexSha256 = checksum, InterruptedFieldCallbackEntry = fallback, BattleLossRecoveryManifest = battleRecovery });
        return manifest;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFullLocalOrOwnerBudgetKeepsThePreviousNamedSourceAndAlias(bool exhaustedOwner)
    {
        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        GameState state = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130 };
        string firstManifest;
        using (AutoPlayController first = fixture.Controller(state))
        {
            first.StartFromCurrentState();
            firstManifest = first.LatestCheckpoint!;
        }
        byte[] preserved = File.ReadAllBytes(firstManifest);
        string alias = Assert.Single(Directory.GetFiles(fixture.Store, "*-latest.run.json"));
        byte[] preservedAlias = File.ReadAllBytes(alias);
        long bytes = Directory.EnumerateFiles(fixture.Store, "*", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length);
        const int observerBytes = 4096;
        File.WriteAllBytes(Path.Combine(fixture.Root, "observer.bin"), new byte[observerBytes]);
        fixture.Grant(exhaustedOwner ? bytes + observerBytes : bytes + 1, exhaustedOwner ? bytes + observerBytes + 1 : bytes + observerBytes * 4);
        using AutoPlayController next = fixture.Controller();
        Assert.ThrowsAny<IOException>(() => next.ResumeFrom(firstManifest));
        Assert.Equal(preserved, File.ReadAllBytes(firstManifest));
        Assert.Equal(preservedAlias, File.ReadAllBytes(alias));
        Assert.Empty(Directory.GetDirectories(fixture.Store, ".bundle-*"));
    }

    [Fact]
    public void OwnedRollingPublicationChargesTheNamedManifestAndExactAliasLength()
    {
        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        GameState state = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130 };
        using AutoPlayController controller = fixture.Controller(state);
        controller.StartFromCurrentState();
        controller.State.ObservedMessages.UnionWith(Enumerable.Range(0, 160).Select(n => $"{n:D3}-{new string('a', 128)}"));
        string first = controller.SaveBundle("entry-0001", state);
        controller.MaintainCapture();
        string index = first.Replace(".run.json", ".json", StringComparison.Ordinal);
        string alias = Assert.Single(Directory.GetFiles(fixture.Store, "*-latest.run.json"));
        byte[] preserved = File.ReadAllBytes(alias);
        long existing = Directory.EnumerateFiles(fixture.Store, "*", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length);
        long namedBytes = new FileInfo(first).Length;
        string originalJson = AutoPlayCampaignStore.ReadManifest(first).Json;
        string[] originalName = Path.GetFileName(index).Split('-', 3);
        int sequence = int.Parse(originalName[1], System.Globalization.CultureInfo.InvariantCulture);
        long Required(int attempt)
        {
            string snapshot = $"{originalName[0]}-{sequence + attempt:D10}-entry-0002.json";
            string json = originalJson.Replace(Path.GetFileName(index), snapshot, StringComparison.Ordinal);
            return AutoPlayCampaignManifest.Encode(Encoding.UTF8.GetBytes(json)).LongLength + preserved.Length + new FileInfo(index).Length;
        }
        Assert.InRange(preserved.Length, 128, 256);
        Assert.True(Required(1) < 2 * namedBytes);

        fixture.Grant(existing + Required(1) - 1, existing + Required(1) + 1000);
        Assert.Throws<IOException>(() => controller.SaveBundle("entry-0002", state));
        Assert.Equal(preserved, File.ReadAllBytes(alias));
        Assert.Equal(first, AutoPlayCampaignStore.ReadManifest(alias).Path);
        Assert.Empty(Directory.GetDirectories(fixture.Store, ".bundle-*"));

        long required = Required(2);
        fixture.Grant(existing + required, existing + required + 1000);
        string second = controller.SaveBundle("entry-0002", state);
        Assert.Equal(second, AutoPlayCampaignStore.ReadManifest(alias).Path);
        Assert.Equal(required - preserved.Length - new FileInfo(index).Length, new FileInfo(second).Length);
        Assert.Equal(preserved.Length, new FileInfo(alias).Length);
    }

    [Fact]
    public void LatePublicationCollisionLeavesTheCommittedAliasAndBlocksIntact()
    {
        using CaptureFixture fixture = new();
        fixture.ConfigureOwner();
        GameState state = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, FieldId = 130 };
        using AutoPlayController controller = fixture.Controller(state);
        controller.StartFromCurrentState();
        string named = Assert.IsType<string>(controller.LatestCheckpoint);
        string alias = Assert.Single(Directory.GetFiles(fixture.Store, "*-latest.run.json"));
        byte[] committedAlias = File.ReadAllBytes(alias);
        byte[] committedManifest = File.ReadAllBytes(named);
        string[] blocks = Directory.GetFiles(fixture.Blocks).Order().ToArray();
        string candidate = Path.GetFileName(named)[..^".run.json".Length] + "-candidate.json";

        Assert.ThrowsAny<IOException>(() => controller.SaveOwnedBundle(fixture.Store, candidate, named, state with { X = 17 }, new CaptureWriteBudget(25_000_000)));

        Assert.Equal(committedAlias, File.ReadAllBytes(alias));
        Assert.Equal(committedManifest, File.ReadAllBytes(named));
        Assert.Equal(named, AutoPlayCampaignStore.ReadManifest(alias).Path);
        Assert.Equal(blocks, Directory.GetFiles(fixture.Blocks).Order());
        Assert.False(File.Exists(Path.Combine(fixture.Store, candidate)));
        Assert.Empty(Directory.GetDirectories(fixture.Store, ".bundle-*"));
    }

    private static void WriteManifest(string path, AutoPlayRunState state)
    {
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(state, AutoPlayController.JsonOptions));
    }

    private sealed class CaptureFixture : IDisposable
    {
        private const string Prefix = "MEMORIA_FF8_AUTOPLAY_";
        private readonly Dictionary<string, string?> priorEnvironment = [];
        internal string Root { get; } = Directory.CreateTempSubdirectory("ff8-campaign-store-").FullName;
        internal string Store => Path.Combine(Root, "store");
        internal string Legacy => Path.Combine(Root, "legacy");
        internal string Blocks => Path.Combine(Store, AutoPlayCheckpointStore.BlockDirectoryName);
        internal AutoPlayCampaignStore Open(string? directory = null) => AutoPlayCampaignStore.Open(directory ?? Store, Root, "synthetic-campaign");

        internal void ConfigureOwner()
        {
            Set("CAMPAIGN_STORE", Store);
            Set("CAMPAIGN_LINEAGE", "synthetic-campaign");
            Set("CAPTURE_OWNER_ROOT", Root);
            Set("CAPTURE_BUDGET_BYTES", "25000000");
            Set("FAILURE_CAPTURE_HEADROOM_BYTES", "40000000");
        }

        internal void Pin(string? name)
        {
            Set("CAMPAIGN_PIN", name);
        }

        internal void Grant(long local, long owner)
        {
            Set("CAPTURE_BUDGET_BYTES", local.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Set("FAILURE_CAPTURE_HEADROOM_BYTES", owner.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        internal AutoPlayController Controller(GameState? state = null, bool retainPreparation = false)
        {
            GameSession session = state is null ? GameSession.CreateColdProcess() : new(state);
            return new(session, () => throw new InvalidOperationException("The generated replay cannot allocate a game world."), session.Restore, Path.Combine(Root, "unused")) { RetainPreparationCheckpoints = retainPreparation };
        }

        private void Set(string name, string? value)
        {
            string variable = Prefix + name;
            priorEnvironment.TryAdd(variable, Environment.GetEnvironmentVariable(variable));
            Environment.SetEnvironmentVariable(variable, value);
        }

        public void Dispose()
        {
            foreach ((string variable, string? value) in priorEnvironment)
            {
                Environment.SetEnvironmentVariable(variable, value);
            }
            Directory.Delete(Root, recursive: true);
        }
    }
}
