using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    private readonly Dictionary<(int Page, int Palette), PixelImage> pages = [];
    private string? effectMap;
    private FieldTextureBank? effectTextures;

    private void DrawSprites(ITriangleRenderer target, FieldState state, View view, int queue)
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
            pages.Clear();
        }

        foreach ((int key, ModelEffect command) in state.Sprites)
        {
            if (command.Operation != 130 || command.A < 0 || loaded?.SuppressesSprite(command.A) == true)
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
                position = (pose.Transforms[bone] * pose.World).Translation + state.SpriteVector(slot, 165);
            }

            FieldSpriteProjection? projection = loaded?.SpriteProjection;
            Vector3 origin3D = position * (projection?.PositionScale ?? 1);
            if (!ProjectSprite(view, origin3D, projection.HasValue, out Vector3 projected))
            {
                continue;
            }

            FieldSps effect = resources.ReadFieldSps(origin, command.A);
            int count = effect.Frames.Length;
            long frame = state.SpritePhase(slot, count) >> 4;
            SpsSprite[] primitives = effect.Frames[(frame % count + count) % count];
            if (primitives.Length == 0)
            {
                continue;
            }

            Vector2 center = new(projected.X, projected.Y);
            float depth = projected.Z / 4 + view.Camera.DepthOffset;
            float scale = state.SpriteValue(slot, 145, 4096).A / 4096f;
            Vector3 rotation = state.SpriteVector(slot, 140) * (MathF.Tau / 4096);
            if (projection is FieldSpriteProjection world)
            {
                rotation /= -world.AngleDivisor;
            }
            else
            {
                scale *= view.Camera.FocalLength / projected.Z;
                depth += loaded?.SpriteDepth(slot) ?? 0;
            }

            // Convert the original Y-up Euler rotation and negative mesh Y scale to field coordinates.
            Matrix4x4 transform = Matrix4x4.CreateScale(scale, scale, 1) * Matrix4x4.CreateFromYawPitchRoll(rotation.Y, -rotation.X, rotation.Z);
            int fade = state.SpriteValue(slot, 155, 128).A;
            float divisor = loaded?.SpriteColorDivisor(command.A, fade) ?? 127f;
            TriangleMaterial material = pass.Material with { Texture = SpritePage(effect, origin), ClipRectangle = view.Clip };
            if (blend == 3)
            {
                material = material with { ActorOpacity = 0.25f, ActorOpacityReplacesAlpha = true, MinimumAlpha = 0 };
            }
            Vector2 extent = effect.Size * 2;
            Vector2 du = new((effect.Size.X - 1) / 256, 0);
            Vector2 dv = new(0, (effect.Size.Y - 1) / 256);
            for (int i = 0; i < primitives.Length; i++)
            {
                SpsSprite sprite = primitives[i];
                Vector3 rgb = fade < 0 ? sprite.Color : sprite.Color * fade / 256;
                Vector4 color = new(MathF.Floor(rgb.X) / divisor, MathF.Floor(rgb.Y) / divisor, MathF.Floor(rgb.Z) / divisor, 1);
                Vector2 uv = (sprite.Uv + new Vector2(0.5f)) / 256;
                Vector2 start = sprite.Center - extent;
                Vector2 end = sprite.Center + extent;
                if (!Corner(start, uv, out TriangleVertex a) || !Corner(new Vector2(end.X, start.Y), uv + du, out TriangleVertex b) ||
                    !Corner(new Vector2(start.X, end.Y), uv + dv, out TriangleVertex c) || !Corner(end, uv + du + dv, out TriangleVertex d))
                {
                    continue;
                }
                target.Draw(a, b, c, material);
                target.Draw(b, d, c, material);

                bool Corner(Vector2 point, Vector2 texcoord, out TriangleVertex vertex)
                {
                    if (projection.HasValue)
                    {
                        Vector3 corner = origin3D + Vector3.Transform(new Vector3(point, 0), transform);
                        if (!ProjectSprite(view, corner, true, out Vector3 screen))
                        {
                            vertex = default;
                            return false;
                        }
                        vertex = new TriangleVertex(new Vector2(screen.X, screen.Y), Depth(depth - i / 100f), 1, texcoord, color);
                    }
                    else
                    {
                        Vector3 local = Vector3.Transform(new Vector3(point, (primitives.Length - i) / 100f), transform);
                        vertex = new TriangleVertex(center + new Vector2(local.X, local.Y) * view.Scale, Depth(depth + local.Z), 1, texcoord, color);
                    }
                    return true;
                }
            }
        }
    }

    private static bool ProjectSprite(View view, Vector3 position, bool worldPlane, out Vector3 projected)
    {
        Vector3 point = Vector3.Transform(position, view.Camera.WorldToCamera);
        // Billboards behind the camera are discarded. A world-space plane projects
        // each corner using the absolute divisor but keeps the signed origin depth.
        if (point.Z == 0 || !worldPlane && point.Z < 0)
        {
            projected = default;
            return false;
        }
        float scale = view.Camera.FocalLength * view.Scale / Math.Abs(point.Z);
        projected = new Vector3(view.Principal + new Vector2(point.X, point.Y) * scale, point.Z);
        return true;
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
