using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class AutoPlayCheckpointStore
{
    private const int MinimumBlockSize = 8192;
    private const int BlockSize = 131072;
    private static readonly ulong[] Gear = CreateGear();
    internal const long MaxBlockBytes = 64 * 1024 * 1024;
    internal const string BlockDirectoryName = ".checkpoint-blocks";
    private const string Marker = "{\"AutoPlayCheckpoint\":";
    private sealed record Block(string Hash, int Length);
    private sealed record Index(int AutoPlayCheckpoint, long Length, List<Block> Blocks);

    internal sealed class Importer(string directory, long maxBlockBytes = MaxBlockBytes, CaptureWriteBudget? budget = null)
    {
        // One restore owns the destination and imports immutable source blocks across its dependencies.
        private readonly string blocksDirectory = Path.Combine(Path.GetFullPath(directory), BlockDirectoryName);
        private readonly Dictionary<string, int> verifiedSources = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> verifiedDestinations = new(StringComparer.Ordinal);
        private readonly string temporarySuffix = ".import-" + Guid.NewGuid().ToString("N") + ".tmp";
        private long? storedBytes;

        internal void Import(string source, string destination)
        {
            if (Path.GetDirectoryName(Path.GetFullPath(destination)) != Path.GetDirectoryName(blocksDirectory))
            {
                throw new ArgumentException("The imported checkpoint must be local to its destination store.", nameof(destination));
            }
            if (!IsStored(source))
            {
                if (budget is null)
                {
                    Write(source, destination, maxBlockBytes);
                }
                else
                {
                    using FileStream compact = File.OpenRead(source);
                    WriteStaged(compact, destination, budget, maxBlockBytes);
                }
                storedBytes = null;
                return;
            }

            Index index = ReadIndex(source);
            string sourceBlocks = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source))!, BlockDirectoryName);
            CheckManagedPath(sourceBlocks);
            Directory.CreateDirectory(blocksDirectory);
            CheckManagedPath(blocksDirectory);
            long bytes = storedBytes ?? Directory.EnumerateFiles(blocksDirectory).Sum(path => new FileInfo(path).Length);
            List<Block> added = [];
            try
            {
                foreach (Block block in index.Blocks)
                {
                    string name = block.Hash + ".br";
                    string original = Path.Combine(sourceBlocks, name);
                    string target = Path.Combine(blocksDirectory, name);
                    if (!verifiedDestinations.ContainsKey(block.Hash) && !File.Exists(target))
                    {
                        bytes += CopyBlock(original, target, block, maxBlockBytes - bytes);
                        added.Add(block);
                        verifiedSources[original] = block.Length;
                        verifiedDestinations[block.Hash] = block.Length;
                        continue;
                    }
                    VerifyBlockOnce(verifiedSources, original, original, block);
                    VerifyBlockOnce(verifiedDestinations, block.Hash, target, block);
                }
                WriteIndex(index, destination, budget);
                storedBytes = bytes;
            }
            catch
            {
                foreach (Block block in added)
                {
                    File.Delete(Path.Combine(blocksDirectory, block.Hash + ".br"));
                    verifiedDestinations.Remove(block.Hash);
                }
                throw;
            }
        }

        private static void VerifyBlockOnce(Dictionary<string, int> verified, string key, string path, Block block)
        {
            if (verified.TryGetValue(key, out int length))
            {
                if (length != block.Length)
                {
                    throw new InvalidDataException("Shared checkpoint block has conflicting lengths.");
                }
                return;
            }
            ReadBlock(path, block);
            verified.Add(key, block.Length);
        }

        private long CopyBlock(string original, string target, Block block, long remainingBytes)
        {
            CheckManagedPath(original);
            using FileStream source = File.OpenRead(original);
            long length = source.Length;
            if (length > remainingBytes)
            {
                throw new IOException("Automatic exploration checkpoint capture budget exceeded; retain a standalone checkpoint and collect unreferenced blocks before continuing.");
            }
            budget?.Reserve(length);
            byte[] encoded = new byte[checked((int)length)];
            source.ReadExactly(encoded);
            using MemoryStream encodedSource = new(encoded, writable: false);
            ReadBlock(encodedSource, block);

            string temporary = target + temporarySuffix;
            try
            {
                using (FileStream output = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(encoded);
                }
                File.Move(temporary, target);
                return length;
            }
            finally
            {
                File.Delete(temporary);
            }
        }
    }

    public static bool IsStored(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return IsStored(stream);
    }

    private static bool IsStored(Stream stream)
    {
        long start = stream.Position;
        try
        {
            Span<byte> prefix = stackalloc byte[Marker.Length];
            return stream.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false) == prefix.Length && prefix.SequenceEqual(System.Text.Encoding.UTF8.GetBytes(Marker));
        }
        finally
        {
            stream.Position = start;
        }
    }

    public static void Write(string compactSource, string destination, long maxBlockBytes = MaxBlockBytes)
    {
        if (IsStored(compactSource))
        {
            Read(compactSource, materialized =>
            {
                Write(materialized, destination, maxBlockBytes);
                return true;
            });
            return;
        }
        string directory = Path.GetDirectoryName(Path.GetFullPath(destination))!;
        string blocksDirectory = Path.Combine(directory, BlockDirectoryName);
        Directory.CreateDirectory(blocksDirectory);
        CheckManagedPath(blocksDirectory);
        long storedBytes = Directory.EnumerateFiles(blocksDirectory).Sum(path => new FileInfo(path).Length);
        using FileStream source = File.OpenRead(compactSource);
        using Stream payload = OpenPayload(source);
        Index index = CreateIndex(payload, StoreBlock);
        payload.Dispose();
        source.Dispose();
        WriteIndex(index, destination);

        void StoreBlock(Block block, byte[] buffer)
        {
            string blockPath = Path.Combine(blocksDirectory, block.Hash + ".br");
            if (File.Exists(blockPath))
            {
                ReadBlock(blockPath, block);
            }
            else
            {
                string temporaryBlock = blockPath + ".tmp";
                try
                {
                    using (FileStream file = File.Create(temporaryBlock))
                    using (BrotliStream compressed = new(file, CompressionLevel.Fastest))
                    {
                        compressed.Write(buffer, 0, block.Length);
                    }
                    long compressedBytes = new FileInfo(temporaryBlock).Length;
                    if (storedBytes > maxBlockBytes - compressedBytes)
                    {
                        throw new IOException("Automatic exploration checkpoint capture budget exceeded; retain a standalone checkpoint and collect unreferenced blocks before continuing.");
                    }
                    File.Move(temporaryBlock, blockPath);
                    storedBytes += compressedBytes;
                }
                finally
                {
                    File.Delete(temporaryBlock);
                }
            }
        }
    }

    private static void WriteIndex(Index index, string destination, CaptureWriteBudget? budget = null)
    {
        string temporary = destination + ".index-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (budget is null)
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(index));
            }
            else
            {
                using FileStream file = new(temporary, FileMode.CreateNew, FileAccess.Write);
                using Stream bounded = budget.Limit(file);
                JsonSerializer.Serialize(bounded, index);
                file.Flush(true);
            }
            AutoPlayController.CommitCheckpointFile(temporary, destination);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal static void WriteStaged(Stream compactSource, string destination, CaptureWriteBudget budget, long maxBlockBytes)
    {
        using (compactSource)
        {
            WriteStaged(destination, (stagedIndex, directory) => Stage(compactSource, stagedIndex, directory, budget, maxBlockBytes));
        }
    }

    internal static void WriteStagedState(GameState state, string destination, CaptureWriteBudget budget, long maxBlockBytes, Action<double>? recordVerification = null) =>
        WriteStaged(destination, (stagedIndex, directory) => StageState(state, stagedIndex, directory, budget, maxBlockBytes, recordVerification));

    private static void WriteStaged(string destination, Action<string, string> stage)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(destination))!;
        string staging = Path.Combine(directory, ".checkpoint-write-" + Guid.NewGuid().ToString("N"));
        string stagedIndex = Path.Combine(staging, Path.GetFileName(destination));
        List<string> published = [];
        Directory.CreateDirectory(staging);
        try
        {
            stage(stagedIndex, directory);
            PublishStagedBlocks(staging, directory, published);
            AutoPlayController.CommitCheckpointFile(stagedIndex, destination);
        }
        catch
        {
            foreach (string block in published)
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
                // A staging cleanup failure cannot invalidate a published index.
            }
        }
    }

    internal static void PublishStagedBlocks(string staging, string directory, List<string> published)
    {
        string staged = Path.Combine(staging, BlockDirectoryName);
        if (!Directory.Exists(staged))
        {
            return;
        }
        string retained = Path.Combine(directory, BlockDirectoryName);
        Directory.CreateDirectory(retained);
        CheckManagedPath(retained);
        foreach (string block in Directory.EnumerateFiles(staged))
        {
            string destination = Path.Combine(retained, Path.GetFileName(block));
            File.Move(block, destination);
            published.Add(destination);
        }
    }

    internal static void Stage(Stream compactSource, string destination, string retainedDirectory, CaptureWriteBudget budget, long maxBlockBytes = MaxBlockBytes)
    {
        using Stream payload = OpenPayload(compactSource);
        StagePayload(payload.CopyTo, destination, retainedDirectory, budget, maxBlockBytes);
    }

    internal static void StageState(GameState state, string destination, string retainedDirectory, CaptureWriteBudget budget, long maxBlockBytes, Action<double>? recordVerification = null)
    {
        StagePayload(new GameSession(state).WriteSnapshotPayload, destination, retainedDirectory, budget, maxBlockBytes, verifyReusedBlocks: false);
        long start = recordVerification is null ? 0 : Stopwatch.GetTimestamp();
        using IndexedPayload payload = new(destination, ReadIndex(destination), retainedDirectory, measureVerification: recordVerification is not null);
        long indexTicks = start == 0 ? 0 : Stopwatch.GetTimestamp() - start;
        _ = GameSession.Load(payload);
        payload.CopyTo(Stream.Null);
        recordVerification?.Invoke((indexTicks + payload.VerificationTicks) * 1000d / Stopwatch.Frequency);
    }

    private static void StagePayload(Action<Stream> write, string destination, string retainedDirectory, CaptureWriteBudget budget, long maxBlockBytes, bool verifyReusedBlocks = true)
    {
        string retainedBlocks = Path.Combine(retainedDirectory, BlockDirectoryName);
        long remainingBlockBytes = maxBlockBytes;
        if (Directory.Exists(retainedBlocks))
        {
            CheckManagedPath(retainedBlocks);
            remainingBlockBytes -= Directory.EnumerateFiles(retainedBlocks).Sum(path => new FileInfo(path).Length);
        }
        string stagingBlocks = Path.Combine(Path.GetDirectoryName(destination)!, BlockDirectoryName);
        using MemoryStream compressedBytes = new();
        Index index = CreateIndex(write, StoreBlock);
        using FileStream indexFile = new(destination, FileMode.CreateNew, FileAccess.Write);
        using Stream boundedIndex = budget.Limit(indexFile);
        JsonSerializer.Serialize(boundedIndex, index);
        indexFile.Flush(true);

        void StoreBlock(Block block, byte[] buffer)
        {
            string name = block.Hash + ".br";
            string retained = Path.Combine(retainedBlocks, name);
            string staged = Path.Combine(stagingBlocks, name);
            if (File.Exists(retained))
            {
                if (verifyReusedBlocks)
                {
                    ReadBlock(retained, block);
                }
                return;
            }
            if (File.Exists(staged))
            {
                if (verifyReusedBlocks)
                {
                    ReadBlock(staged, block);
                }
                return;
            }
            compressedBytes.SetLength(0);
            compressedBytes.Position = 0;
            using (BrotliStream compressed = new(compressedBytes, CompressionLevel.Fastest, leaveOpen: true))
            {
                compressed.Write(buffer, 0, block.Length);
            }
            budget.Reserve(compressedBytes.Length);
            if (compressedBytes.Length > remainingBlockBytes)
            {
                throw new IOException("The failure dependency exceeds the remaining indexed checkpoint block budget.");
            }
            remainingBlockBytes -= compressedBytes.Length;
            Directory.CreateDirectory(stagingBlocks);
            using FileStream file = new(staged, FileMode.CreateNew, FileAccess.Write);
            compressedBytes.WriteTo(file);
            file.Flush(true);
        }
    }

    private static Index CreateIndex(Stream payload, Action<Block, byte[]> store) => CreateIndex(payload.CopyTo, store);

    private static Index CreateIndex(Action<Stream> write, Action<Block, byte[]> store)
    {
        using IndexWriter writer = new(store);
        write(writer);
        return writer.Complete();
    }

    private sealed class IndexWriter(Action<Block, byte[]> store) : Stream
    {
        private readonly byte[] buffer = new byte[BlockSize];
        private readonly List<Block> blocks = [];
        private long length;
        private int count;
        private ulong rolling;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> bytes)
        {
            foreach (byte value in bytes)
            {
                buffer[count++] = value;
                rolling = unchecked((rolling << 1) + Gear[value]);
                if (count >= MinimumBlockSize && ((rolling & 32767) == 0 || count == BlockSize))
                {
                    CutBlock();
                }
            }
        }

        internal Index Complete()
        {
            if (count > 0)
            {
                CutBlock();
            }
            if (length == 0)
            {
                throw new InvalidDataException("A checkpoint payload cannot be empty.");
            }
            return new(1, length, blocks);
        }

        private void CutBlock()
        {
            Block block = new(Convert.ToHexStringLower(SHA256.HashData(buffer.AsSpan(0, count))), count);
            store(block, buffer);
            blocks.Add(block);
            length = checked(length + count);
            count = 0;
            rolling = 0;
        }
    }

    private static Stream OpenPayload(Stream source)
    {
        using BinaryReader reader = new(source, System.Text.Encoding.UTF8, leaveOpen: true);
        if (!reader.ReadBytes(8).AsSpan().SequenceEqual("MFF8SAVE"u8))
        {
            source.Position = 0;
            return source;
        }
        if (reader.ReadInt32() != 1)
        {
            throw new InvalidDataException("Checkpoint source must be a supported compact save.");
        }
        int summaryLength = reader.ReadInt32();
        long payloadLength = reader.ReadInt64();
        if (summaryLength is < 1 or > 65536 || payloadLength < 1 || source.Length - 88 - summaryLength != payloadLength)
        {
            throw new InvalidDataException("Invalid compact checkpoint lengths.");
        }
        byte[] summaryHash = reader.ReadBytes(32);
        byte[] payloadHash = reader.ReadBytes(32);
        byte[] summary = reader.ReadBytes(summaryLength);
        if (!CryptographicOperations.FixedTimeEquals(summaryHash, SHA256.HashData(summary)) || !CryptographicOperations.FixedTimeEquals(payloadHash, SHA256.HashData(source)))
        {
            throw new InvalidDataException("Compact checkpoint checksum does not match.");
        }
        source.Position = 88 + summaryLength;
        return new GZipStream(source, CompressionMode.Decompress, leaveOpen: true);
    }

    internal static void VerifyCompactSnapshot(string path)
    {
        using FileStream source = File.OpenRead(path);
        VerifyCompactSnapshot(source);
    }

    private static void VerifyCompactSnapshot(Stream source)
    {
        using Stream payload = OpenPayload(source);
        if (ReferenceEquals(source, payload))
        {
            throw new InvalidDataException("A campaign manifest requires an authenticated compact standalone save.");
        }
    }

    internal static string IndexSha256(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    internal static void VerifyBundleSnapshot(string path, string? indexSha256, bool requireCompact = false)
    {
        bool indexed = IsStored(path);
        if (indexed)
        {
            if (!string.Equals(indexSha256, IndexSha256(path), StringComparison.Ordinal))
            {
                throw new InvalidDataException("The named checkpoint index does not match its manifest checksum.");
            }
        }
        else if (indexSha256 is not null)
        {
            throw new InvalidDataException("The run manifest requires a named checkpoint index.");
        }
        else if (requireCompact)
        {
            VerifyCompactSnapshot(path);
        }
    }

    internal static void ExportIndexedSnapshot(string manifest, string destination, long maxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        manifest = Path.GetFullPath(manifest);
        destination = Path.GetFullPath(destination);
        string sourceDirectory = Path.GetDirectoryName(manifest)!;
        string relative = Path.GetRelativePath(sourceDirectory, destination);
        if (relative == ".." || !Path.IsPathRooted(relative) && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("Export the portable snapshot outside its indexed checkpoint directory.", nameof(destination));
        }
        for (DirectoryInfo? parent = new(Path.GetDirectoryName(destination)!); parent is not null; parent = parent.Parent)
        {
            CheckManagedPath(parent.FullName);
        }
        if (File.Exists(destination) || Directory.Exists(destination))
        {
            throw new IOException("Portable export requires a new destination file.");
        }
        CheckManagedPath(manifest);
        string json = AutoPlayCampaignStore.ReadManifest(manifest).Json;
        AutoPlayRunState run = JsonSerializer.Deserialize<AutoPlayRunState>(json, AutoPlayController.JsonOptions) ?? throw new InvalidDataException("Empty checkpoint manifest.");
        if (run is not { Version: 1, Seed: 1, Snapshot: { } snapshot, SnapshotIndexSha256: not null } || snapshot != Path.GetFileName(snapshot))
        {
            throw new InvalidDataException("Portable export expects a manifest with a local indexed snapshot.");
        }
        string path = Path.Combine(sourceDirectory, snapshot);
        CheckManagedPath(path);
        VerifyBundleSnapshot(path, run.SnapshotIndexSha256);
        Index index = ReadIndex(path);
        if (index.Length > maxBytes)
        {
            throw new IOException("The decoded snapshot exceeds the requested portable export byte budget.");
        }
        string staging = destination + ".export-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (FileStream output = new(staging, FileMode.CreateNew, FileAccess.Write))
            using (IndexedPayload payload = new(path, index))
            {
                payload.CopyTo(output);
                output.Flush(true);
            }
            _ = GameSession.Load(staging);
            File.Move(staging, destination);
        }
        finally
        {
            File.Delete(staging);
        }
    }

    public static GameState Load(string path) => ReadStream(path, GameSession.Load);

    internal static GameState Load(string path, Action<double> recordVerification) => ReadStream(path, GameSession.Load, recordVerification);

    public static GameState Load(string path, Func<NativeLimitProgress> initializeLegacyAngelo) =>
        ReadStream(path, stream => GameSession.Load(stream, initializeLegacyAngelo));

    internal static GameState Load(Stream selected, string path, Func<NativeLimitProgress> initializeLegacyAngelo) =>
        ReadStream(selected, path, stream => GameSession.Load(stream, initializeLegacyAngelo));

    public static T ReadProjection<T>(string path) where T : class => ReadStream(path, GameSession.ReadSnapshotProjection<T>);

    public static void Validate(string path)
    {
        ReadProjection<Dictionary<string, JsonElement>>(path);
    }

    internal static T ReadStream<T>(string path, Func<Stream, T> read, Action<double>? recordVerification = null)
    {
        using FileStream selected = File.OpenRead(path);
        return ReadStream(selected, path, read, recordVerification);
    }

    private static T ReadStream<T>(Stream selected, string path, Func<Stream, T> read, Action<double>? recordVerification = null)
    {
        if (!IsStored(selected))
        {
            return read(selected);
        }
        long start = recordVerification is null ? 0 : Stopwatch.GetTimestamp();
        using IndexedPayload stream = new(path, ReadIndex(selected), measureVerification: recordVerification is not null);
        long indexTicks = start == 0 ? 0 : Stopwatch.GetTimestamp() - start;
        T result = read(stream);
        stream.CopyTo(Stream.Null);
        recordVerification?.Invoke((indexTicks + stream.VerificationTicks) * 1000d / Stopwatch.Frequency);
        return result;
    }

    // SnapshotStorage probes the compact header and rewinds for plain JSON backups.
    private sealed class IndexedPayload(string path, Index index, string? retainedDirectory = null, bool measureVerification = false) : Stream
    {
        private readonly byte[] decoded = new byte[index.Blocks.Max(block => block.Length)];
        private int blockIndex;
        private ReadOnlyMemory<byte> block;
        private long position;

        internal long VerificationTicks { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => index.Length;
        public override long Position
        {
            get => position;
            set => Seek(value, SeekOrigin.Begin);
        }

        public override int Read(Span<byte> buffer)
        {
            if (buffer.IsEmpty)
            {
                return 0;
            }
            if (block.IsEmpty)
            {
                if (blockIndex == index.Blocks.Count)
                {
                    return 0;
                }
                Block next = index.Blocks[blockIndex];
                long started = measureVerification ? Stopwatch.GetTimestamp() : 0;
                ReadIndexedBlock(path, next, retainedDirectory, decoded.AsSpan(0, next.Length));
                block = decoded.AsMemory(0, next.Length);
                blockIndex++;
                if (measureVerification)
                {
                    VerificationTicks += Stopwatch.GetTimestamp() - started;
                }
            }
            int count = Math.Min(buffer.Length, block.Length);
            block.Span[..count].CopyTo(buffer);
            block = block[count..];
            position += count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin)
        {
            if (origin != SeekOrigin.Begin || offset != 0)
            {
                throw new NotSupportedException("The indexed snapshot reader supports a header rewind only.");
            }
            blockIndex = 0;
            block = default;
            position = 0;
            return position;
        }
    }

    private static T Read<T>(string path, Func<string, T> read)
    {
        if (!IsStored(path))
        {
            return read(path);
        }
        Index index = ReadIndex(path);
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, ".checkpoint-read-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (FileStream output = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                foreach (Block block in index.Blocks)
                {
                    output.Write(ReadBlock(BlockPath(path, block), block));
                }
            }
            return read(temporary);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static Index ReadIndex(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return ReadIndex(stream);
    }

    private static Index ReadIndex(Stream stream)
    {
        Index index = JsonSerializer.Deserialize<Index>(stream) ?? throw new InvalidDataException("Empty checkpoint index.");
        if (index.AutoPlayCheckpoint != 1 || index.Length <= 0 || index.Blocks is null || index.Blocks.Count == 0)
        {
            throw new InvalidDataException("Unsupported checkpoint index.");
        }
        long length = 0;
        for (int i = 0; i < index.Blocks.Count; i++)
        {
            Block block = index.Blocks[i];
            if (block is null || block.Hash is null || block.Hash.Length != 64 || block.Hash.Any(character => character is not (>= '0' and <= '9') and not (>= 'a' and <= 'f')) || block.Length is < 1 or > BlockSize || i < index.Blocks.Count - 1 && block.Length < MinimumBlockSize)
            {
                throw new InvalidDataException("Invalid checkpoint block.");
            }
            length = checked(length + block.Length);
        }
        if (length != index.Length)
        {
            throw new InvalidDataException("Checkpoint length does not match its blocks.");
        }
        return index;
    }

    private static void ReadIndexedBlock(string path, Block block, string? retainedDirectory, Span<byte> decoded)
    {
        if (retainedDirectory is not null)
        {
            string staged = Path.Combine(Path.GetDirectoryName(path)!, BlockDirectoryName, block.Hash + ".br");
            if (!File.Exists(staged))
            {
                ReadBlock(BlockPath(Path.Combine(retainedDirectory, Path.GetFileName(path)), block), block, decoded);
                return;
            }
        }
        ReadBlock(BlockPath(path, block), block, decoded);
    }

    private static string BlockPath(string path, Block block)
    {
        string directory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, BlockDirectoryName);
        CheckManagedPath(directory);
        return Path.Combine(directory, block.Hash + ".br");
    }

    private static void CheckManagedPath(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException("Checkpoint storage cannot follow redirected filesystem entries.");
        }
    }

    private static ulong[] CreateGear()
    {
        ulong[] gear = new ulong[256];
        ulong seed = 0;
        for (int i = 0; i < gear.Length; i++)
        {
            seed = unchecked(seed + 0x9e3779b97f4a7c15UL);
            ulong value = seed;
            value = unchecked((value ^ (value >> 30)) * 0xbf58476d1ce4e5b9UL);
            value = unchecked((value ^ (value >> 27)) * 0x94d049bb133111ebUL);
            gear[i] = value ^ (value >> 31);
        }
        return gear;
    }

    private static byte[] ReadBlock(string path, Block block)
    {
        CheckManagedPath(path);
        using FileStream source = File.OpenRead(path);
        return ReadBlock(source, block);
    }

    private static byte[] ReadBlock(Stream source, Block block)
    {
        byte[] bytes = new byte[block.Length];
        ReadBlock(source, block, bytes);
        return bytes;
    }

    private static void ReadBlock(string path, Block block, Span<byte> bytes)
    {
        CheckManagedPath(path);
        using FileStream source = File.OpenRead(path);
        ReadBlock(source, block, bytes);
    }

    private static void ReadBlock(Stream source, Block block, Span<byte> bytes)
    {
        using BrotliStream compressed = new(source, CompressionMode.Decompress, leaveOpen: true);
        compressed.ReadExactly(bytes);
        if (compressed.ReadByte() != -1 || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(block.Hash), SHA256.HashData(bytes)))
        {
            throw new InvalidDataException("Checkpoint block checksum or length does not match.");
        }
    }

    // Each verification walk owns this state; an audit transfers it only after completion.
    // A cold mark may hold a bounded number of verified immutable files until the writer
    // rewalks current roots. Keep the read handle open so matching timestamps are never
    // sufficient to reuse proof of the underlying bytes.
    internal sealed class CollectionVerification : IDisposable
    {
        private const int MaximumHeldFiles = 65_536;
        private readonly Dictionary<string, (FileStream Stream, int? BlockLength)> held = new(StringComparer.OrdinalIgnoreCase);
        private byte[]? decoded;
        private bool disposed;

        internal void VerifyCompact(string path, bool hold)
        {
            Verify(path, null, hold, VerifyCompactSnapshot);
        }

        internal void VerifyBlock(string path, string hash, int length, bool hold)
        {
            if (length is < 1 or > BlockSize)
            {
                throw new InvalidDataException("Invalid checkpoint block length.");
            }
            Verify(path, length, hold, stream => ReadBlock(stream, new(hash, length), (decoded ??= new byte[BlockSize]).AsSpan(0, length)));
        }

        private void Verify(string path, int? blockLength, bool hold, Action<Stream> verify)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            CheckManagedPath(path);
            if (held.TryGetValue(path, out var existing))
            {
                if (existing.BlockLength != blockLength)
                {
                    throw new InvalidDataException("A verified checkpoint file changed its expected format or length.");
                }
                return;
            }

            FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
            bool retain = false;
            try
            {
                verify(stream);
                if (hold && OperatingSystem.IsWindows() && held.Count < MaximumHeldFiles)
                {
                    held.Add(path, (stream, blockLength));
                    retain = true;
                }
            }
            finally
            {
                if (!retain)
                {
                    stream.Dispose();
                }
            }
        }

        internal void ReleaseObsolete(HashSet<string> checkpoints, HashSet<string> blocks)
        {
            foreach (string path in held.Keys.ToArray())
            {
                string name = Path.GetFileName(path);
                if (!(held[path].BlockLength is null ? checkpoints : blocks).Contains(name))
                {
                    held.Remove(path, out var released);
                    released.Stream.Dispose();
                }
            }
        }

        public void Dispose()
        {
            foreach (var retained in held.Values)
            {
                retained.Stream.Dispose();
            }
            held.Clear();
            decoded = null;
            disposed = true;
        }
    }

    internal static HashSet<string> VerifyCollectionCheckpoints(string directory, IEnumerable<string> retainedCheckpoints, CollectionVerification? proof, bool holdVerifiedFiles, CancellationToken cancellationToken = default)
    {
        using CollectionVerification? local = proof is null ? new() : null;
        CollectionVerification verification = proof ?? local!;
        HashSet<string> retained = new(StringComparer.Ordinal);
        Dictionary<string, int> lengths = new(StringComparer.Ordinal);
        string blockDirectory = Path.Combine(directory, BlockDirectoryName);
        bool verifiedBlockDirectory = false;
        foreach (string checkpoint in retainedCheckpoints)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(checkpoint) || checkpoint != Path.GetFileName(checkpoint) || checkpoint is "." or "..")
            {
                throw new InvalidDataException("Retained checkpoint must be a filename within its run directory.");
            }
            string path = Path.Combine(directory, checkpoint);
            if (IsStored(path))
            {
                foreach (Block block in ReadIndex(path).Blocks)
                {
                    if (lengths.TryGetValue(block.Hash, out int existingLength))
                    {
                        if (existingLength != block.Length)
                        {
                            throw new InvalidDataException("Shared checkpoint block has conflicting lengths.");
                        }
                    }
                    else
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!verifiedBlockDirectory)
                        {
                            CheckManagedPath(blockDirectory);
                            verifiedBlockDirectory = true;
                        }
                        string blockPath = Path.Combine(blockDirectory, block.Hash + ".br");
                        verification.VerifyBlock(blockPath, block.Hash, block.Length, proof is not null && holdVerifiedFiles);
                        lengths.Add(block.Hash, block.Length);
                    }
                    retained.Add(block.Hash + ".br");
                }
            }
        }
        return retained;
    }

    public static void Collect(string directory, IEnumerable<string> retainedCheckpoints, Action? beforeRemovingBlocks = null)
    {
        Collect(directory, retainedCheckpoints, beforeRemovingBlocks, null, null);
    }

    internal static void Collect(string directory, IEnumerable<string> retainedCheckpoints, Action? beforeRemovingBlocks, CollectionVerification? proof, HashSet<string>? retainedNames)
    {
        directory = Path.GetFullPath(directory);
        HashSet<string> retained = VerifyCollectionCheckpoints(directory, retainedCheckpoints, proof, holdVerifiedFiles: false);
        if (proof is not null)
        {
            proof.ReleaseObsolete(retainedNames!, retained);
        }
        string blocksDirectory = Path.Combine(directory, BlockDirectoryName);
        if (Directory.Exists(blocksDirectory))
        {
            CheckManagedPath(blocksDirectory);
        }
        beforeRemovingBlocks?.Invoke();
        if (!Directory.Exists(blocksDirectory))
        {
            return;
        }
        foreach (string block in Directory.EnumerateFiles(blocksDirectory, "*.br"))
        {
            string name = Path.GetFileNameWithoutExtension(block);
            if (name.Length == 64 && name.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f') && !retained.Contains(Path.GetFileName(block)))
            {
                File.Delete(block);
            }
        }
    }
}
