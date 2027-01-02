using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9WorldRenderer
{
    private const float WorldAngle = MathF.Tau / 4096;

    internal void DrawLandmarks(ITriangleRenderer target, WorldResources world, WorldState state, int frame, View view, bool lateTwister)
    {
        if (view.Visible(world.Landmarks.Windmill))
        {
            float angle = state.Scenario is >= 6990 and < 11090 ? 0 : (frame * 64 & 4095) * WorldAngle;
            Matrix4x4 rotation = Matrix4x4.CreateRotationY(angle);
            DrawEffect(target, world, view, WorldEffect.Windmill, rotation * Matrix4x4.CreateTranslation(world.Landmarks.Windmill));
        }
        if (world.TwisterActive && !lateTwister)
        {
            DrawTwister(target, world, frame, view);
        }
    }

    private void DrawTwister(ITriangleRenderer target, WorldResources world, int frame, View view)
    {
        if (!view.Visible(world.Landmarks.Twister))
        {
            return;
        }
        Matrix4x4 position = Matrix4x4.CreateTranslation(world.Landmarks.Twister);
        Matrix4x4 body = Matrix4x4.CreateScale(1.4648438f, 1, 1.4648438f) * Rotate(-256);
        DrawEffect(target, world, view, WorldEffect.Core, body);
        DrawEffect(target, world, view, WorldEffect.Twister, body);
        DrawEffect(target, world, view, WorldEffect.Spiral0, Rotate(256));
        DrawEffect(target, world, view, WorldEffect.Spiral1, Rotate(-64));
        DrawEffect(target, world, view, WorldEffect.Spiral2, Rotate(-384));

        Matrix4x4 Rotate(int rate) => Matrix4x4.CreateRotationY((frame * rate & 4095) * WorldAngle) * position;
    }

    internal void DrawStorm(ITriangleRenderer target, WorldResources world, WorldStorm storm, int frame, View view)
    {
        if (!view.Visible(world.Landmarks.Core))
        {
            return;
        }

        Matrix4x4 center = Matrix4x4.CreateTranslation(world.Landmarks.Core);
        Matrix4x4 billboard = Matrix4x4.Transpose(view.Transform with { Translation = Vector3.Zero });
        DrawEffect(target, world, view, WorldEffect.Black, Matrix4x4.CreateRotationY(MathF.PI) * billboard * center);
        DrawEffect(target, world, view, WorldEffect.Sphere1, Sphere(-16, -8));
        DrawEffect(target, world, view, WorldEffect.Sphere2, Sphere(-8, -16));
        foreach (WorldBolt bolt in storm.Bolts)
        {
            if (bolt.Age == 0 || bolt.Variant == 2)
            {
                continue;
            }

            Vector3 angle = bolt.Rotation * WorldAngle;
            Matrix4x4 rotation = Matrix4x4.CreateFromYawPitchRoll(angle.Y, angle.X, angle.Z);
            Matrix4x4 offset = Matrix4x4.CreateTranslation(0, 700f / WorldGrid.FixedPointScale, 0);
            Matrix4x4 scale = Matrix4x4.CreateScale(new Vector3(12192, bolt.Length, 6192) / 4096);
            WorldEffect effect = bolt.Variant == 0 ? WorldEffect.Thunder1 : WorldEffect.Thunder2;
            DrawEffect(target, world, view, effect, offset * scale * rotation * center, (255 - 7 * bolt.Age) / 255f);
        }
        for (int i = 0; i < WorldStorm.Count; i++)
        {
            float offset = (300 - storm.Arcs[i]) / (float)WorldGrid.FixedPointScale;
            Matrix4x4 transform = Matrix4x4.CreateTranslation(0, 0, offset) * Matrix4x4.CreateScale(6192f / 4096) * storm.ArcRotation(frame, i) * center;
            DrawEffect(target, world, view, WorldEffect.Arch, transform, WorldStorm.ArcOpacity(frame, i) / 255f);
        }

        Matrix4x4 Sphere(int yaw, int roll) => Matrix4x4.CreateFromYawPitchRoll((frame * yaw & 4095) * WorldAngle, 0, (frame * roll & 4095) * WorldAngle) * center;
    }

    private void DrawEffect(ITriangleRenderer target, WorldResources world, View view, WorldEffect effect, Matrix4x4 transform, float? opacity = null)
    {
        WorldEffectModel model = world.EffectModel(effect);
        UnityModelPart mesh = model.Mesh;
        UnityModelMaterial surface = mesh.Material!;
        UnityRenderState pass = UnityRenderState.From(model.Pass, reciprocalDepth: false);
        Vector4 tint = effect == WorldEffect.Windmill ? new Vector4(view.Weather.SurfaceLight, 1) : Vector4.One;
        bool twister = surface.ShaderName == "WorldMap/Twister_Abr_1";
        if (surface.ShaderName == "Particles/Alpha Blended")
        {
            Vector4 color = surface.Properties!.Colors["_TintColor"];
            tint = (color with { W = opacity ?? color.W }) * 2;
        }
        TriangleMaterial material = pass.Material with
        {
            Texture = textures.Get(mesh.Texture!),
            Sampler = mesh.Texture!.Sampler(),
            MinimumAlpha = 0,
            TextureSelectsAlpha = false,
            FogColor = view.Weather.Fog * (twister ? 0.1f : 1),
            FogStart = view.FogStart,
            FogEnd = view.FogEnd,
            FogProfile = model.RadialFog switch
            {
                WorldFogRange.None => view.GlobalFog,
                WorldFogRange.Scene => view.TerrainFog,
                WorldFogRange.Actor => view.ActorFog,
                _ => throw new NotSupportedException($"Unknown world fog range {model.RadialFog}.")
            }
        };
        DrawMesh(target, view, transform * view.Transform, mesh.Vertices, mesh.Uvs, mesh.Indices, tint, false, Vector2.One, Vector2.Zero, material, view.Radius, pass.Cull, reflected: true);
    }
}
