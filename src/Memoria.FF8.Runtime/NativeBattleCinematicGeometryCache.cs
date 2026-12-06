using System.Buffers;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

internal sealed record NativeBattleCinematicGeometry(NativeBattleRawMesh Mesh, ImmutableArray<ushort> Counts, int Faces, int End);

internal sealed class NativeBattleCinematicGeometryCache
{
    private readonly NativeBattleDecodedGeometryCache<NativeBattleCinematicGeometry> cache = new(4, Decode);

    internal NativeBattleCinematicGeometry Read(uint address, int boneCount, NativeBattleRawGeometryRead read) => cache.Read(address, boneCount, read);

    internal static NativeBattleCinematicGeometry Decode(NativeBattleRawGeometryRead read, int boneCount)
    {
        ImmutableArray<ushort> counts = default;
        int faces = 0;
        int end = 0;
        ImmutableArray<NativeBattleRawMesh> meshes = NativeBattleRawGeometryReader.Read(read, boneCount, (_, actualCounts, payload, sourceEnd) =>
        {
            counts = actualCounts;
            faces = payload;
            end = sourceEnd;
        });
        if (counts.IsDefault || counts[2] != 0 || counts[3] != 0)
        {
            throw new NotSupportedException("Native cinematic embedded colored geometry groups require their selected rendering contract.");
        }
        return new(meshes[0], counts, faces, end);
    }
}

/// <summary>Reuses decoded geometry while its original, possibly patched, input reads are still exact.</summary>
internal sealed class NativeBattleDecodedGeometryCache<T>(int capacity, Func<NativeBattleRawGeometryRead, int, T> decode) where T : class
{
    private readonly Entry?[] entries = new Entry?[capacity];
    private int nextEntry;

    private readonly record struct ReadRange(int Source, int Data, int Length);

    private sealed record Entry(uint Address, int BoneCount, ReadRange[] Reads, int LargestRead, ReadOnlyMemory<byte> Bytes, T Geometry)
    {
        internal bool Matches(NativeBattleRawGeometryRead read)
        {
            byte[] rented = ArrayPool<byte>.Shared.Rent(LargestRead);
            try
            {
                foreach (ReadRange range in Reads)
                {
                    Span<byte> actual = rented.AsSpan(0, range.Length);
                    read(range.Source, actual);
                    if (!actual.SequenceEqual(Bytes.Span.Slice(range.Data, range.Length)))
                    {
                        return false;
                    }
                }
                return true;
            }
            catch (Exception error) when (error is InvalidDataException or NotSupportedException or ArgumentOutOfRangeException or OverflowException)
            {
                // The old layout may ask for bytes that the current resource no longer uses.
                return false;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    internal T Read(uint address, int boneCount, NativeBattleRawGeometryRead read)
    {
        int slot = nextEntry;
        for (int index = 0; index < entries.Length; index++)
        {
            if (entries[index] is { } entry && entry.Address == address && entry.BoneCount == boneCount)
            {
                if (entry.Matches(read))
                {
                    return entry.Geometry;
                }
                slot = index;
                break;
            }
        }
        List<ReadRange> ranges = [];
        ArrayBufferWriter<byte> bytes = new();
        T geometry = decode(Capture, boneCount);
        entries[slot] = new(address, boneCount, ranges.ToArray(), ranges.Max(range => range.Length), bytes.WrittenMemory, geometry);
        if (slot == nextEntry)
        {
            nextEntry = (nextEntry + 1) % entries.Length;
        }
        return geometry;

        void Capture(int offset, Span<byte> destination)
        {
            read(offset, destination);
            if (ranges.Count != 0 && ranges[^1] is { } previous && (long)previous.Source + previous.Length == offset)
            {
                ranges[^1] = previous with { Length = checked(previous.Length + destination.Length) };
            }
            else
            {
                ranges.Add(new(offset, bytes.WrittenCount, destination.Length));
            }
            bytes.Write(destination);
        }
    }
}
