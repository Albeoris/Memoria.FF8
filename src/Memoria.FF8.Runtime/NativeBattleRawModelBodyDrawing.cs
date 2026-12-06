using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleRawModelBodyDraw(ImmutableArray<byte> ProjectedScratch, int ProjectedBytesWritten, NativeBattleGfGeometryBatch Packets);

/// <summary>One packed object's posed body projection and5099D0 packets, without shadow or bounds side effects.</summary>
public static class NativeBattleRawModelBodyDrawing
{
    public static NativeBattleRawModelBodyDraw Draw5099D0(ImmutableArray<NativeBattleRawMesh> meshes, ImmutableArray<NativeBattleActionMatrix> bones, NativeBattleCameraProjection projection, uint color, uint objectMask, ImmutableArray<byte> projectedScratch, NativeBattleSummonColors colors, byte depthShift = 4, NativeBattleGeometryViewport? viewport = null, int tableBaseBucket = 17, short? depthCue = 0, NativeBattlePilotVisualIdentity? pilotIdentity = null, bool pilotScreenSpace = false, bool pilotContinuous = true)
    {
        if (meshes.IsDefault || projectedScratch.IsDefault)
        {
            throw new InvalidDataException("Native raw body drawing requires its selected objects and explicit projected scratch owner.");
        }
        ImmutableArray<byte> scratch = projectedScratch;
        ImmutableArray<NativeBattleGfGeometryAttempt>.Builder attempts = ImmutableArray.CreateBuilder<NativeBattleGfGeometryAttempt>();
        int allocated = 0;
        int bytesWritten = 0;
        NativeBattlePilotModelPose? modelPose = pilotIdentity is { } identity && !pilotScreenSpace && NativeBattlePilotVisualGeometry.CanCaptureWorld(projection) ? NativeBattlePilotModelPose.Capture(meshes, bones, projection, identity, 397, false, pilotContinuous) : null;
        for (int index = 0; index < meshes.Length; index++)
        {
            if ((objectMask & (1u << (index & 31))) == 0)
            {
                continue;
            }
            // Each selected object restarts projection at the same context work pointer.
            NativeBattleRawModelBodyDraw body = Draw5099D0(meshes[index], bones, projection, color, 1, scratch, colors, depthShift, viewport, tableBaseBucket, depthCue, pilotIdentity is { } selected ? selected with { Primitive = unchecked(selected.Primitive * 397 + index) } : null, pilotScreenSpace, pilotContinuous, modelPose);
            scratch = body.ProjectedScratch;
            bytesWritten = Math.Max(bytesWritten, body.ProjectedBytesWritten);
            attempts.AddRange(body.Packets.Attempts.Select(attempt => attempt with { ByteOffsetRelative = checked(allocated + attempt.ByteOffsetRelative) }));
            allocated = checked(allocated + body.Packets.AllocationBytes);
        }
        return new(scratch, bytesWritten, new(attempts.ToImmutable(), allocated));
    }

    public static NativeBattleRawModelBodyDraw Draw5099D0(NativeBattleRawMesh mesh, ImmutableArray<NativeBattleActionMatrix> bones, NativeBattleCameraProjection projection, uint color, uint objectMask, ImmutableArray<byte> projectedScratch, NativeBattleSummonColors colors, byte depthShift = 4, NativeBattleGeometryViewport? viewport = null, int tableBaseBucket = 17, short? depthCue = 0, NativeBattlePilotVisualIdentity? pilotIdentity = null, bool pilotScreenSpace = false, bool pilotContinuous = true, NativeBattlePilotModelPose? modelPose = null)
    {
        if (bones.IsDefault || projectedScratch.IsDefault || depthShift > 31)
        {
            throw new InvalidDataException("Native raw body drawing requires explicit bone matrices and projected scratch owners.");
        }
        byte[] scratch = projectedScratch.ToArray();
        int bytesWritten = 0;
        ImmutableArray<NativeBattleGeometryPrimitive> body = [];
        if ((objectMask & 1) != 0)
        {
            NativeBattleProjectedVertex[] vertices = ProjectBody(mesh, bones, projection, viewport ?? new(0, 0, 320, 216));
            bytesWritten = WriteProjectedScratch(vertices, scratch);
            System.Numerics.Vector3[]? world = null;
            if (pilotIdentity is { } identity && !pilotScreenSpace && NativeBattlePilotVisualGeometry.CanCaptureWorld(projection))
            {
                world = mesh.Vertices.Select(vertex => NativeBattlePilotVisualGeometry.CameraToWorld(NativeBattlePilotVisualGeometry.Transform(bones[vertex.Bone], vertex.Position), projection)).ToArray();
                modelPose ??= NativeBattlePilotModelPose.Capture([mesh], bones, projection, identity, 1, false, pilotContinuous);
            }
            body = NativeBattleRawGeometryPackets.EmitProjected5099D0(mesh.Polygons, vertices, color, tableBaseBucket, depthShift, depthCue, null, colors, pilotWorldVertices: world, pilotIdentity: pilotIdentity, pilotScreenSpace: pilotScreenSpace, pilotContinuous: pilotContinuous, modelPose: modelPose);
        }
        ImmutableArray<NativeBattleGfGeometryAttempt>.Builder attempts = ImmutableArray.CreateBuilder<NativeBattleGfGeometryAttempt>();
        int allocated = 0;
        foreach (NativeBattleGeometryPrimitive primitive in body)
        {
            byte[] data = new byte[primitive.Words.Length * 4];
            for (int index = 0; index < primitive.Words.Length; index++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(index * 4), primitive.Words[index]);
            }
            attempts.Add(new(allocated, data.ToImmutableArray(), primitive.PhysicalWriteMask ?? Enumerable.Repeat(NativeBattleGfPacketByteState.Known, data.Length).ToImmutableArray(), primitive));
            allocated += data.Length;
        }
        return new(scratch.ToImmutableArray(), bytesWritten, new(attempts.ToImmutable(), allocated));
    }

    internal static NativeBattleModelPrimitiveBatch DrawCinematicBody(NativeBattleRawMesh mesh, ImmutableArray<NativeBattleActionMatrix> bones, NativeBattleCameraProjection projection, uint color, Span<byte> scratch, NativeBattleSummonColors colors, NativeBattleGeometryViewport viewport, int tableBaseBucket, short cue, NativeBattlePilotVisualIdentity? pilotIdentity)
    {
        NativeBattleModelPrimitiveBatch.Builder packets = new();
        _ = AppendCinematicBody(packets, mesh, bones, projection, color, scratch, colors, viewport, tableBaseBucket, cue, pilotIdentity);
        return packets.Freeze();
    }

    internal static int AppendCinematicBody(NativeBattleModelPrimitiveBatch.Builder packets, NativeBattleRawMesh mesh, ImmutableArray<NativeBattleActionMatrix> bones, NativeBattleCameraProjection projection, uint color, Span<byte> scratch, NativeBattleSummonColors colors, NativeBattleGeometryViewport viewport, int tableBaseBucket, short cue, NativeBattlePilotVisualIdentity? pilotIdentity)
    {
        NativeBattleProjectedVertex[] vertices = ProjectBody(mesh, bones, projection, viewport);
        if (WriteProjectedScratch(vertices, scratch) != scratch.Length)
        {
            throw new InvalidDataException("Native cinematic embedded projection did not publish its complete output records.");
        }
        NativeBattlePilotModelPose? pose = pilotIdentity is { } identity && NativeBattlePilotVisualGeometry.CanCaptureWorld(projection)
            ? NativeBattlePilotModelPose.Capture([mesh], bones, projection, identity, 1, false, true)
            : null;
        return NativeBattleRawGeometryPackets.AppendCinematicBodyPackets(packets, mesh.Polygons, vertices, color, tableBaseBucket, cue, colors, pose);
    }

    private static NativeBattleProjectedVertex[] ProjectBody(NativeBattleRawMesh mesh, ImmutableArray<NativeBattleActionMatrix> bones, NativeBattleCameraProjection projection, NativeBattleGeometryViewport viewport)
    {
        mesh.Validate();
        NativeBattleProjectedVertex[] vertices = new NativeBattleProjectedVertex[mesh.Vertices.Length];
        for (int index = 0; index < vertices.Length; index++)
        {
            NativeBattleRawVertex vertex = mesh.Vertices[index];
            if (vertex.Bone >= bones.Length)
            {
                throw new InvalidDataException("Native raw body lacks its selected bone matrix.");
            }
            vertices[index] = NativeBattleGeometryProjection.Project50F900(bones[vertex.Bone], vertex.Position, projection, viewport);
        }
        return vertices;
    }

    private static int WriteProjectedScratch(ReadOnlySpan<NativeBattleProjectedVertex> vertices, Span<byte> scratch)
    {
        int bytesWritten = checked(vertices.Length * 8);
        if (bytesWritten > scratch.Length)
        {
            throw new InvalidDataException("Native raw body projection leaves its supplied scratch allocation.");
        }
        for (int index = 0; index < vertices.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(scratch[(index * 8)..], vertices[index].Screen);
            BinaryPrimitives.WriteUInt32LittleEndian(scratch[(index * 8 + 4)..], vertices[index].DepthAndClip);
        }
        return bytesWritten;
    }
}
