using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Albeoris.Games.FF8.Imaging.Map;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Rendering;

public sealed partial class FieldRenderer
{
    private readonly List<EditorActorFace> editorActorFaces = [];

    public bool CaptureEditorPicking { get; set; }

    private void RecordEditorActorFace(int actor, ModelFace face, int a, int b, int c, PixelImage texture, Vector2 textureScale)
    {
        ProjectedPoint first = projected[face.Vertices[a]];
        ProjectedPoint second = projected[face.Vertices[b]];
        ProjectedPoint third = projected[face.Vertices[c]];
        if (!OutsideWorldDepth(first.Depth) && !OutsideWorldDepth(second.Depth) && !OutsideWorldDepth(third.Depth))
        {
            editorActorFaces.Add(new(actor, first, second, third, face.TextureCoordinates[a] * textureScale, face.TextureCoordinates[b] * textureScale, face.TextureCoordinates[c] * textureScale, texture));
        }
    }

    /// <summary>Finds the nearest submitted actor triangle under a point in the presented field target.</summary>
    public int? PickEditorActor(Vector2 screen)
    {
        int[] actors = PickEditorActors(screen);
        return actors.Length == 0 ? null : actors[0];
    }

    /// <summary>Finds submitted actors at a point in front-to-back order, using the presented backdrop for occlusion.</summary>
    public int[] PickEditorActors(Vector2 screen)
    {
        if (screen.X < clipLeft || screen.X >= clipRight || screen.Y < clipTop || screen.Y >= clipBottom)
        {
            return [];
        }
        Dictionary<int, float> samples = [];
        float backdrop = InspectionCamera is null ? PickEditorBackdropDepth(screen) : float.PositiveInfinity;
        foreach (EditorActorFace face in editorActorFaces)
        {
            float area = Edge(face.A, face.B, face.C.X, face.C.Y);
            if (!float.IsFinite(area) || MathF.Abs(area) < 0.00001f)
            {
                continue;
            }
            float a = Edge(face.B, face.C, screen.X, screen.Y) / area;
            float b = Edge(face.C, face.A, screen.X, screen.Y) / area;
            float c = 1 - a - b;
            if (a < 0 || b < 0 || c < 0)
            {
                continue;
            }
            float first = OrthographicScene ? a : a / face.A.Depth;
            float second = OrthographicScene ? b : b / face.B.Depth;
            float third = OrthographicScene ? c : c / face.C.Depth;
            float weight = first + second + third;
            float depth = OrthographicScene ? a * face.A.Depth + b * face.B.Depth + c * face.C.Depth : 1 / weight;
            if (depth >= backdrop || depth >= samples.GetValueOrDefault(face.Actor, float.PositiveInfinity))
            {
                continue;
            }
            Vector2 uv = (face.UvA * first + face.UvB * second + face.UvC * third) / weight;
            if (SampleTexture(face.Texture, uv).A == 0)
            {
                continue;
            }
            samples[face.Actor] = depth;
        }
        return samples.OrderBy(sample => sample.Value).Select(sample => sample.Key).ToArray();
    }

    private float PickEditorBackdropDepth(Vector2 screen)
    {
        float nearest = float.PositiveInfinity;
        foreach (TileRaster raster in visibleBackground)
        {
            if (raster.Depth >= nearest || screen.X < raster.Origin.X || screen.X >= raster.End.X || screen.Y < raster.Origin.Y || screen.Y >= raster.End.Y || screen.X < raster.Clip.X || screen.X >= raster.Clip.Z || screen.Y < raster.Clip.Y || screen.Y >= raster.Clip.W || UsesSubtractivePalette(raster.Tile))
            {
                continue;
            }
            PixelImage image = ResolveBackgroundImage(raster.Tile);
            Vector2 pixel = (screen - raster.Origin) / raster.SamplingSize * new Vector2(image.Width, image.Height);
            int x = Math.Clamp((int)pixel.X, 0, image.Width - 1);
            int y = Math.Clamp((int)pixel.Y, 0, image.Height - 1);
            byte alpha = image.Pixels[y * image.Width + x].A;
            if (alpha != 0 && (!raster.Tile.Blend || raster.Tile.BlendMode == MapBlendMode.None || alpha >= 192))
            {
                nearest = raster.Depth;
            }
        }
        return nearest;
    }

    private readonly record struct EditorActorFace(int Actor, ProjectedPoint A, ProjectedPoint B, ProjectedPoint C, Vector2 UvA, Vector2 UvB, Vector2 UvC, PixelImage Texture);
}
