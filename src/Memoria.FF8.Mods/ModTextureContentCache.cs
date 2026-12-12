namespace Memoria.FF8.Mods;

/// <summary>Runtime-owned encoded texture reuse. Borrowers keep their immutable buffers alive independently of eviction.</summary>
internal sealed class ModTextureContentCache : IDisposable
{
    internal sealed class Entry(long revision)
    {
        internal readonly object Gate = new();
        internal readonly long Revision = revision;
        internal WeakReference<byte[]>? Buffer;
        internal byte[]? Retained;
        internal LinkedListNode<Entry>? Node;
    }

    internal const long DefaultMaximumBytes = 256L * 1024 * 1024;
    private readonly object gate = new();
    private readonly LinkedList<Entry> recent = [];
    private readonly long maximumBytes;
    private HashSet<long>? activeRevisions;
    private long retainedBytes;
    private bool disposed;

    internal ModTextureContentCache(long maximumBytes = DefaultMaximumBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);
        this.maximumBytes = maximumBytes;
    }

    internal long RetainedBytes
    {
        get
        {
            lock (gate)
            {
                return retainedBytes;
            }
        }
    }

    internal byte[] Read(Entry entry, Func<byte[]> read)
    {
        lock (entry.Gate)
        {
            byte[]? bytes;
            lock (gate)
            {
                bytes = entry.Retained;
            }
            if (bytes is null)
            {
                if (entry.Buffer is not null && entry.Buffer.TryGetTarget(out byte[]? borrowed))
                {
                    bytes = borrowed;
                }
                else
                {
                    bytes = read();
                    entry.Buffer = new(bytes);
                }
            }
            lock (gate)
            {
                if (entry.Node is not null)
                {
                    recent.Remove(entry.Node);
                    recent.AddFirst(entry.Node);
                }
                else if (!disposed && bytes.Length <= maximumBytes && (activeRevisions is null || activeRevisions.Contains(entry.Revision)))
                {
                    while (retainedBytes > maximumBytes - bytes.Length && recent.Last is { } oldest)
                    {
                        Remove(oldest.Value);
                    }
                    entry.Retained = bytes;
                    entry.Node = recent.AddFirst(entry);
                    retainedBytes += bytes.Length;
                }
            }
            return bytes;
        }
    }

    internal void RetainRevisions(IEnumerable<long> revisions)
    {
        lock (gate)
        {
            activeRevisions = revisions.ToHashSet();
            for (LinkedListNode<Entry>? node = recent.First; node is not null;)
            {
                LinkedListNode<Entry>? next = node.Next;
                if (!activeRevisions.Contains(node.Value.Revision))
                {
                    Remove(node.Value);
                }
                node = next;
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            while (recent.Last is { } node)
            {
                Remove(node.Value);
            }
            activeRevisions = null;
        }
    }

    private void Remove(Entry entry)
    {
        recent.Remove(entry.Node!);
        retainedBytes -= entry.Retained!.Length;
        entry.Node = null;
        entry.Retained = null;
    }
}
