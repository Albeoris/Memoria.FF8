using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Albeoris.Games.FF8.Imaging.Map;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Rendering;

public sealed partial class FieldRenderer
{
    private enum DeferredKind : byte
    {
        Tile,
        InspectionTile,
        Model,
        Shadow,
        Particle,
        Spark,
        GpuTriangle
    }

    private readonly record struct DeferredDraw(float Depth, int Sequence, DeferredKind Kind, int Index) : IComparable<DeferredDraw>
    {
        public int CompareTo(DeferredDraw other)
        {
            int depthOrder = other.Depth.CompareTo(Depth);
            return depthOrder != 0 ? depthOrder : Sequence.CompareTo(other.Sequence);
        }
    }

    private readonly record struct DeferredInspectionTile(TileRaster Raster, Vector3 Shade, InspectionBackdropQuad Quad);
    private readonly record struct DeferredModelTriangle(ProjectedPoint A, ProjectedPoint B, ProjectedPoint C, Vector2 UvA, Vector2 UvB, Vector2 UvC, PixelImage Texture, Vector3 Color, Vector4? ColorA, Vector4? ColorB, Vector4? ColorC);
    private readonly record struct DeferredShadowTriangle(ProjectedPoint A, ProjectedPoint B, ProjectedPoint C, byte Level);
    private readonly record struct DeferredParticle(ProjectedPoint A, ProjectedPoint B, ProjectedPoint C, ProjectedPoint D, Vector2 UvA, Vector2 UvB, Vector2 UvC, Vector2 UvD, PixelImage Texture, Vector3 Color, MapBlendMode Blend);
    private readonly record struct DeferredSpark(ProjectedPoint A, ProjectedPoint B, ProjectedPoint C, ProjectedPoint D, Vector3 Head, Vector3 Tail, float Depth);
    private readonly record struct DeferredGpuTriangle(TriangleVertex A, TriangleVertex B, TriangleVertex C, TriangleMaterial Material);

    private sealed class DeferredBuffer<T>(DeferredKind kind) : List<T>
    {
        public DeferredKind Kind { get; } = kind;
    }

    // Keep sort keys small. Each phase owns its payloads until that phase has submitted.
    private readonly List<DeferredDraw> deferredDraws = [];
    private readonly DeferredBuffer<TileRaster> deferredTiles = new(DeferredKind.Tile);
    private readonly DeferredBuffer<DeferredInspectionTile> deferredInspectionTiles = new(DeferredKind.InspectionTile);
    private readonly DeferredBuffer<DeferredModelTriangle> deferredModelTriangles = new(DeferredKind.Model);
    private readonly DeferredBuffer<DeferredShadowTriangle> deferredShadowTriangles = new(DeferredKind.Shadow);
    private readonly DeferredBuffer<DeferredParticle> deferredParticles = new(DeferredKind.Particle);
    private readonly DeferredBuffer<DeferredSpark> deferredSparks = new(DeferredKind.Spark);
    private readonly List<DeferredSpark> revealedSparks = [];
    private readonly DeferredBuffer<DeferredGpuTriangle> deferredGpuTriangles = new(DeferredKind.GpuTriangle);
    private bool deferredDrawsOutOfOrder;

    private void QueueDraw<T>(DeferredBuffer<T> payloads, float depth, T payload)
    {
        if (!deferredDrawsOutOfOrder && deferredDraws.Count != 0 && deferredDraws[^1].Depth.CompareTo(depth) < 0)
        {
            deferredDrawsOutOfOrder = true;
        }
        deferredDraws.Add(new(depth, deferredDraws.Count, payloads.Kind, payloads.Count));
        payloads.Add(payload);
    }

    private void FlushDeferredDraws()
    {
        if (deferredDraws.Count == 0)
        {
            return;
        }

        if (deferredDrawsOutOfOrder)
        {
            deferredDraws.Sort();
        }
        foreach (DeferredDraw draw in deferredDraws)
        {
            switch (draw.Kind)
            {
                case DeferredKind.Tile:
                    DrawTile(deferredTiles[draw.Index], translucentPass: true);
                    break;
                case DeferredKind.InspectionTile:
                    DeferredInspectionTile tile = deferredInspectionTiles[draw.Index];
                    DrawGpuTile(tile.Raster, tile.Shade, true, tile.Quad);
                    break;
                case DeferredKind.Model:
                    DeferredModelTriangle model = deferredModelTriangles[draw.Index];
                    Triangle(model.A, model.B, model.C, model.UvA, model.UvB, model.UvC, model.Texture, model.Color, true, model.ColorA, model.ColorB, model.ColorC);
                    break;
                case DeferredKind.Shadow:
                    DeferredShadowTriangle shadow = deferredShadowTriangles[draw.Index];
                    DrawShadowTriangle(shadow.A, shadow.B, shadow.C, shadow.Level);
                    break;
                case DeferredKind.Particle:
                    DrawFieldParticle(deferredParticles[draw.Index], transparentPass: true);
                    break;
                case DeferredKind.Spark:
                    DrawSpark(deferredSparks[draw.Index], revealed: false);
                    break;
                case DeferredKind.GpuTriangle:
                    DeferredGpuTriangle triangle = deferredGpuTriangles[draw.Index];
                    TriangleRenderer!.Draw(triangle.A, triangle.B, triangle.C, triangle.Material);
                    break;
                default:
                    throw new InvalidOperationException("Unknown deferred field primitive.");
            }
        }
        ClearDeferredDraws();
    }

    private void ClearDeferredDraws()
    {
        deferredDrawsOutOfOrder = false;
        deferredDraws.Clear();
        deferredTiles.Clear();
        deferredInspectionTiles.Clear();
        deferredModelTriangles.Clear();
        deferredShadowTriangles.Clear();
        deferredParticles.Clear();
        deferredSparks.Clear();
        deferredGpuTriangles.Clear();
    }

    private void DrawFieldParticle(in DeferredParticle particle, bool transparentPass)
    {
        DrawFieldParticleTriangle(particle.A, particle.B, particle.C, particle.UvA, particle.UvB, particle.UvC, particle.Texture, particle.Color, particle.Blend, transparentPass);
        DrawFieldParticleTriangle(particle.B, particle.D, particle.C, particle.UvB, particle.UvD, particle.UvC, particle.Texture, particle.Color, particle.Blend, transparentPass);
    }

    private void DrawSpark(in DeferredSpark spark, bool revealed)
    {
        // 474D90 emits five untextured Gouraud quads, draw mode1.
        DrawSparkTriangle(spark.A, spark.B, spark.C, spark.Head, spark.Head, spark.Tail, spark.Depth, revealed);
        DrawSparkTriangle(spark.B, spark.D, spark.C, spark.Head, spark.Tail, spark.Tail, spark.Depth, revealed);
    }
}
