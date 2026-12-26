using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    private MovieFrameTexture? movieTexture;
    private MovieBackground? maskOwner;
    private PixelImage? maskSheet;
    private int sheetIndex;
    private MovieProjection? displayedMovie;

    private readonly record struct MovieProjection(MovieState? Source, FieldCamera Camera, int Width, int Height)
    {
        public View Fit(int width, int height)
        {
            PixelBounds fit = ViewportLayout.Fit(Width, Height, width, height);
            Vector2 size = new(fit.Width, fit.Height);
            Vector2 center = new(Camera.Width * 0.5f, Camera.Height * 0.5f);
            return new View(Camera, center, new Vector2(fit.X, fit.Y) + size * 0.5f, size.X / Camera.Width) { HalfSize = size * 0.5f };
        }
    }

    public void ReleaseMovie()
    {
        displayedMovie = null;
        movieTexture = null;
        maskSheet = null;
        maskOwner = null;
    }

    public void DrawMovie(ITriangleRenderer target, FieldResources field, FieldState state, MovieBackground movie, int frame, ReadOnlySpan<byte> pixels, int movieWidth, int movieHeight, MovieFrameRevision revision, int width, int height)
    {
        ValidateSize(width, height);
        if (!ReferenceEquals(field, loaded))
        {
            LoadField(field);
        }
        FieldCamera camera = movie.Track.CameraAt(frame) ?? throw new InvalidDataException($"Missing camera for movie frame {frame}.");
        FieldBackground background = field.Background ?? throw new InvalidDataException("A movie camera requires a field.");
        movieTexture ??= new MovieFrameTexture();
        PixelImage image = movieTexture.Update(pixels, movieWidth, movieHeight, revision);
        MovieProjection projection = new(state.Movie, camera, movieWidth, movieHeight);
        View view = projection.Fit(width, height);
        Vector2 origin = view.OutputCenter - view.HalfSize;
        Vector2 size = view.HalfSize * 2;
        TrackMovement(state);
        target.Begin(width, height, new Vector4(0, 0, 0, 1));
        try
        {
            TriangleMaterial video = new(image, TriangleBlend.Replace, TriangleDepthComparison.Always, false, 0, TriangleSampler.LinearClamp);
            TrianglePrimitives.Quad(target, origin, size, 1, Vector4.One, video, Vector2.One);
            bool masked = movie.Masks.TryGetValue(frame, out MovieMask mask);
            if (masked)
            {
                DrawMask(target, movie, mask, origin, size);
            }
            DrawLayers(target, state, background, view, movie: true, masked: masked);
        }
        finally
        {
            target.End();
        }
        // Dialogs follow the decoded frame actually submitted, even if the script clock is between steps.
        displayedMovie = projection;
    }

    private void DrawMask(ITriangleRenderer target, MovieBackground movie, MovieMask mask, Vector2 origin, Vector2 size)
    {
        if (maskSheet == null || !ReferenceEquals(maskOwner, movie) || sheetIndex != mask.Sheet)
        {
            maskSheet = UnityTextureCache.Decode(movie.ReadSheet(mask.Sheet));
            sheetIndex = mask.Sheet;
            maskOwner = movie;
        }
        if (mask.AtlasX > maskSheet.Width - mask.Width || mask.AtlasY > maskSheet.Height - mask.Height)
        {
            throw new InvalidDataException($"Mask rectangle exceeds movie sheet {mask.Sheet}.");
        }

        // Opaque foreground texels reserve depth while preserving the original movie color.
        TriangleMaterial occluder = new(maskSheet, TriangleBlend.Replace, TriangleDepthComparison.Always, true, 0.5f, TriangleSampler.PointClamp) { ColorWrite = false };
        Vector2 scale = size / new Vector2(mask.CanvasWidth, mask.CanvasHeight);
        Vector2 extent = new(mask.Width, mask.Height);
        Vector2 texels = new(mask.AtlasX, mask.AtlasY);
        Vector2 sheet = new(maskSheet.Width, maskSheet.Height);
        TrianglePrimitives.Quad(target, origin + new Vector2(mask.X, mask.Y) * scale, extent * scale, 0, Vector4.One, occluder, (texels + extent) / sheet, texels / sheet, true);
    }
}
