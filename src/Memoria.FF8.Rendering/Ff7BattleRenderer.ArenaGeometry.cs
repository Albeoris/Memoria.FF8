using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed record Ff7BattleArenaFace(NativeBattleArenaPrimitiveId Id, Vector3 A, Vector3 B, Vector3 C, NativeBattleForeignSurface Surface);
public sealed record Ff7BattleArenaGeometry(ImmutableArray<Ff7BattleArenaFace> Faces);

public sealed partial class Ff7BattleRenderer
{
    private static readonly ConditionalWeakTable<Ff7BattleArenaResources, Ff7BattleArenaGeometry> ArenaGeometry = new();
    private static readonly ConditionalWeakTable<Ff7BattleArenaResources, Ff7BattleArenaGeometry> ArenaGeometryWithoutGroundDepth = new();

    /// <summary>Original stage primitives in host world coordinates, with stable source identities and resolved materials.</summary>
    public Ff7BattleArenaGeometry CaptureArenaGeometry() => (groundDepthEnabled ? ArenaGeometry : ArenaGeometryWithoutGroundDepth).GetValue(arena, _ => BuildArenaGeometry());

    private Ff7ModelMaterialState BeginArenaMaterial()
    {
        return new() { Cull = true, DepthTest = groundDepthEnabled, DepthWrite = groundDepthEnabled };
    }

    private void EndArenaPart(Ff7ModelMaterialState material, int index)
    {
        if (index == 0 && !groundDepthEnabled)
        {
            material.DepthTest = true;
            material.DepthWrite = true;
        }
    }

    private Ff7BattleArenaGeometry BuildArenaGeometry()
    {
        ImmutableArray<Ff7BattleArenaFace>.Builder faces = ImmutableArray.CreateBuilder<Ff7BattleArenaFace>();
        Ff7ModelMaterialState material = BeginArenaMaterial();
        for (int partIndex = 0; partIndex < arena.Geometry.Count; partIndex++)
        {
            PcPolygonModel model = arena.Geometry[partIndex].Polygon;
            if (model.Groups.Count != model.RenderStates.Count)
            {
                throw new InvalidDataException("FFVII battle P groups require their original material records.");
            }
            for (int groupIndex = 0; groupIndex < model.Groups.Count; groupIndex++)
            {
                PcModelGroup group = model.Groups[groupIndex];
                PcRenderState state = model.GetRenderState(groupIndex);
                material.Apply(state);
                PixelImage? image = null;
                if (group.TexturesUsed != 0)
                {
                    image = BattleModelTexture(arenaTextures[group.TextureNumber], group.TextureNumber, null);
                }
                NativeBattleForeignRenderMaterial surfaceMaterial = new(new(image, material.Blend, material.DepthTest ? TriangleDepthComparison.GreaterEqual : TriangleDepthComparison.Always, material.DepthWrite, material.AlphaReference, material.Sampler) { PreserveTargetAlpha = false, TextureSelectsAlpha = false }, material.Cull);
                for (int polygonIndex = group.PolygonStart; polygonIndex < group.PolygonStart + group.PolygonCount; polygonIndex++)
                {
                    PcModelPolygon polygon = model.Polygons[polygonIndex];
                    Vector4 first = Color(polygon.A);
                    NativeBattleForeignSurface surface = new(surfaceMaterial, [Uv(polygon.A), Uv(polygon.B), Uv(polygon.C)], [first, material.Gouraud ? Color(polygon.B) : first, material.Gouraud ? Color(polygon.C) : first]);
                    faces.Add(new(new(partIndex, groupIndex, polygonIndex), Vertex(polygon.A), Vertex(polygon.B), Vertex(polygon.C), surface));
                }
                Vector3 Vertex(int local) => model.Vertices[group.VertexStart + local];
                Vector2 Uv(int local) => image is null ? default : model.TextureCoordinates[group.TextureCoordinateStart + local];
                Vector4 Color(int local)
                {
                    int vertex = group.VertexStart + local;
                    uint argb = vertex < model.VertexColors.Count ? model.VertexColors[vertex] : uint.MaxValue;
                    return new((argb >> 16 & 255) / 255f, (argb >> 8 & 255) / 255f, (argb & 255) / 255f, (argb >> 24) / 255f * state.VertexAlpha / 255f);
                }
            }
            EndArenaPart(material, partIndex);
        }
        return new(faces.ToImmutable());
    }

    private void DrawArena(ITriangleRenderer renderer, CameraView view, ModelColorBlend? stageTint = null, CrossoverNativeStageColor? guestStageColor = null, IReadOnlySet<NativeBattleArenaPrimitiveId>? suppressed = null, Ff7BattlePrimaryState? primary = null)
    {
        Ff7ModelMaterialState material = BeginArenaMaterial();
        int[] offsets = PrepareArenaCameraPositions(view);
        bool finalStage = arena.StageData.Span is [4, ..];
        Ff7BattleFinalStage stage = primary?.FinalStage ?? default;
        bool hideBackdrop = false;
        if (primary is not null)
        {
            for (int i = 0; i < primary.Slots.Count; i++)
            {
                if (primary.Slots[i] is Ff7BattlePrimaryTypoon { Age: >= 331 and <= 404 })
                {
                    hideBackdrop = true;
                    break;
                }
            }
        }
        int partCount = finalStage ? Ff7BattleFinalStage.PartCount : arena.Geometry.Count;
        for (int i = 0; i < partCount; i++)
        {
            int partIndex = finalStage ? stage.PartIndex(i) : i;
            if (partIndex < 0 || hideBackdrop && partIndex is >= 1 and <= 3)
            {
                continue;
            }
            PcPolygonModel model = arena.Geometry[partIndex].Polygon;
            ReadOnlyMemory<Vector3> positions = arenaCameraPositions.AsMemory(offsets[partIndex], model.Vertices.Count);
            if (finalStage && partIndex == 7)
            {
                short roll = stage.Angles(primary?.Tick ?? -1).Z;
                WriteCameraPositions(model, FinalStageTransform(roll), view, arenaCameraPositions.AsSpan(offsets[partIndex], model.Vertices.Count));
            }
            DrawModel(renderer, model, arenaTextures, Matrix4x4.Identity, view, material, colorBlend: stageTint, guestStageColor: guestStageColor, arenaPart: partIndex, suppressedArenaPrimitives: suppressed, cameraPositions: positions);
            EndArenaPart(material, partIndex);
        }
    }

    /// <summary>Submits only the original arena into an independently selected render target and camera.</summary>
    public void RenderArena(ITriangleRenderer renderer, int width, int height, SceneCameraPlacement camera)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        CameraView view = CameraView.Create(camera, width, height);
        renderer.Begin(width, height, new Vector4(0, 0, 0, 1), 0);
        try
        {
            DrawArena(renderer, view);
        }
        finally
        {
            renderer.End();
        }
    }
}
