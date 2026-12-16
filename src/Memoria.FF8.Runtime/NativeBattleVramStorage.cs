using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

/// <summary>An immutable presentation version; only explicitly changed pages are copied at publication.</summary>
internal sealed class NativeBattleVramVersion
{
    internal const int PageLength = 512;
    private readonly ImmutableArray<NativeBattleEffectMemoryRegion> initial;
    private readonly ImmutableDictionary<int, ImmutableArray<byte>> pages;
    private readonly ImmutableSortedDictionary<int, int> coverage;
    private readonly bool hasCanonicalInitialRegions;
    private WeakReference<NativeBattleEffectMemoryRegion[]>? capturedRegions;

    internal NativeBattleVramVersion(ImmutableArray<NativeBattleEffectMemoryRegion> regions)
    {
        NativeBattleEffectArena.CreateSnapshot(regions, []).Validate();
        initial = regions;
        pages = ImmutableDictionary<int, ImmutableArray<byte>>.Empty;
        ImmutableSortedDictionary<int, int> ranges = ImmutableSortedDictionary<int, int>.Empty;
        foreach (NativeBattleEffectMemoryRegion region in regions)
        {
            ranges = AddRange(ranges, region.Offset, region.Data.Length);
        }
        coverage = ranges;
        // Initial regions are sorted and disjoint. Only adjacent ranges need coalescing.
        hasCanonicalInitialRegions = coverage.Count == initial.Length;
    }

    private NativeBattleVramVersion(NativeBattleVramVersion previous, ImmutableDictionary<int, ImmutableArray<byte>> pages, ImmutableSortedDictionary<int, int> coverage)
    {
        initial = previous.initial;
        this.pages = pages;
        this.coverage = coverage;
    }

    internal void ReadInto(int offset, Span<byte> destination)
    {
        if (offset < 0 || offset > NativeBattleEffectArena.Length - destination.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(offset));
        }
        destination.Clear();
        NativeBattleTelemetry.Record(1242, NativeBattleTrafficKind.ZeroFill, destination.Length);
        int end = offset + destination.Length;
        foreach (NativeBattleEffectMemoryRegion region in initial)
        {
            int first = Math.Max(offset, region.Offset);
            int last = Math.Min(end, region.Offset + region.Data.Length);
            if (first < last)
            {
                NativeBattleTelemetry.Copy<byte>(1243, region.Data.AsSpan(first - region.Offset, last - first), destination[(first - offset)..]);
            }
        }
        for (int page = offset / PageLength; page * PageLength < end; page++)
        {
            if (!pages.TryGetValue(page, out ImmutableArray<byte> data))
            {
                continue;
            }
            int first = Math.Max(offset, page * PageLength);
            int last = Math.Min(end, (page + 1) * PageLength);
            NativeBattleTelemetry.Copy<byte>(1244, data.AsSpan(first - page * PageLength, last - first), destination[(first - offset)..]);
        }
    }

    internal ushort ReadWord(int offset)
    {
        if (pages.TryGetValue(offset / PageLength, out ImmutableArray<byte> page) && offset % PageLength <= PageLength - 2)
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(page.AsSpan(offset % PageLength, 2));
        }
        return (ushort)(ReadByte(offset) | ReadByte(offset + 1) << 8);
    }

    internal bool HasSameSpan(NativeBattleVramVersion other, int offset, int length)
    {
        if (offset < 0 || length < 0 || offset > NativeBattleEffectArena.Length - length)
        {
            throw new ArgumentOutOfRangeException(nameof(offset));
        }
        if (ReferenceEquals(this, other))
        {
            return true;
        }
        Span<byte> before = stackalloc byte[PageLength];
        Span<byte> after = stackalloc byte[PageLength];
        while (length > 0)
        {
            int index = offset / PageLength;
            int start = offset % PageLength;
            int count = Math.Min(length, PageLength - start);
            pages.TryGetValue(index, out ImmutableArray<byte> first);
            other.pages.TryGetValue(index, out ImmutableArray<byte> second);
            if (!first.IsDefault && !second.IsDefault)
            {
                if (first != second && !first.AsSpan(start, count).SequenceEqual(second.AsSpan(start, count)))
                {
                    return false;
                }
            }
            else if (first != second || initial != other.initial)
            {
                ReadInto(offset, before[..count]);
                other.ReadInto(offset, after[..count]);
                if (!before[..count].SequenceEqual(after[..count]))
                {
                    return false;
                }
            }
            offset += count;
            length -= count;
        }
        return true;
    }

    private byte ReadByte(int offset)
    {
        if (pages.TryGetValue(offset / PageLength, out ImmutableArray<byte> page))
        {
            return page[offset % PageLength];
        }
        int first = 0;
        int last = initial.Length - 1;
        while (first <= last)
        {
            int middle = first + (last - first) / 2;
            NativeBattleEffectMemoryRegion region = initial[middle];
            if (offset < region.Offset)
            {
                last = middle - 1;
            }
            else if (offset >= region.Offset + region.Data.Length)
            {
                first = middle + 1;
            }
            else
            {
                return region.Data[offset - region.Offset];
            }
        }
        return 0;
    }

    internal NativeBattleVramVersion PublishChangedPages(NativeBattleVramOwner owner, HashSet<int> changedPages, List<(int Offset, int Length)> writes)
    {
        ImmutableSortedDictionary<int, int> ranges = coverage;
        foreach ((int offset, int length) in writes)
        {
            ranges = AddRange(ranges, offset, length);
        }
        if (changedPages.Count == 0 && ReferenceEquals(ranges, coverage))
        {
            return this;
        }
        if (changedPages.Count == 0)
        {
            return new(this, pages, ranges);
        }
        ImmutableDictionary<int, ImmutableArray<byte>>.Builder next = pages.ToBuilder();
        foreach (int page in changedPages)
        {
            next[page] = owner.CapturePage(page);
        }
        return new(this, next.ToImmutable(), ranges);
    }

    internal ImmutableArray<NativeBattleEffectMemoryRegion> CaptureRegions()
    {
        if (hasCanonicalInitialRegions)
        {
            return initial;
        }
        // Share an immutable publication while a snapshot uses it. Keeping the version
        // alive for a later draw must not pin another flattened copy of VRAM.
        if (Volatile.Read(ref capturedRegions) is { } cached && cached.TryGetTarget(out NativeBattleEffectMemoryRegion[]? regions))
        {
            return ImmutableCollectionsMarshal.AsImmutableArray(regions);
        }
        NativeBattleEffectMemoryRegion[] result = new NativeBattleEffectMemoryRegion[coverage.Count];
        int index = 0;
        foreach ((int offset, int length) in coverage)
        {
            byte[] bytes = new byte[length];
            ReadInto(offset, bytes);
            result[index++] = new(offset, ImmutableCollectionsMarshal.AsImmutableArray(bytes));
        }
        Volatile.Write(ref capturedRegions, new WeakReference<NativeBattleEffectMemoryRegion[]>(result));
        return ImmutableCollectionsMarshal.AsImmutableArray(result);
    }

    private static ImmutableSortedDictionary<int, int> AddRange(ImmutableSortedDictionary<int, int> ranges, int offset, int length)
    {
        if (length == 0)
        {
            return ranges;
        }
        int end = checked(offset + length);
        List<int>? remove = null;
        foreach ((int first, int count) in ranges)
        {
            if (first > end)
            {
                break;
            }
            if (first + count < offset)
            {
                continue;
            }
            if (first <= offset && first + count >= end)
            {
                return ranges;
            }
            offset = Math.Min(offset, first);
            end = Math.Max(end, first + count);
            (remove ??= []).Add(first);
        }
        if (remove is not null)
        {
            ranges = ranges.RemoveRange(remove);
        }
        return ranges.SetItem(offset, end - offset);
    }
}

/// <summary>One physical VRAM authority with a journaled immutable publication cursor.</summary>
internal sealed class NativeBattleVramOwner : INativeBattleCheckpointParticipant
{
    internal readonly NativeBattleEffectArena Arena;
    internal NativeBattleVramVersion Initial { get; }
    internal NativeBattleVramVersion Current { get; private set; }
    private readonly List<NativeBattleVramVersion> marks = [];

    internal NativeBattleVramOwner(ImmutableArray<NativeBattleEffectMemoryRegion> regions)
    {
        Arena = new(regions);
        Initial = new(regions);
        Current = Initial;
    }

    // A small content cache for repeated tile transfers. Only immutable bytes are
    // shared. The publication, its coverage and the native writes remain independent.
    private const int PageCacheSlots = 1024;
    private ImmutableArray<byte>[]? pageCache;

    internal ImmutableArray<byte> CapturePage(int page)
    {
        Span<byte> data = stackalloc byte[NativeBattleVramVersion.PageLength];
        Arena.ReadInto(page * NativeBattleVramVersion.PageLength, data);
        HashCode hash = new();
        hash.AddBytes(data);
        int slot = hash.ToHashCode() & (PageCacheSlots - 1);
        pageCache ??= new ImmutableArray<byte>[PageCacheSlots];
        ImmutableArray<byte> cached = pageCache[slot];
        if (!data.SequenceEqual(cached.AsSpan()))
        {
            cached = ImmutableArray.Create<byte>(data);
            pageCache[slot] = cached;
        }
        return cached;
    }

    internal Mutation BeginMutation(NativeBattleVramVersion version)
    {
        if (!ReferenceEquals(Current, version))
        {
            throw new InvalidOperationException("Historical texture versions must be explicitly restored before mutation.");
        }
        return new(this, version);
    }

    void INativeBattleCheckpointParticipant.BeginCheckpoint() => marks.Add(Current);
    void INativeBattleCheckpointParticipant.CommitCheckpoint() => marks.RemoveAt(marks.Count - 1);
    void INativeBattleCheckpointParticipant.RollbackCheckpoint()
    {
        Current = marks[^1];
        marks.RemoveAt(marks.Count - 1);
    }

    internal sealed class Mutation : IDisposable
    {
        private readonly NativeBattleVramOwner owner;
        private readonly NativeBattleVramVersion previous;
        private readonly bool nested;
        private readonly HashSet<int> pages = [];
        private readonly List<(int Offset, int Length)> writes = [];
        private bool complete;
        internal NativeBattleEffectArena Arena => owner.Arena;

        internal Mutation(NativeBattleVramOwner owner, NativeBattleVramVersion previous)
        {
            this.owner = owner;
            this.previous = previous;
            NativeBattleWorkingMemory storage = owner.Arena.Working;
            NativeBattleTaskOperation.EnlistRetained(storage);
            nested = storage.HasCheckpoint;
            if (nested)
            {
                storage.BeginNestedCheckpoint();
            }
            else
            {
                storage.BeginCheckpoint();
            }
            storage.EnlistCheckpointParticipant(owner);
        }

        internal void Write(int offset, ReadOnlySpan<byte> bytes)
        {
            RequireActive();
            owner.Arena.RequireRange(offset, bytes.Length);
            owner.Arena.RequireWritable();
            bool unchanged = HasSameKnownBytes(offset, bytes);
            owner.Arena.Write(offset, bytes);
            if (bytes.Length == 0)
            {
                return;
            }
            if (writes.Count != 0 && writes[^1].Offset + writes[^1].Length == offset)
            {
                (int first, int count) = writes[^1];
                writes[^1] = (first, count + bytes.Length);
            }
            else
            {
                writes.Add((offset, bytes.Length));
            }
            if (unchanged)
            {
                return;
            }
            int last = (offset + bytes.Length - 1) / NativeBattleVramVersion.PageLength;
            for (int page = offset / NativeBattleVramVersion.PageLength; page <= last; page++)
            {
                pages.Add(page);
            }
        }

        internal NativeBattleVramVersion Commit()
        {
            RequireActive();
            NativeBattleVramVersion version = previous.PublishChangedPages(owner, pages, writes);
            owner.Current = version;
            if (nested)
            {
                owner.Arena.Working.CommitNestedCheckpoint();
            }
            else
            {
                owner.Arena.Working.CommitCheckpoint();
            }
            complete = true;
            return version;
        }

        private bool HasSameKnownBytes(int offset, ReadOnlySpan<byte> bytes)
        {
            Span<byte> previousBytes = stackalloc byte[256];
            Span<bool> known = stackalloc bool[256];
            for (int first = 0; first < bytes.Length; first += previousBytes.Length)
            {
                int count = Math.Min(previousBytes.Length, bytes.Length - first);
                owner.Arena.ReadWithKnownness(offset + first, previousBytes[..count], known[..count]);
                if (known[..count].Contains(false) || !previousBytes[..count].SequenceEqual(bytes.Slice(first, count)))
                {
                    return false;
                }
            }
            return true;
        }

        private void RequireActive()
        {
            if (complete)
            {
                throw new InvalidOperationException("A completed VRAM mutation cannot write or publish another version.");
            }
        }

        public void Dispose()
        {
            if (complete)
            {
                return;
            }
            if (nested)
            {
                owner.Arena.Working.RollbackNestedCheckpoint();
            }
            else
            {
                owner.Arena.Working.RollbackCheckpoint();
            }
            complete = true;
        }
    }
}
