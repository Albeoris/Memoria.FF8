using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayCheckpointStoreTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ColdCollectionVerificationDoesNotAllocateEveryDecodedBlock(bool suppliedProof)
    {
        using TestDirectory files = new();
        byte[][] blocks = Enumerable.Range(0, 12).Select(index => Enumerable.Repeat((byte)(index + 1), index == 11 ? 37 : 131072).ToArray()).ToArray();
        string path = WriteBlocks(files, blocks);
        using AutoPlayCheckpointStore.CollectionVerification? proof = suppliedProof ? new() : null;
        long before = GC.GetAllocatedBytesForCurrentThread();
        HashSet<string> retained = AutoPlayCheckpointStore.VerifyCollectionCheckpoints(files.Directory, [Path.GetFileName(path)], proof, holdVerifiedFiles: false, TestContext.Current.CancellationToken);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(blocks.Length, retained.Count);
        Assert.True(allocated < blocks.Sum(block => block.Length) / 2, $"Cold collection allocated {allocated} bytes for the decoded blocks.");
    }

    [Fact]
    public void CollectionVerificationRejectsCorruptBlocksAndCanRetryWithoutCachingFailedProof()
    {
        using TestDirectory files = new();
        byte[][] blocks = [Enumerable.Repeat((byte)17, 9001).ToArray(), Enumerable.Repeat((byte)29, 85001).ToArray()];
        string path = WriteBlocks(files, blocks);
        string damaged = Path.Combine(files.Blocks, ReadHashes(path)[1] + ".br");
        byte[] original = File.ReadAllBytes(damaged);
        WriteCompressed(damaged, Enumerable.Repeat((byte)31, blocks[1].Length).ToArray());
        using AutoPlayCheckpointStore.CollectionVerification proof = new();
        Assert.Throws<InvalidDataException>(() => AutoPlayCheckpointStore.VerifyCollectionCheckpoints(files.Directory, [Path.GetFileName(path)], proof, holdVerifiedFiles: false, TestContext.Current.CancellationToken));
        File.WriteAllBytes(damaged, original);
        Assert.Equal(blocks.Length, AutoPlayCheckpointStore.VerifyCollectionCheckpoints(files.Directory, [Path.GetFileName(path)], proof, holdVerifiedFiles: false, TestContext.Current.CancellationToken).Count);
    }

    [Fact]
    public void CancelledCollectionKeepsItsCallerOwnedProofUntilDisposalAndRejectsLaterUse()
    {
        using TestDirectory files = new();
        string path = WriteBlocks(files, [Enumerable.Repeat((byte)17, 9001).ToArray()]);
        string block = Directory.GetFiles(files.Blocks).Single();
        using CancellationTokenSource cancellation = new();
        using AutoPlayCheckpointStore.CollectionVerification proof = new();
        IEnumerable<string> Checkpoints()
        {
            yield return Path.GetFileName(path);
            cancellation.Cancel();
            yield return Path.GetFileName(path);
        }
        Assert.Throws<OperationCanceledException>(() => AutoPlayCheckpointStore.VerifyCollectionCheckpoints(files.Directory, Checkpoints(), proof, holdVerifiedFiles: true, cancellation.Token));
        if (OperatingSystem.IsWindows())
        {
            Assert.Throws<IOException>(() => File.Open(block, FileMode.Open, FileAccess.Write, FileShare.Read));
        }
        proof.Dispose();
        using FileStream writable = File.Open(block, FileMode.Open, FileAccess.Write, FileShare.Read);
        Assert.Throws<ObjectDisposedException>(() => proof.VerifyBlock(block, ReadHashes(path)[0], 9001, hold: true));
    }

    [Fact]
    public void IndexedReadsPreserveUnevenSlicesAndRewindWithoutAllocatingEveryDecodedBlock()
    {
        using TestDirectory files = new();
        byte[][] blocks = Enumerable.Range(0, 12).Select(index => Enumerable.Repeat((byte)(index + 1), index == 11 ? 37 : 131072).ToArray()).ToArray();
        string path = WriteBlocks(files, blocks);
        byte[] expected = blocks.SelectMany(block => block).ToArray();
        byte[] slice = new byte[17003];
        AutoPlayCheckpointStore.ReadStream(path, stream =>
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            int position = 0;
            while (true)
            {
                Assert.Equal(0, stream.Read(Span<byte>.Empty));
                int count = stream.Read(slice);
                if (count == 0)
                {
                    break;
                }
                Assert.True(expected.AsSpan(position, count).SequenceEqual(slice.AsSpan(0, count)));
                position += count;
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(expected.Length, position);
            Assert.True(allocated < expected.Length / 2, $"Sequential indexed read allocated {allocated} bytes for {expected.Length} payload bytes.");
            stream.Position = 0;
            using MemoryStream replay = new();
            stream.CopyTo(replay, 8191);
            Assert.Equal(expected, replay.ToArray());
            Assert.Throws<NotSupportedException>(() => stream.Seek(1, SeekOrigin.Begin));
            return 0;
        });
    }

    [Theory]
    [InlineData("checksum")]
    [InlineData("extra")]
    [InlineData("short")]
    [InlineData("missing")]
    public void IndexedReadDoesNotExposeOrSkipAnUnverifiedBlock(string failure)
    {
        using TestDirectory files = new();
        byte[][] blocks = [Enumerable.Repeat((byte)17, 9001).ToArray(), Enumerable.Repeat((byte)29, 85001).ToArray(), new byte[] { 1, 2, 3 }];
        string path = WriteBlocks(files, blocks);
        string damaged = Path.Combine(files.Blocks, ReadHashes(path)[1] + ".br");
        byte[] original = File.ReadAllBytes(damaged);
        if (failure == "missing")
        {
            File.Delete(damaged);
        }
        else
        {
            byte[] replacement = failure switch
            {
                "extra" => blocks[1].Append((byte)3).ToArray(),
                "short" => blocks[1][..^1],
                _ => Enumerable.Repeat((byte)31, blocks[1].Length).ToArray()
            };
            WriteCompressed(damaged, replacement);
        }
        AutoPlayCheckpointStore.ReadStream(path, stream =>
        {
            byte[] first = new byte[blocks[0].Length];
            stream.ReadExactly(first);
            Assert.Equal(blocks[0], first);
            byte[] next = Enumerable.Repeat((byte)211, 17003).ToArray();
            Exception? error = Record.Exception(() => stream.Read(next));
            Assert.True(error is IOException or InvalidDataException, error?.ToString());
            Assert.All(next, value => Assert.Equal(211, value));
            Assert.Equal(blocks[0].Length, stream.Position);
            File.WriteAllBytes(damaged, original);
            byte[] recovered = new byte[blocks[1].Length];
            stream.ReadExactly(recovered);
            Assert.Equal(blocks[1], recovered);
            return 0;
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NormalStateStagingVerifiesBothNewAndRetainedBlocks(bool corruptRetained)
    {
        using TestDirectory retained = new();
        using TestDirectory staging = new();
        GameState first = GameSession.CreateColdProcess().State with { FieldId = 130, X = 17 };
        string previous = retained.PathFor("previous.json");
        AutoPlayCheckpointStore.WriteStagedState(first, previous, new CaptureWriteBudget(10000000), 10000000);
        GameState next = first with { X = 29 };
        if (corruptRetained)
        {
            using TestDirectory comparison = new();
            string expected = comparison.PathFor("expected.json");
            AutoPlayCheckpointStore.WriteStagedState(next, expected, new CaptureWriteBudget(10000000), 10000000);
            string shared = ReadHashes(previous).Intersect(ReadHashes(expected)).First();
            string block = Path.Combine(retained.Blocks, shared + ".br");
            WriteCompressed(block, new byte[] { 1, 2, 3 });
        }
        string proposed = staging.PathFor("proposed.json");
        Action stage = () => AutoPlayCheckpointStore.StageState(next, proposed, retained.Directory, new CaptureWriteBudget(10000000), 10000000);
        if (corruptRetained)
        {
            Assert.Throws<EndOfStreamException>(stage);
        }
        else
        {
            stage();
            Assert.NotEmpty(Directory.GetFiles(staging.Blocks));
            Assert.True(Directory.GetFiles(staging.Blocks).Length < ReadHashes(proposed).Length);
            AutoPlayCheckpointStore.PublishStagedBlocks(staging.Directory, retained.Directory, []);
            File.Move(proposed, retained.PathFor("next.json"));
            GameState restored = AutoPlayCheckpointStore.Load(retained.PathFor("next.json"));
            Assert.Equal((130, 29f), (restored.FieldId, restored.X));
            Assert.Equal(first.AppliedBattleResultIds, restored.AppliedBattleResultIds);
        }
    }

    private static string WriteBlocks(TestDirectory files, byte[][] blocks)
    {
        Directory.CreateDirectory(files.Blocks);
        var index = new
        {
            AutoPlayCheckpoint = 1,
            Length = blocks.Sum(block => (long)block.Length),
            Blocks = blocks.Select(block => new { Hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(block)), Length = block.Length }).ToArray()
        };
        for (int i = 0; i < blocks.Length; i++)
        {
            WriteCompressed(Path.Combine(files.Blocks, index.Blocks[i].Hash + ".br"), blocks[i]);
        }
        string path = files.PathFor("indexed.json");
        File.WriteAllText(path, JsonSerializer.Serialize(index));
        return path;
    }

    private static void WriteCompressed(string path, byte[] payload)
    {
        using FileStream file = File.Create(path);
        using System.IO.Compression.BrotliStream compressed = new(file, System.IO.Compression.CompressionLevel.Fastest);
        compressed.Write(payload);
    }

    [Fact]
    public void InPlaceConversionAndSaveTemporarySourcePreserveTheirPayloads()
    {
        using TestDirectory files = new();
        string stored = files.PathFor("stored.json");
        GameSession session = GameSession.CreateColdProcess();
        session.Save(stored, compact: true);
        string expected = JsonSerializer.Serialize(GameSession.Load(stored));
        AutoPlayCheckpointStore.Write(stored, stored);
        Assert.True(AutoPlayCheckpointStore.IsStored(stored));
        Assert.Equal(expected, JsonSerializer.Serialize(AutoPlayCheckpointStore.Load(stored)));
        AutoPlayCheckpointStore.Write(stored, stored);
        Assert.Equal(expected, JsonSerializer.Serialize(AutoPlayCheckpointStore.Load(stored)));
        string temporarySource = stored + ".tmp";
        session.Save(temporarySource, compact: true);
        byte[] sourceBytes = File.ReadAllBytes(temporarySource);
        AutoPlayCheckpointStore.Write(temporarySource, stored);
        Assert.Equal(sourceBytes, File.ReadAllBytes(temporarySource));
        Assert.Equal(expected, JsonSerializer.Serialize(AutoPlayCheckpointStore.Load(stored)));
        Assert.Empty(Directory.GetFiles(files.Directory, "*.index-*.tmp"));
    }

    [Fact]
    public void FailedInPlaceConversionKeepsTheOriginalStandaloneSave()
    {
        using TestDirectory files = new();
        string source = files.PathFor("standalone.json");
        GameSession.CreateColdProcess().Save(source, compact: true);
        byte[] previous = File.ReadAllBytes(source);
        Assert.Throws<IOException>(() => AutoPlayCheckpointStore.Write(source, source, maxBlockBytes: 0));
        Assert.Equal(previous, File.ReadAllBytes(source));
        Assert.False(AutoPlayCheckpointStore.IsStored(source));
        GameSession.Load(source);
        Assert.Empty(Directory.GetFiles(files.Directory, "*.index-*.tmp"));
    }

    [Fact]
    public void CompactAndLegacySavesRoundTripWithTheSameStateAndProjection()
    {
        using TestDirectory files = new();
        GameState state = GameSession.CreateColdProcess().State with { FieldId = 130, X = 17, Y = 29 };
        GameSession session = new(state);
        foreach (bool compact in new[] { true, false })
        {
            string source = files.PathFor("source.json");
            string stored = files.PathFor("stored.json");
            session.Save(source, compact: compact);
            AutoPlayCheckpointStore.Write(source, stored);
            Assert.True(AutoPlayCheckpointStore.IsStored(stored));
            Assert.False(AutoPlayCheckpointStore.IsStored(source));
            Assert.Equal(JsonSerializer.Serialize(GameSession.Load(source)), JsonSerializer.Serialize(AutoPlayCheckpointStore.Load(stored)));
            Assert.Equal(130, AutoPlayCheckpointStore.ReadProjection<Projection>(stored).FieldId);
            Assert.Equal(130, AutoPlayCheckpointStore.Load(source).FieldId);
            Assert.Empty(Directory.GetFiles(files.Directory, ".checkpoint-read-*"));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Open_player_selection_reads_the_original_snapshot_after_the_path_is_replaced(bool compact, bool indexed)
    {
        using TestDirectory files = new();
        string path = files.PathFor("selected.json");
        GameSession first = new(new GameState { Scene = SceneKind.Field, FieldId = 130, X = 17 });
        first.Save(path, compact: compact);
        if (indexed)
        {
            AutoPlayCheckpointStore.Write(path, path);
        }
        using FileStream selected = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        File.Move(path, files.PathFor("retired.json"));
        GameSession newer = new(new GameState { Scene = SceneKind.Field, FieldId = 131, X = 19 });
        newer.Save(path, compact: true);

        GameState restored = PlayerStateLoader.Load(selected, path);
        Assert.Equal((130, 17f), (restored.FieldId, restored.X));
        GameState onDisk = GameSession.Load(path);
        Assert.Equal((131, 19f), (onDisk.FieldId, onDisk.X));
    }

    [Fact]
    public void IdenticalPayloadBlocksAreSharedAndStoredCheckpointsImportToAnotherDirectory()
    {
        using TestDirectory files = new();
        using TestDirectory imported = new();
        string source = files.PathFor("source.json");
        File.WriteAllText(source, JsonSerializer.Serialize(new { FieldId = 42, Padding = new string('a', 150000) }));
        AutoPlayCheckpointStore.Write(source, files.PathFor("first.json"));
        string[] originalBlocks = Directory.GetFiles(files.Blocks);
        Assert.True(ReadHashes(files.PathFor("first.json")).Length >= 2);
        AutoPlayCheckpointStore.Write(source, files.PathFor("second.json"));
        Assert.Equal(originalBlocks.Order(), Directory.GetFiles(files.Blocks).Order());
        AutoPlayCheckpointStore.Write(files.PathFor("first.json"), imported.PathFor("copied.json"));
        Assert.Equal(42, AutoPlayCheckpointStore.ReadProjection<Projection>(imported.PathFor("copied.json")).FieldId);
        Assert.Equal(originalBlocks.Select(System.IO.Path.GetFileName).Order(), Directory.GetFiles(imported.Blocks).Select(System.IO.Path.GetFileName).Order());
    }

    [Fact]
    public void IndexedImportPreservesTheIndexAndCopiesSharedBlocksOnlyOnce()
    {
        using TestDirectory sourceFiles = new();
        using TestDirectory destinationFiles = new();
        string payload = sourceFiles.PathFor("source.json");
        string first = sourceFiles.PathFor("first.json");
        string second = sourceFiles.PathFor("second.json");
        File.WriteAllText(payload, JsonSerializer.Serialize(new { FieldId = 42, Padding = new string('a', 150000) }));
        AutoPlayCheckpointStore.Write(payload, first);
        AutoPlayCheckpointStore.Write(payload, second);
        long blockBytes = Directory.GetFiles(sourceFiles.Blocks).Sum(path => new FileInfo(path).Length);

        AutoPlayCheckpointStore.Importer importer = new(destinationFiles.Directory, blockBytes);
        string importedFirst = destinationFiles.PathFor("first.json");
        string importedSecond = destinationFiles.PathFor("second.json");
        importer.Import(first, importedFirst);
        importer.Import(second, importedSecond);

        Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(importedFirst));
        Assert.Equal(File.ReadAllBytes(second), File.ReadAllBytes(importedSecond));
        Assert.Equal(blockBytes, Directory.GetFiles(destinationFiles.Blocks).Sum(path => new FileInfo(path).Length));
        Assert.Equal(42, AutoPlayCheckpointStore.ReadProjection<Projection>(importedSecond).FieldId);
        Assert.Empty(Directory.GetFiles(sourceFiles.Directory, ".checkpoint-read-*.tmp"));
    }

    [Theory]
    [InlineData("budget")]
    [InlineData("corrupt")]
    [InlineData("missing")]
    public void RejectedIndexedImportPreservesThePreviousIndexAndRemovesPartialCopies(string reason)
    {
        using TestDirectory sourceFiles = new();
        using TestDirectory destinationFiles = new();
        string payload = sourceFiles.PathFor("source.json");
        string indexed = sourceFiles.PathFor("index.json");
        File.WriteAllText(payload, JsonSerializer.Serialize(new { FieldId = 42, Padding = new string('a', 150000) }));
        AutoPlayCheckpointStore.Write(payload, indexed);
        string[] hashes = ReadHashes(indexed);
        Assert.NotEqual(hashes[0], hashes[^1]);
        long firstBlockBytes = new FileInfo(Path.Combine(sourceFiles.Blocks, hashes[0] + ".br")).Length;
        string lastBlock = Path.Combine(sourceFiles.Blocks, hashes[^1] + ".br");
        if (reason == "corrupt")
        {
            File.Copy(Path.Combine(sourceFiles.Blocks, hashes[0] + ".br"), lastBlock, overwrite: true);
        }
        else if (reason == "missing")
        {
            File.Delete(lastBlock);
        }
        string destination = destinationFiles.PathFor("checkpoint.json");
        File.WriteAllText(destination, "{\"FieldId\":7}");
        AutoPlayCheckpointStore.Importer importer = new(destinationFiles.Directory, reason == "budget" ? firstBlockBytes : AutoPlayCheckpointStore.MaxBlockBytes);

        switch (reason)
        {
            case "corrupt":
                Assert.Throws<InvalidDataException>(() => importer.Import(indexed, destination));
                break;
            case "missing":
                Assert.Throws<FileNotFoundException>(() => importer.Import(indexed, destination));
                break;
            default:
                Assert.Throws<IOException>(() => importer.Import(indexed, destination));
                break;
        }
        Assert.Equal(7, AutoPlayCheckpointStore.ReadProjection<Projection>(destination).FieldId);
        Assert.Empty(Directory.GetFiles(destinationFiles.Blocks));
        Assert.Empty(Directory.GetFiles(destinationFiles.Directory, "*.tmp"));
    }

    [Fact]
    public void FailureIndexFitsInAnIndexSizedBudgetWhenAllBlocksAreAlreadyRetained()
    {
        using TestDirectory retained = new();
        using TestDirectory staging = new();
        byte[] random = new byte[150000];
        new Random(11).NextBytes(random);
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new { FieldId = 42, Padding = Convert.ToBase64String(random) });
        string source = retained.PathFor("source.json");
        string previous = retained.PathFor("previous.json");
        File.WriteAllBytes(source, payload);
        AutoPlayCheckpointStore.Write(source, previous);
        string[] originalBlocks = Directory.GetFiles(retained.Blocks);
        long indexSize = new FileInfo(previous).Length;
        Assert.True(indexSize < payload.Length);
        var budget = new CaptureWriteBudget(indexSize);
        using MemoryStream input = new(payload);

        string staged = staging.PathFor("failure-source.json");
        AutoPlayCheckpointStore.Stage(input, staged, retained.Directory, budget);

        Assert.Equal(0, budget.Remaining);
        Assert.Equal(originalBlocks.Order(), Directory.GetFiles(retained.Blocks).Order());
        Assert.False(Directory.Exists(staging.Blocks));
        Assert.Equal(ReadHashes(previous), ReadHashes(staged));
        string published = retained.PathFor("failure-source.json");
        File.Move(staged, published);
        Assert.Equal(42, AutoPlayCheckpointStore.ReadProjection<Projection>(published).FieldId);
        Assert.Equal(42, AutoPlayCheckpointStore.ReadProjection<Projection>(previous).FieldId);
    }

    [Fact]
    public void StagedCheckpointChargesOnlyNovelBlocksAndPreservesExistingClosureOnRejectionAndCollision()
    {
        using TestDirectory files = new();
        using TestDirectory expected = new();
        byte[] random = new byte[300000];
        new Random(43).NextBytes(random);
        string padding = Convert.ToBase64String(random);
        byte[] oldPayload = JsonSerializer.SerializeToUtf8Bytes(new { FieldId = 11, Padding = padding });
        byte[] newPayload = JsonSerializer.SerializeToUtf8Bytes(new { FieldId = 29, Padding = padding });
        string previous = files.PathFor("previous.json");
        string destination = files.PathFor("current.json");
        AutoPlayCheckpointStore.WriteStaged(new MemoryStream(oldPayload), previous, new CaptureWriteBudget(1000000), 1000000);
        var before = Directory.GetFiles(files.Blocks).Select(Path.GetFileName).ToHashSet();
        string proposed = expected.PathFor("proposed.json");
        AutoPlayCheckpointStore.WriteStaged(new MemoryStream(newPayload), proposed, new CaptureWriteBudget(1000000), 1000000);
        long newBytes = Directory.GetFiles(expected.Blocks).Where(path => !before.Contains(Path.GetFileName(path))).Sum(path => new FileInfo(path).Length);
        long indexBytes = new FileInfo(proposed).Length;
        long expectedBytes = newBytes + indexBytes;
        Assert.InRange(newBytes, 1, newPayload.Length - 1);
        Assert.Contains(Directory.GetFiles(expected.Blocks), path => before.Contains(Path.GetFileName(path)));
        Assert.Throws<IOException>(() => AutoPlayCheckpointStore.WriteStaged(new MemoryStream(newPayload), destination, new CaptureWriteBudget(expectedBytes - 1), 1000000));
        Assert.False(File.Exists(destination));
        Assert.Empty(Directory.GetDirectories(files.Directory, ".checkpoint-write-*"));
        Assert.Equal(before.Order(), Directory.GetFiles(files.Blocks).Select(Path.GetFileName).Order());

        Directory.CreateDirectory(destination);
        Exception? collision = Record.Exception(() => AutoPlayCheckpointStore.WriteStaged(new MemoryStream(newPayload), destination, new CaptureWriteBudget(expectedBytes), 1000000));
        Assert.True(collision is IOException or UnauthorizedAccessException, collision?.ToString());
        Assert.True(Directory.Exists(destination));
        Assert.Empty(Directory.GetDirectories(files.Directory, ".checkpoint-write-*"));
        Assert.Equal(before.Order(), Directory.GetFiles(files.Blocks).Select(Path.GetFileName).Order());
        Assert.Equal(11, AutoPlayCheckpointStore.ReadProjection<Projection>(previous).FieldId);
        Directory.Delete(destination);

        CaptureWriteBudget retry = new(expectedBytes);
        AutoPlayCheckpointStore.WriteStaged(new MemoryStream(newPayload), destination, retry, 1000000);
        Assert.Equal(0, retry.Remaining);
        Assert.Equal(29, AutoPlayCheckpointStore.ReadProjection<Projection>(destination).FieldId);
        Assert.Equal(11, AutoPlayCheckpointStore.ReadProjection<Projection>(previous).FieldId);
    }

    [Fact]
    public void CompactFailureWriteCannotGrowPastItsLimitAndHeaderRewritesAreFree()
    {
        GameSession session = GameSession.CreateColdProcess();
        using MemoryStream baseline = new();
        session.SaveCompactSnapshot(baseline);
        // Save timestamps can have different numbers of fractional-second digits.
        const int timestampLengthRange = 8;
        long rejectedLimit = baseline.Length - timestampLengthRange - 1;
        using MemoryStream rejected = new();
        using Stream tooSmall = new CaptureWriteBudget(rejectedLimit).Limit(rejected);
        Assert.Throws<IOException>(() => session.SaveCompactSnapshot(tooSmall));
        Assert.InRange(rejected.Length, 0L, rejectedLimit);
        using MemoryStream accepted = new();
        long acceptedLimit = baseline.Length + timestampLengthRange;
        CaptureWriteBudget budget = new(acceptedLimit);
        using Stream bounded = budget.Limit(accepted);
        session.SaveCompactSnapshot(bounded);
        Assert.InRange(accepted.Length, baseline.Length - timestampLengthRange, acceptedLimit);
        Assert.Equal(acceptedLimit - accepted.Length, budget.Remaining);
    }

    [Fact]
    public void ContentBoundariesShareTheSuffixAfterAnEarlierValueChangesLength()
    {
        using TestDirectory files = new();
        byte[] random = new byte[500000];
        new Random(12345).NextBytes(random);
        string padding = Convert.ToBase64String(random);
        string source = files.PathFor("source.json");
        File.WriteAllText(source, JsonSerializer.Serialize(new { FieldId = 1, Padding = padding }));
        AutoPlayCheckpointStore.Write(source, files.PathFor("first.json"));
        string[] first = ReadHashes(files.PathFor("first.json"));
        File.WriteAllText(source, JsonSerializer.Serialize(new { FieldId = 100000, Padding = padding }));
        AutoPlayCheckpointStore.Write(source, files.PathFor("second.json"));
        string[] second = ReadHashes(files.PathFor("second.json"));
        Assert.True(first.Intersect(second).Count() >= first.Length / 2);
        Assert.Equal(100000, AutoPlayCheckpointStore.ReadProjection<Projection>(files.PathFor("second.json")).FieldId);
    }

    [Fact]
    public void CorruptCompactSourceDoesNotReplaceACommittedIndex()
    {
        using TestDirectory files = new();
        string source = files.PathFor("source.json");
        string stored = files.PathFor("stored.json");
        GameSession.CreateColdProcess().Save(source, compact: true);
        AutoPlayCheckpointStore.Write(source, stored);
        byte[] previous = File.ReadAllBytes(stored);
        byte[] compact = File.ReadAllBytes(source);
        compact[^1] ^= 1;
        File.WriteAllBytes(source, compact);
        Assert.Throws<InvalidDataException>(() => AutoPlayCheckpointStore.Write(source, stored));
        Assert.Equal(previous, File.ReadAllBytes(stored));
    }

    [Fact]
    public void CollectionKeepsSharedBlocksAndDeletesOnlyUnreferencedManagedBlocks()
    {
        using TestDirectory files = new();
        string source = files.PathFor("source.json");
        File.WriteAllText(source, "{\"FieldId\":1}");
        AutoPlayCheckpointStore.Write(source, files.PathFor("old.json"));
        File.WriteAllText(source, "{\"FieldId\":2}");
        AutoPlayCheckpointStore.Write(source, files.PathFor("current.json"));
        AutoPlayCheckpointStore.Write(source, files.PathFor("shared.json"));
        string unrelated = System.IO.Path.Combine(files.Blocks, "other.br");
        File.WriteAllText(unrelated, "Unmanaged file");
        AutoPlayCheckpointStore.Collect(files.Directory, ["current.json", "shared.json"]);
        Assert.Equal(2, Directory.GetFiles(files.Blocks).Length);
        Assert.True(File.Exists(unrelated));
        Assert.Equal(2, AutoPlayCheckpointStore.ReadProjection<Projection>(files.PathFor("shared.json")).FieldId);
        Assert.Throws<FileNotFoundException>(() => AutoPlayCheckpointStore.ReadProjection<Projection>(files.PathFor("old.json")));
    }

    [Fact]
    public void CorruptionAndTraversalFailWithoutCollectingOtherBlocks()
    {
        using TestDirectory files = new();
        string source = files.PathFor("source.json");
        string stored = files.PathFor("stored.json");
        File.WriteAllText(source, "{\"FieldId\":42}");
        AutoPlayCheckpointStore.Write(source, stored);
        string block = Assert.Single(Directory.GetFiles(files.Blocks));
        File.WriteAllBytes(block, [0]);
        Assert.ThrowsAny<IOException>(() => AutoPlayCheckpointStore.ReadProjection<Projection>(stored));
        Assert.Empty(Directory.GetFiles(files.Directory, ".checkpoint-read-*"));
        Assert.Throws<InvalidDataException>(() => AutoPlayCheckpointStore.Collect(files.Directory, ["../outside.json"]));
        Assert.True(File.Exists(block));
        Assert.ThrowsAny<IOException>(() => AutoPlayCheckpointStore.Collect(files.Directory, ["stored.json"]));
        Assert.True(File.Exists(block));
        File.WriteAllText(stored, "{\"AutoPlayCheckpoint\":1,\"Length\":1,\"Blocks\":[{\"Hash\":\"../outside\",\"Length\":1}]}");
        Assert.Throws<InvalidDataException>(() => AutoPlayCheckpointStore.ReadProjection<Projection>(stored));
    }

    [Fact]
    public void ProjectionVerifiesTheLastBlockAfterReadingTheRequestedField()
    {
        using TestDirectory files = new();
        string source = files.PathFor("source.json");
        string indexed = files.PathFor("indexed.json");
        File.WriteAllText(source, JsonSerializer.Serialize(new { FieldId = 42, Padding = new string('a', 150000) }));
        AutoPlayCheckpointStore.Write(source, indexed);
        string[] hashes = ReadHashes(indexed);
        Assert.NotEqual(hashes[0], hashes[^1]);
        Assert.Equal(42, AutoPlayCheckpointStore.ReadProjection<Projection>(indexed).FieldId);

        File.Delete(Path.Combine(files.Blocks, hashes[^1] + ".br"));

        Assert.Throws<FileNotFoundException>(() => AutoPlayCheckpointStore.ReadProjection<Projection>(indexed));
    }

    [Fact]
    public void CaptureBudgetPreservesThePreviouslyCommittedCheckpoint()
    {
        using TestDirectory files = new();
        string source = files.PathFor("source.json");
        string stored = files.PathFor("stored.json");
        File.WriteAllText(source, "{\"FieldId\":1}");
        AutoPlayCheckpointStore.Write(source, stored);
        byte[] previous = File.ReadAllBytes(stored);
        File.WriteAllText(source, "{\"FieldId\":2}");
        IOException failure = Assert.Throws<IOException>(() => AutoPlayCheckpointStore.Write(source, stored, maxBlockBytes: 1));
        Assert.Contains("capture budget", failure.Message);
        Assert.Equal(previous, File.ReadAllBytes(stored));
        Assert.Equal(1, AutoPlayCheckpointStore.ReadProjection<Projection>(stored).FieldId);
        Assert.Empty(Directory.GetFiles(files.Blocks, "*.tmp"));
    }

    private static string[] ReadHashes(string path)
    {
        using JsonDocument index = JsonDocument.Parse(File.ReadAllText(path));
        return index.RootElement.GetProperty("Blocks").EnumerateArray().Select(block => block.GetProperty("Hash").GetString()!).ToArray();
    }

    private sealed record Projection(int FieldId);

    private sealed class TestDirectory : IDisposable
    {
        public string Directory { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "autoplay-checkpoint-tests-" + Guid.NewGuid().ToString("N"));
        public string Blocks => System.IO.Path.Combine(Directory, ".checkpoint-blocks");

        public TestDirectory()
        {
            System.IO.Directory.CreateDirectory(Directory);
        }

        public string PathFor(string name) => System.IO.Path.Combine(Directory, name);

        public void Dispose()
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
    }
}
