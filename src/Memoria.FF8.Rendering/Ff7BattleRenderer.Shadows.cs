using System.Buffers;
using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private readonly Ff7BattleShadowResources? shadow;
    private readonly Dictionary<string, BattleShadowParameters> shadowParameters = new(StringComparer.OrdinalIgnoreCase);

    public ImmutableArray<Vector3> CaptureActorShadow(Ff7BattleActorVisual actor)
    {
        return TryGetActorShadowShape(actor, out Matrix4x4 shape) ? shadow!.Vertices.Select(vertex => Vector3.Transform(vertex, shape)).ToImmutableArray() : [];
    }

    private bool TryGetActorShadowShape(Ff7BattleActorVisual actor, out Matrix4x4 shape)
    {
        if (shadow is null || actor.ShadowSuppressed || actor.ModelModifiers is { ShadowSuppressed: true } or { Visible: false } or { Alpha: 0 })
        {
            shape = default;
            return false;
        }
        if (!shadowParameters.TryGetValue(actor.ModelPrefix, out var parameters))
        {
            parameters = BattleShadowParameters.Read(Read(archive, actor.ModelPrefix + "ab"));
            shadowParameters.Add(actor.ModelPrefix, parameters);
        }
        Matrix4x4 placement = Matrix4x4.CreateRotationY(actor.FacingRadians) * Matrix4x4.CreateTranslation(actor.Position);
        placement *= actor.PresentationTransform ?? Matrix4x4.Identity;
        ActorModel resource = LoadActor(actor.ModelPrefix);
        BattleClipFrame frame = Frame(resource.GetClip(actor.ClipIndex, false, actor.Limit), actor.ClipFrame);
        Vector3 ground = Vector3.Transform(Vector3.Zero, BattleRigidPose.FrameTransform(frame, actor.ModelModifiers?.PoseTransform) * placement);
        ground.Y = shadow.GroundHeight;
        placement.Translation = ground;
        shape = Matrix4x4.CreateScale(parameters.X / 4096f, 1, parameters.Z / 4096f) * Matrix4x4.CreateTranslation(0, 0, parameters.Offset == -1 ? 0 : parameters.Offset) * placement;
        return true;
    }

    private void DrawActorShadow(ITriangleRenderer renderer, Ff7BattleActorVisual actor, CameraView view)
    {
        if (!TryGetActorShadowShape(actor, out Matrix4x4 shape))
        {
            return;
        }
        DrawGroundShadow(renderer, shadow!, shape, actor.ModelModifiers?.Alpha ?? 255, view);
    }

    private static void DrawGroundShadow(ITriangleRenderer renderer, Ff7BattleShadowResources resource, Matrix4x4 shape, int alpha, CameraView view)
    {
        int count = resource.Vertices.Length;
        if (count == 0)
        {
            return;
        }
        Vector3[]? rented = null;
        Span<Vector3> vertices = count <= 256 ? stackalloc Vector3[count] : (rented = ArrayPool<Vector3>.Shared.Rent(count)).AsSpan(0, count);
        try
        {
            for (int index = 0; index < count; index++)
            {
                vertices[index] = view.Transform(Vector3.Transform(resource.Vertices[index], shape));
            }
            // The PC shadow callback replaces the material color with black and alpha 0x60.
            Vector4 color = new(0, 0, 0, (96 * alpha / 255) / 255f);
            foreach (Ff7BattleShadowFace face in resource.Faces)
            {
                BattleFloorShadowSubmission.DrawCameraSpace(renderer, vertices[face.A], vertices[face.B], vertices[face.C], color, color, color, view.Width, view.Height, view.Focal, TriangleBlend.Alpha);
            }
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<Vector3>.Shared.Return(rented);
            }
        }
    }
}
