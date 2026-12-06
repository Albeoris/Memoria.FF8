using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleChoco100ActorPacketTests
{
    private static NativeBattleActionMatrix Identity => NativeBattleCuragaMatrices.Identity8DD770();
    private static NativeBattleCameraProjection Projection => new(null, 128, 0, 0);

    [Theory]
    [InlineData(6)]
    [InlineData(13)]
    public void Actual_geometry_provenance_applies_nonidentity_material_relocation_exactly_once(byte slot)
    {
        byte?[] rows = new byte?[16];
        rows[0] = slot;
        NativeBattleModelTextureBinding binding = new(rows.ToImmutableArray());
        NativeBattleRawMesh authored = Mesh() with
        {
            Polygons = Mesh().Polygons.Select(polygon =>
            {
                byte[] bytes = polygon.Bytes.ToArray();
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(10), (ushort)((224 << 6) | 2));
                return polygon with { Bytes = bytes.ToImmutableArray() };
            }).ToImmutableArray()
        };
        NativeBattleRawMesh relocated = authored with { Polygons = authored.Polygons.Select(polygon => polygon with { Bytes = NativeBattleRawGeometryPackets.Relocate507550(polygon, binding) }).ToImmutableArray() };
        Assert.All(relocated.Polygons, polygon =>
        {
            Assert.Equal((ushort)(((224 + slot) << 6) | 2), BinaryPrimitives.ReadUInt16LittleEndian(polygon.Bytes.AsSpan().Slice(10)));
            Assert.Throws<NotSupportedException>(() => NativeBattleRawGeometryPackets.Relocate507550(polygon, binding));
        });
        NativeBattleChoco100ActorDraw expected = Emit(relocated, NativeBattleEffectArena.Clear());
        NativeBattleChoco100ActorDraw fromAuthored = EmitSelected(new(authored, binding));
        NativeBattleChoco100ActorDraw fromCurrent = EmitSelected(new(relocated, binding, AlreadyRelocated: true));
        Assert.NotEmpty(expected.Packets.Attempts);
        Assert.Equal(NativeBattleTestSnapshots.Json(expected), NativeBattleTestSnapshots.Json(fromAuthored));
        Assert.Equal(NativeBattleTestSnapshots.Json(expected), NativeBattleTestSnapshots.Json(fromCurrent));
        NativeBattleCureActorGeometry cold = JsonSerializer.Deserialize<NativeBattleCureActorGeometry>(JsonSerializer.Serialize(new NativeBattleCureActorGeometry(relocated, binding, AlreadyRelocated: true)))!;
        Assert.Equal(NativeBattleTestSnapshots.Json(expected), NativeBattleTestSnapshots.Json(EmitSelected(cold)));

        static NativeBattleChoco100ActorDraw EmitSelected(NativeBattleCureActorGeometry geometry)
        {
            return NativeBattleChoco100ActorPackets.Emit716DD0(geometry, [Identity], Identity with { Z = 1024 }, Projection, 0xFF102030, new(0, 0, 0, 0, 0), NativeBattleEffectArena.Clear(), 0x20000);
        }
    }

    [Theory]
    [InlineData(1024, 512)]
    [InlineData(3072, -512)]
    public void Wave_uses_32768_division_after_flattening_and_preserves_XY(ushort angle, short expectedZ)
    {
        Assert.Equal(new NativeBattleVector(12, 34, expectedZ), NativeBattleChoco100ActorPackets.DeformVertex(new(12, 34, 1000), new(4096, 4096, 4096, 0, angle)));
    }

    [Fact]
    public void Signed_divisions_truncate_toward_zero_and_angle_wraps_before_lookup()
    {
        Assert.Equal(new NativeBattleVector(1, 2, -3), NativeBattleChoco100ActorPackets.DeformVertex(new(1, 2, -5), new(-7, 2048, 2048, 0, 1024)));
        Assert.Equal(new NativeBattleVector(1, 2, 512), NativeBattleChoco100ActorPackets.DeformVertex(new(1, 2, 0), new(4096, 4096, 0, ushort.MaxValue, 1026)));
    }

    [Fact]
    public void Radius_and_flatten_operands_are_signed_WORDs_before_multiplication()
    {
        Assert.Equal(new NativeBattleVector(1, 2, -512), NativeBattleChoco100ActorPackets.DeformVertex(new(1, 2, 0), new(4096, 0xF000, 0, 0, 1024)));
        Assert.Equal(new NativeBattleVector(1, 2, 2000), NativeBattleChoco100ActorPackets.DeformVertex(new(1, 2, 1000), new(4096, 0, 0xF000, 0, 0)));
    }

    [Fact]
    public void Native_work_records_and_plain_faces_preserve_unknown_padding_and_partial_UV_stores()
    {
        NativeBattleEffectArena arena = NativeBattleEffectArena.Clear().Write(0x20000, Enumerable.Repeat((byte)0xA5, 0xA000).ToArray());
        NativeBattleChoco100ActorDraw result = Emit(Mesh(), arena);
        Assert.Equal(72, result.Packets.AllocationBytes);
        Assert.Equal(new[] { 0, 32 }, result.Packets.Attempts.Select(attempt => attempt.ByteOffsetRelative));
        NativeBattleGfGeometryAttempt triangle = result.Packets.Attempts[0];
        NativeBattleGfGeometryAttempt quad = result.Packets.Attempts[1];
        Assert.Equal(0x26102030u, triangle.Primitive!.Words[1]);
        Assert.Equal(0x2C102030u, quad.Primitive!.Words[1]);
        Assert.Equal(81, triangle.Primitive.Bucket);
        Assert.Equal(81, quad.Primitive.Bucket);
        Assert.Equal(new[] { 1024, 1024, 1024, 0 }, triangle.Primitive.VertexPayload4);
        Assert.Equal(new[] { 1024, 1024, 1024, 1024 }, quad.Primitive.VertexPayload4);
        Assert.All(triangle.WriteMask.Skip(28).Take(2), state => Assert.Equal(NativeBattleGfPacketByteState.Known, state));
        Assert.All(triangle.WriteMask.Skip(30).Take(2), state => Assert.Equal(NativeBattleGfPacketByteState.Untouched, state));
        Assert.All(quad.WriteMask.Skip(30).Take(2), state => Assert.Equal(NativeBattleGfPacketByteState.Untouched, state));
        Assert.All(quad.WriteMask.Skip(38).Take(2), state => Assert.Equal(NativeBattleGfPacketByteState.Untouched, state));
        for (int index = 0; index < 4; index++)
        {
            int offset = 0x20000 + index * 16;
            Assert.Throws<NotSupportedException>(() => result.Arena.Read(offset + 6, 2));
            Assert.Equal(1024u, BinaryPrimitives.ReadUInt32LittleEndian(result.Arena.Read(offset + 12, 4)));
        }
        Assert.Equal((byte)0xA5, result.Arena.Read(0x20040, 1)[0]);
        NativeBattleEffectArena restored = NativeBattleTestSnapshots.RestoreJson<NativeBattleEffectArena>(NativeBattleTestSnapshots.Json(result.Arena))!;
        Assert.Equal(NativeBattleTestSnapshots.Json(Emit(Mesh(), result.Arena)), NativeBattleTestSnapshots.Json(Emit(Mesh(), restored)));
    }

    [Fact]
    public void Deformed_actor_does_not_apply_near_flags_or_the_normal_screen_rectangle()
    {
        NativeBattleRawMesh mesh = Mesh() with { Polygons = [Face(false)] };
        NativeBattleChoco100ActorDraw result = NativeBattleChoco100ActorPackets.Emit716DD0(mesh, [Identity], Identity with { X = 500, Z = -1 }, Projection, 0x123456, new(0, 0, 0, 0, 0), NativeBattleEffectArena.Clear(), 0x20000);
        NativeBattleGeometryPrimitive primitive = Assert.Single(result.Packets.Attempts).Primitive!;
        Assert.Equal(17, primitive.Bucket);
        Assert.Equal(new[] { 0, 0, 0, 0 }, primitive.VertexPayload4);
        Assert.True(unchecked((short)primitive.Words[2]) > 2560);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nonpositive_NCLIP_emits_no_prefix_but_still_updates_vertex_work(bool reverse)
    {
        NativeBattleRawMesh mesh = Mesh() with { Polygons = [Face(false)] };
        if (reverse)
        {
            byte[] bytes = mesh.Polygons[0].Bytes.ToArray();
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), 2);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 1);
            mesh = mesh with { Polygons = [new(false, bytes.ToImmutableArray())] };
        }
        else
        {
            mesh = mesh with { Vertices = mesh.Vertices.SetItem(2, new(new(128, 0, 0), 0)) };
        }
        NativeBattleChoco100ActorDraw result = Emit(mesh, NativeBattleEffectArena.Clear());
        Assert.Empty(result.Packets.Attempts);
        Assert.Equal(0, result.Packets.AllocationBytes);
        Assert.Equal(1024u, BinaryPrimitives.ReadUInt32LittleEndian(result.Arena.Read(0x2000C, 4)));
    }

    [Fact]
    public void Each_mesh_reuses_the_same_work_base_and_keeps_larger_previous_mesh_suffix()
    {
        NativeBattleChoco100ActorDraw first = Emit(Mesh(), NativeBattleEffectArena.Clear());
        NativeBattleRawMesh small = new([new(new(123, 4, 5), 0)], []);
        NativeBattleChoco100ActorDraw second = Emit(small, first.Arena);
        Assert.Equal((short)123, BinaryPrimitives.ReadInt16LittleEndian(second.Arena.Read(0x20000, 2)));
        Assert.Equal((short)64, BinaryPrimitives.ReadInt16LittleEndian(second.Arena.Read(0x20010, 2)));
        Assert.Throws<NotSupportedException>(() => second.Arena.Read(0x20016, 2));
        NativeBattleActionMatrix saturating = Identity with { X = 40000 };
        NativeBattleChoco100ActorDraw clamped = NativeBattleChoco100ActorPackets.Emit716DD0(small, [saturating], Identity with { Z = 1024 }, Projection, 0, new(0, 0, 0, 0, 0), second.Arena, 0x20000);
        Assert.Equal(short.MaxValue, BinaryPrimitives.ReadInt16LittleEndian(clamped.Arena.Read(0x20000, 2)));
    }

    [Fact]
    public void Actual_work_extent_is_bounded_without_allocating_an_alternate_vertex_bank()
    {
        NativeBattleRawMesh oversized = new(Enumerable.Repeat(new NativeBattleRawVertex(new(0, 0, 0), 0), 0xA000 / 16 + 1).ToImmutableArray(), []);
        Assert.Throws<NotSupportedException>(() => Emit(oversized, NativeBattleEffectArena.Clear()));
        Assert.Throws<NotSupportedException>(() => NativeBattleChoco100ActorPackets.Emit716DD0(Mesh(), [Identity], Identity, Projection, 0, new(0, 0, 0, 0, 0), NativeBattleEffectArena.Clear(), NativeBattleEffectArena.Length - 0xA000 + 1));
    }

    [Fact]
    public void Remastered_projection_keeps_final_vertex_and_native_packets_after_legacy_work_restore()
    {
        const int VertexCount = 2960;
        int offset = NativeBattleChoco100Controller.ActorWorkOffset;
        uint address = NativeBattleEffectNodeMemory.ArenaAddress + (uint)offset;
        uint model = NativeBattleChoco100LoadedModelResources.RemasteredAddress;
        NativeBattleOriginalEffectState effect = Effect(0);
        NativeBattleChoco100SecondarySettings settings = NativeBattleChoco100SecondarySettings.FromColdProcess().Initialize717450(address);
        NativeBattleChoco100SecondarySettings restored = NativeBattleTestSnapshots.RestoreJson<NativeBattleChoco100SecondarySettings>(NativeBattleTestSnapshots.Json(settings));
        int end = offset + 0xA000;
        NativeBattleEffectArena arena = NativeBattleEffectArena.Clear().Write(end, [0x12, 0x34]).Write(NativeBattleChoco100LoadedModelResources.RemasteredOffset, [0x56, 0x78]);
        (int restoredOffset, bool wideProjection) = NativeBattleChoco100Controller.ActorWork(effect, arena, model, address, restored.WorkAddress());
        Assert.Equal(offset, restoredOffset);
        Assert.True(wideProjection);

        NativeBattleRawMesh small = Mesh();
        int prefix = VertexCount - small.Vertices.Length;
        ImmutableArray<NativeBattleRawVertex> vertices = Enumerable.Repeat(small.Vertices[0], prefix).Concat(small.Vertices).ToImmutableArray().SetItem(0xA000 / 16 - 1, new(new(123, 0, 0), 0));
        NativeBattleRawMesh large = new(vertices, small.Polygons.Select(polygon => MoveIndices(polygon, prefix)).ToImmutableArray());
        var geometry = new NativeBattleCureActorGeometry(large, new(new byte?[16].ToImmutableArray()), AlreadyRelocated: true);
        NativeBattleChoco100ActorDraw drawn = NativeBattleChoco100ActorPackets.Emit716DD0(geometry, [Identity], Identity with { Z = 1024 }, Projection, 0xFF102030, new(0, 0, 0, 0, 0), arena, restoredOffset, wideProjection, null);
        Assert.Equal(NativeBattleTestSnapshots.Json(Emit(small, NativeBattleEffectArena.Clear()).Packets), NativeBattleTestSnapshots.Json(drawn.Packets));
        Assert.Equal((short)123, BinaryPrimitives.ReadInt16LittleEndian(drawn.Arena.Read(end - 16, 2)));
        Assert.Throws<NotSupportedException>(() => drawn.Arena.Read(end - 10, 2));
        Assert.Equal(new byte[] { 0x12, 0x34 }, drawn.Arena.Read(end, 2));
        Assert.Equal(new byte[] { 0x56, 0x78 }, drawn.Arena.Read(NativeBattleChoco100LoadedModelResources.RemasteredOffset, 2));

        static NativeBattleRawPolygon MoveIndices(NativeBattleRawPolygon polygon, int prefix)
        {
            byte[] data = polygon.Bytes.ToArray();
            for (int corner = 0; corner < (polygon.Quad ? 4 : 3); corner++)
            {
                Span<byte> word = data.AsSpan(corner * 2, 2);
                ushort source = BinaryPrimitives.ReadUInt16LittleEndian(word);
                BinaryPrimitives.WriteUInt16LittleEndian(word, checked((ushort)((source & 0xF000) | ((source & 0xFFF) + prefix))));
            }
            return polygon with { Bytes = data.ToImmutableArray() };
        }
    }

    [Fact]
    public void Work_ranges_reject_other_pointers_and_never_admit_the_model_bank()
    {
        int offset = NativeBattleChoco100Controller.ActorWorkOffset;
        uint address = NativeBattleEffectNodeMemory.ArenaAddress + (uint)offset;
        uint classic = NativeBattleChoco100LoadedModelResources.ClassicAddress;
        uint remastered = NativeBattleChoco100LoadedModelResources.RemasteredAddress;
        NativeBattleEffectArena arena = NativeBattleEffectArena.Clear();
        NativeBattleOriginalEffectState effect = Effect(0);
        Assert.Equal((offset, false), NativeBattleChoco100Controller.ActorWork(effect, arena, classic, address, address));
        Assert.Throws<InvalidDataException>(() => NativeBattleChoco100Controller.ActorWork(effect, arena, remastered, address, address + 16));
        Assert.Throws<InvalidDataException>(() => NativeBattleChoco100Controller.ActorWork(effect, arena, remastered, address + 16, address + 16));
        Assert.Throws<InvalidDataException>(() => NativeBattleChoco100Controller.ActorWork(effect, NativeBattleEffectArena.CreateUnknown(offset + 0x9FFF), classic, address, address));
        int collidingOffset = NativeBattleChoco100LoadedModelResources.RemasteredOffset - 0x9FFF;
        uint collidingAddress = NativeBattleEffectNodeMemory.ArenaAddress + (uint)collidingOffset;
        Assert.Throws<InvalidDataException>(() => NativeBattleChoco100Controller.ActorWork(Effect(collidingOffset - offset), arena, remastered, collidingAddress, collidingAddress));
    }

    [Fact]
    public void Captured_deformed_corners_preserve_native_work_masks_UVs_and_depths()
    {
        NativeBattleActionMatrix camera = Identity with { Z = 1024 };
        NativeBattleCameraProjection projection = Projection with { View = Identity };
        NativeBattleChoco100Wave wave = new(512, 2048, 1024, 32, 1024);
        NativeBattleChoco100ActorDraw plain = NativeBattleChoco100ActorPackets.Emit716DD0(Mesh(), [Identity], camera, projection, 0xFF102030, wave, NativeBattleEffectArena.Clear(), 0x20000);
        string nativeArena = NativeBattleTestSnapshots.Json(plain.Arena);
        NativeBattleChoco100ActorDraw captured = NativeBattleChoco100ActorPackets.Emit716DD0(Mesh(), [Identity], camera, projection, 0xFF102030, wave, NativeBattleEffectArena.Clear(), 0x20000, pilotIdentity: new(100, 17, 2, 3, 4) { ResourceGeneration = 91 });
        Assert.Equal(nativeArena, NativeBattleTestSnapshots.Json(captured.Arena));
        Assert.Equal(plain.Packets.AllocationBytes, captured.Packets.AllocationBytes);
        Assert.Equal(plain.Packets.Attempts.Length, captured.Packets.Attempts.Length);
        Assert.NotEmpty(captured.Packets.Attempts);
        for (int index = 0; index < plain.Packets.Attempts.Length; index++)
        {
            NativeBattleGfGeometryAttempt before = plain.Packets.Attempts[index];
            NativeBattleGfGeometryAttempt after = captured.Packets.Attempts[index];
            NativeBattleGeometryPrimitive primitive = after.Primitive!;
            NativeBattlePilotVisualGeometry visual = Assert.IsType<NativeBattlePilotVisualGeometry>(primitive.PilotGeometry);
            Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(after with { Primitive = primitive with { PilotGeometry = null } }));
            Assert.True(visual.UseSourceDepths);
            Assert.Equal(91, visual.Identity.ResourceGeneration);
            NativeBattleVector expected = NativeBattleChoco100ActorPackets.DeformVertex(Mesh().Vertices[0].Position, wave);
            Assert.Equal(new NativeBattleVector(expected.X, expected.Y, (short)(expected.Z + 1024)), new NativeBattleVector((short)visual.A.X, (short)visual.A.Y, (short)visual.A.Z));
            Assert.Equal(primitive.VertexPayload4[0], visual.SourceDepths!.Value.X);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Hosted_body_attaches_material_once_without_changing_captured_packets(bool sceneCaptured)
    {
        NativeBattleModelTextureOwner material = new("enemy-6");
        NativeBattleCureActorGeometry geometry = new(Mesh(), new(new byte?[16].ToImmutableArray()), AlreadyRelocated: true) { MaterialOwner = material };
        NativeBattleActionMatrix camera = Identity with { Z = 1024 };
        NativeBattleCameraProjection projection = Projection with { View = Identity };
        NativeBattleChoco100Wave wave = new(512, 2048, 1024, 32, 1024);
        NativeBattlePilotVisualIdentity identity = new(100, 17, 2, 3, 4);
        using IDisposable? capture = sceneCaptured ? NativeBattleSceneCapture.Begin(NativeBattleSceneCaptureKind.Image) : null;
        NativeBattleChoco100ActorDraw unbound = NativeBattleChoco100ActorPackets.Emit716DD0(geometry, [Identity], camera, projection, 0xFF102030, wave, NativeBattleEffectArena.Clear(), 0x20000, identity);
        NativeBattleChoco100ActorDraw hosted = NativeBattleChoco100ActorPackets.Emit716DD0(geometry, [Identity], camera, projection, 0xFF102030, wave, NativeBattleEffectArena.Clear(), 0x20000, false, identity);

        Assert.Equal(2, hosted.Packets.Attempts.Length);
        Assert.Equal(unbound.Packets.AllocationBytes, hosted.Packets.AllocationBytes);
        Assert.Equal(NativeBattleTestSnapshots.Json(unbound.Arena), NativeBattleTestSnapshots.Json(hosted.Arena));
        for (int index = 0; index < hosted.Packets.Attempts.Length; index++)
        {
            NativeBattleGfGeometryAttempt expected = unbound.Packets.Attempts[index];
            NativeBattleGfGeometryAttempt actual = hosted.Packets.Attempts[index];
            Assert.Equal(expected.ByteOffsetRelative, actual.ByteOffsetRelative);
            Assert.Equal(expected.Data.AsSpan(), actual.Data.AsSpan());
            Assert.Equal(expected.WriteMask.AsEnumerable(), actual.WriteMask.AsEnumerable());
            NativeBattleGeometryPrimitive packet = Assert.IsType<NativeBattleGeometryPrimitive>(actual.Primitive);
            Assert.Same(sceneCaptured ? null : material, packet.ModelTextureOwner);
            Assert.Same(NativeBattleSceneCapture.Current, packet.SceneCapture);
            Assert.Equal(expected.Primitive!.PilotGeometry, packet.PilotGeometry);
            Assert.Equal(expected.Primitive.Words.AsSpan(), packet.Words.AsSpan());
            Assert.Equal(expected.Primitive.VertexPayload4.AsSpan(), packet.VertexPayload4.AsSpan());
        }
    }

    private static NativeBattleOriginalEffectState Effect(int baseOffset) => new(100, 99, new(100, 0x70D390, 0x70D370), null, null) { ResourcePointers = [new(0x255EAC8, baseOffset)] };
    private static NativeBattleChoco100ActorDraw Emit(NativeBattleRawMesh mesh, NativeBattleEffectArena arena) => NativeBattleChoco100ActorPackets.Emit716DD0(mesh, [Identity], Identity with { Z = 1024 }, Projection, 0xFF102030, new(0, 0, 0, 0, 0), arena, 0x20000);
    private static NativeBattleRawMesh Mesh() => new([new(new(0, 0, 0), 0), new(new(64, 0, 0), 0), new(new(0, 64, 0), 0), new(new(64, 64, 0), 0)], [Face(true), Face(false)]);
    private static NativeBattleRawPolygon Face(bool quad)
    {
        byte[] bytes = new byte[quad ? 20 : 16];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, 0x8000);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), quad ? (ushort)3 : (ushort)0x0908);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 0x12340201);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), quad ? 0x00560605u : 0x02560605u);
        if (quad)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(16), 0x0908);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(18), 0x0B0A);
        }
        return new(quad, bytes.ToImmutableArray());
    }
}
