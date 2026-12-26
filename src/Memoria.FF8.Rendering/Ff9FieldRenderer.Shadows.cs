using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    private FieldLighting lighting = new();
    private PixelImage? shadow;

    private void DrawShadow(ITriangleRenderer target, View view, int depthShift, FieldActor actor, FieldActorPose pose, FieldActorLight light)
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
        TriangleMaterial material = passes.Shadow.Material with { Texture = shadow, ClipRectangle = view.Clip };
        // Unlike the imported actors the field's procedural plate has no reflected X axis.
        DrawMesh(target, view, depthShift, Ff9Shadow.Corners, Ff9Shadow.Uvs, Ff9Shadow.Indices, transform, tint, material, passes.Shadow.Cull, reflected: true);
    }
}
