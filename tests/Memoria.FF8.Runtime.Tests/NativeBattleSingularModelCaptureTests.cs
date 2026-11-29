using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleSingularModelCaptureTests
{
    private static readonly NativeBattleActionMatrix Identity = new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], 0, 0, 0, 4096);
    private static readonly NativeBattlePilotVisualIdentity Pilot = new(0, 0x502D40, 11, 7, 0);
    private static readonly NativeBattleModelTextureOwner Material = new("party-10");
    private static readonly NativeBattleGeometryViewport Viewport = new(-100, -100, 420, 316);
    private static readonly NativeBattleSummonColors Colors = NativeBattleGteColorInterpolation.CodeConstants45F270;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Singular_emitted_view_keeps_native_object_and_model_page_packets(bool vertical)
    {
        NativeBattleCameraProjection projection = SingularProjection(vertical);
        NativeBattleRawMesh admitted = Mesh(0);
        NativeBattleRawMesh rejected = Mesh(1);
        NativeBattleRawMesh masked = Mesh(2);
        ImmutableArray<NativeBattleRawMesh> meshes = [admitted, rejected, masked];
        NativeBattleActionMatrix[] bones = [Identity, projection.View!];
        List<NativeBattleProjectedVertex[]> expectedScratch = [];
        List<NativeBattleProjectedVertex[]> objectScratch = [];
        List<NativeBattleProjectedVertex[]> pageScratch = [];

        NativeBattleGeometryPrimitive expected = Assert.Single(NativeBattleRawGeometryPackets.Emit5099D0(meshes, bones, projection, 0x808080, 3, null, 17, 4, null, publishProjectedScratch: vertices => expectedScratch.Add(vertices.ToArray()), viewport: Viewport, actorId: "party-10", material: Material));
        NativeBattleGeometryPrimitive actual = Assert.Single(NativeBattleRawGeometryPackets.Emit5099D0(meshes, bones, projection, 0x808080, 3, null, 17, 4, null, publishProjectedScratch: vertices => objectScratch.Add(vertices.ToArray()), viewport: Viewport, pilotIdentity: Pilot, actorId: "party-10", material: Material));
        NativeBattleModelPrimitiveBatch pages = NativeBattleRawGeometryPackets.EmitModel5099D0(meshes, bones, projection, 0x808080, 3, null, 17, 4, null, publishProjectedScratch: vertices => pageScratch.Add(vertices.ToArray()), viewport: Viewport, pilotIdentity: Pilot, actorId: "party-10", material: Material);

        Assert.Equal(2, expectedScratch.Count);
        Assert.Equal(2, objectScratch.Count);
        Assert.Equal(2, pageScratch.Count);
        for (int index = 0; index < expectedScratch.Count; index++)
        {
            Assert.Equal(expectedScratch[index], objectScratch[index]);
            Assert.Equal(expectedScratch[index], pageScratch[index]);
        }
        Assert.Equal(expected.Bucket, actual.Bucket);
        Assert.Equal(expected.Words.ToArray(), actual.Words.ToArray());
        Assert.Equal(expected.VertexPayload4.ToArray(), actual.VertexPayload4.ToArray());
        Assert.Equal(expected.ProjectedCoordinates!.Value.ToArray(), actual.ProjectedCoordinates!.Value.ToArray());
        Assert.Equal(expected.PhysicalWriteMask!.Value.ToArray(), actual.PhysicalWriteMask!.Value.ToArray());
        Assert.Null(actual.PilotGeometry);
        Assert.Equal("party-10", actual.PresentationActorId);
        Assert.Same(Material, actual.ModelTextureOwner);

        Assert.Equal(1, pages.Count);
        Assert.Equal(expected.Bucket, pages.ReadBucket(0));
        Assert.Equal(expected.Words.ToArray(), pages.ReadWords(0).AsSpan().ToArray());
        Assert.Equal(expected.VertexPayload4.ToArray(), pages.ReadVertexPayload4(0).AsSpan().ToArray());
        Assert.Equal(expected.ProjectedCoordinates.Value.ToArray(), pages.ReadProjectedCoordinates(0)!.Value.AsSpan().ToArray());
        Assert.Equal(expected.PhysicalWriteMask.Value.ToArray(), pages.ReadPhysicalWriteMask(0)!.Value.ToArray());
        Assert.True(pages.ReadPilot(0).IsEmpty);
        Assert.Null(pages[0].PilotGeometry);
        Assert.Equal("party-10", pages.ReadPresentationActorId(0));
        Assert.Same(Material, pages.ReadModelTextureOwner(0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Singular_emitted_view_keeps_body_scratch_attempts_and_allocation(bool vertical)
    {
        NativeBattleCameraProjection projection = SingularProjection(vertical);
        NativeBattleRawMesh admitted = Mesh(0);
        NativeBattleRawMesh rejected = Mesh(1);
        NativeBattleRawMesh masked = Mesh(2);
        ImmutableArray<NativeBattleRawMesh> meshes = [admitted, rejected, masked];
        ImmutableArray<NativeBattleActionMatrix> bones = [Identity, projection.View!];
        ImmutableArray<byte> scratch = Enumerable.Repeat((byte)0xA5, 32).ToImmutableArray();

        NativeBattleRawModelBodyDraw expected = NativeBattleRawModelBodyDrawing.Draw5099D0(meshes, bones, projection, 0x808080, 3, scratch, Colors);
        NativeBattleRawModelBodyDraw actual = NativeBattleRawModelBodyDrawing.Draw5099D0(meshes, bones, projection, 0x808080, 3, scratch, Colors, pilotIdentity: Pilot);
        NativeBattleRawModelBodyDraw single = NativeBattleRawModelBodyDrawing.Draw5099D0(admitted, bones, projection, 0x808080, 1, scratch, Colors, pilotIdentity: Pilot);
        NativeBattleRawModelBodyDraw rejectedDraw = NativeBattleRawModelBodyDrawing.Draw5099D0(rejected, bones, projection, 0x808080, 1, scratch, Colors, pilotIdentity: Pilot);
        NativeBattleRawModelBodyDraw maskedDraw = NativeBattleRawModelBodyDrawing.Draw5099D0(masked, bones, projection, 0x808080, 0, scratch, Colors, pilotIdentity: Pilot);

        Assert.Equal(NativeBattleTestSnapshots.Json(expected), NativeBattleTestSnapshots.Json(actual));
        Assert.Equal(NativeBattleTestSnapshots.Json(expected.Packets), NativeBattleTestSnapshots.Json(single.Packets));
        Assert.Equal(32, actual.Packets.AllocationBytes);
        Assert.Equal(24, actual.ProjectedBytesWritten);
        Assert.Null(Assert.Single(actual.Packets.Attempts).Primitive!.PilotGeometry);
        Assert.Null(Assert.Single(single.Packets.Attempts).Primitive!.PilotGeometry);
        Assert.Equal(rejectedDraw.ProjectedScratch.ToArray(), actual.ProjectedScratch.ToArray());
        Assert.Empty(rejectedDraw.Packets.Attempts);
        Assert.Equal(24, rejectedDraw.ProjectedBytesWritten);
        Assert.Equal(scratch.ToArray(), maskedDraw.ProjectedScratch.ToArray());
        Assert.Equal(0, maskedDraw.ProjectedBytesWritten);
        Assert.Empty(maskedDraw.Packets.Attempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Shared_shadow_keeps_native_registers_reservation_and_packets(bool vertical)
    {
        NativeBattleCameraProjection projection = SingularProjection(vertical);
        NativeBattleEffectLocalBounds bounds = new(new(-100, 0, -100), new(100, 0, 100));
        NativeBattleShadowSource source = new(Identity, new(4096, 0, 4096), Enumerable.Repeat(new NativeBattleVector(0, 0, 0), 10).ToImmutableArray());
        NativeBattleScriptedGraphicsMemory controls = NativeBattleScriptedGraphicsMemory.FromColdProcess();
        NativeBattleGeometryRegisterStep registers = new(NativeBattleGeometryRegisters.Unknown(), NativeBattleScriptedColorRegisters.Unknown());

        NativeBattleShadowDrawStep expected = Draw();
        NativeBattleShadowDrawStep captured = Draw(Pilot);
        Assert.Equal(expected.TemporaryAddress, captured.TemporaryAddress);
        Assert.Equal(expected.Staging.Read(NativeBattleTemporaryMemory.Cursor, 4), captured.Staging.Read(NativeBattleTemporaryMemory.Cursor, 4));
        Assert.Equal(expected.Temporary78.Read(0x70, 8), captured.Temporary78.Read(0x70, 8));
        Assert.Equal(NativeBattleTestSnapshots.Json(expected.Registers), NativeBattleTestSnapshots.Json(captured.Registers));
        Assert.Equal(NativeBattleTestSnapshots.Json(expected.Batch), NativeBattleTestSnapshots.Json(captured.Batch));
        Assert.All(captured.Batch.Attempts, attempt => Assert.Null(attempt.Primitive?.PilotGeometry));

        NativeBattleShadowDrawStep Draw(NativeBattlePilotVisualIdentity? pilotIdentity = null)
        {
            NativeBattleFileStaging staging = NativeBattleTemporaryMemory.Reset5082F0(NativeBattleFileStaging.Unknown());
            return NativeBattleShadowDrawing.Prepare5088A0(staging, registers, Identity with { Z = 2000 }, 0, bounds, 0x32808080, projection, controls, source, true, 4121, 16, pilotIdentity);
        }
    }

    [Fact]
    public void Screen_space_remains_available_with_a_singular_view_and_valid_world_capture_keeps_complete_pose()
    {
        NativeBattleCameraProjection singular = SingularProjection(vertical: true);
        NativeBattleCameraProjection valid = singular with { View = Identity };
        NativeBattleRawMesh admitted = Mesh(0);
        NativeBattleRawMesh rejected = Mesh(1);
        NativeBattleRawMesh masked = Mesh(0);
        ImmutableArray<NativeBattleRawMesh> meshes = [admitted, rejected, masked];
        ImmutableArray<NativeBattleActionMatrix> bones = [Identity, Identity with { Z = -2000 }];

        NativeBattleModelPrimitiveBatch screen = NativeBattleRawGeometryPackets.EmitModel5099D0(meshes, bones, singular, 0x808080, 3, null, 17, 4, null, pilotIdentity: Pilot, pilotScreenSpace: true);
        NativeBattleModelPrimitiveBatch world = NativeBattleRawGeometryPackets.EmitModel5099D0(meshes, bones, valid, 0x808080, 3, null, 17, 4, null, pilotIdentity: Pilot);
        Assert.Equal(1, screen.Count);
        Assert.Equal(1, world.Count);
        NativeBattlePilotGeometryReference screenPilot = screen.ReadPilot(0);
        NativeBattlePilotGeometryReference worldPilot = world.ReadPilot(0);
        uint firstScreen = screen.ReadWords(0)[2];
        Vector3 expectedScreen = new(unchecked((short)firstScreen), unchecked((short)(firstScreen >> 16)), 1000);
        Assert.True(screenPilot.ScreenSpace);
        Assert.Equal(expectedScreen, screenPilot.Corner(0));
        Assert.Null(screenPilot.ModelPose);
        Assert.False(worldPilot.ScreenSpace);
        Assert.Equal(new Vector3(-10, -10, 1000), worldPilot.Corner(0));
        Assert.Equal(3, worldPilot.ModelPose!.Geometry().Count());

        NativeBattleRawModelBodyDraw screenBody = NativeBattleRawModelBodyDrawing.Draw5099D0(meshes, bones, singular, 0x808080, 3, new byte[24].ToImmutableArray(), Colors, pilotIdentity: Pilot, pilotScreenSpace: true);
        NativeBattleRawModelBodyDraw worldBody = NativeBattleRawModelBodyDrawing.Draw5099D0(meshes, bones, valid, 0x808080, 3, new byte[24].ToImmutableArray(), Colors, pilotIdentity: Pilot);
        NativeBattlePilotVisualGeometry bodyScreen = Assert.IsType<NativeBattlePilotVisualGeometry>(Assert.Single(screenBody.Packets.Attempts).Primitive!.PilotGeometry);
        NativeBattlePilotVisualGeometry bodyWorld = Assert.IsType<NativeBattlePilotVisualGeometry>(Assert.Single(worldBody.Packets.Attempts).Primitive!.PilotGeometry);
        Assert.True(bodyScreen.ScreenSpace);
        Assert.Equal(expectedScreen, bodyScreen.A);
        Assert.Null(bodyScreen.ModelPose);
        Assert.False(bodyWorld.ScreenSpace);
        Assert.Equal(3, bodyWorld.ModelPose!.Geometry().Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void World_capability_caches_a_singular_view_and_strict_conversion_still_rejects_it(bool vertical)
    {
        NativeBattleCameraProjection singular = SingularProjection(vertical);
        Assert.False(NativeBattlePilotVisualGeometry.CanCaptureWorld(singular));
        Assert.Throws<InvalidOperationException>(() => NativeBattlePilotVisualGeometry.CameraToWorld(Vector3.One, singular));
        Assert.Throws<InvalidOperationException>(() => NativeBattlePilotVisualGeometry.CameraToWorldDirection(Vector3.One, singular));
        Assert.False(NativeBattlePilotVisualGeometry.CanCaptureWorld(singular));
        NativeBattleCameraProjection valid = singular with { View = Identity with { X = 100 } };
        Assert.True(NativeBattlePilotVisualGeometry.CanCaptureWorld(valid));
        Assert.Equal(new Vector3(-99, 1, 1), NativeBattlePilotVisualGeometry.CameraToWorld(Vector3.One, valid));
        Assert.Equal(Vector3.One, NativeBattlePilotVisualGeometry.CameraToWorldDirection(Vector3.One, valid));

        Assert.Throws<InvalidOperationException>(() => NativeBattlePilotVisualGeometry.CanCaptureWorld(singular with { View = null }));
        Assert.Throws<InvalidDataException>(() => NativeBattlePilotVisualGeometry.CanCaptureWorld(singular with { View = Identity with { Rotation = [] } }));
    }

    [Fact]
    public void World_capability_rejects_exactly_dependent_native_rows()
    {
        NativeBattleActionMatrix dependent = Identity with { Rotation = [486, 2173, -1335, -1196, 2801, -1446, -710, 4974, -2781] };
        NativeBattleCameraProjection singular = new(dependent, 512, 160, 108);
        NativeBattleCameraProjection invertible = singular with { View = dependent with { Rotation = dependent.Rotation.SetItem(8, -2780) } };

        Assert.False(NativeBattlePilotVisualGeometry.CanCaptureWorld(singular));
        Assert.Throws<InvalidOperationException>(() => NativeBattlePilotVisualGeometry.CameraToWorld(Vector3.One, singular));
        Assert.Throws<InvalidOperationException>(() => NativeBattlePilotVisualGeometry.CameraToWorldDirection(Vector3.One, singular));
        Assert.True(NativeBattlePilotVisualGeometry.CanCaptureWorld(invertible));
    }

    private static NativeBattleCameraProjection SingularProjection(bool vertical)
    {
        NativeBattleCameraPose pose = new(new(0, 0, 0), new(0, vertical ? (short)1000 : (short)0, 0), 512, 0);
        return new(NativeBattlePoseMatrices.CameraView(pose), 512, 160, 108);
    }

    private static NativeBattleRawMesh Mesh(ushort bone)
    {
        byte[] polygon = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(polygon, 0x8000);
        BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(4), 2);
        return new([new(new(-10, -10, 1000), bone), new(new(10, -10, 1000), bone), new(new(0, 10, 1000), bone)], [new(false, polygon.ToImmutableArray())]);
    }
}
