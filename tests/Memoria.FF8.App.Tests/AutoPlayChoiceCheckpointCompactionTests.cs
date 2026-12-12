using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayChoiceCheckpointCompactionTests
{
    [Fact]
    public void PublicationPreservesNativeBytesAndAllFactsAndRetriesTheSameIdentity()
    {
        using Fixture fixture = new();
        byte[] source = File.ReadAllBytes(fixture.Manifest);
        string[] blocks = Directory.GetFiles(Path.Combine(fixture.Store.Directory, AutoPlayCheckpointStore.BlockDirectoryName));

        AutoPlayChoiceCheckpointCompaction result = fixture.Compact();

        Assert.False(result.ReusedPublication);
        Assert.Equal(1, result.RetiredOwners);
        Assert.Equal(source, File.ReadAllBytes(fixture.Manifest));
        Assert.Equal(File.ReadAllBytes(fixture.Index), File.ReadAllBytes(result.Snapshot));
        Assert.Equal(fixture.NativeHash, AutoPlayCheckpointStore.ReadStream(result.Snapshot, stream => Convert.ToHexStringLower(SHA256.HashData(stream))));
        Assert.Equal(blocks, Directory.GetFiles(Path.Combine(fixture.Store.Directory, AutoPlayCheckpointStore.BlockDirectoryName)));
        JsonNode expected = JsonNode.Parse(AutoPlayCampaignStore.ReadManifest(fixture.Manifest).Json)!;
        expected["Snapshot"] = Path.GetFileName(result.Snapshot);
        JsonNode choice = expected["Coverage"]!["Choices"]![0]!;
        choice["BeforeCheckpoint"] = null;
        choice["ContinuationCheckpoint"] = null;
        choice["BeforeContext"]!["BeforeCheckpoint"] = null;
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(AutoPlayCampaignStore.ReadManifest(result.Manifest).Json)));
        Assert.Equal(new[] { "earned-before", "earned-after" }, AutoPlayCheckpointStore.Load(result.Snapshot).AppliedBattleResultIds);
        AutoPlayChoiceCheckpointCompaction retry = fixture.Compact(0);
        Assert.True(retry.ReusedPublication);
        Assert.Equal(result.Manifest, retry.Manifest);
        Assert.Equal(0, retry.AdditionalBytes);
        Assert.Empty(Directory.GetDirectories(fixture.Store.Directory, ".bundle-*"));
    }

    [Theory]
    [InlineData("source")]
    [InlineData("index")]
    [InlineData("native")]
    [InlineData("budget")]
    [InlineData("open")]
    public void InvalidIdentityOrOwnershipCannotPublishOrAlterOriginal(string fault)
    {
        using Fixture fixture = new(openSearch: fault == "open");
        byte[] original = File.ReadAllBytes(fixture.Manifest);
        string source = fault == "source" ? new string('0', 64) : fixture.SourceHash;
        string index = fault == "index" ? new string('0', 64) : fixture.IndexHash;
        string native = fault == "native" ? new string('0', 64) : fixture.NativeHash;

        Assert.ThrowsAny<Exception>(() => fixture.Store.CompactClosedForwardInputCheckpoints(fixture.Manifest, source, index, native, fault == "budget" ? 1 : 1000000));

        Assert.Equal(original, File.ReadAllBytes(fixture.Manifest));
        Assert.Single(Directory.GetFiles(fixture.Store.Directory, "*.run.json"));
        Assert.Empty(Directory.GetDirectories(fixture.Store.Directory, ".bundle-*"));
    }

    [Fact]
    public void AnInterruptedExactIndexCanCompleteButAConflictingPublicationCannotBeReplaced()
    {
        using Fixture fixture = new();
        string partial = fixture.Manifest[..^9] + "-forward-input-lifetime.json";
        File.Copy(fixture.Index, partial);
        AutoPlayChoiceCheckpointCompaction result = fixture.Compact();
        Assert.Equal(partial, result.Snapshot);
        Assert.Equal(new FileInfo(result.Manifest).Length, result.AdditionalBytes);
        File.WriteAllText(result.Manifest, "conflicting publication");
        Assert.Throws<InvalidDataException>(() => fixture.Compact());
        Assert.Equal("conflicting publication", File.ReadAllText(result.Manifest));
        Assert.Equal(fixture.SourceHash, Hash(fixture.Manifest));
    }

    [Fact]
    public void TheNativeStoreWriterPreventsASecondCompactionOwner()
    {
        using Fixture fixture = new();
        Assert.Throws<IOException>(() => AutoPlayCampaignStore.Open(fixture.Store.Directory, fixture.Root, "fixture"));
        Assert.Equal(fixture.SourceHash, Hash(fixture.Manifest));
    }

    [Fact]
    public void PreviewComputesTheExactCommitIdentityWithoutPublishingAnything()
    {
        using Fixture fixture = new();
        string[] original = Directory.GetFiles(fixture.Store.Directory);
        AutoPlayChoiceCheckpointCompaction preview = fixture.Store.CompactClosedForwardInputCheckpoints(fixture.Manifest, fixture.SourceHash, fixture.IndexHash, fixture.NativeHash, 1000000, previewOnly: true);
        Assert.False(preview.Published);
        Assert.Equal(original, Directory.GetFiles(fixture.Store.Directory));
        Assert.False(File.Exists(preview.Manifest));
        Assert.False(File.Exists(preview.Snapshot));
        AutoPlayChoiceCheckpointCompaction published = fixture.Compact();
        Assert.True(published.Published);
        Assert.Equal(preview.ManifestSha256, published.ManifestSha256);
        Assert.Equal(preview.AdditionalBytes, published.AdditionalBytes);
    }

    private static string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    private sealed class Fixture : IDisposable
    {
        internal string Root { get; } = Directory.CreateTempSubdirectory("ff8-choice-compaction-").FullName;
        internal AutoPlayCampaignStore Store { get; }
        internal string Manifest { get; }
        internal string Index { get; }
        internal string SourceHash { get; }
        internal string IndexHash { get; }
        internal string NativeHash { get; }

        internal Fixture(bool openSearch = false)
        {
            try
            {
                Store = AutoPlayCampaignStore.Open(Path.Combine(Root, "store"), Root, "fixture");
                string portable = Path.Combine(Root, "native.ffsave");
                GameState native = GameSession.CreateColdProcess().State with { AppliedBattleResultIds = ["earned-before", "earned-after"] };
                new GameSession(native).Save(portable, compact: true);
                string name = Store.NextName("stopped-0000000100");
                Index = Path.Combine(Store.Directory, name + ".json");
                Manifest = Path.Combine(Store.Directory, name + ".run.json");
                AutoPlayCheckpointStore.Write(portable, Index);
                foreach (string checkpoint in new[] { "old.json", "returned.json", "event.json" })
                {
                    File.Copy(Index, Path.Combine(Store.Directory, checkpoint));
                }
                var (state, _, _) = AutoPlayChoiceCheckpointLifetimeTests.Closed();
                state.InputSearch!.Closed = !openSearch;
                state.Snapshot = Path.GetFileName(Index);
                state.SnapshotIndexSha256 = AutoPlayCheckpointStore.IndexSha256(Index);
                JsonNode metadata = JsonSerializer.SerializeToNode(state, AutoPlayController.JsonOptions)!;
                metadata["UnrecognizedOptionalFacts"] = new JsonObject { ["Preserve"] = 17 };
                File.WriteAllBytes(Manifest, AutoPlayCampaignManifest.Encode(JsonSerializer.SerializeToUtf8Bytes(metadata)));
                SourceHash = Hash(Manifest);
                IndexHash = Hash(Index);
                NativeHash = AutoPlayCheckpointStore.ReadStream(Index, stream => Convert.ToHexStringLower(SHA256.HashData(stream)));
            }
            catch
            {
                Store?.Dispose();
                Directory.Delete(Root, recursive: true);
                throw;
            }
        }

        internal AutoPlayChoiceCheckpointCompaction Compact(long budget = 1000000) => Store.CompactClosedForwardInputCheckpoints(Manifest, SourceHash, IndexHash, NativeHash, budget);

        public void Dispose()
        {
            Store.Dispose();
            Directory.Delete(Root, recursive: true);
        }
    }
}
