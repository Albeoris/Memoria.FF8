using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    private static readonly Vector3[] ShadowCorners = [new(-1, 0, -1), new(1, 0, -1), new(1, 0, 1), new(-1, 0, 1)];
    private static readonly Vector2[] ShadowUvs = [Vector2.UnitY, Vector2.One, Vector2.UnitX, Vector2.Zero];
    private static readonly int[] QuadIndices = [0, 1, 2, 0, 2, 3];
    private FieldLighting lighting = new();
    private PixelImage? shadow;

    private void DrawShadow(ITriangleRenderer target, View view, int depthShift, FieldActor actor, ActorPose pose, FieldActorLight light)
    {
        if (actor.ShadowDisabled || (actor.Attributes & 16) != 0)
        {
            return;
        }

        int intensity = actor.ShadowIntensity ?? light.Intensity;
        Vector2 radii = actor.ShadowScaleSpecified || actor.ShadowScale != Vector2.Zero ? actor.ShadowScale : new Vector2(light.Radius);
        if (intensity <= 0 || radii.X <= 0 || radii.Y <= 0)
        {
            return;
        }

        // Root motion moves a shadow over the ground without lifting it with the feet.
        int root = pose.Model.FindNode("bone000");
        Vector3 center = root >= 0 ? (pose.Transforms[root] * pose.World).Translation : pose.World.Translation;
        center.X += actor.ShadowOffset.X;
        center.Y = actor.Position.Y - 5;
        center.Z += actor.ShadowOffset.Y;
        float heading = (actor.ShadowDirection ?? actor.Direction) * MathF.Tau / 256;
        Matrix4x4 scale = Matrix4x4.CreateScale(224 * radii.X / 16, 1, 192 * radii.Y / 16);
        Matrix4x4 transform = scale * Matrix4x4.CreateRotationY(heading) * Matrix4x4.CreateTranslation(center);

        // The shadow plate stores intensity in RGB. A subtractive pass darkens the
        // underlying floor, scaled by the field shader's 60% vertex coverage.
        shadow ??= UnityTextureCache.Decode(resources.ReadShadowPlate());
        float strength = (byte)(intensity * 2) * (2 * 0.6f / 255);
        Vector4 tint = new(strength, strength, strength, 1);
        TriangleMaterial material = new(shadow, TriangleBlend.Subtract, TriangleDepthComparison.LessEqual, false, 0, TriangleSampler.LinearClamp) { ClipRectangle = view.Clip };
        DrawMesh(target, view, depthShift, ShadowCorners, ShadowUvs, QuadIndices, transform, tint, material);
    }
}
