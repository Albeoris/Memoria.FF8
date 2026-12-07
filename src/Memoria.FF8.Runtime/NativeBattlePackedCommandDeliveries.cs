namespace Memoria.FF8.Runtime;

/// <summary>Published draws share one native traversal and local run tables for the delivered draw modes.</summary>
internal sealed class NativeBattlePackedCommandDeliveries
{
    private const int PageSize = 256;
    private const uint IndexMask = 0x3FFFFFFF;
    internal const int MinimumHostedRows = PageSize * 2;
    private readonly NativeBattleCommandPages<NativeBattleLogicalCommandReference> source;
    private readonly Page[] pages;
    private NativeBattleLogicalResolvedCommand[]?[]? referencePages;

    private readonly record struct Page(uint FirstSource, uint[]? ExplicitSources, byte[] ModeRuns, NativeBattlePrimitiveDrawMode[] Modes)
    {
        internal uint ReadSource(int slot) => ExplicitSources is { } sources ? sources[slot] : FirstSource + (uint)slot;
    }

    private NativeBattlePackedCommandDeliveries(NativeBattleCommandPages<NativeBattleLogicalCommandReference> source, Page[] pages, int length, int firstSceneCopy, bool mayReferenceSceneSource, int requiredTextureSnapshots)
    {
        this.source = source;
        this.pages = pages;
        Length = length;
        FirstSceneCopy = firstSceneCopy;
        MayReferenceSceneSource = mayReferenceSceneSource;
        RequiredTextureSnapshots = requiredTextureSnapshots;
    }

    internal int Length { get; }
    internal int FirstSceneCopy { get; }
    internal bool MayReferenceSceneSource { get; }
    internal int RequiredTextureSnapshots { get; }

    internal NativeBattleLogicalResolvedCommand Read(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Length, nameof(index));
        ref readonly Page page = ref pages[index / PageSize];
        return Read(in page, index % PageSize);
    }

    internal byte ReadPass(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Length, nameof(index));
        return (byte)(pages[index / PageSize].ReadSource(index % PageSize) >> 30);
    }

    private NativeBattleLogicalResolvedCommand Read(in Page page, int slot)
    {
        uint packed = page.ReadSource(slot);
        return new(source[(int)(packed & IndexMask)], page.Modes[page.ModeRuns[slot]], (byte)(packed >> 30));
    }

    internal ref readonly NativeBattleLogicalResolvedCommand ReadReference(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Length, nameof(index));
        int pageIndex = index / PageSize;
        NativeBattleLogicalResolvedCommand[]?[]? legacy = Volatile.Read(ref referencePages);
        if (legacy is null)
        {
            NativeBattleLogicalResolvedCommand[]?[] detached = new NativeBattleLogicalResolvedCommand[]?[pages.Length];
            legacy = Interlocked.CompareExchange(ref referencePages, detached, null) ?? detached;
        }
        NativeBattleLogicalResolvedCommand[]? rows = Volatile.Read(ref legacy[pageIndex]);
        if (rows is null)
        {
            ref readonly Page page = ref pages[pageIndex];
            NativeBattleLogicalResolvedCommand[] detached = new NativeBattleLogicalResolvedCommand[Math.Min(PageSize, Length - pageIndex * PageSize)];
            for (int slot = 0; slot < detached.Length; slot++)
            {
                detached[slot] = Read(in page, slot);
            }
            rows = Interlocked.CompareExchange(ref legacy[pageIndex], detached, null) ?? detached;
        }
        return ref rows[index % PageSize];
    }

    internal sealed class Builder(NativeBattleCommandPages<NativeBattleLogicalCommandReference> source, bool mayReferenceSceneSource)
    {
        private readonly List<Page> pages = [];
        private readonly NativeBattlePrimitiveDrawMode[] runs = new NativeBattlePrimitiveDrawMode[PageSize];
        private uint firstSource;
        private uint[]? explicitSources;
        private byte[]? modeRuns;
        private int runCount;
        private int length;
        private int firstSceneCopy = -1;
        private int requiredTextureSnapshots;

        internal void Add(int sourceIndex, byte opcode, byte pass, NativeBattlePrimitiveDrawMode mode)
        {
            int slot = length % PageSize;
            uint source = (uint)sourceIndex | (uint)pass << 30;
            byte run = BeginRun(slot, source, mode);
            StoreSources(slot, 1, source);
            modeRuns![slot] = run;
            RecordReplayFacts(opcode, pass, mode);
            length++;
        }

        internal void AddRepeated(int sourceIndex, int endSourceIndex, byte opcode, byte pass, NativeBattlePrimitiveDrawMode mode)
        {
            uint encodedSource = (uint)sourceIndex | (uint)pass << 30;
            RecordReplayFacts(opcode, pass, mode);
            while (sourceIndex < endSourceIndex)
            {
                int slot = length % PageSize;
                int count = Math.Min(endSourceIndex - sourceIndex, PageSize - slot);
                byte run = BeginRun(slot, encodedSource, mode);
                StoreSources(slot, count, encodedSource);
                modeRuns.AsSpan(slot, count).Fill(run);
                sourceIndex += count;
                encodedSource += (uint)count;
                length += count;
            }
        }

        private byte BeginRun(int slot, uint source, NativeBattlePrimitiveDrawMode mode)
        {
            if (slot == 0)
            {
                CompletePage();
                firstSource = source;
                modeRuns = new byte[PageSize];
            }
            if (runCount == 0 || !ReferenceEquals(mode, runs[runCount - 1]))
            {
                runs[runCount++] = mode;
            }
            return (byte)(runCount - 1);
        }

        private void StoreSources(int slot, int count, uint source)
        {
            uint[]? rows = explicitSources;
            if (rows is null)
            {
                if (source == firstSource + (uint)slot)
                {
                    return;
                }
                // A skipped source row or a pass boundary ends the implicit progression.
                explicitSources = rows = new uint[PageSize];
                for (int prior = 0; prior < slot; prior++)
                {
                    rows[prior] = firstSource + (uint)prior;
                }
            }
            Span<uint> destination = rows.AsSpan(slot, count);
            for (int index = 0; index < destination.Length; index++)
            {
                destination[index] = source + (uint)index;
            }
        }

        private void RecordReplayFacts(byte opcode, byte pass, NativeBattlePrimitiveDrawMode mode)
        {
            if (opcode == 0x80 && firstSceneCopy == -1)
            {
                firstSceneCopy = length;
            }
            if (requiredTextureSnapshots >= 0 && pass != 0 && NativeBattleResolvedCommandList.RequiresTextureSnapshot(opcode))
            {
                requiredTextureSnapshots = mode.TexturePixelSnapshot is int snapshot and >= 0 and < int.MaxValue ? Math.Max(requiredTextureSnapshots, snapshot + 1) : -1;
            }
        }

        internal NativeBattlePackedCommandDeliveries Freeze()
        {
            CompletePage();
            return new(source, pages.ToArray(), length, firstSceneCopy, mayReferenceSceneSource, requiredTextureSnapshots);
        }

        private void CompletePage()
        {
            if (modeRuns is not null)
            {
                pages.Add(new(firstSource, explicitSources, modeRuns, runs.AsSpan(0, runCount).ToArray()));
                explicitSources = null;
                modeRuns = null;
                runCount = 0;
            }
        }
    }
}
