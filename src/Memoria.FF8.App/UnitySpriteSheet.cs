using Memoria.Unity.Formats;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed class UnitySpriteSheet : IDisposable
{
    private readonly Dictionary<UnityTexture2D, Texture2D> textures = new(ReferenceEqualityComparer.Instance);
    private readonly UnityTexture2D primary;
    private readonly IReadOnlyDictionary<string, UnityUiSprite> sprites;
    private readonly float pixelSize;

    public UnitySpriteSheet(GraphicsDevice device, UnityUiAtlas atlas)
    {
        sprites = atlas.Sprites;
        pixelSize = atlas.PixelSize;
        primary = atlas.Texture;
        try
        {
            foreach (UnityUiSprite sprite in sprites.Values)
            {
                UnityTexture2D source = sprite.Texture ?? primary;
                if (!textures.ContainsKey(source))
                {
                    textures.Add(source, CreateTexture(device, source));
                }
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal static Texture2D CreateTexture(GraphicsDevice device, UnityTexture2D source)
    {
        byte[] rgba = source.DecodeRgba32();
        for (int i = 0; i < rgba.Length; i += 4)
        {
            byte alpha = rgba[i + 3];
            if (alpha != 255)
            {
                rgba[i] = (byte)((rgba[i] * alpha + 127) / 255);
                rgba[i + 1] = (byte)((rgba[i + 1] * alpha + 127) / 255);
                rgba[i + 2] = (byte)((rgba[i + 2] * alpha + 127) / 255);
            }
        }
        Texture2D texture = new(device, source.Width, source.Height);
        texture.SetData(rgba);
        return texture;
    }

    public Texture2D CopySprite(string name)
    {
        UnityUiSprite sprite = sprites[name];
        Rectangle area = new(sprite.X, sprite.Y, sprite.Width, sprite.Height);
        Color[] pixels = new Color[area.Width * area.Height];
        Texture2D texture = textures[sprite.Texture ?? primary];
        texture.GetData(0, area, pixels, 0, pixels.Length);
        Texture2D result = new(texture.GraphicsDevice, area.Width, area.Height);
        result.SetData(pixels);
        return result;
    }

    public int WidthForHeight(string name, int height)
    {
        UnityUiSprite sprite = sprites[name];
        return (int)MathF.Round(height * (float)sprite.Width / sprite.Height);
    }

    public Vector2 Size(string name)
    {
        UnityUiSprite sprite = sprites[name];
        return new Vector2(sprite.Width, sprite.Height) * pixelSize;
    }

    public string[] AnimationFrames(string prefix)
    {
        string[] names = sprites.Keys.Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();
        return names.Length != 0 ? names : throw new InvalidDataException($"No sprite frames with prefix '{prefix}'.");
    }

    public void Draw(SpriteBatch batch, string name, Rectangle bounds, float fill = 1, float opacity = 1, Color? tint = null)
    {
        UnityUiSprite sprite = sprites[name];
        fill = Math.Clamp(fill, 0, 1);
        int width = (int)MathF.Round(bounds.Width * fill);
        if (width <= 0 || bounds.Height <= 0)
        {
            return;
        }
        bounds.Width = width;
        Rectangle source = new(sprite.X, sprite.Y, Math.Max(1, (int)MathF.Round(sprite.Width * fill)), sprite.Height);
        batch.Draw(textures[sprite.Texture ?? primary], bounds, source, (tint ?? Color.White) * opacity);
    }

    public void DrawPadded(SpriteBatch batch, string name, Rectangle bounds, float opacity = 1)
    {
        UnityUiSprite sprite = sprites[name];
        UnityInsets padding = sprite.Padding;
        int width = (padding.Left + sprite.Width + padding.Right + 1) & ~1;
        int height = (padding.Top + sprite.Height + padding.Bottom + 1) & ~1;
        int left = bounds.X + (int)MathF.Round(padding.Left * (float)bounds.Width / width);
        int top = bounds.Y + (int)MathF.Round(padding.Top * (float)bounds.Height / height);
        int right = bounds.X + (int)MathF.Round((padding.Left + sprite.Width) * (float)bounds.Width / width);
        int bottom = bounds.Y + (int)MathF.Round((padding.Top + sprite.Height) * (float)bounds.Height / height);
        Draw(batch, name, new Rectangle(left, top, right - left, bottom - top), opacity: opacity);
    }

    public void DrawRotated(SpriteBatch batch, string name, Vector2 position, Vector2 size, float angle, bool pivotLeft, float opacity = 1, Color? tint = null)
    {
        UnityUiSprite sprite = sprites[name];
        Rectangle source = new(sprite.X, sprite.Y, sprite.Width, sprite.Height);
        Vector2 origin = new(pivotLeft ? 0 : sprite.Width * 0.5f, sprite.Height * 0.5f);
        Vector2 scale = new(size.X / sprite.Width, size.Y / sprite.Height);
        batch.Draw(textures[sprite.Texture ?? primary], position, source, (tint ?? Color.White) * opacity, angle, origin, scale, SpriteEffects.None, 0);
    }

    public void DrawTiled(SpriteBatch batch, string name, Rectangle bounds, float scale, Color? color = null)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }
        UnityUiSprite sprite = sprites[name];
        UnityInsets border = sprite.Border;
        Rectangle tile = new(sprite.X + border.Left, sprite.Y + border.Top, sprite.Width - border.Left - border.Right, sprite.Height - border.Top - border.Bottom);
        if (tile.Width < 1 || tile.Height < 1 || scale <= 0 || !float.IsFinite(scale))
        {
            throw new InvalidDataException($"Invalid tiled sprite '{name}'.");
        }

        // NGUI repeats the inner UV rectangle from the lower left. Only the last row and column are clipped.
        float width = Math.Max(1, tile.Width * pixelSize * scale);
        float height = Math.Max(1, tile.Height * pixelSize * scale);
        int bottom = bounds.Bottom;
        for (int row = 1; bottom > bounds.Top; row++)
        {
            int top = bounds.Bottom - (int)MathF.Round(row * height);
            int cropTop = Math.Max(top, bounds.Top);
            int sourceHeight = Math.Max(1, (int)MathF.Round(tile.Height * (bottom - cropTop) / (float)(bottom - top)));
            int left = bounds.Left;
            for (int column = 1; left < bounds.Right; column++)
            {
                int right = bounds.Left + (int)MathF.Round(column * width);
                int cropRight = Math.Min(right, bounds.Right);
                int sourceWidth = Math.Max(1, (int)MathF.Round(tile.Width * (cropRight - left) / (float)(right - left)));
                Rectangle source = new(tile.X, tile.Bottom - sourceHeight, sourceWidth, sourceHeight);
                batch.Draw(textures[sprite.Texture ?? primary], new Rectangle(left, cropTop, cropRight - left, bottom - cropTop), source, color ?? Color.White);
                left = right;
            }
            bottom = top;
        }
    }

    public void DrawSliced(SpriteBatch batch, string name, Rectangle bounds, float scale)
    {
        UnityUiSprite sprite = sprites[name];
        UnityInsets border = sprite.Border;
        UnityInsets padding = sprite.Padding;
        scale *= pixelSize;
        int fixedWidth = padding.Left + border.Left + border.Right + padding.Right;
        int fixedHeight = padding.Top + border.Top + border.Bottom + padding.Bottom;
        if (fixedWidth > 0)
        {
            scale = Math.Min(scale, bounds.Width / (float)fixedWidth);
        }
        if (fixedHeight > 0)
        {
            scale = Math.Min(scale, bounds.Height / (float)fixedHeight);
        }
        int Pixels(int value) => (int)MathF.Round(value * scale);
        ReadOnlySpan<int> sourceX = [sprite.X, sprite.X + border.Left, sprite.X + sprite.Width - border.Right, sprite.X + sprite.Width];
        ReadOnlySpan<int> sourceY = [sprite.Y, sprite.Y + border.Top, sprite.Y + sprite.Height - border.Bottom, sprite.Y + sprite.Height];
        ReadOnlySpan<int> targetX = [bounds.Left + Pixels(padding.Left), bounds.Left + Pixels(padding.Left + border.Left), bounds.Right - Pixels(border.Right + padding.Right), bounds.Right - Pixels(padding.Right)];
        ReadOnlySpan<int> targetY = [bounds.Top + Pixels(padding.Top), bounds.Top + Pixels(padding.Top + border.Top), bounds.Bottom - Pixels(border.Bottom + padding.Bottom), bounds.Bottom - Pixels(padding.Bottom)];
        for (int y = 0; y < 3; y++)
        {
            for (int x = 0; x < 3; x++)
            {
                Rectangle target = new(targetX[x], targetY[y], targetX[x + 1] - targetX[x], targetY[y + 1] - targetY[y]);
                Rectangle source = new(sourceX[x], sourceY[y], sourceX[x + 1] - sourceX[x], sourceY[y + 1] - sourceY[y]);
                if (target.Width > 0 && target.Height > 0 && source.Width > 0 && source.Height > 0)
                {
                    batch.Draw(textures[sprite.Texture ?? primary], target, source, Color.White);
                }
            }
        }
    }

    public void Dispose()
    {
        foreach (Texture2D texture in textures.Values)
        {
            texture.Dispose();
        }
        textures.Clear();
    }
}
