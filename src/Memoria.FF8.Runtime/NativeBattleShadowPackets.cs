using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

/// <summary>5088A0's ten projected vertices, two draw-mode packets and eight-triangle shadow fan.</summary>
public static class NativeBattleShadowPackets
{
    private const int VertexCount = 10;
    private static readonly ImmutableArray<uint> BeginWords = [0x01000000, 0xE1000620];
    private static readonly ImmutableArray<uint> EndWords = [0x01000000, 0xE1000640];
    private static readonly ImmutableArray<byte> BeginData = Encode(BeginWords.AsSpan());
    private static readonly ImmutableArray<byte> EndData = Encode(EndWords.AsSpan());
    private static readonly ImmutableArray<int> ModeDepths = [0, 0, 0, 0];
    private static readonly ImmutableArray<NativeBattleGfPacketByteState> ModeMask = Enumerable.Repeat(NativeBattleGfPacketByteState.Known, 8).ToImmutableArray();
    private static readonly ImmutableArray<NativeBattleGfPacketByteState> TriangleMask = Enumerable.Repeat(NativeBattleGfPacketByteState.Known, 28).ToImmutableArray();

    public static ImmutableArray<NativeBattleGeometryPrimitive> Emit5088A0(IReadOnlyList<NativeBattleModuleProjectedVertex> vertices, uint color44, bool gouraudShadows, int tableBaseBucket, byte depthShift)
    {
        return EmitBatch5088A0(vertices, color44, gouraudShadows, tableBaseBucket, depthShift).Attempts.Where(attempt => attempt.Primitive is not null).Select(attempt => attempt.Primitive!).ToImmutableArray();
    }

    public static NativeBattleGfGeometryBatch EmitBatch5088A0(IReadOnlyList<NativeBattleModuleProjectedVertex> vertices, uint color44, bool gouraudShadows, int tableBaseBucket, byte depthShift, IReadOnlyList<Vector3>? pilotWorldVertices = null, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        if (vertices.Count != VertexCount)
        {
            throw new InvalidDataException("Native5088A0 requires its center and nine perimeter vertices.");
        }
        Span<NativeBattleModuleProjectedVertex> projected = stackalloc NativeBattleModuleProjectedVertex[VertexCount];
        for (int index = 0; index < projected.Length; index++)
        {
            projected[index] = vertices[index];
        }
        return EmitFan(projected, color44, gouraudShadows, tableBaseBucket, depthShift, pilotIdentity, pilotWorldVertices, null);
    }

    internal static NativeBattleGfGeometryBatch EmitActorBatch5088A0(NativeBattleShadowGeometry shape, NativeBattleCameraProjection projection, uint color44, bool gouraudShadows, int tableBaseBucket, byte depthShift, string actorId, NativeBattlePilotVisualIdentity? pilotIdentity, bool pilotScreenSpace, bool pilotContinuous)
    {
        if (shape.Vertices.Length != VertexCount)
        {
            throw new InvalidDataException("Native5088A0 requires its center and nine perimeter vertices.");
        }
        Span<NativeBattleModuleProjectedVertex> projected = stackalloc NativeBattleModuleProjectedVertex[VertexCount];
        for (int index = 0; index < projected.Length; index++)
        {
            projected[index] = NativeBattleModuleProjection.Project45FE10(shape.CameraMatrix, shape.Vertices[index], projection);
        }
        return EmitFan(projected, color44, gouraudShadows, tableBaseBucket, depthShift, pilotIdentity, null, new(shape, projection, actorId, pilotScreenSpace, pilotContinuous));
    }

    private readonly record struct ActorShadow(NativeBattleShadowGeometry Shape, NativeBattleCameraProjection Projection, string Id, bool ScreenSpace, bool Continuous);

    private static NativeBattleGfGeometryBatch EmitFan(ReadOnlySpan<NativeBattleModuleProjectedVertex> vertices, uint color44, bool gouraudShadows, int tableBaseBucket, byte depthShift, NativeBattlePilotVisualIdentity? pilotIdentity, IReadOnlyList<Vector3>? pilotWorldVertices, ActorShadow? actor)
    {
        uint flags = 0;
        foreach (NativeBattleModuleProjectedVertex vertex in vertices)
        {
            flags |= vertex.Flags;
        }
        if ((flags & 0x60000) != 0 || NativeBattleModulePackets.Nclip(vertices[0].Screen, vertices[1].Screen, vertices[2].Screen) < 0)
        {
            return new([], 0);
        }
        //56C880 returns SZ3>>2;5088A0 stores its lowWORD and uses an x86 byte shift count.
        int bucket = checked(tableBaseBucket + ((vertices[0].Depth >> 2) >> ((depthShift - 2) & 31)));
        uint color = gouraudShadows ? color44 : (color44 & 0xFF000000) | (color44 & 0xFEFEFE) >> 1;
        Span<Vector3> corners = stackalloc Vector3[VertexCount];
        if (actor is { } source && pilotIdentity.HasValue)
        {
            if (source.ScreenSpace || NativeBattlePilotVisualGeometry.CanCaptureWorld(source.Projection))
            {
                for (int index = 0; index < vertices.Length; index++)
                {
                    NativeBattleModuleProjectedVertex point = vertices[index];
                    corners[index] = source.ScreenSpace
                        ? new(unchecked((short)point.Screen), unchecked((short)(point.Screen >> 16)), point.Depth)
                        : NativeBattlePilotVisualGeometry.CameraToWorld(NativeBattlePilotVisualGeometry.Transform(source.Shape.CameraMatrix, source.Shape.Vertices[index]), source.Projection);
                }
            }
            else
            {
                pilotIdentity = null;
            }
        }

        ImmutableArray<NativeBattleGfGeometryAttempt>.Builder attempts = ImmutableArray.CreateBuilder<NativeBattleGfGeometryAttempt>(10);
        attempts.Add(new(0, BeginData, ModeMask, new(bucket, BeginWords, ModeDepths) { PresentationActorId = actor?.Id }));
        int allocated = BeginData.Length;
        int centerDepth = Depth(vertices[0]);
        uint edge = gouraudShadows ? 0 : color;
        Span<uint> words = stackalloc uint[7] { 0x06000000, color, vertices[0].Screen, edge, 0, edge, 0 };
        for (int triangle = 0; triangle < 8; triangle++)
        {
            int previous = triangle + 1;
            int current = triangle + 2;
            int previousDepth = Depth(vertices[previous]);
            int currentDepth = Depth(vertices[current]);
            words[4] = vertices[previous].Screen;
            words[6] = vertices[current].Screen;
            // Rejected triangles still write their complete candidate at the unchanged packet cursor.
            ImmutableArray<byte> data = Encode(words);
            if (centerDepth <= 0 || previousDepth <= 0 || currentDepth <= 0)
            {
                attempts.Add(new(allocated, data, TriangleMask, null));
                continue;
            }

            NativeBattlePilotVisualGeometry? pilot = null;
            if (pilotIdentity is { } identity)
            {
                identity = identity with { Primitive = unchecked(identity.Primitive * 397 + triangle) };
                if (actor is { } model)
                {
                    pilot = new(identity, corners[0], corners[previous], corners[current], default, 3, model.Continuous)
                    {
                        ScreenSpace = model.ScreenSpace,
                        DepthOffset = -300,
                        DepthQuantum = 4,
                        SourceDepths = new(centerDepth, previousDepth, currentDepth, 0),
                        UseSourceDepths = model.ScreenSpace || identity.Effect is 274 or 276
                    };
                }
                else if (pilotWorldVertices is not null)
                {
                    pilot = new(identity, pilotWorldVertices[0], pilotWorldVertices[previous], pilotWorldVertices[current], default, 3) { ProjectionScreenBounds = new(-8192, -8192, 8184, 8184), DepthQuantum = 4, DepthOffset = -300 };
                }
            }
            NativeBattleGeometryPrimitive primitive = new(bucket, ImmutableArray.Create(words), [centerDepth, previousDepth, currentDepth, 0]) { PresentationActorId = actor?.Id, PilotGeometry = pilot };
            attempts.Add(new(allocated, data, TriangleMask, primitive));
            allocated += data.Length;
        }
        attempts.Add(new(allocated, EndData, ModeMask, new(bucket, EndWords, ModeDepths) { PresentationActorId = actor?.Id }));
        return new(attempts.MoveToImmutable(), allocated + EndData.Length);
    }

    private static int Depth(NativeBattleModuleProjectedVertex vertex) => 4 * (vertex.Depth >> 2) - 300;

    private static ImmutableArray<byte> Encode(ReadOnlySpan<uint> words)
    {
        byte[] data = new byte[sizeof(uint) * words.Length];
        for (int index = 0; index < words.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(sizeof(uint) * index), words[index]);
        }
        return ImmutableCollectionsMarshal.AsImmutableArray(data);
    }
}
