using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    private FieldLighting lighting = new();
    private PixelImage? shadow;
    private TriangleSampler shadowSampler;

    private void DrawShadow(ITriangleRenderer target, View view, int depthShift, FieldState state, int id, FieldActorPose pose, FieldActorLight light)
    {
        FieldActor actor = state.Actors[id];
        if (actor.ShadowDisabled || (actor.Attributes & 16) != 0)
        {
            return;
        }

        byte intensity = unchecked((byte)((actor.ShadowIntensity ?? light.Intensity) * 2));
        Vector2 radii = actor.ShadowScaleSpecified || actor.ShadowScale != Vector2.Zero ? actor.ShadowScale : new Vector2(light.Radius);
        if (intensity == 0 || radii.X <= 0 || radii.Y <= 0)
        {
            return;
        }

        FieldShadowDisplay display = resources.FieldActors.Shadow(state.Map, id);
        Vector3 center = pose.World.Translation;
        if (display.AtActorOrigin)
        {
            center.Y = 0;
        }
        else
        {
            int root = pose.Model.FindNode("bone000");
            if (root >= 0)
            {
                center = (pose.Transforms[root] * pose.World).Translation;
            }
            // The plate uses the actor's local height even when the carrier supplies its X/Z.
            center.Y = actor.ParentId is int parent && state.Actors.TryGetValue(parent, out FieldActor? carrier) && carrier.Model >= 0 ? actor.ParentOffset.Y : actor.Position.Y;
        }
        center += new Vector3(actor.ShadowOffset.X, 0, actor.ShadowOffset.Y) + display.Offset;
        if (display.ScaleWithActor)
        {
            radii *= (sbyte)actor.Scale.Z / 64f;
        }
        // The plate is parented to the field. Actor yaw and the stored lock angle do not rotate it.
        Matrix4x4 scale = Matrix4x4.CreateScale(224 * radii.X / 16, 1, 192 * radii.Y / 16);
        Matrix4x4 transform = scale * Matrix4x4.CreateTranslation(center);

        // The shadow plate stores intensity in RGB. A subtractive pass darkens the
        // underlying floor, scaled by the field shader's 60% vertex coverage.
        if (shadow == null)
        {
            UnityTexture2D texture = resources.ReadShadowPlate();
            shadow = UnityTextureCache.Decode(texture);
            shadowSampler = texture.Sampler();
        }
        float strength = intensity * (2 * 0.6f / 255);
        Vector4 tint = new(strength, strength, strength, 1);
        TriangleMaterial material = passes.Shadow.Material with { Texture = shadow, Sampler = shadowSampler, ClipRectangle = view.Clip };
        // Unlike the imported actors the field's procedural plate has no reflected X axis.
        DrawMesh(target, view, depthShift, Ff9Shadow.Corners, Ff9Shadow.Uvs, Ff9Shadow.Indices, transform, tint, material, passes.Shadow.Cull, reflected: true);
    }
}
