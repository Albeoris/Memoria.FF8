using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

/// <summary>Shares separately decoded model members within one open character archive.</summary>
public sealed class Ff7FieldModelLoader
{
    private readonly LgpArchive archive;
    private readonly int maximumSourceBytes;
    private readonly Dictionary<MemberKey, Member> members = [];
    private readonly Queue<MemberKey> admission = [];
    private int sourceBytes;

    private readonly record struct MemberKey(int Entry, Type Format, bool KeepEncoded);
    private sealed record Member(byte[] Bytes, object Value, int Weight);

    public Ff7FieldModelLoader(LgpArchive archive, int maximumSourceBytes = 4 * 1024 * 1024)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumSourceBytes);
        this.archive = archive;
        this.maximumSourceBytes = maximumSourceBytes;
    }

    public Ff7FieldModelResources Load(PcFieldModelDescriptor model, Ff7PcExecutableData? executable = null, LgpArchive? nativeEyeArchive = null, bool advancedBlinking = false)
    {
        ObjectDisposedException.ThrowIf(archive.IsDisposed, archive);
        return Ff7FieldModelResources.LoadCore(archive, model, executable, nativeEyeArchive, this, advancedBlinking);
    }

    internal (T Value, byte[] Bytes) Read<T>(LgpEntry entry, Func<byte[], T> decode, bool keepEncoded) where T : class
    {
        MemberKey key = new(entry.Index, typeof(T), keepEncoded);
        lock (members)
        {
            if (members.TryGetValue(key, out Member? retained))
            {
                return ((T)retained.Value, retained.Bytes);
            }

            byte[] bytes = archive.ReadEntry(entry);
            T value = decode(bytes);
            int weight = Math.Max(128, bytes.Length);
            if (weight <= maximumSourceBytes)
            {
                while (sourceBytes > maximumSourceBytes - weight)
                {
                    MemberKey oldest = admission.Dequeue();
                    sourceBytes -= members[oldest].Weight;
                    members.Remove(oldest);
                }
                members.Add(key, new(keepEncoded ? bytes : [], value, weight));
                admission.Enqueue(key);
                sourceBytes += weight;
            }
            return (value, bytes);
        }
    }

    internal void Clear()
    {
        lock (members)
        {
            members.Clear();
            admission.Clear();
            sourceBytes = 0;
        }
    }
}
