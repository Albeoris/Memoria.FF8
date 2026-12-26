using System.Globalization;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    private void DrawActors(ITriangleRenderer target, FieldState state, FieldBackground scene, View view)
    {
        foreach ((int id, FieldActor actor) in state.Actors)
        {
            if (actor.Model < 0 || (actor.Flags & 1) == 0)
            {
                continue;
            }

            if (!models.TryGetValue(actor.Model, out UnityModel? model))
            {
                models.Add(actor.Model, model = resources.ReadModel(actor.Model));
            }

            // Field models have a reflected local X axis. Their local Y is already positive
            // down, like the native walkmesh coordinates consumed by the camera.
            Vector3 scale = new(-(sbyte)actor.Scale.X, (sbyte)actor.Scale.Y, (sbyte)actor.Scale.Z);
            Matrix4x4 world = Matrix4x4.CreateScale(scale / 64f) * Matrix4x4.CreateRotationY(actor.Direction * MathF.Tau / 256) * Matrix4x4.CreateTranslation(actor.Position);
            Matrix4x4 camera = world * view.Camera.WorldToCamera;
            Vector4 color = Shade(actor.Color);
            foreach (UnityModelPart part in Pose(model, id, actor, state.Frame))
            {
                UnityModelNode node = model.Nodes[part.NodeIndex];
                if (node.Path == "battle_model" || node.Path.StartsWith("battle_model/", StringComparison.Ordinal))
                {
                    continue;
                }

                if (node.Name.StartsWith("mesh", StringComparison.Ordinal) && int.TryParse(node.Name.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out int meshIndex) && actor.HiddenMeshes.Contains(meshIndex))
                {
                    continue;
                }

                PixelImage? image = null;
                if (part.Texture is { } texture && !textures.TryGetValue(texture, out image))
                {
                    textures.Add(texture, image = Decode(texture));
                }

                TriangleMaterial material = new(image, TriangleBlend.Alpha, TriangleDepthComparison.LessEqual, true, 0.1f, TriangleSampler.LinearWrap) { ClipRectangle = view.Clip };
                DrawPart(target, view, scene.DepthShift, part, camera, color, material);
            }
        }
    }

    private IReadOnlyList<UnityModelPart> Pose(UnityModel model, int id, FieldActor actor, int frame)
    {
        FieldAnimationState animation = actor.Animation;
        int clipId = animation.Clip;
        if (clipId < 0)
        {
            clipId = actor.Idle;
            if (moving.Contains(id) && actor.Walk > 0)
            {
                clipId = actor.Speed >= 60 && actor.Run > 0 ? actor.Run : actor.Walk;
            }

            if (clipId <= 0)
            {
                return model.Pose();
            }
        }

        if (!clips.TryGetValue(clipId, out UnityAnimationClip? clip))
        {
            clips.Add(clipId, clip = resources.ReadAnimation(clipId));
        }

        int sample = animation.Clip >= 0 ? animation.Frame : frame % clip.FrameCount;
        return model.Pose(clip, sample * clip.DurationSeconds / clip.FrameCount);
    }

    private static void DrawPart(ITriangleRenderer target, View view, int depthShift, UnityModelPart part, Matrix4x4 camera, Vector4 color, TriangleMaterial material)
    {
        CameraSpaceVertex[] vertices = new CameraSpaceVertex[part.Vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i] = new CameraSpaceVertex(Vector3.Transform(part.Vertices[i], camera), part.Uvs[i]);
        }

        Span<CameraSpaceVertex> clipped = stackalloc CameraSpaceVertex[4];
        Vector4 clip = view.Clip;
        Vector2 principal = view.Principal;
        float focal = view.Camera.FocalLength * view.Scale;
        for (int i = 0; i < part.Indices.Length; i += 3)
        {
            CameraSpaceVertex first = vertices[part.Indices[i]];
            CameraSpaceVertex second = vertices[part.Indices[i + 1]];
            CameraSpaceVertex third = vertices[part.Indices[i + 2]];
            int count = CameraSpaceTriangleSubmission.ClipNear([first, second, third], clipped);
            for (int k = 2; k < count; k++)
            {
                TriangleVertex a = Project(clipped[0]);
                TriangleVertex b = Project(clipped[k - 1]);
                TriangleVertex c = Project(clipped[k]);
                Vector2 min = Vector2.Min(a.Position, Vector2.Min(b.Position, c.Position));
                Vector2 max = Vector2.Max(a.Position, Vector2.Max(b.Position, c.Position));
                if (min.X < clip.Z && max.X > clip.X && min.Y < clip.W && max.Y > clip.Y)
                {
                    target.Draw(a, b, c, material);
                }
            }
        }

        TriangleVertex Project(CameraSpaceVertex vertex)
        {
            float reciprocal = 1 / vertex.Position.Z;
            Vector2 screen = principal + new Vector2(vertex.Position.X, vertex.Position.Y) * (focal * reciprocal);
            float orderingDepth = MathF.ScaleB(vertex.Position.Z, -depthShift) + view.Camera.DepthOffset;
            return new TriangleVertex(screen, Depth(orderingDepth), reciprocal, vertex.Uv, color);
        }
    }
}
