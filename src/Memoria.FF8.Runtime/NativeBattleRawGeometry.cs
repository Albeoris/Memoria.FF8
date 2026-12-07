using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleRawVertexGroup(ushort Bone, short Count, ImmutableArray<byte> Bytes);

public sealed record NativeBattleRawVertex(NativeBattleVector Position, ushort Bone);
public sealed record NativeBattleRawPolygon(bool Quad, ImmutableArray<byte> Bytes);
public sealed record NativeBattleRawMesh(ImmutableArray<NativeBattleRawVertex> Vertices, ImmutableArray<NativeBattleRawPolygon> Polygons)
{
    private static readonly ConditionalWeakTable<NativeBattleRawMesh, object> Validated = new();
    private static readonly object ValidShape = new();

    public ImmutableArray<NativeBattleRawVertexGroup>? PackedVertexGroups { get; init; }
    public int? StageGroup { get; init; }
    public ImmutableArray<short>? BoneGroups { get; init; }

    public void Validate()
    {
        _ = Validated.GetValue(this, ValidateShape);
    }

    private static object ValidateShape(NativeBattleRawMesh mesh)
    {
        if (mesh.Vertices.IsDefault || mesh.Polygons.IsDefault || mesh.Vertices.Any(vertex => vertex is null) || mesh.Polygons.Any(polygon => polygon is null || polygon.Bytes.IsDefault || polygon.Bytes.Length != (polygon.Quad ? 20 : 16) && polygon.Bytes.Length != (polygon.Quad ? 24 : 20)))
        {
            throw new InvalidDataException("Native geometry requires bounded original vertex groups and all original polygon bytes.");
        }
        return ValidShape;
    }
}

public sealed partial record NativeBattleGraphicsResource
{
    public bool GeometryRelocated507550 { get; init; }
    public ImmutableArray<NativeBattleRawMesh>? Geometry { get; init; }
    public ImmutableArray<NativeBattleRawMesh>? LinkedGeometry { get; init; }
    public bool? LinkedGeometryUsesBodySkeleton { get; init; }
    public NativeBattleEffectHeapAllocation? LinkedTexturePack { get; init; }
}

public sealed record NativeBattleLinkedModelTransform(NativeBattleVector Rotation, NativeBattleVector Position);

public sealed partial record NativeBattleGraphicsModel
{
    public NativeBattleModelTextureBinding? LinkedTextureSlots { get; init; }
    public int? LinkedTextureResourceIndex { get; init; }
    public NativeBattleLinkedModelTransform? LinkedTransform { get; init; }
    public NativeBattleActionMatrix? GeometryWorldMatrix { get; init; }
}

public sealed partial record NativeBattleStageSource
{
    public ImmutableArray<NativeBattleRawMesh>? Geometry { get; init; }
}
