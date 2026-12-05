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
        private sealed class PreparedUpload
        {
            internal DecodedModImage? Image { get; set; }
        }

        private readonly object gate = new();
        private readonly Dictionary<ModFile, LinkedListNode<Entry>> entries = [];
        private readonly LinkedList<Entry> recent = [];
        private readonly long maximumBytes;
        private Dictionary<ModFile, PreparedUpload>? preparedUploads;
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
            return PrepareUpload(source, upload, availableBytes, prepareCompressed: false);
        }

        /// <summary>Retains a new encoded source version and prepares its deferred compressed image for the first live resolve.</summary>
        public long PrepareCompressedUpload(ResourceSourceDescriptor source, TextureSourceUpload upload, long availableBytes)
        {
            return PrepareUpload(source, upload, availableBytes, prepareCompressed: true);
        }

        private long PrepareUpload(ResourceSourceDescriptor source, TextureSourceUpload upload, long availableBytes, bool prepareCompressed)
        {
            if (availableBytes <= 0 || !IsActive || Resolver.SelectCompleteUpload(source, upload) is not { ContentStamp: { Length: > 0 } stamp } file || stamp.Length > availableBytes)
            {
                return 0;
            }
            if (!prepareCompressed)
            {
                return ReadVersioned(file, allowEviction: false)?.LongLength ?? 0;
            }
            if (ReservePreparation(file, stamp.Length) is not { } preparation)
            {
                return 0;
            }
            bool published = false;
            try
            {
                byte[]? encoded = ReadVersioned(file, allowEviction: false);
                if (encoded is not null && IsActive && ModImageDecoder.TryPrepareBc7Content(file, encoded) is { } image)
                {
                    ValidateContentImageDimensions(file, upload, image);
                    lock (gate)
                    {
                        if (!disposed && preparedUploads!.TryGetValue(file, out PreparedUpload? current) && ReferenceEquals(preparation, current))
                        {
                            preparation.Image = image;
                            published = true;
                        }
                    }
                }
                return encoded?.LongLength ?? 0;
            }
            finally
            {
                if (!published)
                {
                    lock (gate)
                    {
                        if (preparedUploads!.TryGetValue(file, out PreparedUpload? current) && ReferenceEquals(preparation, current))
                        {
                            preparedUploads.Remove(file);
                        }
                    }
                }
            }
        }

        private PreparedUpload? ReservePreparation(ModFile file, long length)
        {
            lock (gate)
            {
                if (disposed || entries.ContainsKey(file) || bytes > maximumBytes - length)
                {
                    return null;
                }
                Dictionary<ModFile, PreparedUpload>? prepared = preparedUploads;
                if (prepared is null)
                {
                    prepared = [];
                    Volatile.Write(ref preparedUploads, prepared);
                }
                if (prepared.ContainsKey(file))
                {
                    return null;
                }
                PreparedUpload reservation = new();
                prepared.Add(file, reservation);
                return reservation;
            }
        }

        internal DecodedModImage? ConsumePreparedUpload(ModFile file)
        {
            if (Volatile.Read(ref preparedUploads) is null)
            {
                return null;
            }
            lock (gate)
            {
                // Removing a pending reservation lets the live caller take ownership even if
                // the worker is still reading or constructing its deferred image.
                return preparedUploads!.Remove(file, out PreparedUpload? prepared) ? prepared.Image : null;
            }
        }

        internal byte[]? Read(ModFile file)
        {
            return ReadVersioned(file, allowEviction: true);
        }

        private byte[]? ReadVersioned(ModFile file, bool allowEviction)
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
                    // Optional preparation uses spare capacity. A live request can reclaim older versions.
                    if (bytes > maximumBytes - stamp.Length && (!allowEviction || !Reserve(stamp.Length)))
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
            preparedUploads?.Remove(node.Value.File);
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
                preparedUploads?.Clear();
            }
        }
    }
}
