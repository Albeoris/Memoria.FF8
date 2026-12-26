using System.Numerics;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9WorldRenderer
{
    private readonly Dictionary<(int Page, int Palette), PixelImage> spritePages = [];

    private void DrawSprites(ITriangleRenderer target, WorldResources world, WorldState state, View view)
    {
        foreach (WorldSprite sprite in state.Sprites)
        {
            Vector3 position = sprite.Position;
            position.X -= MathF.Round((position.X - view.Eye.X) / WorldGrid.Width) * WorldGrid.Width;
            position.Z -= MathF.Round((position.Z - view.Eye.Z) / WorldGrid.Depth) * WorldGrid.Depth;
            Vector3 center = Vector3.Transform(position, view.Transform);
            if (center.Z < 1 || center.Z > view.Radius || sprite.Scale == 0)
            {
                continue;
            }

            FieldSps definition = world.Sprite(sprite.Id);
            var key = (definition.TexturePage, definition.Palette);
            if (!spritePages.TryGetValue(key, out PixelImage? image))
            {
                byte[] rgba = world.SpriteTextures.DecodeRgba32(key.TexturePage, key.Palette);
                image = new PixelImage(256, 256, MemoryMarshal.Cast<byte, Rgba32>(rgba.AsSpan()).ToArray());
                spritePages.Add(key, image);
            }
            TriangleBlend blend = sprite.Id switch
            {
                2 or 3 => TriangleBlend.Subtract,
                16 => TriangleBlend.Alpha,
                _ => TriangleBlend.Add
            };
            TriangleMaterial material = new(image, blend, TriangleDepthComparison.LessEqual, false, 0.1f, TriangleSampler.PointWrap);
            float scale = sprite.Scale / (4096f * WorldGrid.FixedPointScale);
            Vector2 extent = definition.Size * (sprite.Id is 2 or 3 ? 8 : 2);
            foreach (SpsSprite primitive in definition.Frames[sprite.Frame % definition.Frames.Length])
            {
                Vector4 color = new(primitive.Color / 127, 1);
                Vector2 min = primitive.Center - extent;
                Vector2 max = primitive.Center + extent;
                Vector2 uv = primitive.Uv / 256;
                Vector2 du = new(definition.Size.X / 256, 0);
                Vector2 dv = new(0, definition.Size.Y / 256);
                TriangleVertex a = Corner(min.X, min.Y, uv);
                TriangleVertex b = Corner(max.X, min.Y, uv + du);
                TriangleVertex c = Corner(min.X, max.Y, uv + dv);
                TriangleVertex d = Corner(max.X, max.Y, uv + du + dv);
                target.Draw(a, b, c, material);
                target.Draw(b, d, c, material);

                TriangleVertex Corner(float x, float y, Vector2 texcoord)
                {
                    Vector3 point = center + new Vector3(x, -y, 0) * scale;
                    return view.Project(new CameraSpaceVertex(point, texcoord, color));
                }
            }
        }
    }
}
