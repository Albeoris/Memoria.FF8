using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    internal ICrossoverAppearance? AppearanceProvider { get; set; }
    private readonly FieldActorPoses poses = new();
    private readonly Dictionary<int, CrossoverActorMesh> guests = [];
    private readonly List<(int Id, FieldActorPose Pose, FieldActorLight Light)> shadows = [];
    private readonly UnitySkinCache skins = new();
    private FieldVertex[] fieldVertices = [];

    private void PrepareAppearance(int id, FieldActor actor, FieldActorPose pose, bool moving)
    {
        var geometry = resources.Catalog.Geometry;
        int slot = geometry.FieldPartySlot(actor.Model, resources.Party);
        if (AppearanceProvider is { } provider && provider.HasCharacter(slot))
        {
            string model = geometry.Names[geometry.Resolve(actor.Model)];
            CrossoverPose sample = new(Locomotion(actor, moving), actor.Animation.Frame) { Field = new(model, pose) };
            guests.Add(id, provider.Sample(slot, sample));
        }
    }

    internal static CrossoverMotion Locomotion(FieldActor actor, bool moving)
    {
        int clip = actor.CurrentMotion(moving);
        if (clip <= 0 || clip == actor.Idle)
        {
            return CrossoverMotion.Standing;
        }
        if (clip == actor.Run)
        {
            return CrossoverMotion.Running;
        }
        return clip == actor.Walk ? CrossoverMotion.Walking : CrossoverMotion.Standing;
    }

    private void DrawActors(ITriangleRenderer target, FieldState state, FieldBackground scene, View view, int queue, bool masked)
    {
        int mirrorQueue = passes.Mirror.Fields.Contains(state.Map) ? passes.Mirror.Queue : passes.Actor[0].Queue;
        foreach ((int id, FieldActor actor) in state.Actors)
        {
            if (actor.Model < 0 || (actor.Flags & 1) == 0)
            {
                continue;
            }

            int blend = actor.Effects.TryGetValue(0, out ModelEffect transparency) ? (sbyte)transparency.A : resources.FieldActors.InitialBlend(actor.Model);
            UnityRenderState pass = masked ? passes.MaskedActor : passes.Actor[blend is >= 0 and <= 3 ? blend + 1 : 0];
            bool submitActor = queue == (actor.RenderQueue ?? pass.Queue);
            bool drawActor = submitActor && actor.CameraVisible;
            bool drawMirror = queue == mirrorQueue && actor.Effects.GetValueOrDefault(8).A != 0;
            if (!submitActor && !drawMirror)
            {
                continue;
            }

            FieldActorPose pose = ResolvePose(state, id);
            Matrix4x4? reflection = drawMirror ? Mirror(actor) : null;
            FieldActorLight light = lighting.Sample(actor.Model, actor.Floor, (actor.Attributes & 4) != 0);
            if (submitActor)
            {
                shadows.Add((id, pose, light));
            }
            if (!drawActor && !drawMirror)
            {
                continue;
            }

            float? slice = !masked && actor.Effects.TryGetValue(4, out ModelEffect cut) && cut.A != 0 ? cut.B : null;
            Vector4 color = lighting.ActiveModelCount == 0 ? Vector4.One : ActorTint(light.Color);
            if ((actor.Attributes & FieldActor.ColorActive) != 0 && actor.Color is [int r, int g, int b])
            {
                color = ActorTint(new Vector3((byte)r, (byte)g, (byte)b));
            }
            if (!masked && blend == 0)
            {
                color = Vector4.One;
            }
            else if (!masked && blend == 3)
            {
                color *= new Vector4(0.25f, 0.25f, 0.25f, 1);
            }
            float depthOffset = !masked && blend < 0 ? resources.FieldActors.DepthOffset(state.Map, id) : 0;
            Vector4 mirrorTint = actor.Effects.TryGetValue(11, out ModelEffect mirror) ? ActorTint(new Vector3((byte)mirror.A, (byte)mirror.B, (byte)mirror.C)) : Vector4.One;
            if (guests.TryGetValue(id, out CrossoverActorMesh? mesh))
            {
                if (actor.HiddenMeshes.Count == 0 || pose.Model.Nodes.Any(node => Ff9ModelVisibility.FieldVisible(node.Path, actor) && Ff9ModelVisibility.MeshIndex(node.Name) >= 0))
                {
                    Matrix4x4 scale = mesh.Fit(CrossoverUnityActor.HostHeight(pose.Model));
                    foreach (CrossoverActorPart part in mesh.Parts)
                    {
                        if (drawActor)
                        {
                            DrawPart(part, scale * pose.World, color, pass, slice, depthOffset);
                        }
                        if (reflection is { } reflectedWorld)
                        {
                            DrawPart(part, scale * reflectedWorld, mirrorTint, passes.Actor[0], null, 0);
                        }
                    }
                }
                continue;
            }
            textures.Animate(id, actor.Model, pose.Model, state.Frame, actor.TextureAnimations, (actor.Attributes & 4096) == 0);
            // Field space already reflects X. An odd number of negative
            // model axes cancels that reflection and reverses the winding.
            bool reflected = pose.World.GetDeterminant() > 0;
            int previousNode = -1;
            foreach (UnityModelPart part in skins.Update(pose.Model, pose.Transforms))
            {
                UnityModelNode node = pose.Model.Nodes[part.NodeIndex];
                if (!Ff9ModelVisibility.FieldVisible(node.Path, actor))
                {
                    continue;
                }

                TriangleMaterial material = textures.Bind(part, pass.Material) with { ClipRectangle = view.Clip };
                if (drawActor)
                {
                    DrawMesh(target, view, scene.DepthShift, part.Vertices, part.Uvs, part.Indices, pose.World, color, material, pass.Cull, slice, reflected, depthOffset: part.NodeIndex == previousNode ? 0 : depthOffset);
                    previousNode = part.NodeIndex;
                }
                if (reflection is { } mirrored)
                {
                    TriangleMaterial mirrorMaterial = passes.Actor[0].Material with { Texture = material.Texture, Sampler = material.Sampler, ClipRectangle = view.Clip };
                    DrawMesh(target, view, scene.DepthShift, part.Vertices, part.Uvs, part.Indices, mirrored, mirrorTint, mirrorMaterial, passes.Actor[0].Cull, reflected: true);
                }
            }

            void DrawPart(CrossoverActorPart part, Matrix4x4 world, Vector4 tint, UnityRenderState renderState, float? cut, float offset)
            {
                TriangleMaterial material = renderState.Material with { Texture = part.Material.Texture, Sampler = part.Material.Sampler, ClipRectangle = view.Clip };
                DrawMesh(target, view, scene.DepthShift, part.Positions, part.Uvs, part.Indices, world, tint, material, false, cut, depthOffset: offset, colors: part.Colors);
            }
        }
    }

    // Field materials receive normalized Color32 and double the premultiplied RGB.
    private static Vector4 ActorTint(Vector3 rgb) => new(rgb * 2 / 255, 1);

    internal FieldActorPose ResolvePose(FieldState state, int id)
    {
        return poses.Resolve(resources, loaded!, state, id, state.Frame, moving);
    }

    private void DrawMesh(ITriangleRenderer target, View view, int depthShift, Vector3[] points, Vector2[] uvs, int[] indices, Matrix4x4 world, Vector4 color, TriangleMaterial material, bool cull, float? slice = null, bool reflected = false, float depthOffset = 0, Vector4[]? colors = null)
    {
        if (points.Length != uvs.Length)
        {
            throw new ArgumentException("Expected one field UV per vertex.", nameof(uvs));
        }
        if (fieldVertices.Length < points.Length)
        {
            fieldVertices = new FieldVertex[points.Length];
        }

        // The field vertex programs do the perspective divide themselves. Their
        // output W is constant, including for the height sent to the slice test.
        Vector2 principal = view.Principal;
        float focal = view.Camera.FocalLength * view.Scale;
        Vector4 clip = view.Clip;
        Matrix4x4 camera = world * view.Camera.WorldToCamera;
        for (int i = 0; i < points.Length; i++)
        {
            Vector3 position = Vector3.Transform(points[i], camera);
            if (position.Z <= 0)
            {
                fieldVertices[i] = default;
                continue;
            }

            Vector2 screen = principal + new Vector2(position.X, position.Y) * (focal / position.Z);
            float orderingDepth = MathF.ScaleB(position.Z, -depthShift) + view.Camera.DepthOffset + depthOffset;
            float y = slice.HasValue ? Vector3.Transform(points[i], world).Y : 0;
            fieldVertices[i] = new FieldVertex(screen, Depth(orderingDepth), uvs[i], y) { Tint = colors?[i] ?? Vector4.One };
        }

        Span<FieldVertex> sliced = stackalloc FieldVertex[4];
        for (int i = 0; i < indices.Length; i += 3)
        {
            FieldVertex first = fieldVertices[indices[i]];
            FieldVertex second = fieldVertices[indices[i + 1]];
            FieldVertex third = fieldVertices[indices[i + 2]];
            // Vertices behind the eye contribute a negative interpolated
            // coverage flag. This rejects the interior of a straddling face.
            if (!first.InFront || !second.InFront || !third.InFront)
            {
                continue;
            }
            if (slice is float height)
            {
                int size = ClipSlice([first, second, third], sliced, height);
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

        void Submit(FieldVertex a, FieldVertex b, FieldVertex c)
        {
            if (cull)
            {
                Vector2 ab = b.Position - a.Position;
                Vector2 ac = c.Position - a.Position;
                if ((ab.X * ac.Y < ab.Y * ac.X) != reflected)
                {
                    return;
                }
            }

            Vector2 min = Vector2.Min(a.Position, Vector2.Min(b.Position, c.Position));
            Vector2 max = Vector2.Max(a.Position, Vector2.Max(b.Position, c.Position));
            if (min.X < clip.Z && max.X > clip.X && min.Y < clip.W && max.Y > clip.Y)
            {
                target.Draw(a.Vertex(color), b.Vertex(color), c.Vertex(color), material);
            }
        }
    }
}
