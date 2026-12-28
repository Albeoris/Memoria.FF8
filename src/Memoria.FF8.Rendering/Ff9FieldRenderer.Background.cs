using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    private int tileSize = 32;
    private const int Padding = 2;
    private int Pitch => tileSize + 2 * Padding;
    private readonly List<Tile> tiles = [];
    private readonly List<Border> borders = [];

    private void PrepareAtlas(FieldBackground scene, PixelImage atlas)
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
            }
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
        // Scripted window offsets and strip seams are measured from the native screen.
        Vector2 screenStart = view.OutputCenter - new Vector2(ViewWidth, ViewHeight) * (view.Scale * 0.5f);
        Vector2 relative = new Vector2(scene.X + ViewWidth / 2, scene.Y + ViewHeight / 2) - view.Center;
        Vector2 fraction = relative - new Vector2((short)relative.X, (short)relative.Y);
        Vector2 stripOffset = new Vector2(ViewWidth / 2, ViewHeight / 2) - view.Center - fraction;
        for (int i = 0; i < scene.Overlays.Count; i++)
        {
            FieldOverlay overlay = scene.Overlays[i];
            if (overlay.CameraIndex != state.Camera || !state.OverlayVisibility.GetValueOrDefault(i, visible[i]))
            {
                continue;
            }

            OverlayMotion motion = state.OverlayMotions.GetValueOrDefault(i, OverlayMotion.Initial(overlay));
            OverlayPosition initial = (motion.Flags & 8) != 0 ? overlay.Origin : new OverlayPosition(overlay.X, overlay.Y, overlay.Depth);
            OverlayPosition position = state.OverlayPositions.GetValueOrDefault(i, initial);
            Vector2 origin = new(scene.X + position.X, scene.Y + position.Y);
            int windowIndex = state.OverlayWindows.GetValueOrDefault(i, overlay.Viewport);
            OverlayWindow window = state.ScrollWindows.GetValueOrDefault(windowIndex, OverlayWindow.Default);
            origin += motion.Offset(overlay, view.Center - cameraOrigin, state.Frame, window, position, loaded?.SubpixelParallax == true);
            int depth = scene.OverlayDepth(position.Depth);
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
            if (loop)
            {
                origin.X += loaded?.LoopOffsetX ?? 0;
            }
            Vector2 anchor = (motion.Flags & 1) != 0 ? screenStart : view.Screen(Vector2.Zero);
            bool diagonal = !loop && (motion.Flags & 128) != 0;
            // An offset strip uses one window dimension and origin to place its seam.
            // Its cross axis can cover the entire scene, including outside that window.
            if (diagonal && window.Width == 0 && window.Height == 0)
            {
                window = window with { Width = view.Camera.Width, Height = view.Camera.Height };
            }
            Vector4 clip = loop ? window.Clip(anchor, view.Scale, view.Clip) : view.Clip;
            if (clip.Z <= clip.X || clip.W <= clip.Y)
            {
                continue;
            }
            float repeatX = loop && motion.DeltaX != 0 ? overlay.Width * view.Scale : 0;
            float repeatY = loop && motion.DeltaY != 0 ? overlay.Height * view.Scale : 0;
            float size = view.Scale * 16;
            Vector2 stripOrigin = origin + stripOffset;
            Vector2 stripAnchor = diagonal ? (anchor - screenStart) / view.Scale : default;
            foreach (FieldSprite sprite in motion.Sprites(overlay))
            {
                Vector2 tile = new(sprite.X, sprite.Y);
                Vector2 start = diagonal
                    ? screenStart + view.Scale * (motion.WrapTile(overlay, stripOrigin, tile, stripAnchor, window) + fraction)
                    : view.Screen(origin + tile);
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
                            tiles.Add(new Tile(new Vector2(x, y), sprite, color, depth + sprite.Depth, clip, passes.Background[(int)sprite.Blend].Queue));
                        }
                    }
                }
            }
        }

        tiles.Sort(static (left, right) =>
        {
            int order = left.Queue.CompareTo(right.Queue);
            if (order != 0)
            {
                return order;
            }
            order = right.Depth.CompareTo(left.Depth);
            return order != 0 ? order : left.Sprite.AtlasIndex.CompareTo(right.Sprite.AtlasIndex);
        });
    }

    private void DrawTiles(ITriangleRenderer target, View view, PixelImage atlas, int queue, ref int index)
    {
        Vector2 size = new(16 * view.Scale);
        Vector2 extent = new(atlas.Width, atlas.Height);
        int columns = atlas.Width / Pitch;
        while (index < tiles.Count && tiles[index].Queue == queue)
        {
            Tile tile = tiles[index++];
            FieldSprite sprite = tile.Sprite;
            TriangleMaterial material = passes.Background[(int)sprite.Blend].Material with { Texture = atlas, Sampler = atlasSampler, ClipRectangle = tile.Clip };
            // Both edges of the upscaled cell carry the same half-texel shift.
            Vector2 cell = new(sprite.AtlasIndex % columns * Pitch + Padding - 0.5f, sprite.AtlasIndex / columns * Pitch + Padding - 0.5f);
            Vector2 end = (cell + new Vector2(tileSize)) / extent;
            TrianglePrimitives.Quad(target, tile.Start, size, Depth(tile.Depth), tile.Color, material, end, cell / extent);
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

    private readonly record struct Tile(Vector2 Start, FieldSprite Sprite, Vector4 Color, int Depth, Vector4 Clip, int Queue);
    private readonly record struct Border(Vector2 Start, Vector2 End, Vector4 Color);
}
