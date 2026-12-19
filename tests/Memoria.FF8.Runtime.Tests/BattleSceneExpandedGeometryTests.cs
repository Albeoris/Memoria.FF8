using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed class BattleSceneExpandedGeometryTests
{
    private static readonly NativeBattleActionMatrix Identity = new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], 0, 0, 0, 4096);
    private static readonly NativeBattleCameraProjection Projection = new(null, 1000, 160, 108);
    private static readonly NativeBattleGeometryViewport ExpandedViewport = new(short.MinValue / 8, short.MinValue / 8, ushort.MaxValue / 8, ushort.MaxValue / 8);

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void Independent_pose_and_translation_cycles_reuse_exact_packets_and_scratch_after_warmup()
    {
        NativeBattleBodyPacketCycles cycles = new(NativeBattleSlots.Count, 2L << 30);
        BattlePartyActorModel actor = new(new("party-0"));
        NativeBattleCameraProjection camera = Projection with { View = Identity };
        NativeBattleBodyPacketCycles.BodySource body = new([Mesh(0, 0)], [], null, null, -1, 0x808080, 1, new(0, 0x502D40, 0, 0, 0), null, "party-0");
        const int period = 12;
        NativeBattleSequenceState[] clock = new NativeBattleSequenceState[period];
        ImmutableArray<NativeBattleActionMatrix>[] matrices = new ImmutableArray<NativeBattleActionMatrix>[period];
        NativeBattleModelPrimitiveBatch[] packets = new NativeBattleModelPrimitiveBatch[period];
        NativeBattleProjectedVertex[] scratch = new NativeBattleProjectedVertex[period];
        NativeBattleProjectedVertex current = default;
        NativeBattleProjectedScratchWriter publish = vertices => current = vertices[0];
        for (int tick = 0; tick < period; tick++)
        {
            clock[tick] = new() { Pose = 0, PoseFrame114 = (byte)(1 + tick % 3), PoseLimit115 = 3 };
            NativeBattleActionMatrix root = Identity with { X = tick % 3 * 8, Y = tick % 4 * 8 };
            matrices[tick] = [root, root with { X = root.X + 31 }];
        }
        BattlePresentationProcess.PrepareNativeBodyPackets(cycles, actor, clock[0], body, matrices[0], camera, 1, publish);
        for (int tick = 0; tick < period; tick++)
        {
            packets[tick] = BattlePresentationProcess.PrepareNativeBodyPackets(cycles, actor, clock[tick], body, matrices[tick], camera, 2 + tick, publish);
            Assert.Equal(1, packets[tick].Count);
            scratch[tick] = current;
            matrices[tick] = [matrices[tick][0] with { }, matrices[tick][1] with { }];
        }
        Assert.Equal(period, scratch.Distinct().Count());
        bool matches = true;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int tick = period; tick < 8 * period; tick++)
        {
            int index = tick % period;
            NativeBattleModelPrimitiveBatch next = BattlePresentationProcess.PrepareNativeBodyPackets(cycles, actor, clock[index], body, matrices[index], camera, 2 + tick, publish);
            matches &= ReferenceEquals(next, packets[index]) && current == scratch[index];
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.True(matches);
        Assert.Equal(0, allocated);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void Revisited_body_surfaces_and_weapon_replay_their_own_packets_and_projection_without_allocating()
    {
        NativeBattleBodyPacketCycles cycles = new();
        BattlePartyActorModel actor = new(new("party-0"));
        NativeBattleSequenceState sequence = new() { Pose = 1, PoseFrame114 = 1, PoseLimit115 = 2, LinkedPose = new(2, 1, 3, 0) };
        NativeBattleCameraProjection camera = Projection with { View = Identity };
        ImmutableArray<NativeBattleActionMatrix> matrices = [Identity];
        NativeBattleBodyPacketCycles.BodySource body = new([Mesh(0, 0)], [], null, null, -1, 0x808080, 1, new(0, 0x502D40, 0, 0, 0), null, "party-0");
        NativeBattleBodyPacketCycles.BodySource[] sources =
        [
            body,
            body with { Slot = new(NativeBattleBodyPacketCycles.DrawKind.ActorSurface, 2), Geometry = [Mesh(20, 0)] },
            body with { Slot = new(NativeBattleBodyPacketCycles.DrawKind.LinkedWeapon), Geometry = [Mesh(40, 0)] },
            body with { Slot = new(NativeBattleBodyPacketCycles.DrawKind.SharedMesh, 1), WeaponObject = 1, Geometry = [Mesh(0, 0), Mesh(-60, 0)], Linked = [Mesh(60, 0)], Mask = 3 }
        ];
        NativeBattleModelPrimitiveBatch[] retained = new NativeBattleModelPrimitiveBatch[sources.Length];
        NativeBattleProjectedVertex[] firstVertices = new NativeBattleProjectedVertex[sources.Length];
        int publications = 0;
        NativeBattleProjectedVertex current = default;
        NativeBattleProjectedScratchWriter publish = vertices =>
        {
            current = vertices[0];
            publications++;
        };
        for (int index = 0; index < sources.Length; index++)
        {
            NativeBattleModelPrimitiveBatch cold = BattlePresentationProcess.PrepareNativeBodyPackets(cycles, actor, sequence, sources[index], matrices, camera, 1, publish);
            Assert.Equal(1, cold.Count);
            firstVertices[index] = current;
            retained[index] = BattlePresentationProcess.PrepareNativeBodyPackets(cycles, actor, sequence, sources[index], matrices, camera, 2, publish);
            Assert.True(cold[0].Words.AsSpan().SequenceEqual(retained[index][0].Words.AsSpan()));
            Assert.Same(retained[index], BattlePresentationProcess.PrepareNativeBodyPackets(cycles, actor, sequence, sources[index], matrices, camera, 3, publish));
        }
        Assert.Equal(sources.Length, firstVertices.Distinct().Count());
        bool matches = true;
        publications = 0;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int callback = 4; callback < 68; callback++)
        {
            for (int index = 0; index < sources.Length; index++)
            {
                NativeBattleModelPrimitiveBatch next = BattlePresentationProcess.PrepareNativeBodyPackets(cycles, actor, sequence, sources[index], matrices, camera, callback, publish);
                matches &= ReferenceEquals(retained[index], next) && current == firstVertices[index];
            }
            cycles.RetireUndrawnActors(callback);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.True(matches);
        Assert.Equal(64 * sources.Length, publications);
        Assert.Equal(0, allocated);

        NativeBattleSequenceState advanced = sequence with { LinkedPose = new(2, 2, 3, 0) };
        Assert.Same(retained[0], BattlePresentationProcess.PrepareNativeBodyPackets(cycles, actor, advanced, sources[0], matrices, camera, 68, publish));
        Assert.NotSame(retained[2], BattlePresentationProcess.PrepareNativeBodyPackets(cycles, actor, advanced, sources[2], [Identity with { X = 8 }], camera, 68, publish));
        Assert.Same(retained[2], BattlePresentationProcess.PrepareNativeBodyPackets(cycles, actor, sequence, sources[2], matrices, camera, 69, publish));
        Assert.Equal(firstVertices[2], current);
    }

    [Theory]
    [InlineData(-200, 0)]
    [InlineData(200, 0)]
    [InlineData(0, -160)]
    [InlineData(0, 160)]
    public void Expanded_scene_submits_each_native_offscreen_edge_without_mutating_native_scratch_or_geometry(int x, int y)
    {
        NativeBattleRawMesh mesh = Mesh(x, y);
        NativeBattleRawVertex[] originalVertices = mesh.Vertices.ToArray();
        byte[] originalPolygon = mesh.Polygons[0].Bytes.ToArray();
        NativeBattleProjectedVertex[]? nativeScratch = null;
        NativeBattleProjectedVertex[]? expandedScratch = null;
        Assert.Empty(Emit(mesh, publish: vertices => nativeScratch = vertices.ToArray()));
        NativeBattleGeometryPrimitive primitive = Assert.Single(Emit(mesh, ExpandedViewport, vertices => expandedScratch = vertices.ToArray()));
        Assert.Equal(nativeScratch, expandedScratch);
        Assert.All(expandedScratch!, vertex => Assert.NotEqual(0u, vertex.DepthAndClip & 0x3F00000));
        Assert.Equal(expandedScratch![0].Screen, primitive.Words[2]);
        Assert.Equal(expandedScratch[1].Screen, primitive.Words[4]);
        Assert.Equal(expandedScratch[2].Screen, primitive.Words[6]);
        Assert.Equal(originalVertices, mesh.Vertices.ToArray());
        Assert.Equal(originalPolygon, mesh.Polygons[0].Bytes.ToArray());
        Assert.Empty(Emit(mesh));
    }

    [Fact]
    public void Expanded_scene_preserves_native_near_and_backface_rejection()
    {
        Assert.Empty(Emit(Mesh(200, 0, depth: 400), ExpandedViewport));
        Assert.Empty(Emit(Mesh(200, 0, reverse: true), ExpandedViewport));
        Assert.Single(Emit(Mesh(200, 0), ExpandedViewport));
    }

    [Fact]
    public void Expanded_scratch_reclips_full_coordinates_and_preserves_native_near_depth()
    {
        NativeBattleRawMesh mesh = new([
            new(new(-160, -108, 1000), 0),
            new(new(160, 108, 1000), 0),
            new(new(-161, -109, 1000), 0),
            new(new(161, 109, 1000), 0),
            new(new(8192, 0, 1000), 0),
            new(new(30, -50, 499), 0),
            new(new(0, 0, -1), 0)
        ], []);
        NativeBattleProjectedVertex[]? scratch = null;
        Assert.Empty(Emit(mesh, ExpandedViewport, vertices => scratch = vertices.ToArray()));
        Assert.NotNull(scratch);
        Assert.Equal(mesh.Vertices.Select(vertex => NativeBattleGeometryProjection.Project50F900(Identity, vertex.Position, Projection, new(0, 0, 320, 216))), scratch);
        Assert.Equal(0x10003E8u, scratch[4].DepthAndClip);
        Assert.Equal(0x0002FFFFu, scratch[6].DepthAndClip);
    }

    [Fact]
    public void Expanded_scene_retains_representable_coordinate_bounds()
    {
        Assert.Empty(Emit(Mesh(5000, 0), ExpandedViewport));
        Assert.Empty(Emit(Mesh(-5000, 0), ExpandedViewport));
        Assert.Empty(Emit(Mesh(0, 5000), ExpandedViewport));
        Assert.Empty(Emit(Mesh(0, -5000), ExpandedViewport));
    }

    [Fact]
    public void Expanded_scene_preserves_existing_visible_packet_words_depth_and_bucket()
    {
        NativeBattleRawMesh mesh = Mesh(0, 0);
        NativeBattleGeometryPrimitive native = Assert.Single(Emit(mesh));
        NativeBattleGeometryPrimitive expanded = Assert.Single(Emit(mesh, ExpandedViewport));
        Assert.Equal(native.Words, expanded.Words);
        Assert.Equal(native.VertexPayload4, expanded.VertexPayload4);
        Assert.Equal(native.Bucket, expanded.Bucket);
    }

    [Fact]
    public void Expanded_scene_uses_full_coordinates_when_winding_exceeds_signed_DWORD_area()
    {
        NativeBattleRawMesh mesh = Triangle(new(-3900, 0, 1000), new(3900, -3900, 1000), new(0, 3900, 1000));
        NativeBattleGeometryPrimitive primitive = Assert.Single(Emit(mesh, ExpandedViewport));
        Assert.Equal(new BattleSceneScreenPoint(-29920, 864), primitive.ProjectedCoordinates!.Value[0]);
        Assert.Empty(Emit(Triangle(mesh.Vertices[0].Position, mesh.Vertices[2].Position, mesh.Vertices[1].Position), ExpandedViewport));
        Assert.False(NativeBattleGeometryPackets.Accept510680(primitive.Words[2], primitive.Words[4], primitive.Words[6]));
    }

    [Fact]
    public void Expanded_scene_keeps_unwrapped_coordinates_without_accepting_the_wrapped_reverse_face()
    {
        NativeBattleRawMesh mesh = Triangle(new(3000, -10, 1000), new(5000, -10, 1000), new(3000, 10, 1000));
        NativeBattleGeometryPrimitive primitive = Assert.Single(Emit(mesh, ExpandedViewport));
        Assert.Equal(41280, primitive.ProjectedCoordinates!.Value[1].X);
        Assert.Equal(-24256, unchecked((short)primitive.Words[4]));
        Assert.Empty(Emit(Triangle(mesh.Vertices[0].Position, mesh.Vertices[2].Position, mesh.Vertices[1].Position), ExpandedViewport));
    }

    [Fact]
    public void ExpandedMultiMeshProjectionPreservesExactPacketOrderDepthCoordinatesAndNativeScratchClipping()
    {
        using IDisposable scope = BattleSceneVisibleArea.Begin(new(-32768, -32768, 32760, 32760));
        NativeBattleRawMesh first = Mesh(0, 0);
        NativeBattleRawMesh rejected = Mesh(0, 0, reverse: true);
        NativeBattleRawMesh second = Mesh(200, 0);
        second = second with { Vertices = second.Vertices.Select(vertex => vertex with { Bone = 1 }).ToImmutableArray() };
        NativeBattleActionMatrix translated = Identity with { X = 50 };
        List<NativeBattleProjectedVertex[]> scratch = [];
        ImmutableArray<NativeBattleGeometryPrimitive> packets = NativeBattleRawGeometryPackets.Emit5099D0([first, rejected, second], [Identity, translated], Projection, 0x808080, 7, null, 17, 4, null, publishProjectedScratch: vertices => scratch.Add(vertices.ToArray()), viewport: ExpandedViewport);

        Assert.Equal(2, packets.Length);
        Assert.Equal(new uint[] { 0x07000000, 0x24808080, 0x031004B0, 0, 0x03100550, 0, 0x03B00500, 0 }, packets[0].Words.ToArray());
        Assert.Equal(new uint[] { 0x07000000, 0x24808080, 0x03100C80, 0, 0x03100D20, 0, 0x03B00CD0, 0 }, packets[1].Words.ToArray());
        Assert.Equal(new[] { new BattleSceneScreenPoint(1200, 784), new BattleSceneScreenPoint(1360, 784), new BattleSceneScreenPoint(1280, 944) }, packets[0].ProjectedCoordinates!.Value.ToArray());
        Assert.Equal(new[] { new BattleSceneScreenPoint(3200, 784), new BattleSceneScreenPoint(3360, 784), new BattleSceneScreenPoint(3280, 944) }, packets[1].ProjectedCoordinates!.Value.ToArray());
        Assert.All(packets, packet =>
        {
            Assert.Equal(79, packet.Bucket);
            Assert.Equal(new[] { 1000, 1000, 1000, 0 }, packet.VertexPayload4.ToArray());
        });
        Assert.Equal(3, scratch.Count);
        Assert.All(scratch[0], vertex => Assert.Equal(0u, vertex.DepthAndClip & 0x3F00000));
        Assert.All(scratch[2], vertex => Assert.NotEqual(0u, vertex.DepthAndClip & 0x3F00000));
        Assert.Equal(packets[1].Words[2], scratch[2][0].Screen);
        Assert.Equal((ushort)1, second.Vertices[0].Bone);
        Assert.Equal((short)190, second.Vertices[0].Position.X);
    }

    [Fact]
    public void Retained_model_packets_and_pilot_corners_own_values_after_projection_workspace_reuse()
    {
        using IDisposable scope = BattleSceneVisibleArea.Begin(new(-32768, -32768, 32760, 32760));
        NativeBattleRawMesh one = Mesh(0, 0);
        NativeBattleRawMesh two = Mesh(200, 0);
        two = two with { Vertices = two.Vertices.AddRange(Enumerable.Repeat(two.Vertices[0], 128)) };
        NativeBattleModelPrimitiveBatch retained = EmitModels(one, two);
        Assert.Equal(2, retained.Count);
        uint[][] words = [retained[0].Words.AsSpan().ToArray(), retained[1].Words.AsSpan().ToArray()];
        BattleSceneScreenPoint[][] coordinates = [retained[0].ProjectedCoordinates!.Value.AsSpan().ToArray(), retained[1].ProjectedCoordinates!.Value.AsSpan().ToArray()];
        NativeBattlePilotVisualGeometry first = Assert.IsType<NativeBattlePilotVisualGeometry>(retained[0].PilotGeometry);
        NativeBattlePilotVisualGeometry second = Assert.IsType<NativeBattlePilotVisualGeometry>(retained[1].PilotGeometry);
        Assert.NotEqual(first.A, second.A);

        _ = EmitModels(two, one);
        _ = EmitModels(Mesh(100, 10), two);
        Assert.Equal(words[0], retained[0].Words.AsSpan().ToArray());
        Assert.Equal(words[1], retained[1].Words.AsSpan().ToArray());
        Assert.Equal(coordinates[0], retained[0].ProjectedCoordinates!.Value.AsSpan().ToArray());
        Assert.Equal(coordinates[1], retained[1].ProjectedCoordinates!.Value.AsSpan().ToArray());
        Assert.Equal(first, retained[0].PilotGeometry);
        Assert.Equal(second, retained[1].PilotGeometry);

        static NativeBattleModelPrimitiveBatch EmitModels(NativeBattleRawMesh first, NativeBattleRawMesh second)
        {
            return NativeBattleRawGeometryPackets.EmitModel5099D0([first, second], [Identity], Projection with { View = Identity }, 0x808080, 3, null, 17, 4, null, viewport: ExpandedViewport, pilotIdentity: new(0, 0x502D40, 0, 0, 0));
        }
    }

    [Fact]
    public void Expanded_scene_preserves_native_rejection_when_all_corners_cross_opposite_axis_edges()
    {
        Assert.Empty(Emit(Triangle(new(-5000, -10, 1000), new(5000, -10, 1000), new(-5000, 10, 1000)), ExpandedViewport));
        Assert.Empty(Emit(Triangle(new(-10, -5000, 1000), new(10, -5000, 1000), new(-10, 5000, 1000)), ExpandedViewport));
    }

    [Theory]
    [InlineData(0, 0, 2560, 1728, false)]
    [InlineData(-640, 0, 3200, 1728, false)]
    [InlineData(-640, -4000, 3200, 4000, true)]
    public void Scene_axis_rejection_uses_the_actual_visible_bounds_for_a_vertical_quad(int left, int top, int right, int bottom, bool accepted)
    {
        // A narrow vertical face with all four corners beyond the native Y bounds.
        BattleSceneScreenPoint[] coordinates = [new(168, 2511), new(160, 2631), new(181, -2488), new(174, -2738)];
        NativeBattleProjectedVertex[] vertices = coordinates.Select((point, index) => new NativeBattleProjectedVertex(unchecked((ushort)point.X) | unchecked((uint)point.Y << 16), (uint)new[] { 2090, 1944, 2114, 1969 }[index])).ToArray();
        byte[] polygon = new byte[20];
        BinaryPrimitives.WriteUInt16LittleEndian(polygon, 0x8000);
        BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(6), 3);
        using IDisposable scope = BattleSceneVisibleArea.Begin(new(left, top, right, bottom));
        NativeBattleGeometryPrimitive? primitive = NativeBattleGeometryPackets.EmitRaw50FDF0(polygon, vertices, true, 0x808080, 17, 4, projectedCoordinates: coordinates);
        Assert.Equal(accepted, primitive is not null);
    }

    private static NativeBattleRawMesh Triangle(NativeBattleVector a, NativeBattleVector b, NativeBattleVector c)
    {
        byte[] polygon = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(polygon, 0x8000);
        BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(4), 2);
        return new([new(a, 0), new(b, 0), new(c, 0)], [new(false, polygon.ToImmutableArray())]);
    }

    private static ImmutableArray<NativeBattleGeometryPrimitive> Emit(NativeBattleRawMesh mesh, NativeBattleGeometryViewport? viewport = null, NativeBattleProjectedScratchWriter? publish = null)
    {
        using IDisposable? scope = viewport is null ? null : BattleSceneVisibleArea.Begin(new(-32768, -32768, 32760, 32760));
        return NativeBattleRawGeometryPackets.Emit5099D0([mesh], [Identity], Projection, 0x808080, 1, null, 17, 4, null, publishProjectedScratch: publish, viewport: viewport);
    }

    private static NativeBattleRawMesh Mesh(int x, int y, short depth = 1000, bool reverse = false)
    {
        byte[] polygon = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(polygon, 0x8000);
        BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(2), reverse ? (ushort)2 : (ushort)1);
        BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(4), reverse ? (ushort)1 : (ushort)2);
        return new([new(new((short)(x - 10), (short)(y - 10), depth), 0), new(new((short)(x + 10), (short)(y - 10), depth), 0), new(new((short)x, (short)(y + 10), depth), 0)], [new(false, polygon.ToImmutableArray())]);
    }
}
