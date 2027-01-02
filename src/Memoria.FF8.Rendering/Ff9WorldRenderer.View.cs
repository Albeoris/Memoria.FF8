using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9WorldRenderer
{
    internal void DrawSky(ITriangleRenderer target, WorldResources world, Vector3 center, Vector2 cloudOffset, View view)
    {
        // The camera clears to the lower fog color below the open end of the dome.
        Vector4 fog = new(view.Weather.Fog, 1);
        TriangleMaterial clear = new(null, TriangleBlend.Replace, TriangleDepthComparison.Always, false);
        TriangleVertex a = new(Vector2.Zero, 1, 1, Vector2.Zero, fog);
        TriangleVertex b = new(new Vector2(view.Width * 2, 0), 1, 1, Vector2.Zero, fog);
        TriangleVertex c = new(new Vector2(0, view.Height * 2), 1, 1, Vector2.Zero, fog);
        target.Draw(a, b, c, clear);

        Matrix4x4 transform = Matrix4x4.CreateTranslation(center) * view.Transform;
        DrawDome(world.SkyDome, new Vector4(view.Weather.Sky, 1), Vector2.Zero);
        DrawDome(world.CloudDome, Vector4.One, new Vector2(cloudOffset.X, -cloudOffset.Y));

        void DrawDome(UnityModelPart dome, Vector4 color, Vector2 offset)
        {
            UnityRenderState pass = Pass(dome.Material!.ShaderName!);
            float alpha = pass.Material.Blend == TriangleBlend.Alpha ? dome.Material.Properties!.Floats["_Alpha"] : 1;
            // The opaque dome writes scene depth. The camera's global fog pass
            // therefore covers the sky and its clouds, even without local fog.
            TriangleMaterial material = pass.Material with
            {
                Texture = textures.Get(dome.Texture!),
                Sampler = dome.Texture!.Sampler(),
                MinimumAlpha = 0,
                AlphaMultiplier = alpha,
                FogStart = view.FogStart,
                FogEnd = view.FogEnd,
                FogColor = view.Weather.Fog,
                FogProfile = view.GlobalFog
            };
            DrawMesh(target, view, transform, dome.Vertices, dome.Uvs, dome.Indices, color, false, Vector2.One, offset, material, float.PositiveInfinity, pass.Cull);
        }
    }

    internal void DrawShadow(ITriangleRenderer target, WorldResources world, View view, FieldActor actor, Vector3 anchor, int control)
    {
        WorldActorProfile profile = world.Actors[actor.Index];
        if (actor.Index is 8 or 14 || actor.Index is 1 or 2 && control is >= 1 and <= 6 || profile.ShadowSize == 0)
        {
            return;
        }

        // Shadows use the actor's terrain contact, including the road under a bridge.
        // The visibility test uses the continuous slice. Size uses a signed difference
        // after quantizing the actor's altitude to event units.
        if (!world.TryProject(anchor.X, anchor.Z, out WorldLocation ground, flying: profile.Flight != 0, actorHeight: anchor.Y) ||
            (anchor.Y - ground.Position.Y) * WorldGrid.FixedPointScale < -3)
        {
            return;
        }
        int height = (int)(ground.Position.Y * WorldGrid.FixedPointScale - (int)(anchor.Y * WorldGrid.FixedPointScale));
        int size = profile.ShadowSize * (4096 - height / 4) >> 11;
        if (size <= 0)
        {
            return;
        }

        int strength = profile.ShadowOpacity * (4096 - height / 2) >> 12;
        int fog = Math.Clamp((int)(view.Weather.ShadowFactor * 4096), 0, 4095);
        float attenuation = 1 - Math.Clamp(strength * fog >> 12, 0, 100) / 100f;
        UnityModelPart plane = world.ShadowPlane;
        float alpha = plane.Material!.Properties!.Floats["_Alpha"] * attenuation;
        Vector4 tint = new(attenuation, attenuation, attenuation, alpha);
        anchor.Y = ground.Position.Y + (actor.Index == 9 ? 0.6f : 0.1f);
        Matrix4x4 transform = Matrix4x4.CreateScale(size * (300f / 4096)) * Matrix4x4.CreateTranslation(anchor) * view.Transform;
        Submit(target, view, transform, plane.Vertices, plane.Uvs, plane.Indices, plane.Material.ShaderName!, world.Shadow, false, tint, 0, Vector2.One, Vector2.Zero, view.ActorFog);
    }

    internal readonly struct View
    {
        public readonly Vector3 Eye;
        public readonly Matrix4x4 Transform;
        public readonly int Width;
        public readonly int Height;
        public readonly float Focal;
        public readonly float Near;
        private readonly float depthScale;
        public readonly float FogStart;
        public readonly float Radius;
        public readonly Vector2 GroundMin;
        public readonly Vector2 GroundMax;
        public readonly float FogEnd;
        public readonly TriangleFogProfile? GlobalFog;
        public readonly TriangleFogProfile TerrainFog;
        public readonly TriangleFogProfile ActorFog;
        public readonly WorldWeather Weather;

        public View(Memoria.FF9.Runtime.WorldCamera pose, int width, int height)
        {
            Width = width;
            Height = height;
            Eye = pose.Eye;
            Weather = pose.Weather;
            // Global distance fog starts after both the near plane and the scene's start distance.
            Near = pose.Projection.Near;
            depthScale = pose.Projection.Far / (pose.Projection.Far - Near);
            float offset = Near + (pose.HasMist ? 55.5f : 0);
            Vector2 sceneRange = pose.HasMist ? new Vector2(26.7f, 80) : new Vector2(86.25f, 142.2f);
            FogStart = offset + sceneRange.X;
            FogEnd = offset + sceneRange.Y;
            Radius = Math.Min(pose.Projection.Far, Math.Max(FogEnd, pose.FogEnd));
            Vector3 direction = pose.Aim - pose.Eye;
            Focal = height / (2 * MathF.Tan(pose.FieldOfView * MathF.PI / 360));
            float horizontal = new Vector2(direction.X, direction.Z).Length();
            Vector3 up = horizontal > 0 ? Vector3.UnitY : Vector3.UnitZ;
            Transform = Matrix4x4.CreateLookAtLeftHanded(Eye, pose.Aim, up);
            if (pose.Roll != 0)
            {
                Transform *= Matrix4x4.CreateRotationZ(-pose.Roll);
            }
            // Fog is clipped in view Z. A square centered on the eye with this radius
            // drops visible terrain at diagonal headings, particularly on wide screens.
            Vector2 origin = new(Eye.X, Eye.Z);
            Vector2 center = origin + new Vector2(Transform.M13, Transform.M33) * Radius;
            Vector2 half = (Vector2.Abs(new Vector2(Transform.M11, Transform.M31)) * width + Vector2.Abs(new Vector2(Transform.M12, Transform.M32)) * height) * (Radius / (2 * Focal));
            GroundMin = Vector2.Min(origin, center - half);
            GroundMax = Vector2.Max(origin, center + half);
            Vector3 vertical = new(Transform.M21, Transform.M22, Transform.M23);
            float density = pose.HasMist ? 0.07f : 0;
            GlobalFog = pose.HasMist ? new TriangleFogProfile(Focal, vertical, Eye.Y - 29, density) : null;
            TerrainFog = new TriangleFogProfile(Focal, vertical, Eye.Y - 29, density, sceneRange);
            ActorFog = new TriangleFogProfile(Focal, vertical, Eye.Y - 29, density, new Vector2(pose.FogStart, pose.FogEnd));
        }

        public bool Visible(Vector3 center)
        {
            Vector3 camera = Vector3.Transform(center, Transform);
            const float bound = WorldGrid.BlockSize;
            return camera.Z >= -bound && camera.Z < Radius + bound && MathF.Abs(camera.X) <= bound + (camera.Z + bound) * Width / (2 * Focal);
        }

        public TriangleVertex Project(CameraSpaceVertex source)
        {
            CameraSpaceScreenVertex projected = CameraSpaceTriangleSubmission.Project(source, Width, Height, Focal);
            float depth = Math.Clamp((1 - Near * projected.ReciprocalZ) * depthScale, 0, 1);
            return new TriangleVertex(projected.Position, depth, projected.ReciprocalZ, source.Uv, source.Color ?? Vector4.One);
        }
    }
}
