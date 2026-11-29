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
        Span<byte> prefix = stackalloc byte[Marker.Length];
        return stream.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false) == prefix.Length && prefix.SequenceEqual(System.Text.Encoding.UTF8.GetBytes(Marker));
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
        string directory = Path.GetDirectoryName(Path.GetFullPath(destination))!;
        string staging = Path.Combine(directory, ".checkpoint-write-" + Guid.NewGuid().ToString("N"));
        string stagedIndex = Path.Combine(staging, Path.GetFileName(destination));
        List<string> published = [];
        Directory.CreateDirectory(staging);
        try
        {
            using (compactSource)
            {
                Stage(compactSource, stagedIndex, directory, budget, maxBlockBytes);
            }
            string stagedBlocks = Path.Combine(staging, BlockDirectoryName);
            if (Directory.Exists(stagedBlocks))
            {
                string retainedBlocks = Path.Combine(directory, BlockDirectoryName);
                Directory.CreateDirectory(retainedBlocks);
                CheckManagedPath(retainedBlocks);
                foreach (string block in Directory.EnumerateFiles(stagedBlocks))
                {
                    string target = Path.Combine(retainedBlocks, Path.GetFileName(block));
                    File.Move(block, target);
                    published.Add(target);
                }
            }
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

    internal static void Stage(Stream compactSource, string destination, string retainedDirectory, CaptureWriteBudget budget, long maxBlockBytes = MaxBlockBytes)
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
        using Stream payload = OpenPayload(compactSource);
        Index index = CreateIndex(payload, StoreBlock);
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
                ReadBlock(retained, block);
                return;
            }
            if (File.Exists(staged))
            {
                ReadBlock(staged, block);
                return;
            }
            compressedBytes.SetLength(0);
            compressedBytes.Position = 0;
            using (BrotliStream compressed = new(compressedBytes, CompressionLevel.Fastest, leaveOpen: true))
            {
                compressed.Write(buffer, 0, block.Length);
            }
            if (compressedBytes.Length > remainingBlockBytes)
            {
                throw new IOException("The failure dependency exceeds the remaining indexed checkpoint block budget.");
            }
            budget.Reserve(compressedBytes.Length);
            remainingBlockBytes -= compressedBytes.Length;
            Directory.CreateDirectory(stagingBlocks);
            using FileStream file = new(staged, FileMode.CreateNew, FileAccess.Write);
            compressedBytes.WriteTo(file);
            file.Flush(true);
        }
    }

    private static Index CreateIndex(Stream payload, Action<Block, byte[]> store)
    {
        byte[] buffer = new byte[BlockSize];
        List<Block> blocks = [];
        long length = 0;
        void StoreBlock(int count)
        {
            string hash = Convert.ToHexString(SHA256.HashData(buffer.AsSpan(0, count))).ToLowerInvariant();
            Block block = new(hash, count);
            store(block, buffer);
            blocks.Add(block);
            length = checked(length + count);
        }

        byte[] input = new byte[65536];
        int count = 0;
        ulong rolling = 0;
        int read;
        while ((read = payload.Read(input)) != 0)
        {
            for (int i = 0; i < read; i++)
            {
                byte value = input[i];
                buffer[count++] = value;
                rolling = unchecked((rolling << 1) + Gear[value]);
                if (count >= MinimumBlockSize && ((rolling & 32767) == 0 || count == BlockSize))
                {
                    StoreBlock(count);
                    count = 0;
                    rolling = 0;
                }
            }
        }
        if (count > 0)
        {
            StoreBlock(count);
        }
        if (length == 0)
        {
            throw new InvalidDataException("A checkpoint payload cannot be empty.");
        }
        return new Index(1, length, blocks);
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
        using Stream payload = OpenPayload(source);
        if (ReferenceEquals(source, payload))
        {
            throw new InvalidDataException("A campaign manifest requires an authenticated compact standalone save.");
        }
    }

    public static GameState Load(string path) => ReadStream(path, GameSession.Load);

    public static T ReadProjection<T>(string path) where T : class => ReadStream(path, GameSession.ReadSnapshotProjection<T>);

    public static void Validate(string path)
    {
        ReadProjection<Dictionary<string, JsonElement>>(path);
    }

    private static T ReadStream<T>(string path, Func<Stream, T> read)
    {
        if (!IsStored(path))
        {
            using FileStream file = File.OpenRead(path);
            return read(file);
        }
        using IndexedPayload stream = new(path, ReadIndex(path));
        T result = read(stream);
        stream.CopyTo(Stream.Null);
        return result;
    }

    // SnapshotStorage probes the compact header and rewinds for plain JSON backups.
    private sealed class IndexedPayload(string path, Index index) : Stream
    {
        private int blockIndex;
        private ReadOnlyMemory<byte> block;
        private long position;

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
                Block next = index.Blocks[blockIndex++];
                block = ReadBlock(BlockPath(path, next), next);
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
        using BrotliStream compressed = new(source, CompressionMode.Decompress, leaveOpen: true);
        byte[] bytes = new byte[block.Length];
        compressed.ReadExactly(bytes);
        if (compressed.ReadByte() != -1 || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(block.Hash), SHA256.HashData(bytes)))
        {
            throw new InvalidDataException("Checkpoint block checksum or length does not match.");
        }
        return bytes;
    }

    public static void Collect(string directory, IEnumerable<string> retainedCheckpoints, Action? beforeRemovingBlocks = null)
    {
        directory = Path.GetFullPath(directory);
        HashSet<string> retained = new(StringComparer.Ordinal);
        Dictionary<string, int> lengths = new(StringComparer.Ordinal);
        foreach (string checkpoint in retainedCheckpoints)
        {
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
                        ReadBlock(BlockPath(path, block), block);
                        lengths.Add(block.Hash, block.Length);
                    }
                    retained.Add(block.Hash + ".br");
                }
            }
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
