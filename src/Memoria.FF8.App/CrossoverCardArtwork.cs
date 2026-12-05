using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.GameUi;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Frames the complete original battle model in the transparent artwork area of a card face.</summary>
internal sealed class CrossoverCardArtwork : IDisposable
{
    private readonly LgpArchive archive;
    private readonly Dictionary<int, PixelImage?> fronts = [];

    public CrossoverCardArtwork(Ff7Installation installation)
    {
        archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
    }

    public PixelImage? Read(CrossoverCardKey key)
    {
        if (!fronts.TryGetValue(key.EnemyId, out PixelImage? image))
        {
            try
            {
                image = Render(key);
            }
            catch (Exception exception) when (exception is FileNotFoundException or InvalidDataException or NotSupportedException or ArgumentOutOfRangeException)
            {
                image = null;
            }
            fronts.Add(key.EnemyId, image);
        }
        return image;
    }

    private PixelImage Render(CrossoverCardKey key)
    {
        string name = Ff7BattleAnimationResources.ModelPrefix(key.EnemyId, enemy: true);
        Ff7BattleActorGeometry geometry = Ff7BattleRenderer.ForActorModel(archive).CaptureActorGeometry(new(name, Vector3.Zero, 0, 0, 0));
        BattleCameraBasis camera = BattleCameraBasis.Create(new(new Vector3(0.54f, -0.16f, -1), Vector3.Zero));
        Vector3[] posed = geometry.Vertices.Select(camera.Transform).ToArray();
        Vector3[] visibleVertices = geometry.Faces.SelectMany(face => face.VertexIndices).Distinct().Select(index => posed[index]).ToArray();
        if (visibleVertices.Length == 0)
        {
            throw new InvalidDataException("The selected FFVII enemy has no visible battle model polygons.");
        }
        Vector3 lower = visibleVertices.Aggregate(Vector3.Min);
        Vector3 upper = visibleVertices.Aggregate(Vector3.Max);
        Vector3 span = upper - lower;
        if (span.X <= 0 || span.Y <= 0)
        {
            throw new InvalidDataException("The selected FFVII enemy has no two-dimensional card bounds.");
        }
        int size = CardFaceComposer.Size;
        Vector3 center = (upper + lower) / 2;
        float scale = Math.Min(size * 0.87f / span.X, size * 0.67f / span.Y);
        Vector2 anchor = new(size * 0.52f, size * 0.60f);
        Vector2 Position(Vector3 vertex) => anchor + new Vector2(vertex.X - center.X, center.Y - vertex.Y) * scale;

        CatalogPreviewPresentation.PreviewRaster raster = new(preserveTransparentBackground: true);
        raster.Begin(size, size, Vector4.Zero, clearDepth: float.PositiveInfinity);
        foreach (bool transparent in new[] { false, true })
        {
            foreach (Ff7BattleActorFace face in geometry.Faces)
            {
                if (face.Surface is not { Material: NativeBattleForeignRenderMaterial state } surface || (state.Material.Blend != TriangleBlend.Replace) != transparent)
                {
                    continue;
                }
                TriangleVertex a = Vertex(0);
                TriangleVertex b = Vertex(1);
                TriangleVertex c = Vertex(2);
                Vector2 ab = b.Position - a.Position;
                Vector2 ac = c.Position - a.Position;
                if (!state.Cull || ab.X * ac.Y >= ab.Y * ac.X)
                {
                    raster.Draw(a, b, c, state.Material);
                }

                TriangleVertex Vertex(int corner)
                {
                    Vector3 vertex = posed[face.VertexIndices[corner]];
                    return new(Position(vertex), vertex.Z, 1, surface.Uv[corner], surface.Colors[corner]);
                }
            }
        }
        raster.End();
        PixelImage image = raster.Image;
        for (int index = 0; index < image.Pixels.Length; index++)
        {
            Rgba32 color = image.Pixels[index];
            if (color.A > 0)
            {
                image.Pixels[index] = color with { R = Tone(color.R), G = Tone(color.G), B = Tone(color.B) };
            }
        }
        return image;

        static byte Tone(byte channel) => (byte)MathF.Round(255 * MathF.Pow(channel / 255f, 0.72f));
    }

    public void Dispose() => archive.Dispose();
}
