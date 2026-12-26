using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9WorldRenderer
{
    private static readonly Vector2[] ShadowUvs = [Vector2.Zero, Vector2.UnitX, Vector2.One, Vector2.UnitY];
    private static readonly int[] ShadowIndices = [0, 1, 2, 0, 2, 3];
    private readonly Vector3[] shadow = new Vector3[4];

    private void DrawSky(ITriangleRenderer target, WorldResources world, int frame, View view)
    {
        Vector4 fog = new(view.Weather.Fog, 1);
        Vector4 sky = new(view.Weather.Sky, 1);
        float horizon = view.Horizon;
        Quad(Vector2.Zero, Vector2.One, sky, fog, new TriangleMaterial(null, TriangleBlend.Replace, TriangleDepthComparison.Always, false), 0, Math.Max(0, horizon));
        Quad(Vector2.Zero, Vector2.One, fog, fog, new TriangleMaterial(null, TriangleBlend.Replace, TriangleDepthComparison.Always, false), Math.Max(0, horizon), view.Height);
        if (horizon > 0)
        {
            Vector2 uv = new(view.Yaw / 1024f + view.Weather.SkyOffset + frame / 12000f, 0);
            Vector2 span = new(view.Width / view.Focal, horizon / view.Focal * (1 + view.Weather.SkyScale));
            TriangleMaterial clouds = new(textures.Get(world.Clouds), TriangleBlend.Alpha, TriangleDepthComparison.Always, false, 0, TriangleSampler.LinearWrap) { TextureSelectsAlpha = false };
            Quad(uv, uv + span, new Vector4(view.Weather.SkyFog, 1), new Vector4(view.Weather.Fog, 0), clouds, 0, horizon);
        }

        void Quad(Vector2 start, Vector2 end, Vector4 upper, Vector4 lower, TriangleMaterial material, float top, float bottom)
        {
            if (top >= bottom)
            {
                return;
            }
            TriangleVertex a = new(new Vector2(0, top), 1, 1, start, upper);
            TriangleVertex b = new(new Vector2(view.Width, top), 1, 1, new Vector2(end.X, start.Y), upper);
            TriangleVertex c = new(new Vector2(view.Width, bottom), 1, 1, end, lower);
            TriangleVertex d = new(new Vector2(0, bottom), 1, 1, new Vector2(start.X, end.Y), lower);
            target.Draw(a, b, c, material);
            target.Draw(a, c, d, material);
        }
    }

    private void DrawShadow(ITriangleRenderer target, WorldResources world, View view, FieldActor actor, Vector3 position, float heading)
    {
        WorldActorProfile profile = world.Actors[actor.Index];
        if (profile.ShadowSize == 0 || profile.ShadowOpacity == 0)
        {
            return;
        }
        (float sin, float cos) = MathF.SinCos(heading);
        float offset = profile.ShadowOffset / (float)WorldGrid.FixedPointScale;
        Vector3 center = position - new Vector3(sin, 0, cos) * offset;
        float diameter = profile.ShadowSize * 64f / WorldGrid.FixedPointScale;
        for (int i = 0; i < shadow.Length; i++)
        {
            Vector2 local = (ShadowUvs[i] - new Vector2(0.5f)) * diameter;
            Vector3 point = center + new Vector3(local.X, 0, local.Y);
            if (!world.TryProject(point.X, point.Z, out WorldLocation hit))
            {
                return;
            }
            point.Y = hit.Position.Y + 1f / WorldGrid.FixedPointScale;
            shadow[i] = point;
        }
        float opacity = Math.Clamp(profile.ShadowOpacity / 100f, 0, 1);
        Submit(target, view, view.Transform, shadow, ShadowUvs, ShadowIndices, textures.Get(world.Shadow), false, new Vector4(1, 1, 1, opacity), 0, Vector2.One, Vector2.Zero, false);
    }

    private readonly struct View
    {
        public readonly Vector3 Eye;
        public readonly Matrix4x4 Transform;
        public readonly int Width;
        public readonly int Height;
        public readonly int Yaw;
        public readonly float Focal;
        public readonly float FogStart;
        public readonly float Radius;
        public readonly float Horizon;
        public readonly WorldWeather Weather;

        public View(Memoria.FF9.Runtime.WorldCamera pose, int width, int height)
        {
            Width = width;
            Height = height;
            Eye = pose.Eye;
            Weather = pose.Weather;
            Radius = pose.FogEnd;
            FogStart = pose.FogStart;
            Vector3 direction = pose.Aim - pose.Eye;
            Yaw = (int)MathF.Round(MathF.Atan2(-direction.X, -direction.Z) * (4096 / MathF.Tau)) & 4095;
            Focal = height / (2 * MathF.Tan(pose.FieldOfView * MathF.PI / 360));
            float horizontal = new Vector2(direction.X, direction.Z).Length();
            Vector3 up = horizontal > 0 ? Vector3.UnitY : Vector3.UnitZ;
            Transform = Matrix4x4.CreateLookAtLeftHanded(Eye, pose.Aim, up);
            Horizon = Math.Clamp(height * 0.5f + Focal * direction.Y / Math.Max(0.001f, horizontal), 0, height);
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
            return new TriangleVertex(projected.Position, 1 - projected.ReciprocalZ, projected.ReciprocalZ, source.Uv, source.Color ?? Vector4.One);
        }
    }
}
