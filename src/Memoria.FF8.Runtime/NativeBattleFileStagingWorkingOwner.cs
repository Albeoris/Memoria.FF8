using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

internal sealed record NativeBattleFileStagingData(uint BaseAddress, ImmutableArray<NativeBattleEffectMemoryRegion> KnownRanges, ImmutableArray<NativeBattleLoaderZeroRegion> LoaderZeroRanges, ImmutableDictionary<uint, NativeBattleResourcePointer?> ResourcePointers, ImmutableArray<NativeBattleEffectMemoryRegion> RetainedUnknownRanges)
{
    internal ImmutableDictionary<uint, BattleExecutionReferenceEntry> ExecutionReferences { get; init; } = ImmutableDictionary<uint, BattleExecutionReferenceEntry>.Empty;
}

/// <summary>Persistent sparse absolute-address pages; loader-proved zero does not materialize a page.</summary>
internal sealed partial class NativeBattleFileStagingWorkingOwner
{
    internal const int PageLength = 4096;
    private readonly record struct PointerUndo(uint Address, bool Present, NativeBattleResourcePointer? Pointer);
    private readonly record struct ZeroUndo(int Index, NativeBattleLoaderZeroRegion? Removed);
    private readonly Dictionary<uint, NativeBattleStagingPage> pages = [];
    private readonly Dictionary<uint, NativeBattleResourcePointer?> pointers = [];
    private readonly List<NativeBattleLoaderZeroRegion> zeros = [];
    private readonly List<uint> removedPointers = [];
    private readonly List<PointerUndo> pointerUndo = [];
    private readonly List<ZeroUndo> zeroUndo = [];
    private readonly Stack<NativeBattleFileStagingOverlay> overlays = [];
    private readonly List<NativeBattleFileStagingOverlay> activeOverlays = [];
    private bool checkpoint => checkpointDepth != 0;
    private long version;

    public NativeBattleFileStagingWorkingOwner(NativeBattleFileStagingData source)
    {
        BaseAddress = source.BaseAddress;
        zeros.AddRange(source.LoaderZeroRanges);
        NativeBattleStagingPage.ImportKnownPages(BaseAddress, source.KnownRanges, pages);
        Span<bool> unknown = stackalloc bool[PageLength];
        unknown.Clear();
        foreach (NativeBattleEffectMemoryRegion region in source.RetainedUnknownRanges)
        {
            for (int offset = 0; offset < region.Data.Length;)
            {
                int count = Math.Min(PageLength, region.Data.Length - offset);
                WriteWithKnownness(checked(BaseAddress + (uint)region.Offset + (uint)offset), region.Data.AsSpan().Slice(offset, count), unknown[..count]);
                offset += count;
            }
        }
        foreach (var entry in source.ResourcePointers)
        {
            pointers.Add(entry.Key, entry.Value);
        }
        RestoreExecutionReferences(source.ExecutionReferences);
        version = 0;
    }

    public uint BaseAddress { get; private set; }
    public long Version => version;
    public int PageCount => pages.Count;
    internal int MaterializedPageCount => pages.Values.Count(page => page.Working is not null);
    public bool HasCheckpoint => checkpoint;
    public ulong KnownExtentEnd
    {
        get
        {
            ulong last = BaseAddress;
            foreach (var entry in pages)
            {
                if ((ulong)entry.Key + (uint)entry.Value.StoredLength <= last)
                {
                    continue;
                }
                int end = entry.Value.StoredKnownEnd;
                if (end != 0)
                {
                    last = Math.Max(last, (ulong)entry.Key + (uint)end);
                }
            }
            return last;
        }
    }
    public Dictionary<uint, NativeBattleStagingPage>.Enumerator EnumeratePages() => pages.GetEnumerator();
    public Dictionary<uint, NativeBattleResourcePointer?>.Enumerator EnumeratePointers() => pointers.GetEnumerator();
    public ImmutableDictionary<uint, NativeBattleResourcePointer?> CapturePointers() => pointers.ToImmutableDictionary();
    public ImmutableArray<NativeBattleLoaderZeroRegion> CaptureLoaderZeros() => zeros.ToImmutableArray();

    public NativeBattleFileStagingOverlay LeaseOverlay()
    {
        activeOverlays.EnsureCapacity(activeOverlays.Count + 1);
        overlays.EnsureCapacity(overlays.Count + activeOverlays.Count + (overlays.Count == 0 ? 1 : 0));
        NativeBattleFileStagingOverlay overlay = overlays.Count == 0 ? new(this) : overlays.Pop();
        overlay.IsPublicLayer = true;
        overlay.Begin();
        activeOverlays.Add(overlay);
        return overlay;
    }

    public void ReturnOverlay(NativeBattleFileStagingOverlay overlay)
    {
        try
        {
            overlay.Reset();
        }
        finally
        {
            overlay.TransactionOwner = null;
            activeOverlays.Remove(overlay);
            overlays.Push(overlay);
        }
    }

    public void Rebase(uint address)
    {
        ValidateRebase(address);
        if (address == BaseAddress)
        {
            return;
        }
        PrepareOperationMutation();
        BaseAddress = address;
        version++;
    }

    public void ValidateRebase(uint address)
    {
        if (address > BaseAddress)
        {
            throw new ArgumentOutOfRangeException(nameof(address));
        }
        if (address == BaseAddress)
        {
            return;
        }
        foreach (var entry in pages)
        {
            if (entry.Value.StoredLength != 0 && (ulong)entry.Key + (uint)entry.Value.StoredLength - address > int.MaxValue)
            {
                throw new InvalidDataException("Native staging rebase exceeds its offset representation.");
            }
        }
        if (executionReferences.Any(pair => (ulong)pair.Key + (uint)pair.Value.Width - address > int.MaxValue))
        {
            throw new InvalidDataException("Native staging rebase exceeds its live reference extent.");
        }
    }

    public bool IsKnown(uint address, int length)
    {
        for (int offset = 0; offset < length;)
        {
            uint current = checked(address + (uint)offset);
            uint pageAddress = current / PageLength * PageLength;
            int first = (int)(current - pageAddress);
            int count = Math.Min(length - offset, PageLength - first);
            NativeBattleStagingPage? page = pages.GetValueOrDefault(pageAddress);
            if (page is not null && page.IsKnown(first, count) || LoaderZeroCovers(current, count))
            {
                offset += count;
                continue;
            }
            for (int index = 0; index < count; index++)
            {
                if ((page is null || !page.IsKnown(first + index, 1)) && !LoaderZero(checked(current + (uint)index)))
                {
                    return false;
                }
            }
            offset += count;
        }
        return true;
    }

    public void ReadWithKnownness(uint address, Span<byte> destination, Span<bool> destinationKnown)
    {
        for (int offset = 0; offset < destination.Length;)
        {
            uint current = checked(address + (uint)offset);
            uint pageAddress = current / PageLength * PageLength;
            int first = (int)(current - pageAddress);
            int count = Math.Min(destination.Length - offset, PageLength - first);
            Span<byte> data = destination.Slice(offset, count);
            Span<bool> known = destinationKnown.Slice(offset, count);
            bool hasPage = pages.TryGetValue(pageAddress, out NativeBattleStagingPage? page);
            if (page is not null)
            {
                page.ReadWithKnownness(first, data, known);
            }
            else
            {
                data.Clear();
                known.Clear();
                NativeBattleTelemetry.Record(1025, NativeBattleTrafficKind.ZeroFill, count * 2L);
            }
            ulong end = (ulong)current + (uint)count;
            foreach (NativeBattleLoaderZeroRegion region in zeros)
            {
                if (region.Address >= end)
                {
                    break;
                }
                ulong start = Math.Max(current, region.Address);
                ulong last = Math.Min(end, (ulong)region.Address + (uint)region.Length);
                if (last <= start)
                {
                    continue;
                }
                int begin = (int)(start - current);
                int finish = (int)(last - current);
                if (!hasPage)
                {
                    known[begin..finish].Fill(true);
                    continue;
                }
                // Explicitly written bytes take precedence over implicit loader zeros.
                for (int index = begin; index < finish; index++)
                {
                    if (!known[index])
                    {
                        data[index] = 0;
                        known[index] = true;
                    }
                }
            }
            offset += count;
        }
    }

    public void Write(uint address, ReadOnlySpan<byte> data)
    {
        PrepareOperationMutation();
        PrepareReadWindowWrite(address, data.Length);
        InvalidatePointers(address, data.Length);
        for (int offset = 0; offset < data.Length;)
        {
            uint current = checked(address + (uint)offset);
            uint pageAddress = current / PageLength * PageLength;
            int first = (int)(current - pageAddress);
            int count = Math.Min(data.Length - offset, PageLength - first);
            NativeBattleWorkingMemory page = WritablePage(pageAddress);
            long previous = page.Version;
            try
            {
                page.Write(first, data.Slice(offset, count));
            }
            finally
            {
                if (page.Version != previous)
                {
                    version++;
                }
            }
            offset += count;
        }
    }

    internal void BindResource(uint address, ImmutableArray<byte> data) => BindResource(address, data, 0, data.Length);

    internal void BindResource(uint address, ImmutableArray<byte> data, int sourceOffset, int length)
    {
        PrepareOperationMutation();
        PrepareReadWindowWrite(address, length);
        InvalidatePointers(address, length);
        for (int offset = 0; offset < length;)
        {
            uint current = checked(address + (uint)offset);
            uint pageAddress = current / PageLength * PageLength;
            int first = (int)(current - pageAddress);
            int count = Math.Min(length - offset, PageLength - first);
            SetPage(pageAddress, NativeBattleStagingPage.Bind(pages.GetValueOrDefault(pageAddress), first, data, sourceOffset + offset, count));
            version++;
            offset += count;
        }
    }

    internal bool TryResource(uint address, int length, out ImmutableArray<byte> resource)
    {
        if (TryBorrowResource(address, length, out resource, out int sourceOffset) && sourceOffset == 0 && resource.Length == length)
        {
            return true;
        }
        resource = default;
        return false;
    }

    internal bool TryBorrowResource(uint address, int length, out ImmutableArray<byte> resource, out int resourceOffset)
    {
        resource = default;
        resourceOffset = 0;
        for (int offset = 0; offset < length;)
        {
            uint current = checked(address + (uint)offset);
            uint pageAddress = current / PageLength * PageLength;
            int first = (int)(current - pageAddress);
            int count = Math.Min(length - offset, PageLength - first);
            if (!pages.TryGetValue(pageAddress, out NativeBattleStagingPage? page) || !page.TrySource(first, count, out ImmutableArray<byte> source, out int sourceOffset) || !resource.IsDefault && (!resource.Equals(source) || sourceOffset != resourceOffset + offset))
            {
                resource = default;
                return false;
            }
            if (resource.IsDefault)
            {
                resource = source;
                resourceOffset = sourceOffset;
            }
            offset += count;
        }
        return !resource.IsDefault;
    }

    public void WriteWithKnownness(uint address, ReadOnlySpan<byte> data, ReadOnlySpan<bool> known)
    {
        if (data.Length != known.Length)
        {
            throw new ArgumentException("Native staging data and knownness sources must have equal lengths.", nameof(known));
        }
        PrepareOperationMutation();
        PrepareReadWindowWrite(address, data.Length);
        InvalidatePointers(address, data.Length);
        for (int offset = 0; offset < data.Length;)
        {
            uint current = checked(address + (uint)offset);
            uint pageAddress = current / PageLength * PageLength;
            int first = (int)(current - pageAddress);
            int count = Math.Min(data.Length - offset, PageLength - first);
            NativeBattleWorkingMemory page = WritablePage(pageAddress);
            long previous = page.Version;
            try
            {
                page.WriteWithKnownness(first, data.Slice(offset, count), known.Slice(offset, count));
            }
            finally
            {
                if (page.Version != previous)
                {
                    version++;
                }
            }
            offset += count;
        }
    }

    public void MarkUnknown(uint address, int length)
    {
        PrepareOperationMutation();
        PrepareReadWindowWrite(address, length, materializedOnly: true);
        ForgetLoaderZero(address, length);
        InvalidatePointers(address, length);
        ulong end = (ulong)address + (uint)length;
        uint firstPage = address & ~(uint)(PageLength - 1);
        bool singlePage = end <= (ulong)firstPage + PageLength;
        uint[]? pageAddresses = singlePage ? null : pages.Keys.ToArray();
        int pageCount = singlePage ? (pages.ContainsKey(firstPage) ? 1 : 0) : pageAddresses!.Length;
        for (int pageIndex = 0; pageIndex < pageCount; pageIndex++)
        {
            uint pageAddress = singlePage ? firstPage : pageAddresses![pageIndex];
            ulong first = Math.Max(address, pageAddress);
            ulong last = Math.Min(end, (ulong)pageAddress + (uint)pages[pageAddress].StoredLength);
            if (last <= first)
            {
                continue;
            }
            NativeBattleWorkingMemory page = WritablePage(pageAddress);
            long previous = page.Version;
            try
            {
                page.MarkUnknown((int)(first - pageAddress), (int)(last - first));
            }
            finally
            {
                if (page.Version != previous)
                {
                    version++;
                }
            }
        }
    }

    public bool TryGetPointer(uint address, out NativeBattleResourcePointer? pointer) => pointers.TryGetValue(address, out pointer);

    public bool IsExplicitKnown(uint address)
    {
        uint pageAddress = address / PageLength * PageLength;
        return pages.TryGetValue(pageAddress, out NativeBattleStagingPage? page) && page.IsKnown((int)(address - pageAddress), 1);
    }

    public void SetPointerMetadata(uint address, bool present, NativeBattleResourcePointer? pointer)
    {
        PrepareOperationMutation();
        if (present)
        {
            InvalidateExecutionReferences(address, 4);
        }
        bool existed = pointers.TryGetValue(address, out NativeBattleResourcePointer? previous);
        if (checkpoint)
        {
            pointerUndo.Add(new(address, existed, previous));
        }
        if (present)
        {
            pointers[address] = pointer;
        }
        else
        {
            pointers.Remove(address);
        }
        version++;
    }

    public void InvalidatePointers(uint address, int length)
    {
        if (length == 0)
        {
            return;
        }
        InvalidateExecutionReferences(address, length);
        removedPointers.Clear();
        foreach (uint pointer in pointers.Keys)
        {
            if (pointer < (ulong)address + (uint)length && (ulong)pointer + 4 > address)
            {
                removedPointers.Add(pointer);
            }
        }
        foreach (uint pointer in removedPointers)
        {
            SetPointerMetadata(pointer, false, null);
        }
    }

    public bool IntersectsLoaderZero(uint address, int length)
    {
        ulong end = (ulong)address + (uint)length;
        foreach (NativeBattleLoaderZeroRegion region in zeros)
        {
            if (region.Address >= end)
            {
                break;
            }
            if ((ulong)region.Address + (uint)region.Length > address)
            {
                return length != 0;
            }
        }
        return false;
    }

    public void ForgetLoaderZero(uint address, int length)
    {
        PrepareOperationMutation();
        RequireReadWindowMutation();
        ulong end = (ulong)address + (uint)length;
        for (int index = 0; index < zeros.Count;)
        {
            NativeBattleLoaderZeroRegion region = zeros[index];
            ulong last = (ulong)region.Address + (uint)region.Length;
            if (region.Address >= end)
            {
                break;
            }
            if (last <= address || length == 0)
            {
                index++;
                continue;
            }
            if (checkpoint)
            {
                zeroUndo.Add(new(index, region));
            }
            zeros.RemoveAt(index);
            if (region.Address < address)
            {
                InsertZero(index++, new(region.Address, checked((int)(address - region.Address))));
            }
            if (last > end)
            {
                InsertZero(index++, new(checked((uint)end), checked((int)(last - end))));
            }
            version++;
        }
    }

    public NativeBattleFileStagingData Capture()
    {
        if (checkpoint)
        {
            throw new InvalidOperationException("Native staging capture requires a committed owner boundary.");
        }
        ImmutableArray<NativeBattleEffectMemoryRegion>.Builder ranges = ImmutableArray.CreateBuilder<NativeBattleEffectMemoryRegion>();
        ImmutableArray<NativeBattleEffectMemoryRegion>.Builder hidden = ImmutableArray.CreateBuilder<NativeBattleEffectMemoryRegion>();
        Span<byte> bytes = stackalloc byte[PageLength];
        Span<bool> known = stackalloc bool[PageLength];
        foreach (var entry in pages.OrderBy(entry => entry.Key))
        {
            int length = entry.Value.StoredLength;
            entry.Value.ReadWithKnownness(0, bytes[..length], known[..length]);
            for (int index = 0; index < length;)
            {
                bool assigned = known[index];
                if (!assigned && bytes[index] == 0)
                {
                    index++;
                    continue;
                }
                int first = index++;
                while (index < length && known[index] == assigned && (assigned || bytes[index] != 0))
                {
                    index++;
                }
                NativeBattleEffectMemoryRegion region = new(checked((int)((ulong)entry.Key + (uint)first - BaseAddress)), NativeBattleTelemetry.Immutable(1039, bytes[first..index]));
                (assigned ? ranges : hidden).Add(region);
            }
        }
        return new(BaseAddress, ranges.ToImmutable(), zeros.ToImmutableArray(), pointers.ToImmutableDictionary(), hidden.ToImmutable()) { ExecutionReferences = executionReferences.ToImmutableDictionary() };
    }

    private NativeBattleWorkingMemory WritablePage(uint address)
    {
        if (!pages.TryGetValue(address, out NativeBattleStagingPage? page))
        {
            page = new(new NativeBattleWorkingMemory(PageLength, initialKnownZero: false));
            SetPage(address, page);
        }
        else if (page.Working is null)
        {
            page = new(page.Materialize());
            SetPage(address, page);
        }
        else
        {
            // SetPage already journals the old mapping for a newly allocated or materialized
            // page. Only an in-place write needs a byte journal for the current checkpoints.
            EnlistPage(page.Working);
        }
        return page.Working!;
    }

    private void SetPage(uint address, NativeBattleStagingPage page)
    {
        if (checkpoint)
        {
            pageUndo.Add(new(address, pages.GetValueOrDefault(address)));
        }
        pages[address] = page;
    }

    private bool LoaderZero(uint address)
    {
        foreach (NativeBattleLoaderZeroRegion region in zeros)
        {
            if (region.Address > address)
            {
                return false;
            }
            if ((ulong)region.Address + (uint)region.Length > address)
            {
                return true;
            }
        }
        return false;
    }

    private bool LoaderZeroCovers(uint address, int length)
    {
        ulong end = (ulong)address + (uint)length;
        foreach (NativeBattleLoaderZeroRegion region in zeros)
        {
            if (region.Address > address)
            {
                return false;
            }
            if ((ulong)region.Address + (uint)region.Length >= end)
            {
                return true;
            }
        }
        return false;
    }

    private void InsertZero(int index, NativeBattleLoaderZeroRegion region)
    {
        if (checkpoint)
        {
            zeroUndo.Add(new(index, null));
        }
        zeros.Insert(index, region);
    }

    private void RequireCheckpoint()
    {
        if (!checkpoint)
        {
            throw new InvalidOperationException("Native staging requires its active owner checkpoint.");
        }
    }
}
