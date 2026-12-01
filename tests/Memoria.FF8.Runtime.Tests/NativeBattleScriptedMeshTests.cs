using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleScriptedMeshTests
{
    private const uint Base = NativeBattleEffectNodeMemory.ArenaAddress;
    private const uint Manager = 0x2797690;
    private static readonly NativeBattleActionMatrix Identity = new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], 0, 0, 0, 4096);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Projection_enlists_owned_depth_before_its_public_overlay_in_nested_task_passes(bool failNormal)
    {
        NativeBattleWaterMeshPrepared prepared = Prepared(1, failNormal ? 1 : 0);
        if (failNormal)
        {
            prepared = prepared with { Frame = prepared.Frame with { Arena = prepared.Frame.Arena.Write(0x20E1, [1]).MarkUnknown(0x10048, 8) } };
        }
        NativeBattleEffectArena depth = NativeBattleEffectArena.CreateUnknown(8);
        NativeBattleEffectMemory memory = NativeBattleEffectMemory.FromColdProcess() with { Arena = prepared.Frame.Arena, ScriptedGraphics = NativeBattleScriptedGraphicsMemory.FromColdProcess() with { Depths = depth } };
        NativeBattleOriginalEffectState effect = new(202, 201, new(202, 1, 0), null, null);
        var originalDepth = depth.ReadSnapshot(0, 8);
        byte[] originalWork = prepared.Frame.Arena.Read(0x20000, 16);
        using NativeBattleTaskOperation parent = new(memory, effect);
        using (NativeBattleTaskOperation callback = new(memory, effect))
        {
            if (failNormal)
            {
                Assert.Throws<NotSupportedException>(() => Run());
            }
            else
            {
                NativeBattleScriptedMeshProjected projected = Run();
                Assert.Equal(1000u, projected.DepthOwner.ReadUInt32(0));
                Assert.Same(depth.Working, projected.DepthOwner.Working);
                Assert.Null(projected.DepthOwner.Transaction);
                Assert.NotEqual(originalWork, projected.Frame.Arena.Read(0x20000, 16));
            }
        }
        var restoredDepth = depth.ReadSnapshot(0, 8);
        Assert.Equal(originalDepth.Data, restoredDepth.Data);
        Assert.Equal(originalDepth.Known, restoredDepth.Known);
        Assert.Equal(originalWork, prepared.Frame.Arena.Read(0x20000, 16));
        parent.Commit();

        NativeBattleScriptedMeshProjected Run() => NativeBattleScriptedMeshPreparation.Project(prepared, failNormal ? 0x50 : 0x48, new(null, 216, 160, 108), 0, 0, depth, UnitLighting(), Step(prepared));
    }

    [Theory]
    [InlineData(0x95D100u, 0)]
    [InlineData(0x95D100u, 1)]
    [InlineData(0x95D100u, 2)]
    [InlineData(0x95D100u, 3)]
    [InlineData(0xB105B0u, 0)]
    [InlineData(0xAEC030u, 0)]
    [InlineData(0xB105B0u, 1)]
    [InlineData(0xB105B0u, 2)]
    [InlineData(0xAEC030u, 3)]
    [InlineData(0xAEB5B0u, 0)]
    [InlineData(0xAEB5B0u, 1)]
    [InlineData(0xAEB5B0u, 2)]
    [InlineData(0xAEB5B0u, 3)]
    public void Flat_faces_use_native_mode_prefix_material_single_color_scaled_depths_and_partial_rejection_writes(uint handler, int rejection)
    {
        NativeBattleWaterExecutionFrame frame = NativeBattleWaterMeshPacketTests.Frame().WriteTemporaryDword(0x90, rejection == 3 ? 0x10u : 0u);
        byte[] face = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(face, 0x00808080);
        for (int corner = 0; corner < 4; corner++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(face.AsSpan(4 + corner * 2), (ushort)(corner * 8));
        }
        byte[] records = Records().ToArray();
        if (rejection == 1)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(records.AsSpan(4), 0x00460064);
        }
        if (rejection is 2 or 3)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(records.AsSpan(16), 0xFFF60014);
        }
        bool triangle = handler == 0xAEB5B0;
        int length = triangle ? 28 : 32;
        NativeBattleWaterMeshGroup group = new(triangle ? (short)6 : (short)16, 1, face.ToImmutableArray());
        NativeBattleScriptedMeshSubmission Run(NativeBattleWaterExecutionFrame current) => NativeBattleScriptedMeshPackets.EmitSelected(current, group, handler == 0x95D100 ? NativeBattleCinematicDispatch.Canonicalize(261, handler) : handler, 0, records.AsSpan(0, triangle ? 24 : 32).ToArray().ToImmutableArray(), triangle ? [0xFFFF000A, 20, 30] : [0xFFFF000A, 20, 30, 40], 0x5000, NativeBattleScriptedLightingMemory.Unknown(), NativeBattleScriptedColorRegisters.Unknown(), pointer => (int)(pointer / 4), NativeBattleGeometryRegisters.Unknown(), 0.5f);
        NativeBattleWaterExecutionFrame inputSnapshot = NativeBattleStorageSnapshots.Capture(frame);
        NativeBattleScriptedMeshSubmission result = Run(frame);
        NativeBattleGfGeometryAttempt packet = Assert.Single(result.Packets.Attempts);
        Assert.Equal(0u, result.Frame.ReadTemporaryDword(0xF0));
        Assert.Equal(NativeBattleGfPacketByteState.Known, packet.WriteMask[length - 1]);
        bool accepted = rejection is 0 or 3;
        Assert.Equal(accepted ? length : 0, result.Packets.AllocationBytes);
        if (accepted)
        {
            Assert.NotNull(packet.Primitive);
            Assert.Equal((byte)(length / 4 - 1), packet.Data[3]);
            Assert.Equal(0xE1000003u, BinaryPrimitives.ReadUInt32LittleEndian(packet.Data.AsSpan().Slice(4)));
            Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(packet.Data.AsSpan().Slice(8)));
            Assert.Equal(triangle ? 0x20808080u : 0x28808080u, BinaryPrimitives.ReadUInt32LittleEndian(packet.Data.AsSpan().Slice(12)));
            Assert.Equal(new[] { 5, 10, 15, triangle ? 0 : 20 }, packet.Primitive.VertexPayload4);
            Assert.Equal((int)((frame.ReadTemporaryDword(0x5C) + (triangle ? 200 : 248)) / 4), packet.Primitive.Bucket);
        }
        else
        {
            Assert.Null(packet.Primitive);
            Assert.Equal(NativeBattleGfPacketByteState.Untouched, packet.WriteMask[3]);
            Assert.Equal(NativeBattleGfPacketByteState.Untouched, packet.WriteMask[12]);
        }
        Assert.Equal(JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(result)), JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(Run(NativeBattleStorageSnapshots.Restore(inputSnapshot)))));
    }

    [Fact]
    public void Plain_projection_supports_more_than_Water_selected_vertices_and_preserves_IR0_record_upper_DWORD()
    {
        NativeBattleWaterMeshPrepared prepared = Prepared(180, 0);
        int cue = 0x20000 + 180 * 8;
        prepared = prepared with { Frame = prepared.Frame with { Arena = prepared.Frame.Arena.Write(cue + 4, [1, 2, 3, 4]) } };
        NativeBattleScriptedMeshProjected result = Project(prepared, 0x40 + 180 * 8, 1, 0);
        Assert.Equal(180 * 8, result.Frame.Arena.Read(0x20000, 180 * 8).Length);
        Assert.Equal(1000u, BinaryPrimitives.ReadUInt32LittleEndian(result.DepthOwner.Read(179 * 4, 4)));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, result.Frame.Arena.Read(cue + 4, 4));
        Assert.Equal(3u, BinaryPrimitives.ReadUInt32LittleEndian(result.Frame.Arena.Read(cue, 4)));
        Assert.Equal(Base + (uint)cue, result.Frame.ReadTemporaryDword(0x88));
    }

    [Fact]
    public void Normal_pass_uses_actual_packed_normal_and_preserves_work_upper_DWORD_and_FIFO()
    {
        NativeBattleWaterMeshPrepared prepared = Prepared(1, 1);
        NativeBattleWaterExecutionFrame frame = prepared.Frame;
        frame = frame with { Arena = frame.Arena.Write(0x20E1, [1]).Write(0x10048, [0, 0x10, 0, 0, 0, 0, 0xEF, 0xBE]).Write(0x2000C, [9, 8, 7, 6]) };
        NativeBattleScriptedLightingMemory lighting = UnitLighting();
        NativeBattleScriptedMeshProjected result = NativeBattleScriptedMeshPreparation.Project(prepared with { Frame = frame }, 0x50, new(null, 216, 160, 108), 0, 0, NativeBattleEffectArena.Clear(), lighting, Step(prepared));
        Assert.Equal(new byte[] { 9, 8, 7, 6 }, result.Frame.Arena.Read(0x2000C, 4));
        Assert.Equal((ushort)0xBEEF, BinaryPrimitives.ReadUInt16LittleEndian(result.Registers.NormalInput!.Value.AsSpan().Slice(6)));
        Assert.Equal(0x00000080u, BinaryPrimitives.ReadUInt32LittleEndian(result.Frame.Arena.Read(0x20008, 4)));
        Assert.Equal(0x00808080u, result.Registers.Material);
    }

    [Fact]
    public void Zero_E1_does_not_consume_normals_or_unknown_lighting_controls()
    {
        NativeBattleWaterMeshPrepared prepared = Prepared(1, 1);
        prepared = prepared with { Frame = prepared.Frame with { Arena = prepared.Frame.Arena.MarkUnknown(0x10048, 8) } };
        NativeBattleScriptedMeshProjected result = Project(prepared, 0x50);
        Assert.Null(result.Lighting.LightMatrix);
        Assert.Null(result.Registers.Rgb[2]);
    }

    [Theory]
    [InlineData(8, 0xB28110, 20, 32, 0x24)]
    [InlineData(18, 0xB28DD0, 24, 40, 0x2C)]
    [InlineData(19, 0xB290B0, 36, 52, 0x3C)]
    public void Ordinary_textured_writers_publish_exact_layout_UV_carry_and_actual_rank_one_material_controls(short type, uint handler, int stride, int length, byte command)
    {
        NativeBattleWaterExecutionFrame frame = NativeBattleWaterMeshPacketTests.Frame().WriteTemporaryDword(0x98, 1);
        byte[] face = Face(type, stride);
        NativeBattleScriptedMeshSubmission result = NativeBattleScriptedMeshPackets.EmitSelected(frame, new(type, 1, face.ToImmutableArray()), handler, 0, Records(), [10, 20, 30, 40], 0x5000, NativeBattleScriptedLightingMemory.Unknown(), NativeBattleScriptedColorRegisters.Unknown(), pointer => (int)(pointer / 4), NativeBattleGeometryRegisters.Unknown());
        NativeBattleGfGeometryAttempt packet = Assert.Single(result.Packets.Attempts);
        Assert.NotNull(packet.Primitive);
        Assert.Equal(length, result.Packets.AllocationBytes);
        Assert.Equal(command, packet.Data[7]);
        Assert.Equal((ushort)0x1300, BinaryPrimitives.ReadUInt16LittleEndian(packet.Data.AsSpan().Slice(12)));
        Assert.Equal((ushort)0xFFF3, BinaryPrimitives.ReadUInt16LittleEndian(packet.Data.AsSpan().Slice(14)));
        Assert.Equal(new short[] { 4096, 0, 0, 4096, 0, 0, 4096, 0, 0 }, result.Lighting.LightMatrix!.Rotation);
        Assert.Equal(new short[] { 4096, 0, 0, 4096, 0, 0, 4096, 0, 0 }, result.Lighting.ColorMatrix!.Rotation);
        Assert.Equal(new NativeBattleScriptedBackColor(0, 0, 0), result.Lighting.BackColor);
        Assert.Equal(0x00808080u | ((uint)command << 24), BinaryPrimitives.ReadUInt32LittleEndian(packet.Data.AsSpan().Slice(4)));
        Assert.Equal((byte)0, result.Registers.NormalInput!.Value[6]);
        Assert.Throws<NotSupportedException>(() => NativeBattleScriptedMeshPackets.EmitSelected(frame, new(type, 1, face.ToImmutableArray()), handler + 1, 0, Records(), [10, 20, 30, 40], 0, result.Lighting, result.Registers, _ => 0, NativeBattleGeometryRegisters.Unknown()));
    }

    [Theory]
    [InlineData((short)8, 0xB28110u, 20, false)]
    [InlineData((short)18, 0xB28DD0u, 24, false)]
    [InlineData((short)8, 0xB28110u, 20, true)]
    [InlineData((short)18, 0xB28DD0u, 24, true)]
    public void Selected_FT3_FT4_depth_payloads_truncate_fractional_scale_and_rejections_retain_partial_writes(short type, uint handler, int stride, bool reject)
    {
        NativeBattleWaterExecutionFrame frame = NativeBattleWaterMeshPacketTests.Frame();
        byte[] records = Records().ToArray();
        if (reject)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(records.AsSpan(4), 0x00460064);
        }
        NativeBattleWaterMeshGroup group = new(type, 1, Face(type, stride).ToImmutableArray());
        NativeBattleScriptedMeshSubmission Run(NativeBattleWaterExecutionFrame current) => NativeBattleScriptedMeshPackets.EmitSelected(current, group, handler, 0, records.ToImmutableArray(), [11, 23, 35, 47], 0x5000, NativeBattleScriptedLightingMemory.Unknown(), NativeBattleScriptedColorRegisters.Unknown(), pointer => (int)(pointer / 4), NativeBattleGeometryRegisters.Unknown(), 0.5f);
        NativeBattleWaterExecutionFrame inputSnapshot = NativeBattleStorageSnapshots.Capture(frame);
        NativeBattleScriptedMeshSubmission result = Run(frame);
        NativeBattleGfGeometryAttempt packet = Assert.Single(result.Packets.Attempts);
        Assert.Equal(reject ? 0 : type == 8 ? 32 : 40, result.Packets.AllocationBytes);
        if (reject)
        {
            Assert.Null(packet.Primitive);
            Assert.Equal(NativeBattleGfPacketByteState.Untouched, packet.WriteMask[3]);
            Assert.Equal(NativeBattleGfPacketByteState.Untouched, packet.WriteMask[7]);
        }
        else
        {
            Assert.NotNull(packet.Primitive);
            Assert.Equal(new[] { 5, 11, 17, type == 8 ? 0 : 23 }, packet.Primitive.VertexPayload4);
        }
        Assert.Equal(NativeBattleGfPacketByteState.Known, packet.WriteMask[8]);
        Assert.Equal(JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(result)), JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(Run(NativeBattleStorageSnapshots.Restore(inputSnapshot)))));
    }

    [Fact]
    public void Existing_GT3_packet_kernel_is_reused_with_actual_shader_register_publications()
    {
        NativeBattleWaterExecutionFrame frame = NativeBattleWaterMeshPacketTests.Frame();
        byte[] face = new byte[28];
        for (int index = 0; index < 3; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(face.AsSpan(index * 4), 0x00808080);
            BinaryPrimitives.WriteUInt16LittleEndian(face.AsSpan(18 + index * 2), (ushort)(index * 8));
        }
        NativeBattleWaterMeshGroup group = new(9, 1, face.ToImmutableArray());
        NativeBattleWaterMeshResult existing = NativeBattleWaterMeshPackets.EmitSelected(frame, group, Records(), [10, 20, 30, 40], 0x5000, pointer => (int)(pointer / 4));
        NativeBattleScriptedMeshSubmission current = NativeBattleScriptedMeshPackets.EmitSelected(frame, group, 0xB283B0, 0, Records(), [10, 20, 30, 40], 0x5000, NativeBattleScriptedLightingMemory.Unknown(), NativeBattleScriptedColorRegisters.Unknown(), pointer => (int)(pointer / 4), NativeBattleGeometryRegisters.Unknown());
        Assert.Equal(existing.Packets.Attempts[0].Data, current.Packets.Attempts[0].Data);
        Assert.Equal(new uint?[] { 0x34808080, 0x00808080, 0x00808080 }, current.Registers.Rgb);
    }

    [Fact]
    public void Selected_GT3_retains_the_same_registers_and_packets_as_each_face_published_in_order()
    {
        NativeBattleWaterExecutionFrame frame = NativeBattleWaterMeshPacketTests.Frame();
        frame = frame.WriteTemporaryDword(0x84, 0x00FFFFFF);
        byte[] faces = new byte[3 * 28];
        for (int face = 0; face < 3; face++)
        {
            for (int corner = 0; corner < 3; corner++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(faces.AsSpan(face * 28 + corner * 4), (uint)(0x00402010 * (1 + face + corner)));
                BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(face * 28 + 18 + corner * 2), (ushort)(8 * corner));
            }
        }
        BinaryPrimitives.WriteUInt32LittleEndian(faces.AsSpan(28 + 8), 0x00FFFFFF);
        byte[] records = Records().ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(records.AsSpan(8), 0x00000040);
        BinaryPrimitives.WriteUInt32LittleEndian(records.AsSpan(16), 0x00400000);
        BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(2 * 28 + 20), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(2 * 28 + 22), 8);

        NativeBattleScriptedColorRegisters registers = NativeBattleScriptedColorRegisters.Unknown() with { Rgb = [11, 22, 33], Flags = 0x10 };
        NativeBattleGeometryRegisters geometry = NativeBattleGeometryRegisters.Unknown();
        NativeBattleScriptedMeshSubmission batch = Emit(new(9, 3, faces.ToImmutableArray()), registers, geometry);
        for (int face = 0; face < 3; face++)
        {
            NativeBattleScriptedMeshSubmission single = Emit(new(9, 1, faces.AsSpan(face * 28, 28).ToArray().ToImmutableArray()), registers, geometry);
            NativeBattleGfGeometryAttempt actual = batch.Packets.Attempts[face];
            NativeBattleGfGeometryAttempt expected = Assert.Single(single.Packets.Attempts);
            Assert.Equal(expected.Data, actual.Data);
            Assert.Equal(expected.WriteMask, actual.WriteMask);
            registers = single.Registers;
            geometry = single.Geometry!;
            if (face == 1)
            {
                Assert.NotEqual(0u, registers.Flags);
            }
        }

        Assert.Null(batch.Packets.Attempts[2].Primitive);
        Assert.Equal(0u, batch.Registers.Flags);
        Assert.Equal(registers.Mac, batch.Registers.Mac);
        Assert.Equal(registers.Ir, batch.Registers.Ir);
        Assert.Equal(registers.Rgb, batch.Registers.Rgb);
        Assert.Equal(registers.NormalInput!.Value, batch.Registers.NormalInput!.Value);
        Assert.Equal(registers.Material, batch.Registers.Material);
        Assert.Equal(geometry.Sxy, batch.Geometry!.Sxy);
        Assert.Equal(geometry.Mac0, batch.Geometry.Mac0);

        NativeBattleScriptedMeshSubmission Emit(NativeBattleWaterMeshGroup group, NativeBattleScriptedColorRegisters colors, NativeBattleGeometryRegisters fifo) => NativeBattleScriptedMeshPackets.EmitSelected(frame, group, 0xB283B0, 0, records.ToImmutableArray(), [10, 20, 30, 40], 0x5000, NativeBattleScriptedLightingMemory.Unknown(), colors, pointer => (int)(pointer / 4), fifo);
    }

    [Fact]
    public void Normal_G4_emits_quad_then_mode_same_OT_and_keeps_actual_lighting_for_four_corner_shades()
    {
        NativeBattleWaterExecutionFrame frame = NativeBattleWaterMeshPacketTests.Frame().WriteTemporaryDword(0x68, Base + 0x10000).WriteTemporaryDword(0x78, Base + 0x10040);
        frame = frame with { Arena = frame.Arena.Write(0x10040, [0, 0x10, 0, 0, 0, 0, 0xEF, 0xBE]) };
        byte[] face = Face(12, 28);
        NativeBattleScriptedLightingMemory lighting = UnitLighting();
        NativeBattleScriptedMeshSubmission result = NativeBattleScriptedMeshPackets.EmitSelected(frame, new(12, 1, face.ToImmutableArray()), 0xB28690, 0x48, Records(), [10, 20, 30, 40], 0x5000, lighting, NativeBattleScriptedColorRegisters.Unknown(), pointer => (int)(pointer / 4), NativeBattleGeometryRegisters.Unknown());
        Assert.Equal(48, result.Packets.AllocationBytes);
        Assert.Equal(2, result.Packets.Attempts.Length);
        Assert.Equal(36, result.Packets.Attempts[1].ByteOffsetRelative);
        Assert.Equal((byte)8, result.Packets.Attempts[0].Data[3]);
        Assert.Equal(0x3A000080u, BinaryPrimitives.ReadUInt32LittleEndian(result.Packets.Attempts[0].Data.AsSpan().Slice(4)));
        Assert.Equal(0x02000000u, BinaryPrimitives.ReadUInt32LittleEndian(result.Packets.Attempts[1].Data.AsSpan()));
        Assert.Equal(result.Packets.Attempts[0].Primitive!.Bucket, result.Packets.Attempts[1].Primitive!.Bucket);
        Assert.Same(lighting, result.Lighting);
        Assert.Equal(0x3A000000u, result.Frame.ReadTemporaryDword(0x84));
        Assert.Equal((ushort)0xBEEF, BinaryPrimitives.ReadUInt16LittleEndian(result.Registers.NormalInput!.Value.AsSpan().Slice(6)));
    }

    [Theory]
    [InlineData(12, 0xB28690u, 28, 16)]
    [InlineData(2, 0xB5C720u, 20, 12)]
    public void Rejected_lit_face_writes_only_projected_positions_and_does_not_consume_undefined_normal(short type, uint handler, int stride, int written)
    {
        NativeBattleWaterExecutionFrame frame = NativeBattleWaterMeshPacketTests.Frame().WriteTemporaryDword(0x68, Base + 0x10000).WriteTemporaryDword(0x78, Base + 0x10040);
        byte[] records = Records().ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(records.AsSpan(4), 0x00020000);
        NativeBattleScriptedColorRegisters registers = NativeBattleScriptedColorRegisters.Unknown();
        byte[] face = type == 12 ? Face(12, stride) : new byte[stride];
        if (type == 2)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(face.AsSpan(16), 8);
            BinaryPrimitives.WriteUInt16LittleEndian(face.AsSpan(18), 16);
        }
        frame = frame with { Arena = frame.Arena.MarkUnknown(0x10040, 8) };
        NativeBattleScriptedMeshSubmission result = NativeBattleScriptedMeshPackets.EmitSelected(frame, new(type, 1, face.ToImmutableArray()), handler, 0x48, records.ToImmutableArray(), [10, 20, 30, 40], 0x5000, NativeBattleScriptedLightingMemory.Unknown(), registers, _ => 0, NativeBattleGeometryRegisters.Unknown());
        Assert.Equal(0, result.Packets.AllocationBytes);
        Assert.Equal(written, Assert.Single(result.Packets.Attempts).WriteMask.Count(value => value == NativeBattleGfPacketByteState.Known));
        Assert.Equal(0u, result.Registers.Flags);
        Assert.Equal(registers.Mac, result.Registers.Mac);
        Assert.Equal(registers.Ir, result.Registers.Ir);
        Assert.Equal(registers.Rgb, result.Registers.Rgb);
        Assert.Equal(registers.NormalInput, result.Registers.NormalInput);
        Assert.Equal(registers.NormalInputKnown, result.Registers.NormalInputKnown);
        Assert.Equal(registers.Material, result.Registers.Material);
        Assert.Equal(registers.Ir0, result.Registers.Ir0);
    }

    [Fact]
    public void Independent_snapshot_repeats_plain_projection_work_and_native_shader_state()
    {
        NativeBattleWaterMeshPrepared prepared = Prepared(3, 0);
        NativeBattleWaterMeshPrepared restored = NativeBattleStorageSnapshots.Restore(JsonSerializer.Deserialize<NativeBattleWaterMeshPrepared>(JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(prepared)))!);
        NativeBattleScriptedMeshProjected expected = Project(prepared, 0x58);
        Assert.Equal(JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(expected)), JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(Project(restored, 0x58))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Projection_batches_clipped_work_and_depth_preserve_detached_inputs_and_borrow_outer_transactions(bool sharedInitialValue)
    {
        NativeBattleWaterMeshPrepared prepared = Prepared(3, 1);
        NativeBattleEffectArena arena = prepared.Frame.Arena.Write(0x20E1, [1]).Write(0x10058, [0, 0x10, 0, 0, 0, 0, 0xEF, 0xBE]);
        for (int index = 0; index < 3; index++)
        {
            arena = arena.Write(0x10042 + index * 8, BitConverter.GetBytes((short)80));
        }
        byte[] face = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(face, 0x00808080);
        BinaryPrimitives.WriteUInt16LittleEndian(face.AsSpan(6), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(face.AsSpan(8), 16);
        arena = arena.Write(0x10008, BitConverter.GetBytes(0x60u)).Write(0x10060, [6, 0, 1, 0]).Write(0x10064, face).Write(0x10070, [0, 0, 0xFF, 0xFF]);
        arena = arena.WriteResourcePointer(0x20000, new(null, 123)).WriteResourcePointer(0x50000, new(null, 456)).MarkUnknown(0x2001C, 4).MarkUnknown(0x20024, 4);
        prepared = prepared with { Frame = prepared.Frame with { Arena = arena }, LocalClip = new(new(0, 2, 0), 8) };
        NativeBattleEffectArena depths = sharedInitialValue ? arena : NativeBattleEffectArena.Clear().WriteResourcePointer(4, new(null, 789)).WriteResourcePointer(16, new(null, 987)).MarkUnknown(12, 4);
        string originalFrame = JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(prepared.Frame));
        string originalDepths = JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(depths));
        NativeBattleWaterMeshPrepared preparedSnapshot = NativeBattleStorageSnapshots.Capture(prepared);
        NativeBattleEffectArena depthSnapshot = NativeBattleStorageSnapshots.Capture(depths);
        NativeBattleScriptedMeshProjected projected = Run(NativeBattleStorageSnapshots.Restore(preparedSnapshot), NativeBattleStorageSnapshots.Restore(depthSnapshot));
        NativeBattleScriptedMeshProjected projectedSnapshot = NativeBattleStorageSnapshots.Capture(projected);
        Assert.Equal(originalFrame, JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(prepared.Frame)));
        Assert.Equal(originalDepths, JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(depths)));
        Assert.Null(projected.Frame.Arena.Transaction);
        Assert.Null(projected.DepthOwner.Transaction);
        NativeBattleModuleProjectedVertex expected = NativeBattleModuleProjection.Project45FAA0(Identity, new(0, 16, 1000), new(null, 216, 160, 108), 0, 0);
        for (int index = 0; index < 3; index++)
        {
            Assert.Equal(expected.Screen, BinaryPrimitives.ReadUInt32LittleEndian(projected.Frame.Arena.Read(0x20000 + index * 8, 4)));
            Assert.Equal((uint)expected.Depth, BinaryPrimitives.ReadUInt32LittleEndian(projected.DepthOwner.Read(index * 4, 4)));
        }
        Assert.False(projectedSnapshot.Frame.Arena.ResourcePointers!.ContainsKey(0x20000));
        Assert.Equal(arena.ReadResourcePointer(0x50000), projected.Frame.Arena.ReadResourcePointer(0x50000));
        Assert.All(projected.Frame.Arena.ReadSnapshot(0x2001C, 4).Known, known => Assert.False(known));
        Assert.All(projected.Frame.Arena.ReadSnapshot(0x20024, 4).Known, known => Assert.False(known));
        Assert.Equal(0x00000080u, BinaryPrimitives.ReadUInt32LittleEndian(projected.Frame.Arena.Read(0x20018, 4)));
        Assert.Equal((ushort)0xBEEF, BinaryPrimitives.ReadUInt16LittleEndian(projected.Registers.NormalInput!.Value.AsSpan().Slice(6)));

        NativeBattleWaterMeshPrepared outerInput = NativeBattleStorageSnapshots.Restore(preparedSnapshot);
        using NativeBattleEffectArenaTransaction outerArena = new(outerInput.Frame.Arena);
        using NativeBattleEffectArenaTransaction outerDepths = new(NativeBattleStorageSnapshots.Restore(depthSnapshot));
        NativeBattleScriptedMeshProjected nested = Run(outerInput with { Frame = outerInput.Frame with { Arena = outerArena.View } }, outerDepths.View);
        Assert.Same(outerArena.View, nested.Frame.Arena);
        Assert.Same(outerDepths.View, nested.DepthOwner);
        NativeBattleScriptedMeshProjected frozen = NativeBattleStorageSnapshots.Capture(nested with { Frame = nested.Frame with { Arena = outerArena.Freeze() }, DepthOwner = outerDepths.Freeze() });
        Assert.Equal(JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(projected)), JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(frozen)));
        Assert.Equal(JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(Submit(NativeBattleStorageSnapshots.Restore(projectedSnapshot)))), JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(Submit(NativeBattleStorageSnapshots.Restore(frozen)))));
        outerArena.View.Write(0x20000, [1, 2, 3, 4]);
        outerDepths.View.Write(0, [5, 6, 7, 8]);
        Assert.Equal(expected.Screen, BinaryPrimitives.ReadUInt32LittleEndian(projected.Frame.Arena.Read(0x20000, 4)));
        Assert.Equal((uint)expected.Depth, BinaryPrimitives.ReadUInt32LittleEndian(projected.DepthOwner.Read(0, 4)));
        Assert.Equal(JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(projected)), JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(frozen)));

        NativeBattleScriptedMeshProjected Run(NativeBattleWaterMeshPrepared input, NativeBattleEffectArena depthOwner) => NativeBattleScriptedMeshPreparation.Project(input, 0x74, new(null, 216, 160, 108), 0, 0, depthOwner, UnitLighting(), Step(input));
        static NativeBattleScriptedMeshSubmission Submit(NativeBattleScriptedMeshProjected input) => NativeBattleScriptedMeshPreparation.Submit(input, 0x74, _ => 0xAEB5B0, _ => 12, pointer => (int)(pointer / 4));
    }

    private static NativeBattleScriptedMeshProjected Project(NativeBattleWaterMeshPrepared prepared, int extent, short dqa = 0, int dqb = 0) => NativeBattleScriptedMeshPreparation.Project(prepared, extent, new(null, 216, 160, 108), dqa, dqb, NativeBattleEffectArena.Clear(), NativeBattleScriptedLightingMemory.Unknown(), Step(prepared));

    [Fact]
    public void Leviathan_normal_triangle_uses_three_materials_and_shared_normal_then_links_mode_in_same_bucket()
    {
        NativeBattleWaterExecutionFrame frame = NativeBattleWaterMeshPacketTests.Frame().WriteTemporaryDword(0x68, Base + 0x10000).WriteTemporaryDword(0x78, Base + 0x10040);
        frame = frame with { Arena = frame.Arena.Write(0x10040, [0, 0x10, 0, 0, 0, 0, 0xEF, 0xBE]) };
        byte[] face = new byte[20];
        for (int corner = 0; corner < 3; corner++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(face.AsSpan(corner * 4), 0x00808080u + (uint)(corner * 0x10));
            BinaryPrimitives.WriteUInt16LittleEndian(face.AsSpan(14 + corner * 2), (ushort)(corner * 8));
        }
        NativeBattleScriptedMeshSubmission result = NativeBattleScriptedMeshPackets.EmitSelected(frame, new(2, 1, face.ToImmutableArray()), 0xB5C720, 0x48, Records(), [11, 13, 65535, 40], 0x5000, UnitLighting(), NativeBattleScriptedColorRegisters.Unknown(), pointer => (int)(pointer / 4), NativeBattleGeometryRegisters.Unknown(), 0.5f);
        Assert.Equal(40, result.Packets.AllocationBytes);
        Assert.Equal(2, result.Packets.Attempts.Length);
        Assert.Equal(28, result.Packets.Attempts[1].ByteOffsetRelative);
        Assert.Equal((byte)6, result.Packets.Attempts[0].Data[3]);
        for (int corner = 0; corner < 3; corner++)
        {
            Assert.Equal(0x32000080u + (uint)(corner * 0x10), BinaryPrimitives.ReadUInt32LittleEndian(result.Packets.Attempts[0].Data.AsSpan().Slice(4 + corner * 8)));
            Assert.Equal((uint)(corner * 10), BinaryPrimitives.ReadUInt32LittleEndian(result.Packets.Attempts[0].Data.AsSpan().Slice(8 + corner * 8)));
        }
        Assert.Equal(0x02000000u, BinaryPrimitives.ReadUInt32LittleEndian(result.Packets.Attempts[1].Data.AsSpan()));
        Assert.Equal(result.Packets.Attempts[0].Primitive!.Bucket, result.Packets.Attempts[1].Primitive!.Bucket);
        Assert.Equal(new[] { 6, 6, 32768, 0 }, result.Packets.Attempts[0].Primitive!.VertexPayload4);
        Assert.Equal(result.Packets.Attempts[0].Primitive!.VertexPayload4, result.Packets.Attempts[1].Primitive!.VertexPayload4);
        Assert.Equal(0x32000000u, result.Frame.ReadTemporaryDword(0x84));
        Assert.Equal(0u, result.Frame.ReadTemporaryDword(0xF0));
        Assert.Equal((ushort)0xBEEF, BinaryPrimitives.ReadUInt16LittleEndian(result.Registers.NormalInput!.Value.AsSpan().Slice(6)));
        Assert.Throws<NotSupportedException>(() => NativeBattleScriptedMeshPackets.EmitSelected(frame, new(2, 1, face.ToImmutableArray()), 0xB27E40, 0x48, Records(), [10, 20, 30, 40], 0x5000, UnitLighting(), NativeBattleScriptedColorRegisters.Unknown(), _ => 0, NativeBattleGeometryRegisters.Unknown()));
    }

    [Theory]
    [InlineData(-1, 0, 8)]
    [InlineData(0, -1, 4)]
    [InlineData(319, 223, 0)]
    [InlineData(320, 0, 2)]
    [InlineData(0, 224, 1)]
    [InlineData(320, 224, 3)]
    public void Alternate_projection_uses_actual_eighth_pixel_320_by224_boundaries_and_retains_depth_scale(short x, short y, ushort expectedClip)
    {
        NativeBattleWaterMeshPrepared prepared = Prepared(1, 0);
        prepared = prepared with { Frame = prepared.Frame with { Arena = prepared.Frame.Arena.Write(0x204C, [2]) } };
        NativeBattleScriptedMeshProjected result = NativeBattleScriptedMeshPreparation.Project(prepared, 0x48, new(null, 216, x, y), 0, 0, NativeBattleEffectArena.Clear(), NativeBattleScriptedLightingMemory.Unknown(), Step(prepared), retainedDepthScaleBits: 0x40000000);
        Assert.Equal(expectedClip, BinaryPrimitives.ReadUInt16LittleEndian(result.Frame.Arena.Read(0x20006, 2)));
        Assert.Equal((ushort)250, BinaryPrimitives.ReadUInt16LittleEndian(result.Frame.Arena.Read(0x20004, 2)));
        Assert.Equal(0x40000000u, result.DepthScaleBits1877DA8);
        Assert.Throws<NotSupportedException>(() => Project(prepared, 0x48));
    }

    [Fact]
    public void Scaled_projection_precedes_alternate_clip_and_reuses_previous_flags_as_next_X_scale()
    {
        NativeBattleWaterMeshPrepared prepared = Prepared(2, 0);
        NativeBattleWaterExecutionFrame frame = prepared.Frame.WriteTemporaryDword(0x40, 4096).WriteTemporaryDword(0x44, 4096).WriteTemporaryDword(0x48, 4096).WriteTemporaryDword(0xC0, 8192);
        byte[] point = new byte[8];
        BinaryPrimitives.WriteInt16LittleEndian(point, 100);
        BinaryPrimitives.WriteInt16LittleEndian(point.AsSpan(2), 50);
        BinaryPrimitives.WriteInt16LittleEndian(point.AsSpan(4), 1000);
        frame = frame with { Arena = frame.Arena.Write(0x10040, point).Write(0x10048, point).Write(0x204C, [2]) };
        NativeBattleScriptedMeshProjected result = Project(prepared with { Frame = frame }, 0x50);
        NativeBattleCameraProjection projection = new(null, 216, 160, 108);
        NativeBattleModuleProjectedVertex first = NativeBattleModuleProjection.Project45FAA0(Identity, new(100, 50, 1000), projection, 0, 0);
        NativeBattleModuleProjectedVertex second = NativeBattleModuleProjection.Project45FAA0(Identity, new(0, 50, 1000), projection, 0, 0);
        Assert.Equal(first.Screen, BinaryPrimitives.ReadUInt32LittleEndian(result.Frame.Arena.Read(0x20000, 4)));
        Assert.Equal(second.Screen, BinaryPrimitives.ReadUInt32LittleEndian(result.Frame.Arena.Read(0x20008, 4)));
        Assert.Equal(4096u, result.Frame.ReadTemporaryDword(0x40));
        Assert.Equal(0x3F000000u, result.DepthScaleBits1877DA8);
        Assert.Equal(1000u, BinaryPrimitives.ReadUInt32LittleEndian(result.DepthOwner.Read(4, 4)));
    }

    private static NativeBattleGeometryRegisterStep Step(NativeBattleWaterMeshPrepared prepared) => new(NativeBattleGeometry.LoadMatrix(NativeBattleGeometryRegisters.Unknown(), prepared.Matrix, true, true, null), NativeBattleScriptedColorRegisters.Unknown());

    private static NativeBattleWaterMeshPrepared Prepared(int vertices, int normals)
    {
        NativeBattleWaterExecutionFrame frame = WaterSchedulerFixture.Create().WriteTemporaryDword(0x40, 0).WriteTemporaryDword(0x44, 0).WriteTemporaryDword(0x48, 0).WriteTemporaryDword(0x4C, 0).WriteTemporaryDword(0x14C, 0x600000);
        frame = WaterSchedulerFixture.CoreDword(frame, Manager + 0x74, Base + 0x20000);
        frame = WaterSchedulerFixture.SlotDword(frame, 0, 0xD8, Base + 0x10000);
        frame = WaterSchedulerFixture.SlotDword(frame, 0, 0xCC, 0x00808080);
        NativeBattleEffectArena arena = frame.Arena.Write(0x10014, BitConverter.GetBytes(0x40u)).Write(0x10018, BitConverter.GetBytes(vertices)).Write(0x1001C, BitConverter.GetBytes((uint)(0x40 + vertices * 8))).Write(0x10020, BitConverter.GetBytes(normals));
        for (int index = 0; index < vertices; index++)
        {
            arena = arena.Write(0x10040 + index * 8, [0, 0, 0, 0, 0xE8, 3, 0, 0]);
        }
        return new(frame with { Arena = arena }, Identity, 216);
    }

    private static byte[] Face(short type, int stride)
    {
        byte[] face = new byte[stride];
        int colors = type is 12 or 19 ? 4 : 1;
        for (int index = 0; index < colors; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(face.AsSpan(index * 4), 0x00808080);
        }
        int corners = type == 8 ? 3 : 4;
        int indices = type == 8 ? 10 : type == 18 ? 12 : type == 19 ? 24 : 20;
        for (int corner = 0; corner < corners; corner++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(face.AsSpan(indices + corner * 2), (ushort)(corner * 8));
        }
        if (type != 12)
        {
            int uv = type == 19 ? 16 : 4;
            BinaryPrimitives.WriteUInt16LittleEndian(face.AsSpan(uv), 0x12FF);
            int metadata = type == 8 ? 16 : type == 18 ? 20 : 32;
            BinaryPrimitives.WriteUInt16LittleEndian(face.AsSpan(metadata), 0xFFF0);
            BinaryPrimitives.WriteUInt16LittleEndian(face.AsSpan(metadata + 2), 0x10);
        }
        return face;
    }

    private static ImmutableArray<byte> Records()
    {
        byte[] records = new byte[32];
        for (int index = 0; index < 4; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(records.AsSpan(index * 8), (uint)(index * 10));
            BinaryPrimitives.WriteUInt32LittleEndian(records.AsSpan(index * 8 + 4), (uint)(index + 1) * 100);
        }
        return records.ToImmutableArray();
    }

    private static NativeBattleScriptedLightingMemory UnitLighting()
    {
        byte[] bytes = new byte[20];
        BinaryPrimitives.WriteInt16LittleEndian(bytes, 4096);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(8), 4096);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(16), 4096);
        NativeBattleScriptedLightingMatrix matrix = new(bytes.ToImmutableArray(), Enumerable.Repeat(true, 20).ToImmutableArray());
        return new(matrix, matrix, new(0, 0, 0));
    }
}
