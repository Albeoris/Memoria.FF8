using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleEffectMemoryCopyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Validated_and_raw_matrix_packing_preserve_all_lanes(bool partial)
    {
        ImmutableArray<byte> bytes = Enumerable.Range(1, 32).Select(value => (byte)value).ToImmutableArray();
        ImmutableArray<bool> known = Enumerable.Range(0, 32).Select(index => !partial || index % 3 == 0).ToImmutableArray();
        NativeBattlePackedMatrix32 matrix = new(bytes, known);

        AssertMatrix(NativeBattleAcid170Controller.PackedArena(matrix));
        AssertMatrix(NativeBattleEffect140Controller.PackedArena(matrix));

        void AssertMatrix(NativeBattleEffectArena arena)
        {
            (byte[] data, bool[] mask) = arena.ReadSnapshot(0, 33);
            Assert.Equal(bytes.ToArray(), data[..32]);
            Assert.Equal(known.ToArray(), mask[..32]);
            Assert.Equal((byte)0, data[32]);
            Assert.True(mask[32]);
        }
    }

    [Fact]
    public void Matrix_validation_preserves_both_legacy_array_boundaries()
    {
        ImmutableArray<bool> known = Enumerable.Repeat(true, 32).ToImmutableArray().SetItem(5, false);
        NativeBattlePackedMatrix32 shortBytes = new([6, 7], known);
        Assert.Throws<InvalidDataException>(() => NativeBattleAcid170Controller.PackedArena(shortBytes));
        Assert.Equal(new byte[] { 6, 7, 0 }, NativeBattleEffect140Controller.PackedArena(shortBytes).Read(0, 3));
        Assert.False(NativeBattleEffect140Controller.PackedArena(shortBytes).ReadSnapshot(5, 1).Known[0]);
        NativeBattlePackedMatrix32 defaultBytes = new(default, known);
        Assert.Throws<InvalidDataException>(() => NativeBattleAcid170Controller.PackedArena(defaultBytes));
        Assert.Equal(new byte[5], NativeBattleEffect140Controller.PackedArena(defaultBytes).Read(0, 5));
        NativeBattlePackedMatrix32 extra = new(Enumerable.Repeat((byte)42, 33).ToImmutableArray(), known.Add(false));
        Assert.Throws<InvalidDataException>(() => NativeBattleAcid170Controller.PackedArena(extra));
        Assert.Equal((byte)42, NativeBattleEffect140Controller.PackedArena(extra).Read(32, 1)[0]);
        NativeBattlePackedMatrix32 shortKnown = extra with { Known = known.RemoveAt(31) };
        Assert.Throws<InvalidDataException>(() => NativeBattleAcid170Controller.PackedArena(shortKnown));
        Assert.Throws<IndexOutOfRangeException>(() => NativeBattleEffect140Controller.PackedArena(shortKnown));
        NativeBattlePackedMatrix32 defaultKnown = extra with { Known = default };
        Assert.Throws<InvalidDataException>(() => NativeBattleAcid170Controller.PackedArena(defaultKnown));
        Assert.Throws<NullReferenceException>(() => NativeBattleEffect140Controller.PackedArena(defaultKnown));
    }

    [Fact]
    public void Pointer_copy_transfers_only_the_complete_observed_reference()
    {
        NativeBattleResourcePointer beginning = new(new(0, 0x123), null, 20);
        NativeBattleResourcePointer middle = new(new(0, 0x456), null, 20);
        NativeBattleResourcePointer end = new(new(0, 0x789), null, 20);
        NativeBattleEffectArena arena = NativeBattleEffectArena.Clear().Write(13, [71, 72, 73]).MarkUnknown(14, 1).WriteResourcePointer(0, beginning).WriteResourcePointer(6, middle).WriteResourcePointer(16, end);
        NativeBattleModulePoolTask source = Pool().Slots[0];
        NativeBattleEffectTaskMemory.CopyPayloadWithResourcePointers(140, source, 12, arena, 20);
        NativeBattleEffectArena view = source.BorrowPayloadArena(14, 16);
        NativeBattleModulePoolTask plain = Pool().Slots[0];
        NativeBattleModulePoolTask aware = Pool().Slots[0];
        Assert.Same(plain, NativeBattleAcid170Controller.CopyTask(plain, 24, view, 16));
        Assert.Same(aware, NativeBattleEffect140Controller.CopyTask(aware, 24, view, 16));
        AssertSnapshot(plain, 24, view);
        AssertSnapshot(aware, 24, view);
        Assert.Empty(plain.BorrowPayloadArena(24, 16).EnumerateResourcePointers());
        KeyValuePair<int, NativeBattleResourcePointer?> pointer = Assert.Single(aware.BorrowPayloadArena(24, 16).EnumerateResourcePointers());
        Assert.Equal(4, pointer.Key);
        Assert.Equal(middle, pointer.Value);
    }

    [Fact]
    public void Aliased_copy_reads_original_bytes_but_observes_live_pointer_invalidation()
    {
        NativeBattleResourcePointer pointer = new(new(0, 0x123), null, 20);
        NativeBattleModulePoolTask task = Pool().Slots[0];
        task.WriteBytes(12, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]).MarkPayloadUnknown(13, 1).WriteResourcePointer(16, pointer);
        NativeBattleEffectArena view = task.BorrowPayloadArena(12, 12);
        (byte[] bytes, bool[] known) = view.ReadSnapshot(0, 12);
        NativeBattleEffect140Controller.CopyTask(task, 16, view, 12);
        var copied = task.ReadSnapshot(16, 12);
        Assert.Equal(bytes, copied.Data);
        Assert.Equal(known, copied.Known);
        Assert.Empty(task.BorrowPayloadArena(16, 12).EnumerateResourcePointers());
    }

    [Fact]
    public void Unknown_pointer_is_rejected_only_in_the_pointer_copy_path()
    {
        NativeBattleEffectArena source = NativeBattleEffectArena.Clear().WriteResourcePointer(0, null);
        NativeBattleModulePoolTask plain = Pool().Slots[0];
        NativeBattleModulePoolTask aware = Pool().Slots[0];
        NativeBattleAcid170Controller.CopyTask(plain, 24, source, 4);
        NotSupportedException failure = Assert.Throws<NotSupportedException>(() => NativeBattleEffect140Controller.CopyTask(aware, 24, source, 4));
        Assert.Equal("Effect140 task copies require an observed resource pointer.", failure.Message);
        Assert.All(plain.ReadSnapshot(24, 4).Known, value => Assert.False(value));
        Assert.Equal(plain.ReadSnapshot(24, 4).Known, aware.ReadSnapshot(24, 4).Known);
    }

    [Fact]
    public void Private_fork_replays_the_next_payload_callback_with_equal_metadata()
    {
        NativeBattleEffectTaskPool pool = Pool();
        NativeBattleModulePoolTask task = pool.Slots[0];
        task.WriteResourcePointer(16, new(new(0, 0x123), null, 20)).WriteByte(20, 42).MarkPayloadUnknown(21, 1);
        NativeBattleEffectTaskPool restored = NativeBattleTestSnapshots.Independent(pool);
        NativeBattleEffectTaskStep originalStep = Advance(pool);
        NativeBattleEffectTaskStep restoredStep = Advance(restored);
        Assert.Equal(originalStep.Survivors, restoredStep.Survivors);
        Assert.Equal(NativeBattleTestSnapshots.Json(originalStep.Pool), NativeBattleTestSnapshots.Json(restoredStep.Pool));
        Assert.Equal(task.ReadResourcePointer(16), originalStep.Pool.Slots[0].ReadResourcePointer(28));
        Assert.Equal(task.ReadSnapshot(16, 8).Known, originalStep.Pool.Slots[0].ReadSnapshot(28, 8).Known);

        static NativeBattleEffectTaskStep Advance(NativeBattleEffectTaskPool owner)
        {
            return owner.Advance((current, index) =>
            {
                NativeBattleModulePoolTask slot = current.Slots[index];
                NativeBattleEffectArena source = NativeBattleEffectArena.Clear().CopyResourceSnapshot(slot.BorrowPayloadArena(16, 8), 0, 0, 8);
                NativeBattleEffect140Controller.CopyTask(slot, 28, source, 8);
                return new(current, 0);
            });
        }
    }

    [Theory]
    [InlineData(69)]
    [InlineData(70)]
    [InlineData(79)]
    [InlineData(80)]
    [InlineData(83)]
    [InlineData(132)]
    [InlineData(137)]
    [InlineData(158)]
    public void Remaining_plain_effect_adapters_copy_aliased_bytes_and_knownness_without_transferring_pointers(int effect)
    {
        Func<NativeBattleModulePoolTask, int, NativeBattleEffectArena, int, NativeBattleModulePoolTask> copy = effect switch
        {
            69 => NativeBattleEffect69Controller.CopyTask,
            70 => NativeBattleEffect70Controller.CopyTask,
            79 => NativeBattleEffect79Controller.CopyTask,
            80 => NativeBattleEffect80Controller.CopyTask,
            83 => NativeBattleEffect83Controller.CopyTask,
            132 => NativeBattleDisolvingAcid132Controller.CopyTask,
            137 => NativeBattleOilBlast137Controller.CopyToTask,
            158 => NativeBattleMeltEye158Controller.CopyToTask,
            _ => throw new ArgumentOutOfRangeException(nameof(effect))
        };
        NativeBattleModulePoolTask task = Pool().Slots[0];
        task.WriteBytes(12, [11, 22, 33, 44, 55, 66, 77, 88]).MarkPayloadUnknown(13, 1).WriteResourcePointer(16, new(new(0, 0x123), null, 20));
        NativeBattleEffectArena view = task.BorrowPayloadArena(12, 8);
        var before = view.ReadSnapshot(0, 8);
        Assert.Same(task, copy(task, 16, view, 8));
        var after = task.ReadSnapshot(16, 8);
        Assert.Equal(before.Data, after.Data);
        Assert.Equal(before.Known, after.Known);
        Assert.Empty(task.BorrowPayloadArena(16, 8).EnumerateResourcePointers());
    }

    [Fact]
    public void Nonzero_source_offset_snapshots_aliased_data_before_the_write()
    {
        NativeBattleModulePoolTask task = Pool().Slots[0];
        task.WriteBytes(12, [11, 22, 33, 44, 55, 66, 77, 88]).MarkPayloadUnknown(15, 1);
        NativeBattleEffectArena view = task.BorrowPayloadArena(12, 8);
        NativeBattleEffectTaskMemory.CopyPayload(task, 16, view, 2, 4);
        var after = task.ReadSnapshot(16, 4);
        Assert.Equal(new byte[] { 33, 44, 55, 66 }, after.Data);
        Assert.Equal(new[] { true, false, true, true }, after.Known);
        InvalidDataException expected = Assert.Throws<InvalidDataException>(() => view.ReadSnapshot(5, 4));
        InvalidDataException actual = Assert.Throws<InvalidDataException>(() => NativeBattleEffectTaskMemory.CopyPayload(task, 16, view, 5, 4));
        Assert.Equal(expected.Message, actual.Message);
        Assert.Equal(after.Data, task.ReadSnapshot(16, 4).Data);
    }

    private static NativeBattleEffectTaskPool Pool()
    {
        NativeBattleEffectTaskPool pool = NativeBattleEffectTaskPool.Initialize(0x2517AC8, 0x1000, 48, 1);
        (pool, _) = pool.Append(0x6A6750);
        return pool;
    }

    private static void AssertSnapshot(NativeBattleModulePoolTask task, int offset, NativeBattleEffectArena expected)
    {
        var snapshot = task.ReadSnapshot(offset, 16);
        var source = expected.ReadSnapshot(0, 16);
        Assert.Equal(source.Data, snapshot.Data);
        Assert.Equal(source.Known, snapshot.Known);
    }
}
