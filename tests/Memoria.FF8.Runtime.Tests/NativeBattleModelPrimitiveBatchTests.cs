using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleModelPrimitiveBatchTests
{
    private static readonly NativeBattleActionMatrix Identity = new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], 0, 0, 0, 4096);
    private static readonly NativeBattleCameraProjection Projection = new(Identity, 1000, 160, 108);
    private static readonly NativeBattleGeometryViewport Viewport = new(-100, -100, 420, 316);
    private static readonly NativeBattlePilotVisualIdentity Pilot = new(0, 0x502D40, 11, 7, 0);
    private static readonly NativeBattleModelTextureOwner Material = new("party-10");
    private static readonly NativeBattleStageModelPackets.Inputs StageInputs = new([Identity], Projection, 0x808080, 0, 17, 4, new(0, 0, 1, 0), Viewport, Pilot, true);

    [Fact]
    public void StationaryStageReusesPublishedRowsAndPoseWhileKeepingGroupsAndResourceVersionsSeparate()
    {
        NativeBattleRawMesh mesh = Mesh(false, 70) with { StageGroup = 1 };
        ImmutableArray<NativeBattleRawMesh> geometry = [mesh, Mesh(true, 66) with { StageGroup = 2 }];
        NativeBattleStageModelPackets cache = new(101, geometry);
        var first = cache.Sample(1, StageInputs);
        NativeBattleActionMatrix equalMatrix = Identity with { Rotation = Identity.Rotation.ToArray().ToImmutableArray() };
        var sameInput = StageInputs with { Matrices = [equalMatrix], Projection = Projection with { View = equalMatrix } };
        var prepared = cache.Sample(1, sameInput);
        var repeated = cache.Sample(1, StageInputs);
        Assert.NotSame(first.Packets, prepared.Packets);
        Assert.Same(prepared.Packets, repeated.Packets);
        Assert.Same(prepared.Pose, repeated.Pose);
        AssertStagePacketsEqual(first.Packets, repeated.Packets);
        Assert.Equal(66, cache.Sample(2, StageInputs).Packets.Count);
        Assert.Same(prepared.Packets, cache.Sample(1, StageInputs).Packets);

        ImmutableArray<NativeBattleRawMesh> reloaded = [mesh with { Vertices = mesh.Vertices.SetItem(0, new(new(-20, -10, 1000), 0)) }];
        Assert.True(cache.Owns(101, geometry));
        Assert.False(cache.Owns(101, reloaded));
        Assert.False(cache.Owns(102, geometry));
        var replacement = new NativeBattleStageModelPackets(101, reloaded).Sample(1, StageInputs);
        AssertStagePacketsEqual(NativeBattleStageModelPackets.Emit(reloaded, StageInputs).Packets, replacement.Packets);
        Assert.False(replacement.Packets.ReadWords(0).AsSpan().SequenceEqual(first.Packets.ReadWords(0).AsSpan()));
        AssertStagePacketsEqual(NativeBattleStageModelPackets.Emit([mesh], StageInputs).Packets, first.Packets);
    }

    [Fact]
    public void StagePacketsUseCurrentPoseCameraTintVisibilityAndCapture()
    {
        NativeBattleRawMesh mesh = Mesh(true, 2) with { StageGroup = 1 };
        NativeBattleStageModelPackets cache = new(101, [mesh]);
        cache.Sample(1, StageInputs);
        var prior = cache.Sample(1, StageInputs);
        var variations = new[]
        {
            StageInputs with { Matrices = [Identity with { X = 15 }] },
            StageInputs with { Projection = Projection with { OffsetX = 162 } },
            StageInputs with { Projection = Projection with { View = Identity with { Y = 4 } } },
            StageInputs with { Color = 0x5050A0 },
            StageInputs with { Colors = StageInputs.Colors! with { FixedScale = 0.5f } },
            StageInputs with { Viewport = new(180, 90, 15, 15) },
            StageInputs with { PilotIdentity = Pilot with { Generation = 3 } },
            StageInputs with { CapturePose = false }
        };
        foreach (var inputs in variations)
        {
            Assert.Same(prior.Packets, cache.Sample(1, StageInputs).Packets);
            var actual = cache.Sample(1, inputs);
            Assert.NotSame(prior.Packets, actual.Packets);
            AssertStagePacketsEqual(NativeBattleStageModelPackets.Emit([mesh], inputs).Packets, actual.Packets);
            cache.Sample(1, StageInputs);
            prior = cache.Sample(1, StageInputs);
        }
        using (BattleSceneVisibleArea.Begin(new(0, 0, 20, 20)))
        {
            Assert.True(cache.Sample(1, StageInputs).Packets.IsEmpty);
        }
        using (NativeBattleSceneCapture.Begin(NativeBattleSceneCaptureKind.Source))
        {
            var sample = cache.Sample(1, StageInputs);
            Assert.Same(NativeBattleSceneCapture.Current, sample.Packets[0].SceneCapture);
            Assert.NotSame(sample.Packets, cache.Sample(1, StageInputs).Packets);
        }
        AssertStagePacketsEqual(prior.Packets, cache.Sample(1, StageInputs).Packets);
    }

    [Fact]
    public void ContinuouslyMovingStageDoesNotRetainPacketPages()
    {
        NativeBattleStageModelPackets cache = new(101, [Mesh(false, 70) with { StageGroup = 1 }]);
        WeakReference[] published = EmitMovingStagePackets(cache);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.All(published, page => Assert.False(page.IsAlive));
        GC.KeepAlive(cache);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference[] EmitMovingStagePackets(NativeBattleStageModelPackets cache)
    {
        WeakReference[] published = new WeakReference[10];
        for (int step = 0; step < published.Length; step++)
        {
            var inputs = StageInputs with { Projection = Projection with { OffsetX = checked((short)(160 + step)) } };
            published[step] = new(cache.Sample(1, inputs).Packets);
        }
        return published;
    }

    private static void AssertStagePacketsEqual(NativeBattleModelPrimitiveBatch expected, NativeBattleModelPrimitiveBatch actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int index = 0; index < expected.Count; index++)
        {
            NativeBattleModelPrimitive before = expected[index];
            NativeBattleModelPrimitive after = actual[index];
            Assert.Equal(before.Bucket, after.Bucket);
            Assert.Equal(before.PhysicalWriteMask, after.PhysicalWriteMask);
            Assert.True(before.Words.AsSpan().SequenceEqual(after.Words.AsSpan()));
            Assert.True(before.VertexPayload4.AsSpan().SequenceEqual(after.VertexPayload4.AsSpan()));
            Assert.True(before.ProjectedCoordinates!.Value.AsSpan().SequenceEqual(after.ProjectedCoordinates!.Value.AsSpan()));
            Assert.Equal(before.PilotGeometry is { } left ? left with { ModelPose = null } : null, after.PilotGeometry is { } right ? right with { ModelPose = null } : null);
            Assert.Same(before.SceneCapture, after.SceneCapture);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Model_pages_preserve_packet_pilot_and_material_values_across_page_boundaries(bool quad, bool capture)
    {
        using IDisposable? scope = capture ? NativeBattleSceneCapture.Begin(NativeBattleSceneCaptureKind.Image) : null;
        NativeBattleRawMesh mesh = Mesh(quad, 130);
        ImmutableArray<NativeBattleGeometryPrimitive> expected = EmitObjects(mesh);
        NativeBattleModelPrimitiveBatch actual = EmitBatch(mesh);
        Assert.False(System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<NativeBattleModelPrimitiveRow>());
        Assert.Equal(130, actual.Count);
        Assert.Equal(expected.Length, actual.Count);
        NativeBattlePilotModelPose expectedPose = Assert.IsType<NativeBattlePilotModelPose>(expected[0].PilotGeometry?.ModelPose);
        NativeBattlePilotModelPose actualPose = Assert.IsType<NativeBattlePilotModelPose>(actual.ReadPilot(0).ModelPose);
        NativeBattlePilotVisualGeometry?[] expectedSurfaces = expectedPose.Geometry().Select(reference => reference.ToGeometry()).ToArray();
        NativeBattlePilotVisualGeometry?[] actualSurfaces = actualPose.Geometry().Select(reference => reference.ToGeometry()).ToArray();
        Assert.Equal(mesh.Polygons.Length, expectedSurfaces.Length);
        Assert.Equal(expectedSurfaces, actualSurfaces);
        for (int index = 0; index < actual.Count; index++)
        {
            NativeBattleGeometryPrimitive primitive = expected[index];
            NativeBattleModelPrimitive value = actual[index];
            Assert.Equal(primitive.Bucket, value.Bucket);
            Assert.True(primitive.Words.AsSpan().SequenceEqual(value.Words.AsSpan()));
            Assert.True(primitive.VertexPayload4.AsSpan().SequenceEqual(value.VertexPayload4.AsSpan()));
            Assert.True(primitive.ProjectedCoordinates!.Value.AsSpan().SequenceEqual(value.ProjectedCoordinates!.Value.AsSpan()));
            Assert.Equal(primitive.PhysicalWriteMask, value.PhysicalWriteMask);
            NativeBattlePilotVisualGeometry expectedPilot = Assert.IsType<NativeBattlePilotVisualGeometry>(primitive.PilotGeometry);
            NativeBattlePilotVisualGeometry actualPilot = Assert.IsType<NativeBattlePilotVisualGeometry>(value.PilotGeometry);
            Assert.Same(expectedPose, expectedPilot.ModelPose);
            Assert.Same(actualPose, actualPilot.ModelPose);
            Assert.Equal(expectedPilot with { ModelPose = null }, actualPilot with { ModelPose = null });
            Assert.Same(primitive.ModelTextureOwner, value.ModelTextureOwner);
            Assert.Same(primitive.SceneCapture, value.SceneCapture);
            Assert.Equal(primitive.PresentationActorId, value.PresentationActorId);
        }
    }

    [Fact]
    public void Retained_model_pages_survive_suspended_journal_replay_and_later_hosted_writes()
    {
        NativeBattleModelPrimitiveBatch first = EmitBatch(Mesh(false, 65));
        NativeBattleModelPrimitiveBatch second = EmitBatch(Mesh(true, 70));
        NativeBattlePrimitiveProcess process = NativeBattlePrimitiveProcess.FromColdProcess().Initialize500400();
        NativeBattleHostedModelPackets storage = new();
        NativeBattleLogicalOrdering ordering = NativeBattleLogicalOrdering.Clear();
        ImmutableArray<NativeBattleLogicalCommand> before;
        ImmutableArray<NativeBattleLogicalCommand> replayed;
        using (NativeBattleLogicalOrderingTransaction transaction = new(ordering))
        {
            transaction.BeginCheckpoint();
            storage.Append(process, transaction.View, first);
            before = transaction.View.Traverse(Lengths());
            NativeBattleLogicalOrdering.Delta delta = transaction.SuspendCheckpointDelta();
            Assert.Empty(transaction.View.Traverse(Lengths()));
            storage.ResetFrame();
            storage.Append(process, NativeBattleLogicalOrdering.Clear(), second);
            transaction.ResumeDelta(delta);
            replayed = transaction.Freeze().Traverse(Lengths());
        }
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(replayed));
        for (int index = 0; index < replayed.Length; index++)
        {
            Assert.Equal(before[index].Pilot, replayed[index].Pilot);
            Assert.True(replayed[index].Pilot.IsModel);
            Assert.True(first[first.Count - index - 1].Words.AsSpan()[1..].SequenceEqual(replayed[index].WordSpan));
        }
        NativeBattleLogicalOrdering detached = JsonSerializer.Deserialize<NativeBattleLogicalOrdering>(JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(ordering)))!;
        Assert.Equal(JsonSerializer.Serialize(replayed), JsonSerializer.Serialize(detached.Traverse(Lengths())));
    }

    [Fact]
    public void Hosted_raw_placement_reuses_addresses_without_reusing_packet_contents()
    {
        NativeBattleModelPrimitiveBatch triangle = EmitBatch(Mesh(false, 1));
        NativeBattleModelPrimitiveBatch quad = EmitBatch(Mesh(true, 1));
        NativeBattlePrimitiveProcess process = NativeBattlePrimitiveProcess.FromColdProcess().Initialize500400();
        NativeBattleHostedModelPackets storage = new();
        NativeBattleLogicalCommand before = Assert.Single(storage.Append(process, NativeBattleLogicalOrdering.Clear(), triangle).Traverse(Lengths()));
        storage.ResetFrame();
        NativeBattleLogicalCommand after = Assert.Single(storage.Append(process, NativeBattleLogicalOrdering.Clear(), quad).Traverse(Lengths()));
        Assert.Same(before.Packet, after.Packet);
        Assert.Equal(0x24, before.Opcode);
        Assert.Equal(0x2C, after.Opcode);
        Assert.Equal(0x24, (byte)(before.WordSpan[0] >> 24));
    }

    [Fact]
    public void Published_model_pages_cannot_be_changed_by_their_builder()
    {
        NativeBattleModelPrimitiveBatch.Builder builder = new();
        int emission = builder.BeginEmission(new(null, null, null, Pilot, false, false));
        uint[] words = [0x04000000, 0x200000FF, 0, 8, 8u << 16];
        builder.AddRaw(23, words, [], [], [], default, emission);
        NativeBattleModelPrimitiveBatch frozen = builder.Freeze();
        Assert.Throws<InvalidOperationException>(() => builder.AddRaw(23, words, [], [], [], default, emission));
        words[1] = 0;
        Assert.Equal(0x200000FFu, frozen.ReadWords(0)[1]);
    }

    [Fact]
    public void RetainedModelRowsFitFiveWordsPerPolygon()
    {
        const int count = 4096;
        NativeBattleModelPrimitiveBatch.Builder builder = new();
        int emission = builder.BeginEmission(new(null, null, null, Pilot, false, false));
        builder.AddRaw(0, [], [], [], [], default, emission);

        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 1; index < count; index++)
        {
            builder.AddRaw(index, [], [], [], [], default, emission);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.True(bytes <= 21L * count, $"The model row pages allocated {bytes} bytes for {count} polygons.");
        Assert.Equal(count, builder.Freeze().Count);
    }

    [Fact]
    public void SmallModelsAvoidFullSizePayloadPages()
    {
        NativeBattleRawMesh mesh = Mesh(true, 1);
        Func<object> emit = () => EmitBatch(mesh);
        GC.KeepAlive(emit());
        long bytes = Measure(emit);
        Assert.True(bytes < 8192, $"One quad allocated {bytes} bytes, enough for three full payload pages alone.");
    }

    [Fact]
    public void SmallBatchPreservesScreenSpacePilotsAcrossWrappedMeshMask()
    {
        ImmutableArray<NativeBattleRawMesh> meshes = Enumerable.Repeat(Mesh(false, 1), 32).Append(Mesh(true, 1)).ToImmutableArray();
        ImmutableArray<NativeBattleGeometryPrimitive> expected = NativeBattleRawGeometryPackets.Emit5099D0(meshes, [Identity], Projection, 0x808080, 1, null, 17, 4, null, viewport: Viewport, pilotIdentity: Pilot, pilotScreenSpace: true);
        NativeBattleModelPrimitiveBatch actual = NativeBattleRawGeometryPackets.EmitModel5099D0(meshes, [Identity], Projection, 0x808080, 1, null, 17, 4, null, viewport: Viewport, pilotIdentity: Pilot, pilotScreenSpace: true);
        Assert.Equal(2, actual.Count);
        for (int index = 0; index < actual.Count; index++)
        {
            Assert.True(actual.ReadPilot(index).ScreenSpace);
            Assert.Equal(expected[index].PilotGeometry, actual[index].PilotGeometry);
            Assert.Equal(expected[index].PhysicalWriteMask, actual.ReadPhysicalWriteMask(index));
            Assert.True(expected[index].Words.AsSpan().SequenceEqual(actual.ReadWords(index).AsSpan()));
        }
    }

    [Fact]
    public void EmptyModelReusesFrozenBatchButMissingGeometryIsStillRejected()
    {
        static NativeBattleModelPrimitiveBatch Emit(ImmutableArray<NativeBattleRawMesh> meshes)
        {
            return NativeBattleRawGeometryPackets.EmitModel5099D0(meshes, [Identity], Projection, 0x808080, uint.MaxValue, null, 17, 4, null, pilotIdentity: Pilot);
        }

        NativeBattleModelPrimitiveBatch batch = Emit([]);
        Assert.True(batch.IsEmpty);
        Assert.False(batch.IsDefault);
        Assert.Same(batch, Emit([]));
        Assert.Throws<NotSupportedException>(() => Emit(default));
    }

    [Fact]
    public void ModelRowsPreserveExtendedEmissionMaskAndPolygonIndices()
    {
        NativeBattleModelPrimitiveBatch.Builder builder = new();
        NativeBattleRawMesh mesh = Mesh(false, 65537);
        NativeBattlePilotModelPose pose = NativeBattlePilotModelPose.Capture([mesh], [Identity], Projection, Pilot, 257, true, true);
        int first = builder.BeginEmission(new("first", null, null, Pilot, true, false) { ModelPose = pose, ModelPoseMesh = 0 });
        builder.AddPosedRaw(12, [], [], [], false, 65534, first);
        builder.AddPosedRaw(13, [], [], [], false, 65536, first);
        ImmutableArray<NativeBattleGfPacketByteState>[] masks = new ImmutableArray<NativeBattleGfPacketByteState>[5];
        for (int index = 0; index < masks.Length; index++)
        {
            masks[index] = [NativeBattleGfPacketByteState.Known];
            builder.AddRaw(14 + index, [], [], [], masks[index], default, first);
        }
        for (int index = 1; index < 4096; index++)
        {
            builder.BeginEmission(new(null, null, null, Pilot, false, false));
        }
        int last = builder.BeginEmission(new("last", null, null, Pilot, false, false));
        builder.AddRaw(19, [], [], [], masks[0], default, last);
        NativeBattleModelPrimitiveBatch batch = builder.Freeze();

        Assert.Equal(pose.RetainPolygon(0, 65534), batch.ReadPilot(0));
        Assert.Equal(pose.RetainPolygon(0, 65536), batch.ReadPilot(1));
        for (int index = 0; index < masks.Length; index++)
        {
            Assert.True(masks[index] == batch.ReadPhysicalWriteMask(2 + index));
            Assert.Equal("first", batch[2 + index].PresentationActorId);
        }
        Assert.Equal("last", batch.ReadPresentationActorId(7));
        Assert.True(masks[0] == batch[7].PhysicalWriteMask);
    }

    [Fact]
    public void IndexedPayloadsRoundTripAcrossPageAndAddressBoundaries()
    {
        NativeBattleImmutableSlice<byte>.Builder builder = new(indexPages: true);
        byte[] page = new byte[512];
        NativeBattleImmutableSliceAddress prefix = builder.AppendAddress(page.AsSpan(1));
        NativeBattleImmutableSliceAddress tail = builder.AppendAddress([17]);
        NativeBattleImmutableSliceAddress full = builder.AppendAddress(page);
        for (int index = 2; index < 8191; index++)
        {
            builder.AppendAddress(page);
        }
        NativeBattleImmutableSliceAddress late = builder.AppendAddress([31, 32]);
        NativeBattleImmutableSliceAddress next = builder.AppendAddress([41]);
        NativeBattleImmutableSlice<byte>.PageTable pages = builder.FreezePageTable();

        Assert.Equal(511, pages.Read(prefix).Length);
        Assert.Equal(17, pages.Read(tail)[0]);
        Assert.Equal(512, pages.Read(full).Length);
        Assert.True(pages.Read(late).AsSpan().SequenceEqual(new byte[] { 31, 32 }));
        Assert.Equal(41, pages.Read(next)[0]);
    }

    [Fact]
    public void IndexedPayloadsPreserveEmptyPagesAndSeparatelyOwnedLargeSlices()
    {
        NativeBattleImmutableSlice<uint>.Builder builder = new(indexPages: true);
        NativeBattleImmutableSliceAddress first = builder.AppendAddress([7, 11]);
        NativeBattleImmutableSliceAddress empty = builder.AppendAddress([]);
        uint[] full = new uint[ushort.MaxValue + 1];
        full[0] = 88;
        full[^1] = 99;
        NativeBattleImmutableSliceAddress large = builder.AppendAddress(full);
        NativeBattleImmutableSliceAddress last = builder.AppendAddress([53]);
        NativeBattleImmutableSlice<uint>.PageTable pages = builder.FreezePageTable();
        full[^1] = 0;

        Assert.True(pages.Read(first).AsSpan().SequenceEqual([7u, 11u]));
        Assert.False(pages.Read(empty).IsDefault);
        Assert.True(pages.Read(empty).IsEmpty);
        Assert.Equal(full.Length, pages.Read(large).Length);
        Assert.Equal(88u, pages.Read(large)[0]);
        Assert.Equal(99u, pages.Read(large)[full.Length - 1]);
        Assert.Equal(53u, pages.Read(last)[0]);
        Assert.Throws<InvalidOperationException>(() => builder.AppendAddress([1]));
    }

    [Fact]
    public void Model_emission_reduces_allocated_bytes_without_dropping_pilot_geometry()
    {
        NativeBattleRawMesh mesh = Mesh(false, 2048);
        Func<object> objects = () => EmitObjects(mesh);
        Func<object> pages = () => EmitBatch(mesh);
        Func<object> inlineCorners = () => EmitBatch(mesh, screenSpace: true);
        for (int iteration = 0; iteration < 3; iteration++)
        {
            GC.KeepAlive(objects());
            GC.KeepAlive(pages());
            GC.KeepAlive(inlineCorners());
        }
        long objectBytes = Measure(objects);
        long pageBytes = Measure(pages);
        Assert.True(pageBytes < objectBytes - 80 * mesh.Polygons.Length, $"Model pages allocated {pageBytes} bytes; object packets allocated {objectBytes} bytes.");
        long inlineBytes = Measure(inlineCorners);
        Assert.True(pageBytes < inlineBytes - 48 * mesh.Polygons.Length, $"Indexed world corners allocated {pageBytes} bytes; inline corners allocated {inlineBytes} bytes.");
        Assert.True(EmitBatch(mesh)[2047].Pilot.IsModel);
    }

    private static long Measure(Func<object> emit)
    {
        long start = GC.GetAllocatedBytesForCurrentThread();
        object result = emit();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        GC.KeepAlive(result);
        return bytes;
    }

    private static NativeBattleModelPrimitiveBatch EmitBatch(NativeBattleRawMesh mesh, bool screenSpace = false)
    {
        return NativeBattleRawGeometryPackets.EmitModel5099D0([mesh], [Identity], Projection, 0x808080, 1, null, 17, 4, null, viewport: Viewport, pilotIdentity: Pilot, pilotScreenSpace: screenSpace, actorId: "party-10", material: Material);
    }

    private static ImmutableArray<NativeBattleGeometryPrimitive> EmitObjects(NativeBattleRawMesh mesh)
    {
        return NativeBattleRawGeometryPackets.Emit5099D0([mesh], [Identity], Projection, 0x808080, 1, null, 17, 4, null, viewport: Viewport, pilotIdentity: Pilot, actorId: "party-10", material: Material);
    }

    private static NativeBattleRawMesh Mesh(bool quad, int count)
    {
        byte[] polygon = new byte[quad ? 20 : 16];
        BinaryPrimitives.WriteUInt16LittleEndian(polygon, 0x8000);
        BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(4), 2);
        if (quad)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(6), 3);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(14), 0x80);
        return new([new(new(-10, -10, 1000), 0), new(new(10, -10, 1000), 0), new(new(-10, 10, 1000), 0), new(new(10, 10, 1000), 0)], Enumerable.Repeat(new NativeBattleRawPolygon(quad, polygon.ToImmutableArray()), count).ToImmutableArray());
    }

    private static ImmutableArray<byte> Lengths()
    {
        return new byte[256].ToImmutableArray().SetItem(0x24, 7).SetItem(0x2C, 9);
    }
}
