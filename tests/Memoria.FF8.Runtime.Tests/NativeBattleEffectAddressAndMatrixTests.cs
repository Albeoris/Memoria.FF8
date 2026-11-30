using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleEffectAddressAndMatrixTests
{
    private static readonly NativeBattlePackedMatrix32 Matrix = NativeBattlePackedMatrix32.FromMatrix(new([2048, -1024, 33, 99, -603, 17, -29, 128, 4096], 0x71234567, -0x61234567, 0x51234567, 4096), 0xA507);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Effect140_and_Acid170_load_selected_register_lanes_and_preserve_padding(bool rotation, bool translation)
    {
        NativeBattlePackedMatrix32 packed = Matrix with { Known = Matrix.Known.SetItem(19, false) };
        NativeBattleGeometryRegisters before = NativeBattleGeometryRegisters.Unknown() with { Rotation20 = [.. Enumerable.Repeat<byte?>(0x55, 20)], Translation = [11, null, 33], Mac0 = 0x42, Lzcr = 7 };
        NativeBattleEffectMemory memory = NativeBattleEffectMemory.FromColdProcess() with { GeometryRegisters = before };
        NativeBattleEffect140Frame strict = NativeBattleEffect140LowerFixture.Frame() with { Memory = memory };
        NativeBattleAcid170Frame unknown = new(memory, strict.Effect, strict.Random, NativeBattleAcid170State.FromColdProcess());
        AssertSelection(NativeBattleEffect140Controller.LoadMatrix(strict, packed, rotation, translation).Memory.GeometryRegisters!);
        AssertSelection(NativeBattleAcid170Controller.LoadMatrix(unknown, packed, rotation, translation).Memory.GeometryRegisters!);

        void AssertSelection(NativeBattleGeometryRegisters result)
        {
            Assert.Equal(rotation ? packed.Bytes.Take(19).Select(value => (byte?)value).Append(null).ToArray() : before.Rotation20.ToArray(), result.Rotation20.ToArray());
            Assert.Equal(translation ? new int?[] { 0x71234567, -0x61234567, 0x51234567 } : before.Translation.ToArray(), result.Translation.ToArray());
            Assert.Equal(before, result with { Rotation20 = before.Rotation20, Translation = before.Translation });
        }
    }

    [Fact]
    public void Strict_matrix_requires_selected_bytes_while_unknown_initial_state_requires_the_complete_decoded_transform()
    {
        NativeBattleEffect140Frame strict = NativeBattleEffect140LowerFixture.Frame();
        NativeBattleEffectMemory missing = strict.Memory with { GeometryRegisters = null };
        NativeBattleAcid170Frame unknown = new(missing, strict.Effect, strict.Random, NativeBattleAcid170State.FromColdProcess());
        Assert.Equal("Effect140 requires current geometry registers.", Assert.Throws<NotSupportedException>(() => NativeBattleEffect140Controller.LoadMatrix(strict with { Memory = missing }, Matrix, false, false)).Message);
        Assert.NotNull(NativeBattleAcid170Controller.LoadMatrix(unknown, Matrix, false, false).Memory.GeometryRegisters);
        NativeBattlePackedMatrix32 unknownTranslation = Matrix with { Known = Matrix.Known.SetItem(20, false) };
        Assert.NotNull(NativeBattleEffect140Controller.LoadMatrix(strict, unknownTranslation, true, false).Memory.GeometryRegisters);
        Assert.Equal("Effect140 requires the selected native matrix components.", Assert.Throws<NotSupportedException>(() => NativeBattleEffect140Controller.LoadMatrix(strict, unknownTranslation, false, true)).Message);
        Assert.Throws<NotSupportedException>(() => NativeBattleAcid170Controller.LoadMatrix(unknown, unknownTranslation, false, false));
        NativeBattlePackedMatrix32 malformed = Matrix with { Bytes = [] };
        Assert.Throws<InvalidDataException>(() => NativeBattleEffect140Controller.LoadMatrix(strict with { Memory = missing }, malformed));
        Assert.Throws<InvalidDataException>(() => NativeBattleAcid170Controller.LoadMatrix(unknown, malformed));
        NativeBattleGeometryRegisters invalid = NativeBattleGeometryRegisters.Unknown() with { Rotation20 = [] };
        Assert.Throws<InvalidDataException>(() => NativeBattleEffect140Controller.LoadMatrix(strict with { Memory = strict.Memory with { GeometryRegisters = invalid } }, Matrix, false, false));
    }

    [Fact]
    public void Decoded_matrix_consumers_still_check_their_arithmetic_owner_before_decoding()
    {
        NativeBattleEffect140Frame fixture = NativeBattleEffect140LowerFixture.Frame();
        NativeBattleEffectMemory memory = fixture.Memory with { ScriptedColorRegisters = null };
        NativeBattleEffect69Frame frame = new(memory, fixture.Effect, fixture.Random, NativeBattleEffect69State.FromColdProcess());
        NativeBattlePackedMatrix32 malformed = Matrix with { Bytes = [] };
        Assert.Equal("Effect69 requires its current GTE arithmetic registers.", Assert.Throws<NotSupportedException>(() => NativeBattleEffect69Controller.LoadMatrix(frame, malformed, false, false)).Message);
        NativeBattleScriptedColorRegisters colors = NativeBattleScriptedColorRegisters.Unknown();
        frame = frame with { Memory = memory with { ScriptedColorRegisters = colors } };
        Assert.Throws<InvalidDataException>(() => NativeBattleEffect69Controller.LoadMatrix(frame, malformed, false, false));
        Assert.Same(colors, NativeBattleEffect69Controller.LoadMatrix(frame, Matrix).Memory.ScriptedColorRegisters);
    }

    [Fact]
    public void Public_decoded_matrix_adapters_preserve_unselected_translation()
    {
        NativeBattleEffect140Frame fixture = NativeBattleEffect140LowerFixture.Frame();
        NativeBattleEffectMemory memory = fixture.Memory with { GeometryRegisters = NativeBattleGeometryRegisters.Unknown() with { Translation = [11, null, 33] }, ScriptedColorRegisters = NativeBattleScriptedColorRegisters.Unknown() };
        NativeBattlePackedMatrix32 packed = Matrix with { Known = Matrix.Known.SetItem(19, false) };
        NativeBattleEffect70Frame effect70 = new(memory, fixture.Effect, fixture.Random, NativeBattleEffect70State.FromColdProcess());
        NativeBattleEffect79Frame effect79 = new(memory, fixture.Effect, fixture.Random, NativeBattleEffect79State.FromColdProcess());
        NativeBattleEffect80Frame effect80 = new(memory, fixture.Effect, fixture.Random, NativeBattleEffect80State.FromColdProcess());
        NativeBattleEffect83Frame effect83 = new(memory, fixture.Effect, fixture.Random, NativeBattleEffect83State.FromColdProcess());
        AssertLoaded(NativeBattleEffect70Controller.LoadMatrix(effect70, packed, translation: false).Memory);
        AssertLoaded(NativeBattleEffect79Controller.LoadMatrix(effect79, packed, translation: false).Memory);
        AssertLoaded(NativeBattleEffect80Controller.LoadMatrix(effect80, packed, translation: false).Memory);
        AssertLoaded(NativeBattleEffect83Controller.LoadMatrix(effect83, packed, translation: false).Memory);

        void AssertLoaded(NativeBattleEffectMemory result)
        {
            NativeBattleGeometryRegisters registers = Assert.IsType<NativeBattleGeometryRegisters>(result.GeometryRegisters);
            Assert.Equal(packed.Bytes.Take(19).Select(value => (byte?)value).Append(null), registers.Rotation20);
            Assert.Equal(memory.GeometryRegisters.Translation.ToArray(), registers.Translation.ToArray());
            Assert.Same(memory.ScriptedColorRegisters, result.ScriptedColorRegisters);
        }
    }

    [Fact]
    public void Active_slot_alignment_and_byte_ranges_use_distinct_first_eligible_banks_even_for_inactive_slots()
    {
        const uint bank = 0x20DFBB8;
        NativeBattleEffectTaskPool first = NativeBattleEffectTaskPool.Initialize(0x1000, bank, 24, 2);
        NativeBattleEffectTaskPool second = NativeBattleEffectTaskPool.Initialize(0x1004, bank + 16, 32, 1);
        ImmutableArray<NativeBattleEffectTaskPool> pools = [first, second];
        Assert.Same(first.Slots[0], NativeBattleEffectTaskMemory.ResolvePhysicalTaskSlot(pools, bank, 140).Task);
        Assert.Same(second.Slots[0], NativeBattleEffectTaskMemory.ResolveCanonicalTaskSlot(pools, bank + 16, 315).Task);
        Assert.Same(first.Slots[1], NativeBattleEffectTaskMemory.ResolvePhysicalTaskSlot(pools, bank + 24, 140).Task);
        Assert.Equal("Effect140 task pointer leaves its physical banks.", Assert.Throws<InvalidDataException>(() => NativeBattleEffectTaskMemory.ResolvePhysicalTaskSlot(pools, bank - 1, 140)).Message);
        Assert.Equal("Effect315 task write leaves its canonical physical pools.", Assert.Throws<InvalidDataException>(() => NativeBattleEffectTaskMemory.ResolveCanonicalTaskSlot(pools, bank + 48, 315, writing: true)).Message);
        Assert.Equal(new(NativeBattleEffectRegionOwner.ActiveBank, 16, 32, 0), NativeBattleEffectTaskMemory.ResolveStateFirstRegion(pools, [], [], bank + 16, 64));
        Assert.Equal(NativeBattleEffectRegionOwner.Common, NativeBattleEffectTaskMemory.ResolveStateFirstRegion(pools, [], [], bank + 48, 4).Owner);
        Assert.Equal(new(NativeBattleEffectRegionOwner.Common, 0xFF, 2), NativeBattleEffectTaskMemory.ResolveStateFirstRegion(pools, [], [], bank - 1, 2));
    }

    [Fact]
    public void First_state_declaration_controls_contiguous_length_before_fixed_bank_and_common_aliases()
    {
        const uint address = 0x20DFBF8;
        NativeBattleCureFamilyPool fixedBank = new(0x1000, address, 12, 1);
        Assert.Equal(new(NativeBattleEffectRegionOwner.State, 0, 20), NativeBattleEffectTaskMemory.ResolveStateFirstRegion([], [(address, 20)], [fixedBank], address, 24));
        Assert.Equal(new(NativeBattleEffectRegionOwner.FixedBank, 2, 2, BankAddress: address), NativeBattleEffectTaskMemory.ResolveStateFirstRegion([], [(address, 4), (address, 20)], [fixedBank], address + 2, 24));
        Assert.Equal(new(NativeBattleEffectRegionOwner.FixedBank, 11, 1, BankAddress: address), NativeBattleEffectTaskMemory.ResolveStateFirstRegion([], [], [fixedBank], address + 11, 4));
        Assert.Equal(new(NativeBattleEffectRegionOwner.Common, checked((int)(address + 12 - 0x20DFAB8)), 4), NativeBattleEffectTaskMemory.ResolveStateFirstRegion([], [], [fixedBank], address + 12, 4));
        Assert.Equal(new(NativeBattleEffectRegionOwner.Temporary, 0, 4), NativeBattleEffectTaskMemory.ResolveStateFirstRegion([], [], [fixedBank], 0x6500000, 4));
    }

    [Fact]
    public void Physical_header_replacement_and_link_preserving_writes_remain_explicit()
    {
        NativeBattleEffectTaskPool pool = NativeBattleEffectTaskPool.Initialize(0x1000, 0x2000, 24, 2);
        (pool, _) = pool.Append(0x1110);
        (pool, _) = pool.Append(0x1114);
        NativeBattleEffectTaskPool source = NativeBattleEffectTaskPool.Initialize(0x1004, 0x3000, 24, 2);
        (source, _) = source.Append(0x1120);
        source.Slots[0].WriteDword(12, 0xFEED);
        NativeBattleEffectTaskSlot slot = NativeBattleEffectTaskMemory.ResolvePhysicalTaskSlot([pool], 0x2000, 140, writing: true);
        slot.WritePreservingLink(source.Slots[0]);
        Assert.Equal(1, pool.Slots[0].Next);
        Assert.Equal(0xFEEDu, pool.Slots[0].ReadDword(12));
        NativeBattleEffectTaskPool freshSource = NativeBattleEffectTaskPool.Initialize(0x1004, 0x3000, 24, 2);
        (freshSource, _) = freshSource.Append(0x1130);
        slot.WritePhysicalHeader(freshSource.Slots[0]);
        Assert.Null(pool.Slots[0].Next);
        Assert.Equal(0x1130u, pool.Slots[0].Callback);
    }
}
