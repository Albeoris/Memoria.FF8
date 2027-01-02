using System.Numerics;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

internal sealed record CrossoverBattleBody(CrossoverActorMesh Mesh, Matrix4x4 Transform)
{
    internal static CrossoverBattleBody Capture(CrossoverActorMesh mesh, NativeBattleActionMatrix world, NativeBattleEffectLocalBounds bounds)
    {
        // The recording worker can still be using an older pose when the next callback reskins the same model.
        CrossoverActorPart[] frozen = mesh.Parts.Select(part => part with { Positions = (Vector3[])part.Positions.Clone() }).ToArray();
        Matrix4x4 placement = mesh.Fit(bounds.Maximum.Y - bounds.Minimum.Y) * NativeBattlePilotVisualGeometry.ViewMatrix(world);
        return new(mesh with { Parts = frozen }, placement);
    }
}

public sealed partial class BattleRenderer
{
    internal IReadOnlyDictionary<string, CrossoverBattleBody>? AppearanceBodies { get; set; }
    internal NativeBattleCameraProjection? AppearanceProjection { get; set; }

    private void DrawAppearanceBody(string id, CrossoverBattleBody actor, NativeBattlePrimitiveDepthState state, in NativeBattleLogicalCommandView command, NativeBattlePrimitiveDrawMode mode, float opacity)
    {
        NativeBattlePilotProjector projector = activePilotInterval is null
            ? NativeBattlePilotVisualGeometry.PrepareProjector(AppearanceProjection ?? throw new InvalidDataException("A mapped battle character requires the current camera projection."))
            : pilotProjector;
        NativeBattlePrimitiveViewportProjector viewport = new(ProjectionBounds, command.Flags20, mode);
        float unit = (command.Flags20 & 1) == 0 ? 1 : 0.125f;
        int bucket = command.OrderingBucket ?? throw new InvalidDataException("A battle character requires its ordering bucket.");
        Span<int> depths = stackalloc int[4];
        depths.Fill(1);
        Span<NativeBattlePrimitiveDepthVertex> projectedDepths = stackalloc NativeBattlePrimitiveDepthVertex[4];
        foreach (CrossoverActorPart part in actor.Mesh.Parts)
        {
            var vertices = new PrimitiveVertex[part.Positions.Length];
            for (int first = 0; first < vertices.Length; first += 4)
            {
                int count = Math.Min(4, vertices.Length - first);
                for (int i = 0; i < count; i++)
                {
                    int index = first + i;
                    Vector3 point = projector.Project(Vector3.Transform(part.Positions[index], actor.Transform));
                    Vector2 screen = viewport.Project(point.X * unit, point.Y * unit);
                    Vector4 tint = part.Color(index) * 255;
                    depths[i] = Math.Max(1, (int)point.Z);
                    vertices[index] = new(screen.X, screen.Y, point.Z, 1, part.Uvs[index], new Vector3(tint.X, tint.Y, tint.Z), tint.W);
                }
                state.Project461220(bucket, true, command.Flags20, depths, projectedDepths);
                for (int i = 0; i < count; i++)
                {
                    ref PrimitiveVertex vertex = ref vertices[first + i];
                    if (vertex.Z > 0)
                    {
                        vertex = vertex with { Z = projectedDepths[i].Depth, ReciprocalW = projectedDepths[i].ReciprocalW };
                    }
                }
            }
            for (int i = 0; i < part.Indices.Length; i += 3)
            {
                PrimitiveVertex a = vertices[part.Indices[i]];
                PrimitiveVertex b = vertices[part.Indices[i + 1]];
                PrimitiveVertex c = vertices[part.Indices[i + 2]];
                if (a.Z <= 0 || b.Z <= 0 || c.Z <= 0)
                {
                    continue;
                }
                QueueNativePrimitive(a, b, c, part.Material.Texture, -1, 1, actorOpacity: opacity, grade: ColorGrade, sampler: part.Material.Sampler, authoredCutoff: part.Material.MinimumAlpha);
                ObserveActorTriangle(id, a, b, c);
            }
        }
    }
}
