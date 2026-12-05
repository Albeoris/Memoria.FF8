using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods;

public sealed partial class DemasterTextureResolver
{
    private const long MaximumBattleEncodedBytes = 384L * 1024 * 1024;

    public BattleContentRetention? BeginBattleContentRetention(ResourceSourceDescriptor source)
    {
        // Encoded versions share system memory with the rest of the encounter, not with the GPU upload cache.
        long budget = Environment.Is64BitProcess ? Math.Min(MaximumBattleEncodedBytes, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 16) : 0;
        return budget > 0 && CanPrepareContentUploads(source) ? new(this, budget) : null;
    }

    /// <summary>Retains selected encoded file versions until the current battle finishes.</summary>
    public sealed class BattleContentRetention : IDisposable
    {
        private sealed record Entry(ModFile File, long Length, Lazy<byte[]> Bytes);

        private readonly object gate = new();
        private readonly Dictionary<ModFile, LinkedListNode<Entry>> entries = [];
        private readonly LinkedList<Entry> recent = [];
        private readonly long maximumBytes;
        private long bytes;
        private bool disposed;

        internal BattleContentRetention(DemasterTextureResolver resolver, long maximumBytes)
        {
            Resolver = resolver;
            this.maximumBytes = maximumBytes;
        }

        internal DemasterTextureResolver Resolver { get; }
        public bool IsActive => !Volatile.Read(ref disposed);

        /// <summary>Reads the version selected by a complete native upload into this encounter's encoded budget.</summary>
        public long PrepareUpload(ResourceSourceDescriptor source, TextureSourceUpload upload, long availableBytes)
        {
            if (availableBytes <= 0 || !IsActive || Resolver.SelectCompleteUpload(source, upload) is not { ContentStamp: { Length: > 0 } stamp } file || stamp.Length > availableBytes)
            {
                return 0;
            }
            return Read(file)?.LongLength ?? 0;
        }

        internal byte[]? Read(ModFile file)
        {
            if (file.ContentStamp is not { Length: > 0 } stamp || stamp.Length > maximumBytes || file.OpenTextureVersion is not { } open)
            {
                return null;
            }
            LinkedListNode<Entry> node;
            lock (gate)
            {
                if (disposed)
                {
                    return null;
                }
                if (entries.TryGetValue(file, out LinkedListNode<Entry>? existing))
                {
                    recent.Remove(existing);
                    recent.AddFirst(existing);
                    node = existing;
                }
                else
                {
                    if (!Reserve(stamp.Length))
                    {
                        return null;
                    }
                    node = recent.AddFirst(new Entry(file, stamp.Length, new Lazy<byte[]>(() => ReadVersion(open, stamp.Length))));
                    entries.Add(file, node);
                    bytes += stamp.Length;
                }
            }
            try
            {
                return node.Value.Bytes.Value;
            }
            catch
            {
                lock (gate)
                {
                    if (entries.TryGetValue(file, out LinkedListNode<Entry>? current) && ReferenceEquals(node, current))
                    {
                        Remove(current);
                    }
                }
                throw;
            }
        }

        private bool Reserve(long length)
        {
            for (LinkedListNode<Entry>? node = recent.Last; node is not null && bytes > maximumBytes - length;)
            {
                LinkedListNode<Entry>? previous = node.Previous;
                if (node.Value.Bytes.IsValueCreated)
                {
                    Remove(node);
                }
                node = previous;
            }
            return bytes <= maximumBytes - length;
        }

        private void Remove(LinkedListNode<Entry> node)
        {
            bytes -= node.Value.Length;
            entries.Remove(node.Value.File);
            recent.Remove(node);
        }

        private static byte[] ReadVersion(Func<FileStream> open, long expectedLength)
        {
            using FileStream stream = open();
            if (stream.Length != expectedLength)
            {
                throw new InvalidDataException("The selected texture file version has an unexpected length.");
            }
            byte[] data = GC.AllocateUninitializedArray<byte>(checked((int)expectedLength));
            stream.ReadExactly(data);
            return data;
        }

        public void Dispose()
        {
            lock (gate)
            {
                Volatile.Write(ref disposed, true);
                bytes = 0;
                entries.Clear();
                recent.Clear();
            }
        }
    }
}
