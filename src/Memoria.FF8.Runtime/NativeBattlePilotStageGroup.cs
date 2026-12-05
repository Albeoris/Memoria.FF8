using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF8.Runtime;

/// <summary>A completed stage group's authored surfaces, independent of the native ordering table's visibility decisions.</summary>
public sealed class NativeBattlePilotStageGroup
{
    internal const uint StageRenderer = 0x500FD0;
    private readonly int group;
    private readonly NativeBattlePilotModelPose pose;
    private readonly uint color;
    private readonly short? colorDepth;
    private readonly int baseBucket;
    private readonly byte depthShift;
    private readonly NativeBattleSummonColors? colors;

    internal NativeBattlePilotStageGroup(int group, NativeBattlePilotModelPose pose, uint color, short? colorDepth, int baseBucket, byte depthShift, NativeBattleSummonColors? colors)
    {
        this.group = group;
        this.pose = pose;
        this.color = color;
        this.colorDepth = colorDepth;
        this.baseBucket = baseBucket;
        this.depthShift = depthShift;
        this.colors = colors;
    }

    public static bool IsStagePolygon(NativeBattleLogicalCommandReference command)
    {
        return command.SceneCapture is null && command.Pilot.Identity.Bank == StageRenderer && command.TextureSourceOwner is not null;
    }

    public bool CanSample(NativeBattlePilotStageGroup next)
    {
        if (group != next.group || pose.Surfaces.Length != next.pose.Surfaces.Length)
        {
            return false;
        }
        for (int mesh = 0; mesh < pose.Surfaces.Length; mesh++)
        {
            if (pose.Surfaces[mesh].Identity != next.pose.Surfaces[mesh].Identity)
            {
                return false;
            }
        }
        return true;
    }

    public bool HasSamePositions(NativeBattlePilotStageGroup next)
    {
        if (pose.Surfaces.Length != next.pose.Surfaces.Length)
        {
            return false;
        }
        for (int mesh = 0; mesh < pose.Surfaces.Length; mesh++)
        {
            if (!pose.Surfaces[mesh].Positions.AsSpan().SequenceEqual(next.pose.Surfaces[mesh].Positions.AsSpan()))
            {
                return false;
            }
        }
        return true;
    }

    public void Sample(NativeBattlePilotStageGroup next, float alpha, NativeBattlePilotProjector projector, ushort focalLength, BattleSceneVisibleArea visibleArea, string textureSourceOwner, IReadOnlySet<NativeBattlePilotVisualIdentity> retained, HashSet<NativeBattlePilotVisualIdentity> visible, List<NativeBattleLogicalCommandReference> additional)
    {
        Span<uint> words = stackalloc uint[10];
        Span<int> depths = stackalloc int[4];
        Span<BattleSceneScreenPoint> coordinates = stackalloc BattleSceneScreenPoint[4];
        int maxVertices = 0;
        foreach (NativeBattlePilotModelPose.Surface surface in pose.Surfaces)
        {
            maxVertices = Math.Max(maxVertices, surface.Positions.Length);
        }
        NativeBattleProjectedVertex[] projected = ArrayPool<NativeBattleProjectedVertex>.Shared.Rent(maxVertices);
        BattleSceneScreenPoint[] points = ArrayPool<BattleSceneScreenPoint>.Shared.Rent(maxVertices);
        try
        {
            for (int mesh = 0; mesh < pose.Surfaces.Length; mesh++)
            {
                NativeBattlePilotModelPose.Surface earlier = pose.Surfaces[mesh];
                ImmutableArray<Vector3> later = next.pose.Surfaces[mesh].Positions;
                int count = earlier.Positions.Length;
                for (int vertex = 0; vertex < count; vertex++)
                {
                    Vector3 world = alpha == 0 ? earlier.Positions[vertex] : Vector3.Lerp(earlier.Positions[vertex], later[vertex], alpha);
                    Vector3 screen = projector.Project(world);
                    int depth = NativeBattlePoseMatrices.RoundNative(screen.Z);
                    int x = NativeBattlePoseMatrices.RoundNative(screen.X);
                    int y = NativeBattlePoseMatrices.RoundNative(screen.Y);
                    points[vertex] = new(x, y);
                    uint flags = NativeBattleGeometryProjection.IsNearClipped(depth, focalLength) ? 0x20000u : 0;
                    projected[vertex] = new(unchecked((ushort)x) | unchecked((uint)y << 16), flags | unchecked((ushort)depth));
                }
                IReadOnlyList<NativeBattleProjectedVertex> projectedSpan = new ArraySegment<NativeBattleProjectedVertex>(projected, 0, count);
                IReadOnlyList<BattleSceneScreenPoint> pointSpan = new ArraySegment<BattleSceneScreenPoint>(points, 0, count);
                for (int polygonIndex = 0; polygonIndex < earlier.Polygons.Length; polygonIndex++)
                {
                    NativeBattleRawPolygon polygon = earlier.Polygons[polygonIndex];
                    if (!NativeBattleGeometryPackets.TryBuildRaw50FDF0(polygon.Bytes.AsSpan(), projectedSpan, polygon.Quad, color, baseBucket, depthShift, colorDepth, colors, pointSpan, words, depths, coordinates, out int bucket, visibleArea))
                    {
                        continue;
                    }
                    var identity = earlier.Identity with { Primitive = unchecked(earlier.Identity.Primitive * 65537 + polygonIndex) };
                    if (retained.Contains(identity))
                    {
                        visible.Add(identity);
                        continue;
                    }
                    int corners = polygon.Quad ? 4 : 3;
                    byte opcode = (byte)(words[1] >> 24);
                    Vector3 Corner(int corner)
                    {
                        ushort selector = BinaryPrimitives.ReadUInt16LittleEndian(polygon.Bytes.AsSpan()[(corner * 2)..]);
                        int vertex = corner == 0 ? selector & 0xFFF : selector;
                        return alpha == 0 ? earlier.Positions[vertex] : Vector3.Lerp(earlier.Positions[vertex], later[vertex], alpha);
                    }
                    // The presentation-only reference retains the authored order for equal depth buckets.
                    additional.Add(new NativeBattleLogicalCommand(new("stage", 0, identity.Primitive * sizeof(uint)), 1, opcode, ImmutableArray.Create(words.Slice(1, polygon.Quad ? 9 : 7)), 0, ImmutableArray.Create(depths), null)
                    {
                        OrderingBucket = bucket,
                        ProjectedCoordinates = ImmutableArray.Create(coordinates[..corners]),
                        TextureSourceOwner = textureSourceOwner,
                        PilotGeometry = new(identity, Corner(0), Corner(1), Corner(2), polygon.Quad ? Corner(3) : default, (byte)corners, false)
                    });
                }
            }
        }
        finally
        {
            ArrayPool<NativeBattleProjectedVertex>.Shared.Return(projected);
            ArrayPool<BattleSceneScreenPoint>.Shared.Return(points);
        }
    }
}
