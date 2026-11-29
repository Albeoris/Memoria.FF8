using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[CollectionDefinition("Campaign store environment", DisableParallelization = true)]
public sealed class CampaignStoreEnvironmentCollection;

[Collection("Campaign store environment")]
public sealed class AutoPlayCampaignStoreTests
{
    [Fact]
    public void OneWriterOwnsTheFreshDirectoryAndCannotAdoptAnExistingCapture()
    {
        using CaptureFixture fixture = new();
        Directory.CreateDirectory(fixture.Legacy);
        string original = Path.Combine(fixture.Legacy, "original.run.json");
        File.WriteAllText(original, "previous owner");
        Assert.ThrowsAny<IOException>(() => AutoPlayCampaignStore.Open(fixture.Legacy, fixture.Root));
        Assert.Equal(new[] { original }, Directory.EnumerateFiles(fixture.Legacy));
        Assert.ThrowsAny<IOException>(() => AutoPlayCampaignStore.Open(fixture.Root, fixture.Root));

        string initial;
        using (AutoPlayCampaignStore first = AutoPlayCampaignStore.Open(fixture.Store, fixture.Root))
        {
            initial = first.NextName("entry.json");
            Assert.NotEqual(initial, first.NextName("entry.json"));
            Assert.ThrowsAny<IOException>(() => AutoPlayCampaignStore.Open(fixture.Store, fixture.Root));
        }
        using AutoPlayCampaignStore next = AutoPlayCampaignStore.Open(fixture.Store, fixture.Root);
        Assert.NotEqual(initial, next.NextName("entry.json"));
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
        using (AutoPlayController second = fixture.Controller())
        {
            second.ResumeFrom(firstManifest);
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
    public void AbortedStagingRemainsUntilTheProtectedClosureVerifiesThenGetsRetired()
    {
        using CaptureFixture fixture = new();
        using AutoPlayCampaignStore store = AutoPlayCampaignStore.Open(fixture.Store, fixture.Root);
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
        byte[] bytes = File.ReadAllBytes(block);
        File.WriteAllBytes(block, [0]);
        Assert.ThrowsAny<IOException>(() => store.Collect([], [], null, hasPublished: false));
        Assert.True(Directory.Exists(stage));
        Assert.True(File.Exists(abandoned));

        File.WriteAllBytes(block, bytes);
        store.Collect([], [], null, hasPublished: false);
        Assert.False(Directory.Exists(stage));
        Assert.False(File.Exists(abandoned));
        Assert.True(File.Exists(Path.Combine(fixture.Store, manifest)));
        Assert.True(File.Exists(block));
    }

    [Fact]
    public void AFailureManifestKeepsItsExactLocationFallbackAfterAnotherSessionPublishes()
    {
        using CaptureFixture fixture = new();
        string location;
        string oldAlias;
        using (AutoPlayCampaignStore previous = AutoPlayCampaignStore.Open(fixture.Store, fixture.Root))
        {
            location = Publish(previous, "entry-0001");
            oldAlias = previous.Alias;
            File.Copy(Path.Combine(fixture.Store, location), Path.Combine(fixture.Store, oldAlias));
            Publish(previous, "failure-0002", location);
        }
        using AutoPlayCampaignStore current = AutoPlayCampaignStore.Open(fixture.Store, fixture.Root);
        string active = Publish(current, "resume-start");
        File.Copy(Path.Combine(fixture.Store, active), Path.Combine(fixture.Store, current.Alias));

        current.Collect([], [active], null, hasPublished: true);

        Assert.True(File.Exists(Path.Combine(fixture.Store, location)));
        Assert.False(File.Exists(Path.Combine(fixture.Store, oldAlias)));
        Assert.True(File.Exists(Path.Combine(fixture.Store, current.Alias)));

        string Publish(AutoPlayCampaignStore store, string name, string? fallback = null)
        {
            string stem = store.NextName(name);
            string snapshot = stem + ".json";
            GameSession.CreateColdProcess().Save(Path.Combine(fixture.Store, snapshot), compact: true);
            string manifest = stem + ".run.json";
            WriteManifest(Path.Combine(fixture.Store, manifest), new() { Snapshot = snapshot, InterruptedFieldCallbackEntry = fallback });
            return manifest;
        }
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
        long bytes = Directory.EnumerateFiles(fixture.Store, "*", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length);
        const int observerBytes = 4096;
        File.WriteAllBytes(Path.Combine(fixture.Root, "observer.bin"), new byte[observerBytes]);
        fixture.Grant(exhaustedOwner ? bytes + observerBytes : bytes + 1, exhaustedOwner ? bytes + observerBytes + 1 : bytes + observerBytes * 4);
        using AutoPlayController next = fixture.Controller();
        Assert.ThrowsAny<IOException>(() => next.ResumeFrom(firstManifest));
        Assert.Equal(preserved, File.ReadAllBytes(firstManifest));
        Assert.Equal(preserved, File.ReadAllBytes(alias));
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

        internal void ConfigureOwner()
        {
            Set("CAMPAIGN_STORE", Store);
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

        internal AutoPlayController Controller(GameState? state = null)
        {
            GameSession session = state is null ? GameSession.CreateColdProcess() : new(state);
            return new(session, () => throw new InvalidOperationException("The generated replay cannot allocate a game world."), session.Restore, Path.Combine(Root, "unused"));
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
