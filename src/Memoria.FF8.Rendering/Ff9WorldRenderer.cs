using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

/// <summary>Projects the installed world surfaces and animated actors into the shared perspective triangle renderer.</summary>
public sealed partial class Ff9WorldRenderer(Ff9Resources resources)
{
    private readonly UnityTextureCache textures = new();
    private readonly UnitySkinCache skins = new();
    private readonly Dictionary<int, UnityModel> models = [];
    private readonly Dictionary<int, UnityAnimationClip> clips = [];
    private readonly Dictionary<int, WorldPose?> poses = [];
    private WorldResources? loaded;
    private int chocoboModel;
    private int shadowModel;
    private readonly CameraSpaceMesh cameraMesh = new();
    public Vector2? PromptAnchor { get; private set; }
    public Vector2? PlayerPosition { get; private set; }

    public void Draw(ITriangleRenderer target, Ff9Session session, int width = 640, int height = 448)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        target.Begin(width, height, Vector4.UnitW);
        try
        {
            DrawScene(target, session, width, height);
        }
        finally
        {
            target.End();
        }
    }

    public void DrawScene(ITriangleRenderer target, Ff9Session session, int width = 640, int height = 448)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        WorldResources world = session.World ?? throw new InvalidOperationException("The selected map has no world geometry.");
        if (!ReferenceEquals(world, loaded))
        {
            textures.Clear();
            models.Clear();
            clips.Clear();
            details.Clear();
            spritePages.Clear();
            chocoboModel = resources.Catalog.Geometry.Resolve("GEO_SUB_W0_003");
            shadowModel = resources.Catalog.Geometry.Resolve("GEO_SUB_W0_025");
            loaded = world;
        }

        if (!session.TryWorldCamera(out Memoria.FF9.Runtime.WorldCamera camera))
        {
            return;
        }
        WorldState state = session.Progress.World!;
        View view = new(camera, width, height);
        DrawSky(target, world, camera.SkyCenter, state.CloudOffset, view);
        DrawTerrain(target, world, session.State.Frame, view);
        bool lateTwister = world.TwisterActive && session.WorldPlayer is Vector3 position && Vector3.Distance(position, world.Landmarks.Twister) < 51.81f;
        DrawLandmarks(target, world, state, session.State.Frame, view, lateTwister);
        DrawActors(target, session, view);
        if (state.Storm != null && world.Disc == 4)
        {
            DrawStorm(target, world, state.Storm, session.State.Frame, view);
        }
        DrawSprites(target, world, state, view, session.State.Frame);
        if (lateTwister)
        {
            DrawTwister(target, world, session.State.Frame, view);
        }
        int strength = session.WorldRainStrength;
        if (strength > 0 && session.WorldPlayer is Vector3 player)
        {
            DrawRain(target, view, player, strength, session.State.Frame);
        }
    }

    private static Vector3 WorldPosition(FieldActor actor)
    {
        return new Vector3(actor.Position.X, -actor.Position.Y, actor.Position.Z) / WorldGrid.FixedPointScale;
    }

    private void DrawTerrain(ITriangleRenderer target, WorldResources world, int frame, View view)
    {
        int first = (int)MathF.Floor(view.GroundMin.X / WorldGrid.BlockSize);
        int last = (int)MathF.Floor(view.GroundMax.X / WorldGrid.BlockSize);
        int top = (int)MathF.Floor(-view.GroundMax.Y / WorldGrid.BlockSize);
        int bottom = (int)MathF.Floor(-view.GroundMin.Y / WorldGrid.BlockSize);
        for (int row = top; row <= bottom; row++)
        {
            for (int column = first; column <= last; column++)
            {
                Vector3 origin = new(column * WorldGrid.BlockSize, 0, -row * WorldGrid.BlockSize);
                Vector3 center = origin + new Vector3(WorldGrid.BlockSize / 2f, 0, -WorldGrid.BlockSize / 2f);
                if (!view.Visible(center))
                {
                    continue;
                }

                WorldBlock block = world.Block(Wrap(column, WorldGrid.Columns), Wrap(row, WorldGrid.Rows));
                Matrix4x4 matrix = Matrix4x4.CreateTranslation(origin) * view.Transform;
                foreach (WorldMesh layer in world.Layers(block))
                {
                    WorldMaterial material = world.Material(layer);
                    PixelImage texture = textures.Get(material.TextureAt(frame));
                    Vector2 scale = material.Properties.Textures["_MainTex"].Scale;
                    Vector2 offset = material.OffsetAt(frame);
                    float cutoff = material.Properties.Floats.GetValueOrDefault("_Cutoff");
                    Vector4 color = material.Shader == "WorldMap/Terrain" ? Vector4.One : material.Properties.Colors.GetValueOrDefault("_Color", Vector4.One);
                    TriangleDetail? detail = Detail(material);
                    float brightness = detail == null ? material.Properties.Floats.GetValueOrDefault("_Brightness", 1) : 1;
                    color *= new Vector4(brightness, brightness, brightness, 1);
                    Submit(target, view, matrix, layer.Vertices, layer.Uvs, layer.Indices, texture, true, color, cutoff, scale, offset, detail: detail);
                }
            }
        }

        static int Wrap(int coordinate, int size) => (coordinate % size + size) % size;
    }

    private void DrawActors(ITriangleRenderer target, Ff9Session session, View view)
    {
        PromptAnchor = null;
        PlayerPosition = null;
        poses.Clear();
        foreach ((int id, FieldActor actor) in session.State.Actors)
        {
            if (actor.Model < 0 || (actor.Flags & 1) == 0)
            {
                continue;
            }

            Vector3 position = Nearest(actor, view);
            if (actor.ParentId == null && Vector3.DistanceSquared(position, view.Eye) > view.Radius * view.Radius)
            {
                continue;
            }
            WorldPose pose = Pose(session, id, actor, view);
            UnityModel model = pose.Model;
            if (!actor.ShadowDisabled && (uint)actor.Index < session.World!.Actors.Count)
            {
                WorldActorProfile profile = session.World.Actors[actor.Index];
                int bone = model.FindNode($"bone{profile.ShadowBone:D3}");
                Vector3 anchor = bone >= 0 ? Vector3.Transform(pose.Bones[bone].Translation, pose.Root) : position;
                DrawShadow(target, session.World, view, actor, anchor, session.Progress.World!.Control);
            }

            Matrix4x4 transform = pose.Root * view.Transform;
            if (session.Machine.ControlId == id)
            {
                Vector3 ground = Vector3.Transform(position, view.Transform);
                if (ground.Z >= 1)
                {
                    PlayerPosition = view.Project(new CameraSpaceVertex(ground, Vector2.Zero)).Position;
                }
                Vector3 top = position;
                foreach (Matrix4x4 joint in pose.Bones)
                {
                    top.Y = Math.Max(top.Y, Vector3.Transform(joint.Translation, pose.Root).Y);
                }
                Vector3 camera = Vector3.Transform(top, view.Transform);
                if (camera.Z >= 1)
                {
                    PromptAnchor = view.Project(new CameraSpaceVertex(camera, Vector2.Zero)).Position;
                }
            }
            foreach (UnityModelPart part in skins.Update(model, pose.Bones))
            {
                string name = model.Nodes[part.NodeIndex].Name;
                UnityTexture2D? texture = part.Texture;
                if (name.StartsWith("mesh", StringComparison.Ordinal) && int.TryParse(name.AsSpan(4), out int index))
                {
                    if (actor.HiddenMeshes.Contains(index))
                    {
                        continue;
                    }
                    if (actor.Index is >= 3 and <= 7 && index is >= 0 and <= 2)
                    {
                        texture = session.World!.ChocoboTexture(actor.Index, index);
                    }
                }
                bool shadowActor = actor.Model == shadowModel;
                Vector4 color = new(shadowActor ? Vector3.One : view.Weather.ActorLight, 1);
                if ((actor.Attributes & FieldActor.ColorActive) != 0 && actor.Color.Length >= 3)
                {
                    color *= new Vector4(actor.Color[0], actor.Color[1], actor.Color[2], 128) / 128;
                }
                float cutoff = shadowActor ? 0 : part.Material?.Properties?.Floats.GetValueOrDefault("_Cutoff", 0.5f) ?? 0.5f;
                bool radial = !shadowActor && id != session.Machine.ControlId && !(actor.Index is 9 or 10 && position.Y >= 22.5f);
                TriangleBlend blend = shadowActor ? TriangleBlend.Subtract : TriangleBlend.Replace;
                Submit(target, view, transform, part.Vertices, part.Uvs, part.Indices, texture == null ? null : textures.Get(texture), false, color, cutoff, Vector2.One, Vector2.Zero, radial: radial, blend: blend);
            }
        }
    }

    private readonly record struct WorldPose(UnityModel Model, Matrix4x4[] Bones, Matrix4x4 Root);

    private WorldPose Pose(Ff9Session session, int id, FieldActor actor, View view)
    {
        if (poses.TryGetValue(id, out WorldPose? cached))
        {
            return cached ?? throw new InvalidDataException($"Cyclic world attachment at actor {id}.");
        }
        poses.Add(id, null);

        int modelId = actor.Index is >= 3 and <= 7 ? chocoboModel : actor.Model;
        if (!models.TryGetValue(modelId, out UnityModel? model))
        {
            models.Add(modelId, model = resources.ReadModel(modelId));
        }
        int anchor = -1;
        Matrix4x4 root;
        if (actor.ParentId is int parentId && session.State.Actors.TryGetValue(parentId, out FieldActor? carrier) && carrier.Model >= 0)
        {
            WorldPose parent = Pose(session, parentId, carrier, view);
            int bone = parent.Model.FindNode($"bone{actor.ParentBone:D3}");
            anchor = model.FindNode("bone000");
            if (bone < 0 || anchor < 0)
            {
                throw new InvalidDataException($"Invalid world attachment on bone {actor.ParentBone} of actor {parentId}.");
            }
            root = Matrix4x4.CreateTranslation(actor.ParentOffset) * parent.Bones[bone] * parent.Root;
        }
        else
        {
            Vector3 position = Nearest(actor, view);
            Vector3 scale = new(-(sbyte)actor.Scale.X, -(sbyte)actor.Scale.Y, (sbyte)actor.Scale.Z);
            float heading = (actor.Direction * 16 + actor.WalkRemainder) * MathF.Tau / 4096;
            float bank = session.Machine.ControlId == id ? session.Progress.World!.Bank : 0;
            Matrix4x4 rotation = Matrix4x4.CreateFromYawPitchRoll(heading, actor.Pitch * MathF.Tau / 256, (actor.Roll * 16 + bank) * MathF.Tau / 4096);
            if (actor.Index == 8)
            {
                position += Vector3.TransformNormal(Vector3.UnitZ, rotation);
            }
            root = Matrix4x4.CreateScale(scale / (64 * WorldGrid.FixedPointScale)) * rotation * Matrix4x4.CreateTranslation(position);
        }

        bool walking = session.Machine.ControlId == id && session.Progress.World!.Moved;
        int clipId = actor.Animation.Clip >= 0 ? actor.Animation.Clip : walking && actor.Walk > 0 ? actor.Walk : actor.Idle;
        UnityAnimationClip? clip = null;
        float seconds = 0;
        if (clipId > 0)
        {
            if (!clips.TryGetValue(clipId, out clip))
            {
                clips.Add(clipId, clip = resources.ReadAnimation(clipId));
            }
            int sample = actor.Animation.Clip >= 0 ? actor.Animation.Frame : session.State.Frame % clip.FrameCount;
            seconds = sample / clip.SampleRate;
        }
        WorldPose pose = new(model, model.Transforms(clip, seconds, anchor), root);
        poses[id] = pose;
        return pose;
    }

    private static Vector3 Nearest(FieldActor actor, View view)
    {
        Vector3 position = WorldPosition(actor);
        position.X -= MathF.Round((position.X - view.Eye.X) / WorldGrid.Width) * WorldGrid.Width;
        position.Z -= MathF.Round((position.Z - view.Eye.Z) / WorldGrid.Depth) * WorldGrid.Depth;
        return position;
    }

    private void Submit(ITriangleRenderer target, View view, Matrix4x4 transform, Vector3[] source, Vector2[] uvs, int[] indices, PixelImage? texture, bool flipV, Vector4 color, float cutoff, Vector2 scale, Vector2 offset, bool depthWrite = true, TriangleDetail? detail = null, bool radial = false, TriangleBlend blend = TriangleBlend.Alpha)
    {
        TriangleMaterial material = new(texture, blend, TriangleDepthComparison.LessEqual, depthWrite, cutoff, TriangleSampler.LinearWrap)
        {
            TextureSelectsAlpha = false,
            Detail = detail,
            FogColor = view.Weather.Fog,
            FogStart = view.FogStart,
            FogEnd = view.FogEnd,
            FogProfile = radial ? view.ActorFog : view.TerrainFog
        };
        DrawMesh(target, view, transform, source, uvs, indices, color, flipV, scale, offset, material, view.Radius);
    }

    private void DrawMesh(ITriangleRenderer target, View view, Matrix4x4 transform, Vector3[] source, Vector2[] uvs, int[] indices, Vector4 color, bool flipV, Vector2 scale, Vector2 offset, TriangleMaterial material, float far, bool cullReflected = false)
    {
        ReadOnlySpan<CameraSpaceVertex> vertices = cameraMesh.Transform(source, uvs, transform, color, scale, offset, flipV);

        for (int i = 0; i < indices.Length; i += 3)
        {
            CameraSpaceVertex a = vertices[indices[i]];
            CameraSpaceVertex b = vertices[indices[i + 1]];
            CameraSpaceVertex c = vertices[indices[i + 2]];
            if (cullReflected && Vector3.Dot(a.Position, Vector3.Cross(b.Position - a.Position, c.Position - a.Position)) <= 0)
            {
                continue;
            }
            DrawTriangle(target, view, a, b, c, material, far);
        }
    }

    private static void DrawTriangle(ITriangleRenderer target, in View view, CameraSpaceVertex a, CameraSpaceVertex b, CameraSpaceVertex c, in TriangleMaterial material, float far)
    {
        if (a.Position.Z >= far && b.Position.Z >= far && c.Position.Z >= far)
        {
            return;
        }
        Span<CameraSpaceVertex> clipped = stackalloc CameraSpaceVertex[4];
        int count = CameraSpaceTriangleSubmission.ClipNear([a, b, c], clipped);
        for (int j = 2; j < count; j++)
        {
            TriangleVertex v0 = view.Project(clipped[0]);
            TriangleVertex v1 = view.Project(clipped[j - 1]);
            TriangleVertex v2 = view.Project(clipped[j]);
            Vector2 min = Vector2.Min(v0.Position, Vector2.Min(v1.Position, v2.Position));
            Vector2 max = Vector2.Max(v0.Position, Vector2.Max(v1.Position, v2.Position));
            if (min.X < view.Width && max.X > 0 && min.Y < view.Height && max.Y > 0)
            {
                target.Draw(v0, v1, v2, material);
            }
        }
    }
}
