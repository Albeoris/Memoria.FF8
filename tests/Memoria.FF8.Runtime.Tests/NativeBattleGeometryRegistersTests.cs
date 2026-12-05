using System.Collections.Immutable;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleGeometryRegistersTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void Packed_V0_reads_require_each_XYZ_byte_but_do_not_consume_unknown_W(int unknownByte)
    {
        NativeBattleGeometryRegisterStep loaded = NativeBattleGeometry.LoadVector(Seed(), 0, new(0x1234, -1234, short.MaxValue), 111);
        loaded = loaded with { Colors = loaded.Colors with { NormalInputKnown = unknownByte < 0 ? null : loaded.Colors.NormalInputKnown!.Value.SetItem(unknownByte, false) } };
        string before = JsonSerializer.Serialize(loaded);
        if (unknownByte is >= 0 and < 6)
        {
            Assert.Throws<NotSupportedException>(() => NativeBattleGeometry.Transform(loaded));
        }
        else
        {
            NativeBattleGeometryRegisterStep transformed = NativeBattleGeometry.Transform(loaded);
            Assert.Equal(new int?[] { 0x1234, -1234, short.MaxValue }, transformed.Colors.Mac);
            Assert.Equal(0u, transformed.Colors.Flags);
        }
        Assert.Equal(before, JsonSerializer.Serialize(loaded));
    }

    [Fact]
    public void Packing_and_matrix_capture_keep_prior_register_publications_independent()
    {
        NativeBattleGeometryRegisterStep first = NativeBattleGeometry.LoadVector(Seed(), 0, new(short.MinValue, short.MaxValue, -1), null);
        first = NativeBattleGeometry.LoadVector(first, 1, new(1, -2, 3), unchecked((short)0xBEEF));
        NativeBattleActionMatrix captured = NativeBattleGeometry.CaptureMatrix(first.Geometry);
        string before = JsonSerializer.Serialize(first);
        NativeBattleGeometryRegisterStep later = first;
        for (int index = 0; index < 16; index++)
        {
            later = NativeBattleGeometry.LoadVector(later, 0, new((short)index, (short)-index, (short)(index + 1)), (short)index);
            later = NativeBattleGeometry.LoadVector(later, 1, new((short)-index, (short)(index + 1), (short)index), null);
            later = NativeBattleGeometry.LoadVector(later, 2, new((short)(index + 2), (short)index, (short)-index), (short)-index);
            later = later with { Geometry = NativeBattleGeometry.LoadMatrix(later.Geometry, Identity() with { X = index, Y = -index, Z = index + 3 }, true, true, null) };
            _ = NativeBattleGeometry.Transform(later);
        }
        Assert.Equal(before, JsonSerializer.Serialize(first));
        Assert.Equal(new byte[] { 0, 0x80, 0xFF, 0x7F, 0xFF, 0xFF, 0, 0 }, first.Colors.NormalInput!.Value);
        Assert.Equal(new[] { true, true, true, true, true, true, false, false }, first.Colors.NormalInputKnown!.Value);
        Assert.Equal(new byte?[] { 1, 0, 0xFE, 0xFF, 3, 0, 0xEF, 0xBE }, first.Geometry.V1);
        Assert.Equal(Identity().Rotation.ToArray(), captured.Rotation.ToArray());
        Assert.Equal(0, captured.X);
        Assert.Equal(0, captured.Y);
        Assert.Equal(0, captured.Z);
        NativeBattleGeometryRegisterStep restored = JsonSerializer.Deserialize<NativeBattleGeometryRegisterStep>(before)!;
        Assert.Equal(new int?[] { short.MinValue, short.MaxValue, -1 }, NativeBattleGeometry.Transform(restored).Colors.Mac);
    }

    [Fact]
    public void Unknown_geometry_has_exact_widths_and_preserves_unknown_lanes_through_JSON()
    {
        NativeBattleGeometryRegisters geometry = NativeBattleGeometryRegisters.Unknown();
        geometry.Validate();
        Assert.All(geometry.Rotation20, value => Assert.Null(value));
        Assert.All(geometry.Translation, value => Assert.Null(value));
        Assert.All(geometry.V1, value => Assert.Null(value));
        Assert.All(geometry.V2, value => Assert.Null(value));
        Assert.All(geometry.Sxy, value => Assert.Null(value));
        Assert.All(geometry.Sz, value => Assert.Null(value));
        Assert.All(geometry.AnchorScratch8, value => Assert.Null(value));
        Assert.Null(geometry.Mac0);
        Assert.Null(geometry.Otz);
        NativeBattleGeometryRegisters restored = JsonSerializer.Deserialize<NativeBattleGeometryRegisters>(JsonSerializer.Serialize(geometry))!;
        Assert.Equal(JsonSerializer.Serialize(geometry), JsonSerializer.Serialize(restored));
        Assert.Throws<InvalidDataException>(() => (geometry with { Rotation20 = new byte?[18].ToImmutableArray() }).Validate());
        Assert.Throws<InvalidDataException>(() => (geometry with { Sz = [null, null, null] }).Validate());
    }

    [Fact]
    public void Matrix_load_masks_write_rotation_padding_or_translation_without_reloading_the_other_half()
    {
        NativeBattleGeometryRegisters original = Seed().Geometry;
        NativeBattleActionMatrix matrix = Identity() with { X = 123, Y = -456, Z = int.MinValue };
        NativeBattleGeometryRegisters rotation = NativeBattleGeometry.LoadMatrix(original, matrix, true, false, null);
        Assert.Equal(original.Translation, rotation.Translation);
        Assert.Null(rotation.Rotation20[18]);
        Assert.Null(rotation.Rotation20[19]);
        Assert.Equal(original.Sxy, rotation.Sxy);
        Assert.Equal(original.Sz, rotation.Sz);
        Assert.Equal(original.Mac0, rotation.Mac0);
        NativeBattleGeometryRegisters translation = NativeBattleGeometry.LoadMatrix(rotation, matrix, false, true, 1234);
        Assert.Equal(rotation.Rotation20, translation.Rotation20);
        Assert.Equal(new int?[] { 123, -456, int.MinValue }, translation.Translation);
        NativeBattleGeometryRegisters padded = NativeBattleGeometry.LoadMatrix(translation, matrix, true, false, unchecked((short)0xBEEF));
        Assert.Equal((byte)0xEF, padded.Rotation20[18]);
        Assert.Equal((byte)0xBE, padded.Rotation20[19]);
        Assert.Same(padded, NativeBattleGeometry.LoadMatrix(padded, matrix, false, false, null));
    }

    [Fact]
    public void Vector_load_replaces_unknown_W_and_keeps_V0_in_the_existing_color_owner_only()
    {
        NativeBattleGeometryRegisterStep original = Seed();
        NativeBattleGeometryRegisterStep loaded = NativeBattleGeometry.LoadVector(original, 0, new(1, -2, 3), null);
        Assert.Equal(new byte[] { 1, 0, 0xFE, 0xFF, 3, 0 }, loaded.Colors.NormalInput!.Value.Take(6));
        Assert.Equal(new[] { true, true, true, true, true, true, false, false }, loaded.Colors.NormalInputKnown!.Value);
        Assert.Equal(original.Colors.Material, loaded.Colors.Material);
        Assert.Equal(original.Colors.Flags, loaded.Colors.Flags);
        Assert.Same(original.Geometry, loaded.Geometry);
        loaded = NativeBattleGeometry.LoadVector(loaded, 1, new(4, 5, 6), unchecked((short)0xABCD));
        Assert.Equal((byte)0xCD, loaded.Geometry.V1[6]);
        Assert.Equal((byte)0xAB, loaded.Geometry.V1[7]);
        Assert.Equal(original.Geometry.V2, loaded.Geometry.V2);
        Assert.Equal(original.Colors.Rgb, loaded.Colors.Rgb);
        Assert.Throws<ArgumentOutOfRangeException>(() => NativeBattleGeometry.LoadVector(loaded, 3, new(0, 0, 0), null));
    }

    [Fact]
    public void Transform_publishes_full_MAC_signed_IR_and_exact_flags_without_touching_other_registers()
    {
        NativeBattleGeometryRegisterStep original = Seed();
        original = original with { Geometry = NativeBattleGeometry.LoadMatrix(original.Geometry, Identity() with { X = 40000, Y = -40000, Z = 40000 }, true, true, null) };
        original = NativeBattleGeometry.LoadVector(original, 0, new(10, -20, 30), null);
        NativeBattleGeometryRegisterStep transformed = NativeBattleGeometry.Transform(original);
        Assert.Equal(new int?[] { 40010, -40020, 40030 }, transformed.Colors.Mac);
        Assert.Equal(new int?[] { 32767, -32768, 32767 }, transformed.Colors.Ir);
        Assert.Equal(0x81C00000u, transformed.Colors.Flags);
        Assert.Same(original.Geometry, transformed.Geometry);
        Assert.Equal(original.Colors.Ir0, transformed.Colors.Ir0);
        Assert.Equal(original.Colors.Rgb, transformed.Colors.Rgb);
        Assert.Equal(original.Colors.NormalInput, transformed.Colors.NormalInput);
        Assert.Equal(original.Colors.Material, transformed.Colors.Material);
    }

    [Fact]
    public void Rotation_only_transform_ignores_unknown_translation_and_IR_input_uses_signed_low_WORDs()
    {
        NativeBattleGeometryRegisterStep original = new(NativeBattleGeometry.LoadMatrix(NativeBattleGeometryRegisters.Unknown(), Identity(), true, false, null), NativeBattleScriptedColorRegisters.Unknown());
        NativeBattleGeometryRegisterStep loaded = NativeBattleGeometry.LoadIrColumn(original, 0xFFFF, 0x8000, 1);
        Assert.Equal(new int?[] { 65535, 32768, 1 }, loaded.Colors.Ir);
        NativeBattleGeometryRegisterStep transformed = NativeBattleGeometry.Transform(loaded, false, true);
        Assert.Equal(new int?[] { -1, -32768, 1 }, transformed.Colors.Mac);
        Assert.Equal(0u, transformed.Colors.Flags);
        Assert.Null(transformed.Colors.NormalInput);
        Assert.Null(transformed.Colors.Ir0);
        Assert.Throws<NotSupportedException>(() => NativeBattleGeometry.Transform(loaded, true, true));
    }

    [Fact]
    public void Single_projection_shifts_partial_FIFOs_and_always_publishes_cue_MAC0_IR0()
    {
        NativeBattleGeometryRegisterStep original = Seed();
        original = original with { Geometry = original.Geometry with { Sxy = [1, null, 3], Sz = [1, null, 3, 4] } };
        original = NativeBattleGeometry.LoadVector(original, 0, new(4, 8, 200), null);
        NativeBattleGeometryRegisterStep projected = NativeBattleGeometry.ProjectSingle(original, Projection(100), 2, 4096);
        Assert.Equal(new uint?[] { null, 3, Packed(16, 32) }, projected.Geometry.Sxy);
        Assert.Equal(new uint?[] { null, 3, 4, 200 }, projected.Geometry.Sz);
        Assert.Equal(69632u, projected.Geometry.Mac0);
        Assert.Equal(17u, projected.Colors.Ir0);
        Assert.Equal(new int?[] { 4, 8, 200 }, projected.Colors.Mac);
        Assert.Equal(0u, projected.Colors.Flags);
        Assert.Equal(original.Geometry.Otz, projected.Geometry.Otz);
        Assert.Equal(original.Geometry.V1, projected.Geometry.V1);
        Assert.Equal(original.Geometry.V2, projected.Geometry.V2);
        Assert.Equal(original.Colors.Rgb, projected.Colors.Rgb);
        Assert.Equal(original.Colors.Material, projected.Colors.Material);
    }

    [Fact]
    public void Captured_matrix_projection_preserves_sequential_FIFOs_flags_and_unknown_retained_fields()
    {
        NativeBattleGeometryRegisterStep original = Seed();
        NativeBattleActionMatrix matrix = new([8192, -4096, 1024, -2048, 4096, short.MinValue, 4096, 0, 8192], 40000, -40000, 70000, 4096);
        original = original with
        {
            Geometry = NativeBattleGeometry.LoadMatrix(original.Geometry, matrix, true, true, null) with { Sxy = [null, 2, null], Sz = [1, null, 3, null], Lzcs = 0x80000000, Lzcr = null },
            Colors = original.Colors with { Rgb = [null, 2, null], Material = null, Ir0 = null }
        };
        string before = JsonSerializer.Serialize(original);
        NativeBattleActionMatrix captured = NativeBattleGeometry.CaptureMatrix(original.Geometry);
        NativeBattleGeometryRegisterStep sequential = original;
        NativeBattleGeometryRegisterStep reused = original;
        NativeBattleVector[] points = [new(0, 0, 0), new(short.MinValue, short.MaxValue, -1), new(short.MaxValue, short.MinValue, short.MinValue), new(1, -2, short.MaxValue)];
        foreach (NativeBattleVector point in points)
        {
            sequential = NativeBattleGeometry.ProjectSingle(NativeBattleGeometry.LoadVector(sequential, 0, point, null), Projection(511), short.MinValue, -4096);
            reused = NativeBattleGeometry.ProjectSingle(NativeBattleGeometry.LoadVector(reused, 0, point, null), captured, Projection(511), short.MinValue, -4096);
            Assert.Equal(JsonSerializer.Serialize(sequential), JsonSerializer.Serialize(reused));
            Assert.Equal(original.Geometry.Rotation20, reused.Geometry.Rotation20);
            Assert.Equal(original.Geometry.Translation, reused.Geometry.Translation);
            Assert.Equal(original.Geometry.V1, reused.Geometry.V1);
            Assert.Equal(original.Geometry.V2, reused.Geometry.V2);
            Assert.Equal(original.Geometry.AnchorScratch8, reused.Geometry.AnchorScratch8);
            Assert.Equal(original.Geometry.Otz, reused.Geometry.Otz);
            Assert.Equal(original.Geometry.Lzcs, reused.Geometry.Lzcs);
            Assert.Null(reused.Geometry.Lzcr);
            Assert.Equal(original.Colors.Rgb, reused.Colors.Rgb);
            Assert.Null(reused.Colors.Material);
            Assert.False(reused.Colors.NormalInputKnown!.Value[6]);
            Assert.False(reused.Colors.NormalInputKnown!.Value[7]);
        }
        Assert.Equal(before, JsonSerializer.Serialize(original));
    }

    [Fact]
    public void Fused_known_V0_projection_matches_sequential_load_projection_and_retained_bytes()
    {
        NativeBattleGeometryRegisterStep original = Seed();
        original = original with
        {
            Geometry = NativeBattleGeometry.LoadMatrix(original.Geometry, Identity() with { X = 40000, Y = -40000, Z = 1000 }, true, true, null) with { Sxy = [null, 2, null], Sz = [null, 2, null, 4] },
            Colors = NativeBattleScriptedColorRegisters.Unknown()
        };
        string before = JsonSerializer.Serialize(original);
        NativeBattleActionMatrix captured = NativeBattleGeometry.CaptureMatrix(original.Geometry);
        NativeBattleGeometryRegisterStep sequential = original;
        NativeBattleGeometryRegisterStep fused = original;
        (int X, int Y, int Z)[] inputs = [(0, 0, 0), (short.MinValue, short.MaxValue, -1), (short.MaxValue, short.MinValue, short.MinValue), (65536, -65537, 98303), (1, -2, short.MaxValue)];
        foreach ((int x, int y, int z) in inputs)
        {
            NativeBattleVector point = new(unchecked((short)x), unchecked((short)y), unchecked((short)z));
            sequential = NativeBattleGeometry.ProjectSingle(NativeBattleGeometry.LoadVector(sequential, 0, point, 0), Projection(511), short.MaxValue, 4096);
            fused = NativeBattleGeometry.ProjectLoadedVector0(fused, captured, point, Projection(511), short.MaxValue, 4096);
            Assert.Equal(JsonSerializer.Serialize(sequential), JsonSerializer.Serialize(fused));
            Assert.Equal((byte)0, fused.Colors.NormalInput!.Value[6]);
            Assert.Equal((byte)0, fused.Colors.NormalInput!.Value[7]);
            Assert.All(fused.Colors.NormalInputKnown!.Value, value => Assert.True(value));
        }
        Assert.Equal(new byte[] { 1, 0, 0xFE, 0xFF, 0xFF, 0x7F, 0, 0 }, fused.Colors.NormalInput!.Value);
        Assert.Equal(before, JsonSerializer.Serialize(original));
    }

    [Fact]
    public void Projection_accumulator_defers_input_validation_until_the_first_projection()
    {
        NativeBattleGeometryRegisterStep invalid = Seed() with { Colors = NativeBattleScriptedColorRegisters.Unknown() with { Rgb = [] } };
        NativeBattleGeometry.LoadedVector0ProjectionAccumulator accumulator = new(invalid, Identity());
        Assert.Same(invalid, accumulator.Publish());
        Assert.Throws<InvalidDataException>(() => accumulator.Project(new(0, 0, 1), Projection(100), 0, 0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(37)]
    public void Projection_accumulator_matches_public_steps_FIFO_unknowns_overflow_and_sequential_scale_feedback(int count)
    {
        foreach (bool scaled in new[] { false, true })
        {
            NativeBattleGeometryRegisterStep original = Seed();
            NativeBattleActionMatrix matrix = new([8192, -4096, 1024, -2048, 4096, short.MinValue, 4096, 0, 8192], int.MaxValue, int.MinValue, 70000, 4096);
            original = original with
            {
                Geometry = NativeBattleGeometry.LoadMatrix(original.Geometry, matrix, true, true, null) with { Sxy = [null, 2, null], Sz = [1, null, 3, null], Lzcs = 0x80000000, Lzcr = null },
                Colors = original.Colors with { Rgb = [null, 2, null], Material = null, Ir0 = null }
            };
            string before = JsonSerializer.Serialize(original);
            NativeBattleGeometryRegisterStep sequential = original;
            NativeBattleGeometry.LoadedVector0ProjectionAccumulator accumulator = new(original, NativeBattleGeometry.CaptureMatrix(original.Geometry));
            NativeBattleVector[] points = [new(0, 0, 0), new(short.MinValue, short.MaxValue, -1), new(short.MaxValue, short.MinValue, short.MinValue), new(1, -2, short.MaxValue)];
            int sequentialScaleX = 8192;
            int accumulatedScaleX = sequentialScaleX;
            short dqa = scaled ? short.MinValue : short.MaxValue;
            int dqb = scaled ? int.MaxValue : int.MinValue;
            for (int index = 0; index < count; index++)
            {
                NativeBattleVector point = points[index % points.Length];
                NativeBattleVector sequentialPoint = scaled ? Scale(point, sequentialScaleX) : point;
                NativeBattleVector accumulatedPoint = scaled ? Scale(point, accumulatedScaleX) : point;
                short w = scaled ? (short)index : (short)0;
                sequential = NativeBattleGeometry.ProjectSingle(NativeBattleGeometry.LoadVector(sequential, 0, sequentialPoint, w), Projection(511), dqa, dqb);
                NativeBattleModuleDepthCueVertex projected = accumulator.Project(accumulatedPoint, Projection(511), dqa, dqb, w);
                Assert.Equal(sequential.Geometry.Sxy[2], projected.Projected.Screen);
                Assert.Equal(sequential.Geometry.Sz[3], projected.Projected.Depth);
                Assert.Equal(sequential.Colors.Flags, projected.Projected.Flags);
                Assert.Equal(sequential.Colors.Ir0, projected.Cue);
                sequentialScaleX = unchecked((int)(sequential.Colors.Flags!.Value << 4));
                accumulatedScaleX = unchecked((int)(projected.Projected.Flags << 4));
            }
            Assert.Equal(sequentialScaleX, accumulatedScaleX);
            Assert.Equal(JsonSerializer.Serialize(sequential), JsonSerializer.Serialize(accumulator.Publish()));
            Assert.Equal(before, JsonSerializer.Serialize(original));
        }

        static NativeBattleVector Scale(NativeBattleVector point, int scaleX)
        {
            return new(unchecked((short)(unchecked(point.X * scaleX) >> 12)), unchecked((short)(unchecked(point.Y * -2048) >> 12)), unchecked((short)(unchecked(point.Z * 8192) >> 12)));
        }
    }

    [Fact]
    public void Triple_projection_keeps_only_final_vertex_IR_saturation_but_accumulates_screen_flags()
    {
        NativeBattleGeometryRegisterStep original = Seed();
        NativeBattleActionMatrix matrix = new([8192, 0, 0, 0, 4096, 0, 0, 0, 4096], 0, 0, 0, 4096);
        original = original with { Geometry = NativeBattleGeometry.LoadMatrix(original.Geometry, matrix, true, true, null) };
        original = NativeBattleGeometry.LoadVector(original, 0, new(20000, 0, 10000), 17);
        original = NativeBattleGeometry.LoadVector(original, 1, new(-20000, 0, 10000), 18);
        original = NativeBattleGeometry.LoadVector(original, 2, new(1, 2, 10000), 19);
        NativeBattleGeometryRegisterStep projected = NativeBattleGeometry.ProjectTriple(original, Projection(100), 0, 0);
        Assert.Equal(new int?[] { 2, 2, 10000 }, projected.Colors.Mac);
        Assert.Equal(new int?[] { 2, 2, 10000 }, projected.Colors.Ir);
        Assert.Equal(0u, projected.Colors.Flags);
        Assert.Equal(new uint?[] { 44, 10000, 10000, 10000 }, projected.Geometry.Sz);
        Assert.Equal(original.Colors.NormalInput, projected.Colors.NormalInput);
        original = NativeBattleGeometry.LoadVector(original, 0, new(30000, 0, 1000), null);
        projected = NativeBattleGeometry.ProjectTriple(original, Projection(100), 0, 0);
        Assert.Equal(0x80004000u, projected.Colors.Flags);
        Assert.Equal((short)8184, unchecked((short)projected.Geometry.Sxy[0]!.Value));
    }

    [Fact]
    public void Triple_then_fourth_projection_establishes_all_depths_and_average_publishes_shifted_MAC0()
    {
        NativeBattleGeometryRegisterStep step = Seed() with { Geometry = NativeBattleGeometryRegisters.Unknown() };
        step = step with { Geometry = NativeBattleGeometry.LoadMatrix(step.Geometry, Identity(), true, true, null) };
        step = NativeBattleGeometry.LoadVector(step, 0, new(0, 0, 1000), null);
        step = NativeBattleGeometry.LoadVector(step, 1, new(0, 0, 2000), null);
        step = NativeBattleGeometry.LoadVector(step, 2, new(0, 0, 3000), null);
        step = NativeBattleGeometry.ProjectTriple(step, Projection(100), 0, 0);
        Assert.Null(step.Geometry.Sz[0]);
        Assert.Throws<NotSupportedException>(() => NativeBattleGeometry.Average45E610(step, 256));
        step = NativeBattleGeometry.LoadVector(step, 0, new(0, 0, 4000), null);
        step = NativeBattleGeometry.ProjectSingle(step, Projection(100), 0, 0);
        Assert.Equal(new uint?[] { 1000, 2000, 3000, 4000 }, step.Geometry.Sz);
        NativeBattleGeometryRegisterStep averaged = NativeBattleGeometry.Average45E610(step, 256);
        Assert.Equal(625u, averaged.Geometry.Mac0);
        Assert.Equal(625u, averaged.Geometry.Otz);
        Assert.Equal(step.Colors.Mac, averaged.Colors.Mac);
        Assert.Equal(step.Colors.Ir, averaged.Colors.Ir);
        Assert.Equal(step.Colors.Ir0, averaged.Colors.Ir0);
        Assert.Equal(0u, averaged.Colors.Flags);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Prepared_projection_publishes_the_same_packed_vectors_and_fifos_as_the_sequential_instructions(bool knownFirstPadding)
    {
        NativeBattleGeometryRegisterStep initial = Seed();
        NativeBattleActionMatrix matrix = new([8192, 0, 0, 0, 4096, 0, 0, 0, 4096], 17, -63, 180, 4096);
        initial = initial with { Geometry = NativeBattleGeometry.LoadMatrix(initial.Geometry, matrix, true, true, null) };
        NativeBattleCameraProjection projection = Projection(150);
        const short dqa = -1024;
        const int dqb = 0x800000;
        NativeBattleGeometry.LoadedProjectionVertex first = Prepare(new(30000, 50, 900), knownFirstPadding ? (short)17 : null);
        NativeBattleGeometry.LoadedProjectionVertex second = Prepare(new(-10, -20, -150), 22);
        NativeBattleGeometry.LoadedProjectionVertex third = Prepare(new(5, 6, 1300), null);
        NativeBattleGeometry.LoadedProjectionVertex fourth = Prepare(new(7, 8, 1600), 33);

        NativeBattleGeometryRegisterStep sequential = NativeBattleGeometry.LoadVector(initial, 0, first.Position, first.Padding);
        sequential = NativeBattleGeometry.LoadVector(sequential, 1, second.Position, second.Padding);
        sequential = NativeBattleGeometry.LoadVector(sequential, 2, third.Position, third.Padding);
        sequential = NativeBattleGeometry.ProjectTriple(sequential, projection, dqa, dqb);
        NativeBattleGeometryRegisterStep batched = NativeBattleGeometry.ProjectLoadedTriple(initial, [first, second, third], dqa, dqb);
        Assert.Equal(JsonSerializer.Serialize(sequential), JsonSerializer.Serialize(batched));

        sequential = NativeBattleGeometry.ProjectSingle(NativeBattleGeometry.LoadVector(sequential, 0, fourth.Position, fourth.Padding), projection, dqa, dqb);
        batched = NativeBattleGeometry.ProjectLoadedSingle(batched, fourth, dqa, dqb);
        Assert.Equal(JsonSerializer.Serialize(sequential), JsonSerializer.Serialize(batched));

        NativeBattleGeometry.LoadedProjectionVertex Prepare(NativeBattleVector position, short? padding)
        {
            return new(position, padding, NativeBattleModuleProjection.Observe45FE10(matrix, position, projection));
        }
    }

    [Fact]
    public void Projection_negative_cue_clamps_IR0_and_preserves_wrapped_full_MAC0()
    {
        NativeBattleGeometryRegisterStep step = NativeBattleGeometry.LoadVector(Seed(), 0, new(0, 0, 200), null);
        NativeBattleGeometryRegisterStep projected = NativeBattleGeometry.ProjectSingle(step, Projection(100), 0, -4096);
        Assert.Equal(0xFFFFF000u, projected.Geometry.Mac0);
        Assert.Equal(0u, projected.Colors.Ir0);
        Assert.Equal(0x1000u, projected.Colors.Flags);
        projected = NativeBattleGeometry.ProjectSingle(step, Projection(100), 32767, 0);
        Assert.Equal(4095u, projected.Colors.Ir0);
        Assert.Equal(0x1000u, projected.Colors.Flags);
    }

    [Fact]
    public void Clip_uses_signed_screen_WORDs_wraps_determinant_and_clears_FLAG_only()
    {
        NativeBattleGeometryRegisterStep step = Seed();
        step = step with { Geometry = step.Geometry with { Sxy = [Packed(-32768, -32768), Packed(32767, -32768), Packed(-32768, 32767)] } };
        NativeBattleGeometryRegisterStep clipped = NativeBattleGeometry.Clip45EE10(step);
        Assert.Equal(0xFFFE0001u, clipped.Geometry.Mac0);
        Assert.Equal(step.Geometry.Otz, clipped.Geometry.Otz);
        Assert.Equal(step.Geometry.Sxy, clipped.Geometry.Sxy);
        Assert.Equal(step.Geometry.Sz, clipped.Geometry.Sz);
        Assert.Equal(step.Colors with { Flags = 0 }, clipped.Colors);
    }

    [Fact]
    public void Average_reads_low_depth_WORDs_and_logically_shifts_wrapped_signed_product()
    {
        NativeBattleGeometryRegisterStep step = Seed();
        step = step with { Geometry = step.Geometry with { Sz = [0x1234FFFF, 0xABCDFFFF, 0xFFFFFFFF, 0x0000FFFF] } };
        NativeBattleGeometryRegisterStep averaged = NativeBattleGeometry.Average45E610(step, -1);
        Assert.Equal(0xFFFC0u, averaged.Geometry.Mac0);
        Assert.Equal(0xFFFC0u, averaged.Geometry.Otz);
        Assert.Equal(step.Geometry.Sz, averaged.Geometry.Sz);
        Assert.Equal(step.Geometry.Sxy, averaged.Geometry.Sxy);
        Assert.Equal(step.Colors with { Flags = 0 }, averaged.Colors);
    }

    [Fact]
    public void Anchor_Z_store_preserves_unknown_XY_and_W_and_full_vector_load_does_not_fill_them()
    {
        NativeBattleGeometryRegisterStep original = Seed() with { Geometry = NativeBattleGeometryRegisters.Unknown() };
        NativeBattleGeometryRegisters stored = NativeBattleGeometry.LoadAnchorScratchZ(original.Geometry, -1234);
        Assert.All(stored.AnchorScratch8.Take(4), value => Assert.Null(value));
        Assert.Equal((byte)0x2E, stored.AnchorScratch8[4]);
        Assert.Equal((byte)0xFB, stored.AnchorScratch8[5]);
        Assert.Null(stored.AnchorScratch8[6]);
        NativeBattleGeometryRegisterStep loaded = NativeBattleGeometry.LoadAnchorVector(original with { Geometry = stored });
        Assert.Equal(new[] { false, false, false, false, true, true, false, false }, loaded.Colors.NormalInputKnown!.Value);
        loaded = loaded with { Geometry = NativeBattleGeometry.LoadMatrix(loaded.Geometry, Identity(), true, true, null) };
        Assert.Throws<NotSupportedException>(() => NativeBattleGeometry.Transform(loaded));
        stored = NativeBattleGeometry.LoadAnchorScratchXYZ(stored, new(1, 2, 3));
        loaded = NativeBattleGeometry.LoadAnchorVector(loaded with { Geometry = stored with { Rotation20 = loaded.Geometry.Rotation20, Translation = loaded.Geometry.Translation } });
        Assert.Equal(new int?[] { 1, 2, 3 }, NativeBattleGeometry.Transform(loaded).Colors.Mac);
        Assert.False(loaded.Colors.NormalInputKnown!.Value[6]);
    }

    [Fact]
    public void Projection_requires_actual_controls_inputs_and_positive_native_denominator()
    {
        NativeBattleGeometryRegisterStep step = NativeBattleGeometry.LoadVector(Seed(), 0, new(0, 0, 0), null);
        Assert.Throws<InvalidDataException>(() => NativeBattleGeometry.ProjectSingle(step, Projection(0), 0, 0));
        Assert.Throws<NotSupportedException>(() => NativeBattleGeometry.ProjectSingle(step, new(null, null, 0, 0), 0, 0));
        Assert.Throws<NotSupportedException>(() => NativeBattleGeometry.ProjectSingle(step with { Geometry = NativeBattleGeometryRegisters.Unknown() }, Projection(100), 0, 0));
        Assert.Throws<NotSupportedException>(() => NativeBattleGeometry.ProjectTriple(step, Projection(100), 0, 0));
    }

    private static NativeBattleGeometryRegisterStep Seed()
    {
        NativeBattleGeometryRegisters geometry = NativeBattleGeometry.LoadMatrix(NativeBattleGeometryRegisters.Unknown(), Identity(), true, true, 1234) with { Sxy = [11, 22, 33], Sz = [11, 22, 33, 44], Mac0 = 0xAABBCCDD, Otz = 0x12345678 };
        NativeBattleScriptedColorRegisters colors = new([101, 102, 103], [201, 202, 203], [null, 0x12345678, 0xABCDEF01], uint.MaxValue) { Ir0 = 0x87654321, Material = 0x11223344, NormalInput = new byte[8].ToImmutableArray() };
        return new(geometry, colors);
    }

    private static NativeBattleActionMatrix Identity() => new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], 0, 0, 0, 4096);
    private static NativeBattleCameraProjection Projection(ushort h) => new(null, h, 0, 0);
    private static uint Packed(short x, short y) => unchecked((ushort)x | ((uint)(ushort)y << 16));
}
