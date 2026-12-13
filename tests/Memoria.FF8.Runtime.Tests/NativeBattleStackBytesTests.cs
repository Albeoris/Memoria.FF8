using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleStackBytesTests
{
    [Fact]
    public void CheckedAppendsMatchIndependentFullReplayForEveryStoreKind()
    {
        NativeBattleStackBytes stack = NativeBattleStackBytes.Unknown("frame", -32, 64);
        Random random = new(1847);
        for (int index = 0; index < 256; index++)
        {
            int offset = -32 + 4 * random.Next(0, 15);
            uint value = unchecked((uint)random.NextInt64());
            stack = (index % 4) switch
            {
                0 => stack.StoreUInt32(offset, value, 0x1000, "literal"),
                1 => stack.StoreRegister32(offset, value, (byte)random.Next(0, 16), 0x1001, "register"),
                2 => stack.StorePointer(offset, new(NativeBattleStackPointerKind.Frame, "frame", -4), 0x1002, "pointer"),
                _ => stack.Invalidate(offset, random.Next(1, 5), 0x1003, "unknown")
            };
            stack.Validate();
            NativeBattleStackBytes independent = stack with { };
            independent.Validate();
            Assert.Equal(index + 1, independent.Observations.Count);
            Assert.Equal(JsonSerializer.Serialize(stack), JsonSerializer.Serialize(independent));
            Assert.Throws<InvalidDataException>(() => (stack with { Observations = stack.Observations.SetItem(0, stack.Observations[0] with { Instruction = 0 }) }).Validate());
        }
        string before = JsonSerializer.Serialize(stack);
        Assert.Throws<InvalidDataException>(() => stack.StoreUInt32(31, 1, 0x1000, "outside"));
        Assert.Throws<InvalidDataException>(() => stack.Invalidate(-32, 1, 0, "missing-instruction"));
        Assert.Throws<InvalidDataException>(() => stack.StoreUInt32(-32, 1, 0x1000, ""));
        Assert.Throws<InvalidDataException>(() => stack.StoreRegister32(-32, 1, 16, 0x1000, "invalid-mask"));
        Assert.Throws<ArgumentNullException>(() => stack.StorePointer(-32, null!, 0x1000, "null-pointer"));
        Assert.Equal(before, JsonSerializer.Serialize(stack));
    }

    [Fact]
    public void SharedHistoryRetainsTheExistingJsonArrayAndIndependentContinuation()
    {
        NativeBattleStackBytes original = NativeBattleStackBytes.Unknown("frame", -8, 8).StoreUInt32(-8, 17, 0x1000, "first");
        NativeBattleStackBytes extended = original.StoreUInt32(-4, 23, 0x1001, "second");
        Assert.Single(original.Observations);
        Assert.Same(original.Observations[0], extended.Observations[0]);
        string legacy = JsonSerializer.Serialize(new { extended.FrameOwner, extended.FirstOffset, extended.Bytes, extended.Known, extended.Pointers, Observations = extended.Observations.ToImmutableArray() });
        Assert.Equal(legacy, JsonSerializer.Serialize(extended));
        NativeBattleStackBytes restored = JsonSerializer.Deserialize<NativeBattleStackBytes>(legacy)!;
        restored.Validate();
        Assert.Equal(JsonSerializer.Serialize(extended.StoreUInt32(-8, 31, 0x1002, "next")), JsonSerializer.Serialize(restored.StoreUInt32(-8, 31, 0x1002, "next")));
        Assert.Throws<InvalidDataException>(() => (restored with { Observations = null! }).Validate());
    }

    [Fact]
    public void AppendingHistoryDoesNotCopyTheCompleteObservationArrayAtEveryStore()
    {
        NativeBattleStackBytes stack = NativeBattleStackBytes.Unknown("frame", -4, 4);
        for (int index = 0; index < 256; index++)
        {
            stack = stack.StoreUInt32(-4, (uint)index, 0x1000, "literal");
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 256; index < 512; index++)
        {
            stack = stack.StoreUInt32(-4, (uint)index, 0x1000, "literal");
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 768 * 1024, $"Appending 256 observations allocated {allocated} bytes.");
        Assert.Equal(512, stack.Observations.Count);
        Assert.Equal(Enumerable.Range(1, 512).Select(value => (long)value), stack.Observations.Select(observation => observation.Order));
        Assert.Equal(511u, stack.ReadUInt32(-4));
        stack.Validate();
    }

    [Fact]
    public void AdjacentStoresRetainTheSamePointerArrayAndPartialOverlapPreservesSurvivorOrder()
    {
        NativeBattleStackBytes original = NativeBattleStackBytes.Unknown("frame", -24, 24)
            .StorePointer(-20, new(NativeBattleStackPointerKind.Frame, "frame", -4), 0x1000, "first-pointer")
            .StorePointer(-12, new(NativeBattleStackPointerKind.Allocation, "temporary", 0), 0x1001, "second-pointer")
            .StorePointer(-4, new(NativeBattleStackPointerKind.Frame, "frame", -8), 0x1002, "third-pointer");
        NativeBattleStackBytes adjacent = original.StoreUInt32(-16, 7, 0x1003, "adjacent-literal").Invalidate(-8, 4, 0x1004, "adjacent-unknown");
        Assert.True(original.Pointers.Equals(adjacent.Pointers));
        Assert.Equal(5, adjacent.Observations.Count);

        NativeBattleStackBytes overwritten = adjacent.StoreRegister32(-13, 0x12345678, 5, 0x1005, "partial-register");
        Assert.Equal(new[] { -20, -4 }, overwritten.Pointers.Select(cell => cell.Offset));
        Assert.Same(original.Pointers[0], overwritten.Pointers[0]);
        Assert.Same(original.Pointers[2], overwritten.Pointers[1]);
        Assert.Equal(3, original.Pointers.Length);
        overwritten.Validate();
        NativeBattleStackBytes restored = JsonSerializer.Deserialize<NativeBattleStackBytes>(JsonSerializer.Serialize(overwritten))!;
        restored.Validate();
        Assert.Equal(JsonSerializer.Serialize(overwritten), JsonSerializer.Serialize(restored));
        Assert.Throws<InvalidDataException>(() => (restored with { Pointers = original.Pointers }).Validate());
    }

    [Fact]
    public void ReplayDoesNotAllocateAPointerPredicateForEveryObservation()
    {
        NativeBattleStackBytes stack = NativeBattleStackBytes.Unknown("frame", -8, 8);
        for (int index = 0; index < 256; index++)
        {
            stack = stack.StoreUInt32(-8, (uint)index, 0x1000, "repeated-literal");
        }
        stack.Validate();
        stack.Validate();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 8; index++)
        {
            (stack with { }).Validate();
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 32 * 1024, $"Eight bounded replays allocated {allocated} bytes.");
        Assert.Equal(256, stack.Observations.Count);
        Assert.Equal(255u, stack.ReadUInt32(-8));
    }

    [Fact]
    public void ValidatedRecordDoesNotAuthenticateAnyChangedFieldOnAClone()
    {
        NativeBattleStackBytes stack = ReceiptFixture();
        stack.Validate();
        Assert.Throws<InvalidDataException>(() => (stack with { FrameOwner = "" }).Validate());
        Assert.Throws<OverflowException>(() => (stack with { FirstOffset = int.MaxValue }).Validate());
        Assert.Throws<InvalidDataException>(() => (stack with { Bytes = stack.Bytes.SetItem(0, 99) }).Validate());
        Assert.Throws<InvalidDataException>(() => (stack with { Known = stack.Known.SetItem(15, true) }).Validate());
        Assert.Throws<InvalidDataException>(() => (stack with { Pointers = [] }).Validate());
        Assert.Throws<InvalidDataException>(() => (stack with { Observations = [] }).Validate());
        stack.Validate();
        Assert.Equal(1u, stack.ReadUInt32(-16));
    }

    [Fact]
    public void NestedWriterAndPointerTamperingAndNewStoreVersionsRetainFullValidation()
    {
        NativeBattleStackBytes stack = ReceiptFixture();
        stack.Validate();
        NativeBattleStackPointerCell cell = stack.Pointers[0];
        NativeBattleStackBytes invalidPointer = stack with { Pointers = stack.Pointers.SetItem(0, cell with { Pointer = cell.Pointer with { Owner = "" } }) };
        Assert.Throws<InvalidDataException>(invalidPointer.Validate);
        Assert.Throws<InvalidDataException>(invalidPointer.Validate);
        NativeBattleStackObservation writer = stack.Observations[1];
        Assert.Throws<InvalidDataException>(() => (stack with { Observations = stack.Observations.SetItem(1, writer with { Pointer = writer.Pointer! with { Offset = 1 } }) }).Validate());
        Assert.Throws<InvalidDataException>(() => (stack with { Observations = stack.Observations.SetItem(0, stack.Observations[0] with { Phase = "" }) }).Validate());

        NativeBattleStackBytes next = stack.StoreLiteral(-7, new byte[] { 9 }, 0x1002, "partial-pointer-overwrite");
        next.Validate();
        Assert.Empty(next.Pointers);
        Assert.Throws<InvalidDataException>(() => (next with { Pointers = stack.Pointers }).Validate());
        Assert.True(stack.IsNonzero(-8));
    }

    [Fact]
    public void JsonRestoreIsIndependentOfAnExistingReceiptAndRejectsChangedReplayBytes()
    {
        NativeBattleStackBytes stack = ReceiptFixture();
        stack.Validate();
        string json = JsonSerializer.Serialize(stack);
        NativeBattleStackBytes restored = JsonSerializer.Deserialize<NativeBattleStackBytes>(json)!;
        restored.Validate();
        Assert.NotSame(stack, restored);
        Assert.Equal(json, JsonSerializer.Serialize(restored));
        NativeBattleStackBytes tampered = JsonSerializer.Deserialize<NativeBattleStackBytes>(JsonSerializer.Serialize(stack with { Bytes = stack.Bytes.SetItem(0, 2) }))!;
        Assert.Throws<InvalidDataException>(tampered.Validate);
        Assert.Throws<InvalidDataException>(tampered.Validate);
    }

    [Fact]
    public void RepeatedValidationOfTheSameRecordDoesNotAllocateReplayState()
    {
        NativeBattleStackBytes stack = ReceiptFixture();
        stack.Validate();
        stack.Validate();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 128; index++)
        {
            stack.Validate();
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 1024, $"Repeated validated identity allocated {allocated} bytes.");
    }

    [Fact]
    public void ValidationReceiptsDoNotRetainDeadStackHistories()
    {
        WeakReference<NativeBattleStackBytes> stack = ValidateTemporaryStack();
        for (int attempt = 0; attempt < 3; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(stack.TryGetTarget(out _));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<NativeBattleStackBytes> ValidateTemporaryStack()
    {
        NativeBattleStackBytes stack = ReceiptFixture();
        stack.Validate();
        return new(stack);
    }

    private static NativeBattleStackBytes ReceiptFixture() => NativeBattleStackBytes.Unknown("root", -16, 16)
        .StoreUInt32(-16, 1, 0x1000, "literal")
        .StorePointer(-8, new(NativeBattleStackPointerKind.Frame, "root", -4), 0x1001, "pointer");

    [Fact]
    public void Model_read_requires_actual_prior_glow_store_in_current_queue()
    {
        NativeBattleStackBytes queue = NativeBattleStackBytes.Unknown("current-player-queue", -0x94, 4);
        Assert.Throws<NotSupportedException>(() => queue.ReadUInt32(-0x94));
        queue = queue.StoreUInt32(-0x94, 1, 0x865AA8, "glow-state1");
        Assert.Equal(1u, queue.ReadUInt32(-0x94));
        Assert.True(queue.EqualsUInt32(-0x94, 1));
        Assert.Equal(0x865AA8u, queue.Observations.Single().Instruction);
        Assert.Equal(4, queue.Observations.Single().Length);
        Assert.Throws<NotSupportedException>(() => NativeBattleStackBytes.Unknown("next-player-queue", -0x94, 4).ReadUInt32(-0x94));
    }

    [Fact]
    public void Byte_and_word_writes_preserve_other_known_bytes_and_writer_order()
    {
        NativeBattleStackBytes stack = NativeBattleStackBytes.Unknown("frame", -8, 8).StoreUInt32(-8, 0x11223344, 0x1000, "first");
        stack = stack.StoreLiteral(-7, new byte[] { 0xAA, 0xBB }, 0x1001, "second");
        Assert.Equal(0x11BBAA44u, stack.ReadUInt32(-8));
        Assert.Equal(new long[] { 1, 2 }, stack.Observations.Select(item => item.Order));
        Assert.Equal(new int[] { 4, 2 }, stack.Observations.Select(item => item.Length));
    }

    [Fact]
    public void Texture_rect_pointer_has_native_owner_but_no_fabricated_numeric_address()
    {
        NativeBattleStackBytes stack = NativeBattleStackBytes.Unknown("root", -0x94, 0x98);
        stack = stack.StorePointer(-0x38, new(NativeBattleStackPointerKind.Frame, "root", -0x20), 0x50C842, "texture-copy");
        Assert.True(stack.IsNonzero(-0x38));
        Assert.False(stack.EqualsUInt32(-0x38, 1));
        Assert.Throws<NotSupportedException>(() => stack.ReadUInt32(-0x38));
        Assert.Throws<NotSupportedException>(() => stack.EqualsUInt32(-0x38, 0x1000));
        Assert.Equal(-0x20, stack.Pointers.Single().Pointer.Offset);
    }

    [Fact]
    public void Partial_write_or_unknown_call_invalidates_symbolic_pointer_comparison()
    {
        NativeBattleStackBytes stack = NativeBattleStackBytes.Unknown("root", -8, 8).StorePointer(-8, new(NativeBattleStackPointerKind.Allocation, "temporary76", 0), 0x50F195, "group-fade");
        NativeBattleStackBytes partial = stack.StoreLiteral(-8, new byte[] { 1 }, 0x1000, "byte-store");
        Assert.Empty(partial.Pointers);
        Assert.Throws<NotSupportedException>(() => partial.EqualsUInt32(-8, 1));
        NativeBattleStackBytes unknown = stack.Invalidate(-8, 4, 0x4825C8, "unmodeled-callback");
        Assert.Empty(unknown.Pointers);
        Assert.Throws<NotSupportedException>(() => unknown.IsNonzero(-8));
        Assert.Equal(NativeBattleStackOperation.UnknownRange, unknown.Observations[^1].Operation);
    }

    [Fact]
    public void Unknown_range_is_not_claimed_as_a_native_instruction_store_width()
    {
        NativeBattleStackBytes stack = NativeBattleStackBytes.Unknown("root", -16, 16).Invalidate(-15, 13, 0x4825C8, "unmodeled-callee");
        Assert.Equal(13, stack.Observations.Single().Length);
        Assert.Equal(NativeBattleStackOperation.UnknownRange, stack.Observations.Single().Operation);
        Assert.Throws<InvalidDataException>(() => stack.StoreLiteral(-16, new byte[3], 0x1000, "invalid-store"));
    }

    [Fact]
    public void Json_roundtrip_retains_literal_pointer_and_unknown_provenance()
    {
        NativeBattleStackBytes stack = NativeBattleStackBytes.Unknown("root", -16, 16).StoreUInt32(-16, 1, 0x865AA8, "glow");
        stack = stack.StorePointer(-8, new(NativeBattleStackPointerKind.Frame, "root", -0x20), 0x50C842, "copy");
        stack = stack.Invalidate(-4, 4, 0x4825C8, "unknown");
        string json = JsonSerializer.Serialize(stack);
        NativeBattleStackBytes restored = JsonSerializer.Deserialize<NativeBattleStackBytes>(json)!;
        restored.Validate();
        Assert.Equal(json, JsonSerializer.Serialize(restored));
        Assert.Equal(1u, restored.ReadUInt32(-16));
        Assert.True(restored.IsNonzero(-8));
        Assert.Throws<NotSupportedException>(() => restored.ReadUInt32(-4));
    }

    [Fact]
    public void Snapshot_cannot_restore_stale_pointer_after_overlapping_invalidation()
    {
        NativeBattleStackBytes stack = NativeBattleStackBytes.Unknown("root", -4, 4).StorePointer(-4, new(NativeBattleStackPointerKind.Frame, "root", -0x20), 0x50C842, "copy");
        NativeBattleStackBytes invalid = stack.Invalidate(-4, 4, 0x4825C8, "unknown");
        Assert.Throws<InvalidDataException>(() => (invalid with { Pointers = stack.Pointers }).Validate());
        Assert.Throws<InvalidDataException>(() => (invalid with { Known = ImmutableArray.Create(true, true, true, true) }).Validate());
    }

    [Fact]
    public void Physical_interval_and_pointer_alignment_are_explicit()
    {
        NativeBattleStackBytes stack = NativeBattleStackBytes.Unknown("root", -4, 4);
        Assert.Throws<InvalidDataException>(() => stack.StoreUInt32(-5, 1, 0x1000, "outside"));
        Assert.Throws<InvalidDataException>(() => stack.StorePointer(-4, new(NativeBattleStackPointerKind.Frame, "root", -3), 0x1000, "unaligned"));
        Assert.Throws<InvalidDataException>(() => stack.StoreUInt32(-4, 1, 0, "missing-writer"));
    }
    [Theory]
    [InlineData(0x00000100u)]
    [InlineData(0x00010000u)]
    [InlineData(0x01000000u)]
    [InlineData(0x80000000u)]
    public void Nonzero_compares_the_complete_native_DWORD(uint value)
    {
        NativeBattleStackBytes stack = NativeBattleStackBytes.Unknown("root", -4, 4).StoreUInt32(-4, value, 0x1000, "literal");
        Assert.True(stack.IsNonzero(-4));
        Assert.False(stack.EqualsUInt32(-4, 1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Either_byte_or_WORD_overwrite_removes_pointer_proof(int width)
    {
        NativeBattleStackBytes stack = NativeBattleStackBytes.Unknown("root", -4, 4).StorePointer(-4, new(NativeBattleStackPointerKind.Frame, "root", -0x20), 0x50C842, "copy");
        stack = stack.StoreLiteral(-4, new byte[width], 0x1000, "partial");
        Assert.Empty(stack.Pointers);
        Assert.Throws<NotSupportedException>(() => stack.IsNonzero(-4));
    }

    [Fact]
    public void Pain_init_and_play_queues_use_actual_stores_without_cross_frame_carry()
    {
        NativeBattleStackBytes init = NativeBattleStackBytes.Unknown("init-player-queue", -0x94, 4);
        init = init.StoreUInt32(-0x94, 0, 0x865A62, "glow-state0-bone-argument");
        init = init.StoreUInt32(-0x94, 0, 0x865E42, "model-state0-bone-argument");
        Assert.Equal(0u, init.ReadUInt32(-0x94));
        NativeBattleStackBytes play = NativeBattleStackBytes.Unknown("play-player-queue", -0x94, 4);
        Assert.Throws<NotSupportedException>(() => play.ReadUInt32(-0x94));
        play = play.StoreUInt32(-0x94, 1, 0x865AA8, "glow-state1");
        Assert.Equal(1u, play.ReadUInt32(-0x94));
        Assert.Equal(1u, play.ReadUInt32(-0x94));
        Assert.Single(play.Observations);
        NativeBattleStackBytes next = NativeBattleStackBytes.Unknown("next-play-player-queue", -0x94, 4);
        Assert.Throws<NotSupportedException>(() => next.ReadUInt32(-0x94));
    }

    [Fact]
    public void Independent_json_restore_has_identical_next_store_order_and_bytes()
    {
        NativeBattleStackBytes first = NativeBattleStackBytes.Unknown("root", -4, 4).StoreUInt32(-4, 1, 0x865AA8, "glow-state1");
        NativeBattleStackBytes second = JsonSerializer.Deserialize<NativeBattleStackBytes>(JsonSerializer.Serialize(first))!;
        first = first.StoreLiteral(-3, new byte[] { 2 }, 0x1000, "next");
        second = second.StoreLiteral(-3, new byte[] { 2 }, 0x1000, "next");
        Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(second));
        Assert.Equal(2L, second.Observations[^1].Order);
        Assert.Equal(0x201u, second.ReadUInt32(-4));
    }
    [Fact]
    public void Undecidable_common_word_reports_bounded_current_frame_bytes_and_last_overlapping_observation()
    {
        NativeBattleStackBytes stack = NativeBattlePreRootStackObserver.BeginHostFrame(2353)
            .StoreLiteral(-0x88, new byte[] { 0x34, 0x12 }, 0x1000, "partial test store")
            .StoreUInt32(-0x8C, 0x11223344, 0x1001, "unrelated adjacent word");
        NotSupportedException failure = Assert.Throws<NotSupportedException>(() => stack.EqualsUInt32(-0x88, 0));
        Assert.StartsWith("Native stack comparison requires literal bytes or a proved pointer distinction.", failure.Message);
        Assert.Contains("owner=common47CF60:2353;off=-136;expected=00000000;raw=34120000;known=1100;ptr=none", failure.Message);
        Assert.Contains("last=LiteralStore@00001000[-136,2]#1:partial test store", failure.Message);
        Assert.DoesNotContain("unrelated adjacent word", failure.Message);
        Assert.InRange(failure.Message.Length, 1, 384);
        Assert.Throws<NotSupportedException>(() => stack.ReadUInt32(-0x88));
    }

    [Fact]
    public void Undecidable_pointer_context_is_single_line_and_bounded_for_public_failure_status()
    {
        string longText = "xx\r\n" + new string('x', 1000);
        NativeBattleStackBytes stack = NativeBattleStackBytes.Unknown(longText, -8, 8)
            .StorePointer(-8, new(NativeBattleStackPointerKind.Frame, longText, -32), 0x1234, longText);
        NotSupportedException failure = Assert.Throws<NotSupportedException>(() => stack.EqualsUInt32(-8, 0x1000));
        Assert.Contains("expected=00001000;raw=00000000;known=0000;ptr=Frame/", failure.Message);
        Assert.Contains("last=PointerStore@00001234[-8,4]#1:", failure.Message);
        Assert.DoesNotContain("\r", failure.Message);
        Assert.DoesNotContain("\n", failure.Message);
        Assert.InRange(failure.Message.Length, 1, 384);
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(failure.Message), 1, 1024);
        Assert.True(stack.IsNonzero(-8));
    }

    [Fact]
    public void Latest_overlapping_writer_survives_many_adjacent_writes_and_partial_matches_stay_unsupported()
    {
        NativeBattleStackBytes stack = NativeBattleStackBytes.Unknown("common47CF60:2353", -0x8C, 8).StoreLiteral(-0x88, new byte[] { 0 }, 0x1000, "matching partial byte");
        for (int index = 0; index < 17; index++)
        {
            stack = stack.StoreUInt32(-0x8C, (uint)index, 0x1001, "adjacent writes");
        }
        NotSupportedException failure = Assert.Throws<NotSupportedException>(() => stack.EqualsUInt32(-0x88, 0));
        Assert.Contains("raw=00000000;known=1000;ptr=none;last=LiteralStore@00001000[-136,1]#1:matching partial byte", failure.Message);
        Assert.True(stack.StoreUInt32(-0x88, 0, 0x1002, "full zero").EqualsUInt32(-0x88, 0));
        Assert.False(stack.StoreUInt32(-0x88, 1, 0x1002, "full one").EqualsUInt32(-0x88, 0));
    }

}
