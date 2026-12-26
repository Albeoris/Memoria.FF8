using System.Globalization;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    private sealed record ActorPose(UnityModel Model, Matrix4x4[] Transforms, Matrix4x4 World);

    private readonly Dictionary<int, ActorPose?> poses = [];
    private readonly List<(FieldActor Actor, ActorPose Pose, FieldActorLight Light)> shadows = [];
    private readonly UnitySkinCache skins = new();
    private readonly CameraSpaceMesh cameraMesh = new();

    private void DrawActors(ITriangleRenderer target, FieldState state, FieldBackground scene, View view, int queue, bool masked)
    {
        int mirrorQueue = passes.Mirror.Fields.Contains(state.Map) ? passes.Mirror.Queue : passes.Actor[0].Queue;
        foreach ((int id, FieldActor actor) in state.Actors)
        {
            if (actor.Model < 0 || (actor.Flags & 1) == 0)
            {
                continue;
            }

            int blend = actor.Effects.TryGetValue(0, out ModelEffect transparency) ? transparency.A & 255 : -1;
            UnityRenderState pass = masked ? passes.MaskedActor : passes.Actor[blend is >= 0 and <= 3 ? blend + 1 : 0];
            bool drawActor = queue == pass.Queue;
            bool drawMirror = queue == mirrorQueue && actor.Effects.GetValueOrDefault(8).A != 0;
            if (!drawActor && !drawMirror)
            {
                continue;
            }

            ActorPose pose = ResolvePose(state, id);
            Matrix4x4? reflection = drawMirror ? Mirror(actor) : null;
            float? slice = actor.Effects.TryGetValue(4, out ModelEffect cut) && cut.A != 0 ? cut.B : null;
            FieldActorLight light = lighting.Sample(actor.Model, actor.Floor, (actor.Attributes & 4) != 0);
            Vector4 color = (actor.Attributes & FieldActor.ColorActive) != 0 ? Shade(actor.Color) : new Vector4(light.Color / 128, 1);
            if (!masked && blend == 0)
            {
                color = Vector4.One;
            }
            else if (!masked && blend == 3)
            {
                color *= new Vector4(0.25f, 0.25f, 0.25f, 1);
            }
            textures.Animate(id, actor.Model, pose.Model, state.Frame, actor.TextureAnimations, (actor.Attributes & 4096) == 0);
            foreach (UnityModelPart part in skins.Update(pose.Model, pose.Transforms))
            {
                UnityModelNode node = pose.Model.Nodes[part.NodeIndex];
                if (node.Path == "battle_model" || node.Path.StartsWith("battle_model/", StringComparison.Ordinal))
                {
                    continue;
                }

                if (node.Name.StartsWith("mesh", StringComparison.Ordinal) && int.TryParse(node.Name.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out int meshIndex) && actor.HiddenMeshes.Contains(meshIndex))
                {
                    continue;
                }

                PixelImage? image = textures.Image(part);
                if (drawActor)
                {
                    TriangleMaterial material = pass.Material with { Texture = image, ClipRectangle = view.Clip };
                    DrawMesh(target, view, scene.DepthShift, part.Vertices, part.Uvs, part.Indices, pose.World, color, material, pass.Cull, slice);
                }
                if (reflection is { } mirrored)
                {
                    Vector4 tint = actor.Effects.TryGetValue(11, out ModelEffect mirror) ? new Vector4((byte)mirror.A, (byte)mirror.B, (byte)mirror.C, 128) / 128 : Vector4.One;
                    TriangleMaterial mirrorMaterial = passes.Actor[0].Material with { Texture = image, ClipRectangle = view.Clip };
                    DrawMesh(target, view, scene.DepthShift, part.Vertices, part.Uvs, part.Indices, mirrored, tint, mirrorMaterial, passes.Actor[0].Cull, reflected: true);
                }
            }
            if (drawActor)
            {
                shadows.Add((actor, pose, light));
            }
        }
    }

    private ActorPose ResolvePose(FieldState state, int id)
    {
        if (poses.TryGetValue(id, out ActorPose? existing))
        {
            return existing ?? throw new InvalidDataException($"Cyclic field actor attachment at object {id}.");
        }
        poses.Add(id, null);

        FieldActor actor = state.Actors[id];
        int file = loaded?.Motions?.ModelFile(actor.Model) ?? resources.Catalog.Geometry.Resolve(actor.Model);
        if (!models.TryGetValue(file, out UnityModel? model))
        {
            models.Add(file, model = resources.ReadModel(file));
        }

        // A carried object replaces its root transform with the animated
        // attachment point. Resolve the parent even when its meshes are hidden.
        int anchor = -1;
        Matrix4x4 world;
        if (actor.ParentId is int parentId && state.Actors.TryGetValue(parentId, out FieldActor? parent) && parent.Model >= 0)
        {
            ActorPose carrier = ResolvePose(state, parentId);
            int bone = carrier.Model.FindNode("bone" + actor.ParentBone.ToString("D3", CultureInfo.InvariantCulture));
            anchor = model.FindNode("bone000");
            if (bone < 0 || anchor < 0)
            {
                throw new InvalidDataException($"Cannot attach actor {id} to bone {actor.ParentBone} of actor {parentId}.");
            }

            world = Matrix4x4.CreateTranslation(actor.ParentOffset) * carrier.Transforms[bone] * carrier.World;
        }
        else
        {
            // Models reflect local X. Their Y is already positive down, like the walkmesh.
            Vector3 scale = new(-(sbyte)actor.Scale.X, (sbyte)actor.Scale.Y, (sbyte)actor.Scale.Z);
            world = Matrix4x4.CreateScale(scale / 64f) * Rotation(actor) * Matrix4x4.CreateTranslation(actor.Position);
        }

        Matrix4x4[] transforms = SampleActor(model, id, actor, state.Frame, anchor);
        ActorPose pose = new(model, transforms, world);
        poses[id] = pose;
        return pose;
    }

    private Matrix4x4[] SampleActor(UnityModel model, int id, FieldActor actor, int frame, int anchor)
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
                return model.Transforms(anchor: anchor);
            }
        }

        UnityAnimationClip clip = loaded?.Motions?.Read(clipId) ?? resources.ReadAnimation(clipId);
        return model.Transforms(clip, animation.SampleTime(clip, frame), anchor);
    }

    private void DrawMesh(ITriangleRenderer target, View view, int depthShift, Vector3[] points, Vector2[] uvs, int[] indices, Matrix4x4 world, Vector4 color, TriangleMaterial material, bool cull, float? slice = null, bool reflected = false)
    {
        Matrix4x4 transform = slice.HasValue ? world : world * view.Camera.WorldToCamera;
        ReadOnlySpan<CameraSpaceVertex> vertices = cameraMesh.Transform(points, uvs, transform, null, Vector2.One, Vector2.Zero);

        Span<CameraSpaceVertex> sliced = stackalloc CameraSpaceVertex[4];
        Vector4 clip = view.Clip;
        Vector2 principal = view.Principal;
        float focal = view.Camera.FocalLength * view.Scale;
        for (int i = 0; i < indices.Length; i += 3)
        {
            CameraSpaceVertex first = vertices[indices[i]];
            CameraSpaceVertex second = vertices[indices[i + 1]];
            CameraSpaceVertex third = vertices[indices[i + 2]];
            if (slice is float height)
            {
                int size = ClipSlice([first, second, third], sliced, height, view.Camera.WorldToCamera);
                for (int j = 2; j < size; j++)
                {
                    Submit(sliced[0], sliced[j - 1], sliced[j]);
                }
            }
            else
            {
                Submit(first, second, third);
            }
        }

        void Submit(CameraSpaceVertex first, CameraSpaceVertex second, CameraSpaceVertex third)
        {
            Span<CameraSpaceVertex> clipped = stackalloc CameraSpaceVertex[4];
            int count = CameraSpaceTriangleSubmission.ClipNear([first, second, third], clipped);
            for (int k = 2; k < count; k++)
            {
                TriangleVertex a = Project(clipped[0]);
                TriangleVertex b = Project(clipped[k - 1]);
                TriangleVertex c = Project(clipped[k]);
                if (cull)
                {
                    Vector2 ab = b.Position - a.Position;
                    Vector2 ac = c.Position - a.Position;
                    if ((ab.X * ac.Y < ab.Y * ac.X) != reflected)
                    {
                        continue;
                    }
                }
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
