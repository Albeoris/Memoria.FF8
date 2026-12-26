using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    private readonly Dictionary<int, FieldSps> effects = [];
    private readonly Dictionary<(int Page, int Palette), PixelImage> pages = [];
    private string? effectMap;
    private FieldTextureBank? effectTextures;

    private void DrawSprites(ITriangleRenderer target, FieldState state, int depthShift, View view, int queue)
    {
        if (state.Sprites.Count == 0)
        {
            return;
        }

        string? origin = state.SpriteMap is int map ? resources.Catalog.Backgrounds[map] : loaded?.BackgroundId;
        if (origin == null)
        {
            return;
        }
        if (effectMap != origin)
        {
            effectMap = origin;
            effectTextures = null;
            effects.Clear();
            pages.Clear();
        }

        foreach ((int key, ModelEffect command) in state.Sprites)
        {
            if (command.Operation != 130 || command.A < 0)
            {
                continue;
            }

            int slot = key >> 8;
            int blend = state.SpriteValue(slot, 156, 15).A;
            UnityRenderState pass = passes.Sprite[blend is >= 0 and <= 3 ? blend + 1 : 0];
            if (queue != pass.Queue || !state.SpriteVisible(slot))
            {
                continue;
            }

            Vector3 position = state.SpriteVector(slot, 135);
            ModelEffect attachment = state.SpriteValue(slot, 150, -1);
            if (attachment.A >= 0)
            {
                if (!state.Actors.TryGetValue(attachment.A, out FieldActor? actor) || actor.Model < 0)
                {
                    continue;
                }

                FieldActorPose pose = ResolvePose(state, attachment.A);
                int bone = pose.Model.FindNode("bone" + attachment.B.ToString("D3", CultureInfo.InvariantCulture));
                if (bone < 0)
                {
                    throw new InvalidDataException($"Missing SPS attachment bone {attachment.B} on model {actor.Model}.");
                }
                position = (pose.Transforms[bone] * pose.World).Translation;
            }

            position += state.SpriteVector(slot, 165);
            if (!view.Camera.TryProject(position, out Vector3 projected))
            {
                continue;
            }
            if (!effects.TryGetValue(command.A, out FieldSps? effect))
            {
                effects.Add(command.A, effect = resources.ReadFieldSps(origin, command.A));
            }

            long frame = state.SpritePhase(slot) >> 4;
            int count = effect.Frames.Length;
            if (frame >= count && (state.SpriteFlags(slot) & 8) != 0)
            {
                continue;
            }

            Vector2 center = view.Screen(new Vector2(projected.X, projected.Y));
            int offset = loaded?.SpriteDepth(slot) ?? 0;
            float depth = Depth(MathF.ScaleB(projected.Z, -depthShift) + view.Camera.DepthOffset + state.SpriteValue(slot, 170).A + offset);
            float scale = state.SpriteValue(slot, 145, 4096).A / 4096f * view.Scale * view.Camera.FocalLength / projected.Z;
            Vector3 rotation = state.SpriteVector(slot, 140) * (MathF.Tau / 4096);
            Matrix4x4 transform = Matrix4x4.CreateFromYawPitchRoll(rotation.Y, -rotation.X, rotation.Z);
            Vector2 right = new Vector2(transform.M11, transform.M12) * scale;
            Vector2 down = new Vector2(transform.M21, transform.M22) * scale;
            int fade = state.SpriteValue(slot, 155, 128).A;
            float divisor = loaded?.SpriteColorDivisor(command.A, fade) ?? 127f;
            TriangleMaterial material = pass.Material with { Texture = SpritePage(effect, origin), ClipRectangle = view.Clip };
            if (blend == 3)
            {
                material = material with { ActorOpacity = 0.25f, ActorOpacityReplacesAlpha = true, MinimumAlpha = 0 };
            }
            foreach (SpsSprite sprite in effect.Frames[(frame % count + count) % count])
            {
                Vector3 rgb = fade < 0 ? sprite.Color : sprite.Color * fade / 256;
                Vector4 color = new(MathF.Floor(rgb.X) / divisor, MathF.Floor(rgb.Y) / divisor, MathF.Floor(rgb.Z) / divisor, 1);
                Vector2 start = sprite.Center - effect.Size * 2;
                Vector2 corner = center + right * start.X + down * start.Y;
                Vector2 u = right * effect.Size.X * 4;
                Vector2 v = down * effect.Size.Y * 4;
                Vector2 uv = sprite.Uv / 256;
                Vector2 du = new(effect.Size.X / 256, 0);
                Vector2 dv = new(0, effect.Size.Y / 256);
                TriangleVertex a = new(corner, depth, 1, uv, color);
                TriangleVertex b = new(corner + u, depth, 1, uv + du, color);
                TriangleVertex c = new(corner + v, depth, 1, uv + dv, color);
                TriangleVertex d = new(corner + u + v, depth, 1, uv + du + dv, color);
                target.Draw(a, b, c, material);
                target.Draw(c, b, d, material);
            }
        }
    }

    private PixelImage SpritePage(FieldSps effect, string origin)
    {
        var key = (effect.TexturePage, effect.Palette);
        if (!pages.TryGetValue(key, out PixelImage? image))
        {
            effectTextures ??= resources.ReadFieldTextures(origin);
            byte[] data = effectTextures.DecodeRgba32(effect.TexturePage, effect.Palette);
            image = new PixelImage(256, 256, MemoryMarshal.Cast<byte, Rgba32>(data.AsSpan()).ToArray());
            pages.Add(key, image);
        }

        return image;
    }
}
