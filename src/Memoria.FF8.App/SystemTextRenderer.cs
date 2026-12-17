using System.Numerics;
using Microsoft.Xna.Framework.Graphics;
using SkiaSharp;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;

namespace Memoria.FF8;

internal sealed class SystemTextRenderer(GraphicsDevice device) : IDisposable
{
    private const int MaximumRetainedUploadPixels = 1024 * 1024;
    private const int MaximumRecycledTextures = 8;
    private readonly Dictionary<(string Text, float Size, float Width, string Family, bool PreserveLineMetrics), Texture2D> cache = [];
    private readonly Queue<(string Text, float Size, float Width, string Family, bool PreserveLineMetrics)> order = [];
    private readonly Queue<(string Text, float Size, float Width, string Family, bool PreserveLineMetrics)> frameOrder = [];
    private bool useFrameTextures;
    private readonly List<Texture2D> recycled = [];
    private int recycledPixels;
    private XnaColor[] uploadPixels = [];

    public string FontFamily { get; set; } = SystemFontCatalog.DefaultFamily;

    internal FrameTextures UseFrameTextures() => new(this);

    internal readonly ref struct FrameTextures
    {
        private readonly SystemTextRenderer renderer;
        private readonly bool previous;

        internal FrameTextures(SystemTextRenderer renderer)
        {
            this.renderer = renderer;
            previous = renderer.useFrameTextures;
            renderer.useFrameTextures = true;
        }

        public void Dispose()
        {
            renderer.useFrameTextures = previous;
        }
    }

    public void BeginFrame()
    {
        // Evict only between frames. A texture still in the cache can be queued in the current sprite batch.
        while (frameOrder.TryDequeue(out var oldest) || cache.Count > 512 && order.TryDequeue(out oldest))
        {
            if (!cache.Remove(oldest, out Texture2D? removed))
            {
                continue;
            }
            long pixels = (long)removed.Width * removed.Height;
            if (pixels > MaximumRetainedUploadPixels)
            {
                removed.Dispose();
                continue;
            }

            // Status lines can alternate widths. Keep unused sizes until another eviction needs the space.
            while (recycled.Count >= MaximumRecycledTextures || recycledPixels + pixels > MaximumRetainedUploadPixels)
            {
                TakeRecycled(0).Dispose();
            }
            recycled.Add(removed);
            recycledPixels += (int)pixels;
        }
    }

    private Texture2D AcquireTexture(int width, int height)
    {
        for (int index = recycled.Count - 1; index >= 0; index--)
        {
            Texture2D texture = recycled[index];
            if (texture.Width == width && texture.Height == height)
            {
                return TakeRecycled(index);
            }
        }
        return new Texture2D(device, width, height);
    }

    private Texture2D TakeRecycled(int index)
    {
        Texture2D texture = recycled[index];
        recycled.RemoveAt(index);
        recycledPixels -= texture.Width * texture.Height;
        return texture;
    }

    public void Preload(string value, float size, float maximumWidth)
    {
        _ = GetTexture(value, size, maximumWidth);
    }

    internal HashSet<(string Text, float Size, float Width, string Family, bool PreserveLineMetrics)> CaptureTextureKeys() => new(order);

    internal void Preload(PreparedSystemText texture)
    {
        if (!cache.ContainsKey(texture.Key))
        {
            Upload(texture.Key, texture.Width, texture.Height, texture.Pixels);
        }
    }

    private Texture2D Upload((string Text, float Size, float Width, string Family, bool PreserveLineMetrics) key, int width, int height, XnaColor[] pixels)
    {
        Texture2D texture = AcquireTexture(width, height);
        try
        {
            texture.SetData(0, null, pixels, 0, checked(width * height));
        }
        catch
        {
            texture.Dispose();
            throw;
        }
        cache.Add(key, texture);
        (useFrameTextures ? frameOrder : order).Enqueue(key);
        return texture;
    }

    public void DrawWrappedClipped(SpriteBatch batch, string value, float size, XnaVector2 position, float maximumWidth, XnaColor color, Microsoft.Xna.Framework.Rectangle clip, string? fontFamily = null)
    {
        // Keep the authored line origin when changing glyphs; the raster margin is only overhang storage.
        Texture2D texture = GetTexture(value, size, maximumWidth, fontFamily, preserveLineMetrics: true);
        position -= new XnaVector2(SystemTextLayout.RasterMargin(size) / (float)SystemTextLayout.RasterScale);
        DrawClipped(batch, texture, position + new XnaVector2(1, 2), XnaColor.Black * (color.A / 255f * 0.75f), clip);
        DrawClipped(batch, texture, position, color, clip);
    }

    public void DrawOutlinedClipped(SpriteBatch batch, string value, float size, XnaVector2 centerLeft, float maximumWidth, XnaColor color, XnaColor outline, float thickness, Microsoft.Xna.Framework.Rectangle clip)
    {
        Texture2D texture = GetTexture(value, size, maximumWidth, preserveLineMetrics: true);
        float margin = SystemTextLayout.RasterMargin(size) / (float)SystemTextLayout.RasterScale;
        XnaVector2 position = centerLeft - new XnaVector2(margin, MeasureWrapped(value, size, maximumWidth).Y / 2 + margin);
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                if (x != 0 || y != 0)
                {
                    DrawClipped(batch, texture, position + new XnaVector2(x, y) * thickness, outline, clip);
                }
            }
        }
        DrawClipped(batch, texture, position, color, clip);
    }

    internal static void DrawClipped(SpriteBatch batch, Texture2D texture, XnaVector2 position, XnaColor color, Microsoft.Xna.Framework.Rectangle clip, float scale = 1f / SystemTextLayout.RasterScale)
    {
        SpriteRegionDrawing.DrawClipped(batch, texture, position, new(0, 0, texture.Width, texture.Height), color, clip, new(scale));
    }

    public XnaVector2 MeasureWrapped(string text, float size, float maximumWidth, string? fontFamily = null)
    {
        return SystemTextLayout.MeasureWrapped(text, size, maximumWidth, fontFamily ?? FontFamily);
    }

    public void DrawCentered(SpriteBatch batch, string text, float size, XnaVector2 center, XnaColor color, string? fontFamily = null)
    {
        Texture2D texture = GetTexture(text, size, float.PositiveInfinity, fontFamily);
        DrawTexture(batch, texture, new XnaVector2(center.X - texture.Width / (2f * SystemTextLayout.RasterScale), center.Y), color);
    }

    public void DrawWrapped(SpriteBatch batch, string text, float size, XnaVector2 position, float maximumWidth, XnaColor color, string? fontFamily = null)
    {
        DrawTexture(batch, GetTexture(text, size, maximumWidth, fontFamily), position, color);
    }

    public void Draw(SpriteBatch batch, string text, float size, XnaVector2 position, XnaColor color, string? fontFamily = null)
    {
        DrawTexture(batch, GetTexture(text, size, float.PositiveInfinity, fontFamily), position, color);
    }

    public void DrawLine(SpriteBatch batch, string value, float size, XnaVector2 position, XnaColor color, string? fontFamily = null)
    {
        float margin = SystemTextLayout.RasterMargin(size) / (float)SystemTextLayout.RasterScale;
        DrawTexture(batch, GetTexture(value, size, float.PositiveInfinity, fontFamily, preserveLineMetrics: true), position - new XnaVector2(margin), color);
    }

    public void DrawLineClipped(SpriteBatch batch, string value, float size, XnaVector2 position, XnaColor color, Microsoft.Xna.Framework.Rectangle clip, string? fontFamily = null)
    {
        float margin = SystemTextLayout.RasterMargin(size) / (float)SystemTextLayout.RasterScale;
        Texture2D texture = GetTexture(value, size, float.PositiveInfinity, fontFamily, preserveLineMetrics: true);
        DrawClipped(batch, texture, position - new XnaVector2(margin), color, clip);
    }

    private static void DrawTexture(SpriteBatch batch, Texture2D texture, XnaVector2 position, XnaColor color)
    {
        batch.Draw(texture, position + new XnaVector2(1, 2), null, XnaColor.Black * (color.A / 255f * 0.75f), 0, XnaVector2.Zero, 1f / SystemTextLayout.RasterScale, SpriteEffects.None, 0);
        batch.Draw(texture, position, null, color, 0, XnaVector2.Zero, 1f / SystemTextLayout.RasterScale, SpriteEffects.None, 0);
    }

    private Texture2D GetTexture(string text, float size, float maximumWidth, string? fontFamily = null, bool preserveLineMetrics = false)
    {
        string family = fontFamily ?? FontFamily;
        var key = (text, size, maximumWidth, family, preserveLineMetrics);
        if (!cache.TryGetValue(key, out Texture2D? texture))
        {
            using var bitmap = SystemTextLayout.Rasterize(text, size, maximumWidth, family, preserveLineMetrics);
            XnaColor[] pixels = PrepareUploadPixels(bitmap);
            texture = Upload(key, bitmap.Width, bitmap.Height, pixels);
        }
        return texture;
    }

    private XnaColor[] PrepareUploadPixels(SKBitmap bitmap)
    {
        int count = checked(bitmap.Width * bitmap.Height);
        XnaColor[] pixels;
        if (count > MaximumRetainedUploadPixels)
        {
            pixels = GC.AllocateUninitializedArray<XnaColor>(count);
        }
        else
        {
            if (uploadPixels.Length < count)
            {
                uploadPixels = GC.AllocateUninitializedArray<XnaColor>((int)BitOperations.RoundUpToPowerOf2((uint)count));
            }
            pixels = uploadPixels;
        }
        SystemTextLayout.CopyPremultipliedPixels(bitmap, pixels);
        return pixels;
    }

    public void Dispose()
    {
        foreach (Texture2D texture in cache.Values)
        {
            texture.Dispose();
        }
        foreach (Texture2D texture in recycled)
        {
            texture.Dispose();
        }
        recycled.Clear();
        recycledPixels = 0;
        cache.Clear();
        order.Clear();
        frameOrder.Clear();
        uploadPixels = [];
    }
}

internal sealed record PreparedSystemText((string Text, float Size, float Width, string Family, bool PreserveLineMetrics) Key, int Width, int Height, XnaColor[] Pixels);
