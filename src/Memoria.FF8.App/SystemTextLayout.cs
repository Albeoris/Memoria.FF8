using System.Globalization;
using Memoria.FF8.Ui;
using SkiaSharp;
using XnaColor = Microsoft.Xna.Framework.Color;

namespace Memoria.FF8;

internal static class SystemTextLayout
{
    internal const int RasterScale = 2;

    public static float MeasureAdvance(string text, float size, string? fontFamily = null)
    {
        using SystemTextMeasurer measurer = CreateMeasurer(size, fontFamily);
        return measurer.Measure(text);
    }

    public static float LineHeight(float size, string? fontFamily = null)
    {
        using SystemTextMeasurer measurer = CreateMeasurer(size, fontFamily);
        return measurer.LineHeight;
    }

    public static SystemTextMeasurer CreateMeasurer(float size, string? fontFamily = null) => new(size, fontFamily);

    public static UiTextInkBounds? MeasureInkBounds(string text, float size, float maximumHeight, string? fontFamily)
    {
        size = UiTextOverflow.FitFontSize(size, maximumHeight, LineHeight(size, fontFamily));
        using SystemTextMeasurer measurer = CreateMeasurer(size, fontFamily);
        var glyphs = measurer.SourceClusters(text);
        if (glyphs.Count == 0)
        {
            return null;
        }
        float top = Math.Max(0, measurer.Baseline + glyphs.Min(glyph => glyph.Bounds.Top));
        float bottom = Math.Min(maximumHeight, measurer.Baseline + glyphs.Max(glyph => glyph.Bounds.Bottom));
        return bottom > top ? new(top, bottom) : null;
    }

    internal static int RasterMargin(float size) => (int)MathF.Ceiling(size * RasterScale);

    public static Microsoft.Xna.Framework.Vector2 MeasureWrapped(string text, float size, float maximumWidth, string? fontFamily = null)
    {
        using SystemTextMeasurer measurer = CreateMeasurer(size, fontFamily);
        List<string> lines = Wrap(text, measurer.Measure, maximumWidth);
        // Layout needs the advances used by wrapping, including spaces and side bearings.
        // Round outward to the raster grid so scaled bounds still fit the measured line.
        float width = MathF.Ceiling(lines.Max(measurer.Measure) * RasterScale) / RasterScale;
        return new Microsoft.Xna.Framework.Vector2(width, lines.Count * measurer.LineHeight);
    }

    public static SKBitmap Rasterize(string text, float size, float maximumWidth, string? fontFamily = null, bool preserveLineMetrics = false)
    {
        return PortableTextRasterizer.Rasterize(text, size, maximumWidth, fontFamily, preserveLineMetrics);
    }

    internal static PortableTextRasterResult RasterizeMapped(string text, float size, float maximumWidth, string? fontFamily = null, bool preserveLineMetrics = false) => PortableTextRasterizer.RasterizeMapped(text, size, maximumWidth, fontFamily, preserveLineMetrics);

    internal static List<string> Wrap(string text, Func<string, float> measure, float maximumWidth)
    {
        return PortableTextRasterizer.Wrap(text, measure, maximumWidth);
    }

    public static XnaColor[] PremultipliedPixels(SKBitmap bitmap)
    {
        XnaColor[] pixels = new XnaColor[checked(bitmap.Width * bitmap.Height)];
        CopyPremultipliedPixels(bitmap, pixels);
        return pixels;
    }

    public static void CopyPremultipliedPixels(SKBitmap bitmap, Span<XnaColor> pixels)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixels.Length, checked(bitmap.Width * bitmap.Height));
        if (PackedBitmapAlpha.Supports(bitmap))
        {
            PackedBitmapAlpha alpha = new(bitmap);
            int width = bitmap.Width;
            int height = bitmap.Height;
            for (int y = 0; y < height; y++)
            {
                ReadOnlySpan<byte> source = alpha.Row(y);
                Span<XnaColor> destination = pixels.Slice(y * width, width);
                for (int x = 0; x < destination.Length; x++)
                {
                    byte coverage = PackedBitmapAlpha.Coverage(source, x);
                    destination[x] = new XnaColor(coverage, coverage, coverage, coverage);
                }
            }
            return;
        }
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                byte alpha = bitmap.GetPixel(x, y).Alpha;
                pixels[y * bitmap.Width + x] = new XnaColor(alpha, alpha, alpha, alpha);
            }
        }
    }
}
