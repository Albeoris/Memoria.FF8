using Memoria.Unity.Formats;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed class UnitySpriteSheet : IDisposable
{
    private readonly Texture2D texture;
    private readonly IReadOnlyDictionary<string, UnityUiSprite> sprites;
    private readonly float pixelSize;

    public UnitySpriteSheet(GraphicsDevice device, UnityUiAtlas atlas)
    {
        sprites = atlas.Sprites;
        pixelSize = atlas.PixelSize;
        texture = CreateTexture(device, atlas.Texture);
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

    public void Draw(SpriteBatch batch, string name, Rectangle bounds, float fill = 1, float opacity = 1)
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
        batch.Draw(texture, bounds, source, Color.White * opacity);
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
        batch.Draw(texture, position, source, (tint ?? Color.White) * opacity, angle, origin, scale, SpriteEffects.None, 0);
    }

    public void DrawSliced(SpriteBatch batch, string name, Rectangle bounds, float scale)
    {
        UnityUiSprite sprite = sprites[name];
        UnityInsets border = sprite.Border;
        scale *= pixelSize;
        if (border.Left + border.Right > 0)
        {
            scale = Math.Min(scale, bounds.Width / (float)(border.Left + border.Right));
        }
        if (border.Top + border.Bottom > 0)
        {
            scale = Math.Min(scale, bounds.Height / (float)(border.Top + border.Bottom));
        }
        int Pixels(int value) => (int)MathF.Round(value * scale);
        ReadOnlySpan<int> sourceX = [sprite.X, sprite.X + border.Left, sprite.X + sprite.Width - border.Right, sprite.X + sprite.Width];
        ReadOnlySpan<int> sourceY = [sprite.Y, sprite.Y + border.Top, sprite.Y + sprite.Height - border.Bottom, sprite.Y + sprite.Height];
        ReadOnlySpan<int> targetX = [bounds.Left, bounds.Left + Pixels(border.Left), bounds.Right - Pixels(border.Right), bounds.Right];
        ReadOnlySpan<int> targetY = [bounds.Top, bounds.Top + Pixels(border.Top), bounds.Bottom - Pixels(border.Bottom), bounds.Bottom];
        for (int y = 0; y < 3; y++)
        {
            for (int x = 0; x < 3; x++)
            {
                Rectangle target = new(targetX[x], targetY[y], targetX[x + 1] - targetX[x], targetY[y + 1] - targetY[y]);
                Rectangle source = new(sourceX[x], sourceY[y], sourceX[x + 1] - sourceX[x], sourceY[y + 1] - sourceY[y]);
                if (target.Width > 0 && target.Height > 0 && source.Width > 0 && source.Height > 0)
                {
                    batch.Draw(texture, target, source, Color.White);
                }
            }
        }
    }

    public void Dispose()
    {
        texture.Dispose();
    }
}
