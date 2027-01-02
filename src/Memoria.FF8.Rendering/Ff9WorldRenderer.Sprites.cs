using System.Numerics;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9WorldRenderer
{
    private readonly Dictionary<(int Page, int Palette), PixelImage> spritePages = [];
    private readonly WorldSprite coreRing = new() { Id = 25, Size = 72988 };
    private readonly WorldSprite corePulse = new() { Id = 25 };

    private void DrawSprites(ITriangleRenderer target, WorldResources world, WorldState state, View view, int frameNumber)
    {
        foreach (WorldSprite sprite in state.Sprites.OrderBy(sprite => world.SpritePass(sprite.BlendRate).QueueIndex))
        {
            DrawSprite(sprite);
        }
        if (world.Disc == 4 && frameNumber >= 10)
        {
            coreRing.Position = world.Landmarks.Core;
            corePulse.Position = world.Landmarks.Core;
            corePulse.Size = WorldStorm.PulseSize(frameNumber);
            DrawSprite(coreRing);
            DrawSprite(corePulse);
        }

        void DrawSprite(WorldSprite sprite)
        {
            Matrix4x4 transform = sprite.Transform();
            Vector3 position = transform.Translation;
            position.X -= MathF.Round((position.X - view.Eye.X) / WorldGrid.Width) * WorldGrid.Width;
            position.Z -= MathF.Round((position.Z - view.Eye.Z) / WorldGrid.Depth) * WorldGrid.Depth;
            int fade = state.SpriteFade(sprite.Id);
            if (!view.Visible(position) || sprite.Scale == 0 || fade == 0)
            {
                return;
            }
            transform.Translation = position;
            transform *= view.Transform;

            FieldSps definition = world.Sprite(sprite.Id);
            if (!world.SpriteBank.CanDraw(definition))
            {
                throw new InvalidDataException($"World sprite {sprite.Id} requires palette {definition.Palette:X4} outside the selected texture bank.");
            }
            var key = (definition.TexturePage, definition.Palette);
            if (!spritePages.TryGetValue(key, out PixelImage? image))
            {
                byte[] rgba = world.SpriteTextures.DecodeRgba32(key.TexturePage, key.Palette);
                image = new PixelImage(256, 256, MemoryMarshal.Cast<byte, Rgba32>(rgba.AsSpan()).ToArray());
                spritePages.Add(key, image);
            }
            TriangleMaterial material = SpriteMaterial(world.SpritePass(sprite.BlendRate)) with { Texture = image };
            Vector2 extent = definition.Size * (sprite.Id is 2 or 3 ? 8 : 2);
            SpsSprite[] frame = definition.Frames[sprite.Frame % definition.Frames.Length];
            for (int i = 0; i < frame.Length; i++)
            {
                SpsSprite primitive = frame[i];
                float depthOffset = (frame.Length - i) / 100f;
                Vector3 rgb = primitive.Color * (fade / 256f);
                Vector4 color = new(new Vector3((int)rgb.X, (int)rgb.Y, (int)rgb.Z) / 127, 1);
                Vector2 min = primitive.Center - extent;
                Vector2 max = primitive.Center + extent;
                Vector2 uv = primitive.Uv / 256;
                Vector2 du = new(definition.Size.X / 256, 0);
                Vector2 dv = new(0, definition.Size.Y / 256);
                CameraSpaceVertex a = Corner(min.X, min.Y, uv);
                CameraSpaceVertex b = Corner(max.X, min.Y, uv + du);
                CameraSpaceVertex c = Corner(min.X, max.Y, uv + dv);
                CameraSpaceVertex d = Corner(max.X, max.Y, uv + du + dv);
                DrawTriangle(target, view, a, b, c, material, view.Radius);
                DrawTriangle(target, view, b, d, c, material, view.Radius);

                CameraSpaceVertex Corner(float x, float y, Vector2 texcoord)
                {
                    Vector3 point = Vector3.Transform(new Vector3(x, y, depthOffset), transform);
                    return new CameraSpaceVertex(point, texcoord, color);
                }
            }
        }
    }

    internal static TriangleMaterial SpriteMaterial(UnityShaderPass pass)
    {
        UnityRenderState state = UnityRenderState.From(pass, reciprocalDepth: false);
        if (state.Cull)
        {
            throw new NotSupportedException("World sprites require a double-sided pass.");
        }
        return state.Material with { Sampler = TriangleSampler.LinearClamp, MinimumAlpha = 0, PremultiplyAlpha = true };
    }
}
