namespace Memoria.FF9.Formats;

public sealed record FieldFrame(int Width, int Height, byte[] Rgba);

public readonly record struct FieldOverlayPose(bool Visible, int X, int Y, int Depth);

public static class FieldRenderer
{
    private const int Tile = 32;
    private const int Gutter = 2;
    private const int Pitch = Tile + 2 * Gutter;
    public const int Scale = Tile / 16;

    public static float MinimumAlpha(FieldBlend mode) => mode == FieldBlend.Add ? 0.01f : 0.1f;

    private static int Layer(FieldBlend mode)
    {
        return mode switch
        {
            FieldBlend.Normal => 0,
            FieldBlend.Alpha => 1,
            FieldBlend.Add or FieldBlend.Subtract or FieldBlend.AddQuarter => 2,
            _ => throw new InvalidDataException("Unsupported field sprite blend.")
        };
    }

    // Select the requested frame of each background sequence for a preview. The event runtime
    // can instead supply its own overlay poses to Compose, including visibility and scrolling.
    public static FieldFrame Render(FieldBackground background, int atlasWidth, int atlasHeight, ReadOnlySpan<byte> atlasRgba, int cameraIndex = 0, int frame = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        FieldOverlayPose[] poses = background.Overlays.Select(o => new FieldOverlayPose(o.IsVisible, o.X, o.Y, o.Depth)).ToArray();
        foreach (FieldAnimation animation in background.Animations)
        {
            if (animation.CameraIndex != cameraIndex || animation.Frames.Count == 0)
            {
                continue;
            }

            foreach (FieldAnimationFrame entry in animation.Frames)
            {
                poses[entry.OverlayIndex] = poses[entry.OverlayIndex] with { Visible = false };
            }

            int active = animation.Frames[frame % animation.Frames.Count].OverlayIndex;
            poses[active] = poses[active] with { Visible = true };
        }

        return Compose(background, atlasWidth, atlasHeight, atlasRgba, cameraIndex, poses);
    }

    public static FieldFrame Compose(FieldBackground background, int atlasWidth, int atlasHeight, ReadOnlySpan<byte> atlasRgba, int cameraIndex, ReadOnlySpan<FieldOverlayPose> poses)
    {
        if ((uint)cameraIndex >= background.Cameras.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(cameraIndex));
        }

        if (poses.Length != background.Overlays.Count)
        {
            throw new ArgumentException("Expected one pose per overlay.", nameof(poses));
        }

        if (atlasWidth < Pitch || atlasHeight < Pitch || (long)atlasWidth * atlasHeight * 4 != atlasRgba.Length)
        {
            throw new InvalidDataException("Invalid field atlas dimensions or pixel count.");
        }

        FieldCamera camera = background.Cameras[cameraIndex];
        int width = checked(camera.Width * Scale);
        int height = checked(camera.Height * Scale);
        if (width <= 0 || height <= 0 || (long)width * height > 16 * 1024 * 1024)
        {
            throw new InvalidDataException("Field frame exceeds the renderer's 16-megapixel limit.");
        }

        int columns = atlasWidth / Pitch;
        int tileCapacity = columns * (atlasHeight / Pitch);
        List<DrawTile> tiles = [];
        for (int i = 0; i < poses.Length; i++)
        {
            FieldOverlay overlay = background.Overlays[i];
            FieldOverlayPose pose = poses[i];
            if (overlay.CameraIndex != cameraIndex || !pose.Visible)
            {
                continue;
            }

            foreach (FieldSprite sprite in overlay.Sprites)
            {
                if ((uint)sprite.AtlasIndex >= tileCapacity)
                {
                    throw new InvalidDataException($"Field sprite {sprite.AtlasIndex} does not fit its atlas.");
                }

                int x = checked((background.X + pose.X + sprite.X) * Scale);
                int y = checked((background.Y + pose.Y + sprite.Y) * Scale);
                if (x > -Tile && x < width && y > -Tile && y < height)
                {
                    tiles.Add(new DrawTile(sprite, x, y, checked(background.OverlayDepth(pose.Depth) + sprite.Depth)));
                }
            }
        }

        FieldFrame output = new(width, height, new byte[width * height * 4]);
        for (int i = 3; i < output.Rgba.Length; i += 4)
        {
            output.Rgba[i] = 255;
        }

        // The normal and alpha queues can occlude later passes even for
        // fractional coverage. A single queue only needs back-to-front order.
        int[]? depth = null;
        if (tiles.Count != 0 && tiles.Any(t => Layer(t.Sprite.Blend) != Layer(tiles[0].Sprite.Blend)))
        {
            depth = new int[width * height];
            Array.Fill(depth, int.MaxValue);
        }
        foreach (DrawTile tile in tiles.OrderBy(t => Layer(t.Sprite.Blend)).ThenByDescending(t => t.Depth).ThenBy(t => t.Sprite.AtlasIndex))
        {
            int sourceX = tile.Sprite.AtlasIndex % columns * Pitch + Gutter;
            int sourceY = tile.Sprite.AtlasIndex / columns * Pitch + Gutter;
            Draw(output, tile, atlasRgba, atlasWidth, sourceX, sourceY, depth);
        }

        return output;
    }

    private static void Draw(FieldFrame output, DrawTile tile, ReadOnlySpan<byte> atlas, int atlasWidth, int sourceX, int sourceY, int[]? depth)
    {
        int threshold = (int)MathF.Ceiling(MinimumAlpha(tile.Sprite.Blend) * 255);
        int left = Math.Max(0, -tile.X);
        int right = Math.Min(Tile, output.Width - tile.X);
        int bottom = Math.Min(Tile, output.Height - tile.Y);
        for (int y = Math.Max(0, -tile.Y); y < bottom; y++)
        {
            int src = ((sourceY + y) * atlasWidth + sourceX + left) * 4;
            int dst = ((tile.Y + y) * output.Width + tile.X + left) * 4;
            for (int x = left; x < right; x++, src += 4, dst += 4)
            {
                int alpha = atlas[src + 3];
                if (alpha < threshold || depth != null && tile.Depth > depth[dst / 4])
                {
                    continue;
                }
                if (depth != null && tile.Sprite.Blend != FieldBlend.Add)
                {
                    depth[dst / 4] = tile.Depth;
                }

                if (alpha == 255 && tile.Sprite.Blend == FieldBlend.Normal)
                {
                    atlas.Slice(src, 4).CopyTo(output.Rgba.AsSpan(dst, 4));
                    continue;
                }

                for (int channel = 0; channel < 3; channel++)
                {
                    int foreground = (atlas[src + channel] * alpha + 127) / 255;
                    int background = output.Rgba[dst + channel];
                    int value = tile.Sprite.Blend switch
                    {
                        FieldBlend.Normal => foreground + (background * (255 - alpha) + 127) / 255,
                        FieldBlend.Alpha => (foreground * alpha + background * (255 - alpha) + 127) / 255,
                        // ABR 3 sets output alpha to a quarter. Its One/One
                        // factors use the full premultiplied color.
                        FieldBlend.Add or FieldBlend.AddQuarter => background + foreground,
                        FieldBlend.Subtract => background - foreground,
                        _ => throw new InvalidDataException("Unsupported field sprite blend.")
                    };
                    output.Rgba[dst + channel] = (byte)Math.Clamp(value, 0, 255);
                }
            }
        }
    }

    private readonly record struct DrawTile(FieldSprite Sprite, int X, int Y, int Depth);
}
