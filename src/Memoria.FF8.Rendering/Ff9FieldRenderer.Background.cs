using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    private const int TileSize = 32;
    private const int Padding = 2;
    private const int Pitch = TileSize + 2 * Padding;
    private readonly List<Tile> tiles = [];
    private readonly List<Border> borders = [];

    private static void PrepareAtlas(FieldBackground scene, PixelImage atlas)
    {
        int columns = atlas.Width / Pitch;
        int capacity = columns * (atlas.Height / Pitch);
        foreach (FieldOverlay overlay in scene.Overlays)
        {
            foreach (FieldSprite sprite in overlay.Sprites)
            {
                if ((uint)sprite.AtlasIndex >= capacity)
                {
                    throw new InvalidDataException($"Missing field atlas cell {sprite.AtlasIndex}.");
                }

                // Normal sprites use the backend's straight-alpha source-over pass. Other
                // materials multiply RGB by coverage before applying their blend equation.
                if (sprite.Blend == FieldBlend.Normal)
                {
                    continue;
                }

                int x = sprite.AtlasIndex % columns * Pitch + Padding;
                int y = sprite.AtlasIndex / columns * Pitch + Padding;
                for (int row = 0; row < TileSize; row++)
                {
                    Span<Rgba32> line = atlas.Pixels.AsSpan((y + row) * atlas.Width + x, TileSize);
                    foreach (ref Rgba32 pixel in line)
                    {
                        pixel = new Rgba32(Premultiply(pixel.R, pixel.A), Premultiply(pixel.G, pixel.A), Premultiply(pixel.B, pixel.A), pixel.A);
                    }
                }
            }
        }

        static byte Premultiply(int channel, int alpha)
        {
            return (byte)((channel * alpha + 127) / 255);
        }
    }

    private void PrepareTiles(FieldBackground scene, FieldState state, Vector2 focus, View view)
    {
        tiles.Clear();
        borders.Clear();
        Span<bool> visible = stackalloc bool[scene.Overlays.Count];
        for (int i = 0; i < visible.Length; i++)
        {
            visible[i] = scene.Overlays[i].IsVisible;
        }

        foreach (FieldAnimation animation in scene.Animations)
        {
            if (animation.Frames.Count != 0)
            {
                visible[animation.Frames[0].OverlayIndex] = true;
            }
        }

        Vector2 cameraOrigin = new((view.Camera.MinX + view.Camera.MaxX) / 2, (view.Camera.MinY + view.Camera.MaxY) / 2);
        for (int i = 0; i < scene.Overlays.Count; i++)
        {
            FieldOverlay overlay = scene.Overlays[i];
            if (overlay.CameraIndex != state.Camera || !state.OverlayVisibility.GetValueOrDefault(i, visible[i]))
            {
                continue;
            }

            OverlayPosition position = state.OverlayPositions.GetValueOrDefault(i, new OverlayPosition(overlay.X, overlay.Y, overlay.Depth));
            Vector2 origin = new(scene.X + position.X, scene.Y + position.Y);
            OverlayMotion motion = state.OverlayMotions.GetValueOrDefault(i, OverlayMotion.Initial(overlay));
            int windowIndex = state.OverlayWindows.GetValueOrDefault(i, overlay.Viewport);
            OverlayWindow window = state.ScrollWindows.GetValueOrDefault(windowIndex, OverlayWindow.Default);
            origin += motion.Offset(overlay, view.Center - cameraOrigin, state.Frame, window);
            int depth = scene.Depth + position.Depth;
            Vector4 color = Shade(state.OverlayColors.GetValueOrDefault(i));
            if (state.Attachments.TryGetValue(i, out OverlayAttachment attachment))
            {
                origin = new Vector2((int)(focus.X - attachment.X), (int)(focus.Y - attachment.Y));
                depth = scene.Depth;
                if (attachment.SurroundMode >= 0)
                {
                    Vector4 surround = new(attachment.Red / 255f, attachment.Green / 255f, attachment.Blue / 255f, 1);
                    borders.Add(new Border(view.Screen(origin), view.Screen(origin + new Vector2(overlay.Width, overlay.Height)), surround));
                }
            }

            bool loop = (motion.Flags & 4) != 0;
            Vector2 anchor = (motion.Flags & 1) != 0 ? view.OutputCenter - view.HalfSize : view.Screen(Vector2.Zero);
            Vector4 clip = loop ? window.Clip(anchor, view.Scale, view.Clip) : view.Clip;
            if (clip.Z <= clip.X || clip.W <= clip.Y)
            {
                continue;
            }
            float repeatX = loop && motion.DeltaX != 0 ? overlay.Width * view.Scale : 0;
            float repeatY = loop && motion.DeltaY != 0 ? overlay.Height * view.Scale : 0;
            float size = view.Scale * 16;
            foreach (FieldSprite sprite in overlay.Sprites)
            {
                Vector2 start = view.Screen(origin + new Vector2(sprite.X, sprite.Y));
                if (repeatX > 0)
                {
                    start.X -= repeatX * MathF.Floor((start.X + size - clip.X) / repeatX);
                }
                if (repeatY > 0)
                {
                    start.Y -= repeatY * MathF.Floor((start.Y + size - clip.Y) / repeatY);
                }
                if (start.X >= clip.Z || start.Y >= clip.W || (repeatX == 0 && start.X + size <= clip.X) || (repeatY == 0 && start.Y + size <= clip.Y))
                {
                    continue;
                }

                // Wrap the tiles themselves so a moving strip can cross the camera
                // edge without exposing an empty band on the opposite side.
                for (float y = start.Y; y < clip.W; y = repeatY > 0 ? y + repeatY : clip.W)
                {
                    for (float x = start.X; x < clip.Z; x = repeatX > 0 ? x + repeatX : clip.Z)
                    {
                        if (x + size > clip.X && y + size > clip.Y)
                        {
                            tiles.Add(new Tile(new Vector2(x, y), sprite, color, depth + sprite.Depth, clip));
                        }
                    }
                }
            }
        }

        tiles.Sort(static (left, right) =>
        {
            int order = right.Depth.CompareTo(left.Depth);
            return order != 0 ? order : left.Sprite.AtlasIndex.CompareTo(right.Sprite.AtlasIndex);
        });
    }

    private void DrawTiles(ITriangleRenderer target, View view, PixelImage atlas, bool transparent)
    {
        Vector2 size = new(16 * view.Scale);
        Vector2 extent = new(atlas.Width, atlas.Height);
        int columns = atlas.Width / Pitch;
        foreach (Tile tile in tiles)
        {
            FieldSprite sprite = tile.Sprite;
            if ((sprite.Blend != FieldBlend.Normal) != transparent)
            {
                continue;
            }

            TriangleBlend blend = sprite.Blend switch
            {
                FieldBlend.Normal or FieldBlend.Alpha => TriangleBlend.Alpha,
                FieldBlend.Add => TriangleBlend.Add,
                FieldBlend.Subtract => TriangleBlend.Subtract,
                FieldBlend.AddQuarter => TriangleBlend.QuarterAdd,
                _ => throw new InvalidDataException("Unknown field blend mode.")
            };
            bool depthWrite = sprite.Blend is FieldBlend.Normal or FieldBlend.Alpha;
            float threshold = sprite.Blend == FieldBlend.Add ? 0.01f : 0.1f;
            TriangleMaterial material = new(atlas, blend, TriangleDepthComparison.LessEqual, depthWrite, threshold, TriangleSampler.PointClamp) { ClipRectangle = tile.Clip };
            Vector2 cell = new(sprite.AtlasIndex % columns * Pitch + Padding, sprite.AtlasIndex / columns * Pitch + Padding);
            Vector2 end = (cell + new Vector2(TileSize)) / extent;
            TrianglePrimitives.Quad(target, tile.Start, size, Depth(tile.Depth), tile.Color, material, end, cell / extent, pointSampleRectangle: true);
        }
    }

    private void DrawBorders(ITriangleRenderer target, View view)
    {
        Vector2 start = view.OutputCenter - view.HalfSize;
        Vector2 end = view.OutputCenter + view.HalfSize;
        TriangleMaterial material = new(null, TriangleBlend.Replace, TriangleDepthComparison.Always, false);
        foreach (Border border in borders)
        {
            Vector2 a = Vector2.Clamp(border.Start, start, end);
            Vector2 b = Vector2.Clamp(border.End, start, end);
            Rectangle(start, new Vector2(a.X, end.Y));
            Rectangle(new Vector2(b.X, start.Y), end);
            Rectangle(new Vector2(a.X, start.Y), new Vector2(b.X, a.Y));
            Rectangle(new Vector2(a.X, b.Y), new Vector2(b.X, end.Y));

            void Rectangle(Vector2 left, Vector2 right)
            {
                if (left.X < right.X && left.Y < right.Y)
                {
                    TrianglePrimitives.Quad(target, left, right - left, 0, border.Color, material, Vector2.One);
                }
            }
        }
    }

    private readonly record struct Tile(Vector2 Start, FieldSprite Sprite, Vector4 Color, int Depth, Vector4 Clip);
    private readonly record struct Border(Vector2 Start, Vector2 End, Vector4 Color);
}
