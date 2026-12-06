using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Memoria.FF8.Runtime;

/// <summary>Complete posed model surfaces, independently of the polygons admitted to the native ordering table.</summary>
public sealed class NativeBattlePilotModelPose
{
    private readonly ImmutableArray<Surface> surfaces;

    private NativeBattlePilotModelPose(ImmutableArray<NativeBattleRawMesh> meshes, IReadOnlyList<NativeBattleActionMatrix> matrices, NativeBattleCameraProjection projection, NativeBattlePilotVisualIdentity identity, int meshFactor, bool resourceEpoch, bool continuous)
    {
        ImmutableArray<Surface>.Builder posed = ImmutableArray.CreateBuilder<Surface>(meshes.Length);
        for (int index = 0; index < meshes.Length; index++)
        {
            NativeBattleRawMesh mesh = meshes[index];
            NativeBattlePilotVisualIdentity selected = identity with { Primitive = unchecked(identity.Primitive * meshFactor + index), ResourceGeneration = resourceEpoch ? NativeBattlePilotVisualLifetimes.EpochFor(mesh) : identity.ResourceGeneration };
            ImmutableArray<Vector3>.Builder positions = ImmutableArray.CreateBuilder<Vector3>(mesh.Vertices.Length);
            foreach (NativeBattleRawVertex vertex in mesh.Vertices)
            {
                positions.Add(NativeBattlePilotVisualGeometry.CameraToWorld(NativeBattlePilotVisualGeometry.Transform(matrices[vertex.Bone], vertex.Position), projection));
            }
            posed.Add(new(this, selected, mesh.Polygons, positions.MoveToImmutable(), continuous));
        }
        surfaces = posed.MoveToImmutable();
    }

    internal static NativeBattlePilotModelPose Capture(ImmutableArray<NativeBattleRawMesh> meshes, IReadOnlyList<NativeBattleActionMatrix> matrices, NativeBattleCameraProjection projection, NativeBattlePilotVisualIdentity identity, int meshFactor, bool resourceEpoch, bool continuous)
    {
        return new(meshes, matrices, projection, identity, meshFactor, resourceEpoch, continuous);
    }

    internal ImmutableArray<Surface> Surfaces => surfaces;

    public IEnumerable<NativeBattlePilotGeometryReference> Geometry()
    {
        foreach (Surface surface in surfaces)
        {
            for (int polygon = 0; polygon < surface.Polygons.Length; polygon++)
            {
                yield return new(surface, polygon);
            }
        }
    }

    /// <summary>Exposes complete posed meshes without enumerating their authored polygons.</summary>
    public IEnumerable<NativeBattlePilotPoseSurface> GeometrySurfaces()
    {
        foreach (Surface surface in surfaces)
        {
            yield return new(surface);
        }
    }

    internal ImmutableArray<Vector3> Positions(int mesh) => surfaces[mesh].Positions;
    internal NativeBattlePilotGeometryReference RetainPolygon(int mesh, int polygon) => new(surfaces[mesh], polygon, retainModelPose: true);

    internal sealed record Surface(NativeBattlePilotModelPose ModelPose, NativeBattlePilotVisualIdentity Identity, ImmutableArray<NativeBattleRawPolygon> Polygons, ImmutableArray<Vector3> Positions, bool Continuous)
    {
        internal Vector3 Corner(int polygon, int corner)
        {
            int selector = BinaryPrimitives.ReadUInt16LittleEndian(Polygons[polygon].Bytes.AsSpan()[(corner * 2)..]);
            return Positions[corner == 0 ? selector & 0xFFF : selector];
        }
    }
}

/// <summary>Immutable authored order and geometry within one posed surface.</summary>
public readonly struct NativeBattlePilotPoseSurface : IEquatable<NativeBattlePilotPoseSurface>
{
    public const int PolygonSlots = 65537;
    private readonly NativeBattlePilotModelPose.Surface surface;

    internal NativeBattlePilotPoseSurface(NativeBattlePilotModelPose.Surface surface)
    {
        this.surface = surface;
    }

    public NativeBattlePilotVisualIdentity Identity => surface.Identity;
    public int PolygonCount => surface.Polygons.Length;
    public ReadOnlySpan<Vector3> VertexPositions => surface.Positions.AsSpan();

    public bool Equals(NativeBattlePilotPoseSurface other) => ReferenceEquals(surface, other.surface);
    public override bool Equals(object? obj) => obj is NativeBattlePilotPoseSurface other && Equals(other);
    public override int GetHashCode() => surface is null ? 0 : RuntimeHelpers.GetHashCode(surface);

    internal bool SharesTopology(NativeBattlePilotPoseSurface other) => surface.Polygons == other.surface.Polygons && surface.Positions.Length == other.surface.Positions.Length;
    internal ReadOnlyMemory<byte> PolygonVertexSelectors(int polygon) => surface.Polygons[polygon].Bytes.AsMemory();

    public NativeBattlePilotGeometryReference ReadPolygon(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)PolygonCount, nameof(index));
        return new(surface, index);
    }
}
