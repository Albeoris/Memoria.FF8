using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleArenaCoverageTests
{
    [Fact]
    public void Fresh_noncheckpointed_coverage_stays_close_to_real_range_storage_allocation()
    {
        MeasureCoverage();
        MeasureRanges();
        long coverageBytes = MeasureCoverage();
        long rangeBytes = MeasureRanges();
        Assert.True(coverageBytes - rangeBytes < 64 * 80, $"Fresh private coverage added {coverageBytes - rangeBytes} bytes above range storage across 64 owners.");

        static long MeasureCoverage()
        {
            int extent = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 64; index++)
            {
                NativeBattleArenaCoverage coverage = new();
                coverage.Reserve(1, reserveJournal: false);
                coverage.Add(4, 4);
                extent += coverage.Extent;
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(64 * 8, extent);
            return allocated;
        }

        static long MeasureRanges()
        {
            int extent = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 64; index++)
            {
                List<(int Offset, int End)> ranges = new();
                ranges.EnsureCapacity(1);
                ranges.Add((4, 8));
                extent += ranges[^1].End;
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(64 * 8, extent);
            return allocated;
        }
    }

    [Fact]
    public void First_explicit_checkpoint_initializes_journals_without_requiring_prior_reservation()
    {
        NativeBattleArenaCoverage coverage = new();
        coverage.Add(4, 4);
        Assert.Equal("index", Assert.Throws<ArgumentOutOfRangeException>(coverage.CommitCheckpoint).ParamName);
        Assert.Equal("index", Assert.Throws<ArgumentOutOfRangeException>(coverage.RollbackCheckpoint).ParamName);
        coverage.BeginCheckpoint();
        coverage.Reserve(2, reserveJournal: false);
        coverage.Add(8, 4);
        coverage.BeginCheckpoint();
        coverage.Reserve(2, reserveJournal: false);
        coverage.Remove(6, 4);
        coverage.CommitCheckpoint();
        coverage.RollbackCheckpoint();
        Assert.Equal(new[] { (4, 8) }, coverage.Ranges);
        coverage.BeginCheckpoint();
        coverage.Reserve(1);
        coverage.Add(16, 4);
        coverage.CommitCheckpoint();
        Assert.Equal(new[] { (4, 8), (16, 20) }, coverage.Ranges);
    }

    [Fact]
    public void Nonjournal_reservation_keeps_ranges_and_active_checkpoint_rollback()
    {
        NativeBattleArenaCoverage coverage = new();
        coverage.Reserve(3, reserveJournal: false);
        coverage.Add(4, 4);
        coverage.Add(16, 4);
        var original = coverage.Ranges.ToArray();
        coverage.BeginCheckpoint();
        coverage.Reserve(3, reserveJournal: false);
        coverage.Add(8, 12);
        coverage.Remove(6, 2);
        coverage.BeginCheckpoint();
        coverage.Reserve(3, reserveJournal: false);
        coverage.Add(0, 32);
        coverage.CommitCheckpoint();
        coverage.RollbackCheckpoint();
        Assert.Equal(original, coverage.Ranges);
    }

    [Fact]
    public void Large_scattered_ranges_preserve_exact_boundaries_across_nested_publication_and_rollback()
    {
        const int byteCount = 16_384;
        NativeBattleArenaCoverage coverage = new();
        bool[] expected = new bool[byteCount];
        for (int offset = 0; offset < byteCount; offset += 8)
        {
            coverage.Add(offset, 2);
            expected.AsSpan(offset, 2).Fill(true);
        }
        var original = coverage.Ranges.ToArray();
        coverage.BeginCheckpoint();
        Random choices = new(591);
        for (int index = 0; index < 1_024; index++)
        {
            int length = choices.Next(1, 33);
            int offset = choices.Next(byteCount - length);
            bool covered = choices.Next(2) == 1;
            coverage.Reserve(2, reserveJournal: false);
            if (covered)
            {
                coverage.Add(offset, length);
            }
            else
            {
                coverage.Remove(offset, length);
            }
            expected.AsSpan(offset, length).Fill(covered);
        }
        coverage.BeginCheckpoint();
        coverage.Remove(9, 8_192);
        expected.AsSpan(9, 8_192).Fill(false);
        coverage.Add(200, 2_000);
        expected.AsSpan(200, 2_000).Fill(true);
        coverage.CommitCheckpoint();

        List<(int Offset, int End)> expectedRanges = [];
        for (int offset = 0; offset < expected.Length;)
        {
            if (!expected[offset])
            {
                offset++;
                continue;
            }
            int first = offset++;
            while (offset < expected.Length && expected[offset])
            {
                offset++;
            }
            expectedRanges.Add((first, offset));
        }
        Assert.Equal(expectedRanges, coverage.Ranges);
        coverage.RollbackCheckpoint();
        Assert.Equal(original, coverage.Ranges);

        coverage.Clear();
        Assert.Empty(coverage.Ranges);
        coverage.Add(0, 8);
        Assert.Equal(8, coverage.Prefix);
    }

    [Fact]
    public void Removal_preserves_touching_gaps_and_can_rollback_a_middle_write()
    {
        NativeBattleArenaCoverage coverage = new();
        coverage.Add(0, 4);
        coverage.Add(6, 4);
        coverage.Add(12, 4);
        coverage.Add(20, 4);
        var original = coverage.Ranges.ToArray();
        coverage.Remove(4, 2);
        coverage.Remove(24, 8);
        Assert.Equal(original, coverage.Ranges);

        coverage.BeginCheckpoint();
        coverage.Remove(7, 14);
        Assert.Equal(new[] { (0, 4), (6, 7), (21, 24) }, coverage.Ranges);
        coverage.RollbackCheckpoint();
        Assert.Equal(original, coverage.Ranges);
    }

    [Fact]
    public void Reservation_capacity_failure_precedes_range_mutation_and_checkpoint_can_continue()
    {
        NativeBattleArenaCoverage coverage = new();
        coverage.Add(4, 4);
        coverage.BeginCheckpoint();
        Assert.Throws<OverflowException>(() => coverage.Reserve(int.MaxValue, reserveJournal: false));
        Assert.Equal(new[] { (4, 8) }, coverage.Ranges);
        coverage.Reserve(2, reserveJournal: false);
        coverage.Add(8, 4);
        coverage.RollbackCheckpoint();
        Assert.Equal(new[] { (4, 8) }, coverage.Ranges);
    }

    [Fact]
    public void Uncheckpointed_reservation_avoids_undo_buffers_but_keeps_real_range_storage()
    {
        Measure(false);
        Measure(true);
        long withoutJournal = Measure(false);
        long withJournal = Measure(true);
        Assert.True(withJournal - withoutJournal >= 64 * 64, $"Optional journal buffers saved only {withJournal - withoutJournal} bytes across 64 fresh range owners.");

        static long Measure(bool reserveJournal)
        {
            int extent = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 64; index++)
            {
                NativeBattleArenaCoverage coverage = new();
                coverage.Reserve(1, reserveJournal);
                coverage.Add(4, 4);
                extent += coverage.Extent;
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(64 * 8, extent);
            return allocated;
        }
    }

    [Fact]
    public void Disjoint_physical_stores_can_insert_before_between_and_after_retained_ranges()
    {
        NativeBattleEffectArena arena = NativeBattleEffectArena.CreateUnknown(8192);
        List<(int Offset, int Length)> expected = [];
        for (int index = 0; index < 128; index++)
        {
            int offset = 64 + index * 32;
            arena.Write(offset, [1, 2, 3, 4]);
            expected.Add((offset, 4));
        }
        foreach (int offset in new[] { 4, 64 + 10 * 32 + 12, 64 + 128 * 32 })
        {
            arena.Write(offset, [5, 6, 7, 8]);
            expected.Add((offset, 4));
        }
        Assert.Equal(expected.OrderBy(range => range.Offset), Ranges(arena));
        Assert.Equal(new byte[] { 5, 6, 7, 8 }, arena.Read(4, 4));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, arena.Read(64 + 127 * 32, 4));
        Assert.False(arena.ReadSnapshot(64 + 10 * 32 + 8, 1).Known[0]);
    }

    [Theory]
    [InlineData(12, 4, "12:8,24:4,40:4")]
    [InlineData(20, 4, "16:12,40:4")]
    [InlineData(20, 20, "16:28")]
    [InlineData(16, 4, "16:4,24:4,40:4")]
    [InlineData(17, 2, "16:4,24:4,40:4")]
    [InlineData(18, 8, "16:12,40:4")]
    [InlineData(28, 12, "16:4,24:20")]
    [InlineData(44, 4, "16:4,24:4,40:8")]
    [InlineData(8, 48, "8:48")]
    public void Actual_stores_merge_adjacent_and_overlapping_footprints_at_exact_boundaries(int offset, int length, string expected)
    {
        NativeBattleEffectArena arena = Seed();
        arena.Write(offset, new byte[length]);
        Assert.Equal(expected, Footprint(arena));
        arena.MarkUnknown(offset, length);
        Assert.Equal(expected, Footprint(arena));
        Assert.All(arena.ReadSnapshot(offset, length).Known, known => Assert.False(known));
    }

    [Fact]
    public void Committed_nested_merges_remain_reversible_by_the_original_physical_checkpoint()
    {
        NativeBattleEffectArena arena = Seed();
        arena.MarkUnknown(17, 1);
        string before = JsonSerializer.Serialize(arena.Capture());
        arena.Working.BeginCheckpoint();
        arena.Write(20, new byte[20]);
        arena.Working.BeginNestedCheckpoint();
        arena.Write(4, [9, 8, 7, 6]);
        arena.Write(44, [5, 4, 3, 2]);
        arena.MarkUnknown(24, 4);
        arena.Working.CommitNestedCheckpoint();
        Assert.Equal("4:4,16:32", Footprint(arena));
        arena.Working.RollbackCheckpoint();
        Assert.Equal(before, JsonSerializer.Serialize(arena.Capture()));
        Assert.Equal("16:4,24:4,40:4", Footprint(arena));
    }

    private static NativeBattleEffectArena Seed() => NativeBattleEffectArena.CreateUnknown(128).Write(16, [1, 2, 3, 4]).Write(24, [5, 6, 7, 8]).Write(40, [9, 10, 11, 12]);
    private static string Footprint(NativeBattleEffectArena arena) => string.Join(",", Ranges(arena).Select(range => $"{range.Offset}:{range.Length}"));

    private static List<(int Offset, int Length)> Ranges(NativeBattleEffectArena arena)
    {
        List<(int Offset, int Length)> ranges = [];
        foreach (NativeBattleEffectStorageRange range in arena.EnumerateDataRanges())
        {
            ranges.Add((range.Offset, range.Length));
        }
        return ranges;
    }
}
