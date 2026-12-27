using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

/// <summary>Projects the installed world surfaces and animated actors into the shared perspective triangle renderer.</summary>
public sealed partial class Ff9WorldRenderer(Ff9Resources resources)
{
    private readonly UnityTextureCache textures = new();
    private readonly Dictionary<string, UnityRenderState> passes = new(StringComparer.Ordinal);
    private readonly UnitySkinCache skins = new();
    private readonly Dictionary<int, UnityModel> models = [];
    private readonly Dictionary<int, UnityAnimationClip> clips = [];
    private WorldResources? loaded;
    private int chocoboModel;
    private int shadowModel;
    private readonly CameraSpaceMesh cameraMesh = new();
    public Vector2? PromptAnchor { get; private set; }
    public Vector2? PlayerPosition { get; private set; }
    internal ICrossoverAppearance? AppearanceProvider { get; set; }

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

    /// <summary>Release the active world and its decoded surfaces when returning to a field.</summary>
    public void Unload()
    {
        if (loaded == null)
        {
            return;
        }
        loaded = null;
        textures.Clear();
        models.Clear();
        clips.Clear();
        details.Clear();
        spritePages.Clear();
        PromptAnchor = null;
        PlayerPosition = null;
    }

    public void DrawScene(ITriangleRenderer target, Ff9Session session, int width = 640, int height = 448)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        WorldResources world = session.World ?? throw new InvalidOperationException("The selected map has no world geometry.");
        if (!ReferenceEquals(world, loaded))
        {
            Unload();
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
        DrawTerrain(target, world, session.State.Frame, view, session.WorldPlayer.HasValue ? session.State.Actors.Values : []);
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
        if (strength > 0 && world.Scene.Rain.Enabled && session.WorldPlayer is Vector3 player)
        {
            DrawRain(target, view, player, strength, session.State.Frame);
        }
    }

    private static Vector3 WorldPosition(FieldActor actor)
    {
        return new Vector3(actor.Position.X, -actor.Position.Y, actor.Position.Z) / WorldGrid.FixedPointScale;
    }

    internal void DrawTerrain(ITriangleRenderer target, WorldResources world, int frame, View view, IReadOnlyCollection<FieldActor> actors)
    {
        WorldTreeOcclusion tree = world.Landmarks.Tree;
        bool insideTree = tree.Contains(view.Eye, frame) && actors.Any(actor => actor.Index is 8 or 9 or 10 && actor.Model >= 0);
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
                IReadOnlyList<WorldScenery> scenery = world.Scenery(block);
                bool replaceObject = insideTree && tree.Blocks.Contains(block.Row * WorldGrid.Columns + block.Column);
                foreach (WorldScenery addition in scenery)
                {
                    DrawScenery(target, view, matrix, addition, frame);
                    replaceObject |= addition.ReplaceObject;
                }
                foreach (WorldMesh layer in world.Layers(block))
                {
                    if (!layer.Visible)
                    {
                        continue;
                    }
                    WorldMaterial material = world.Material(layer);
                    if (replaceObject && material.Name == "Object")
                    {
                        continue;
                    }
                    if (material.Shader == "WorldMap/ScrollTexture")
                    {
                        DrawStream(target, view, matrix, layer, material, frame);
                        continue;
                    }
                    UnityTexture2D texture = material.TextureAt(frame);
                    Vector2 scale = material.Properties.Textures["_MainTex"].Scale;
                    Vector2 offset = material.OffsetAt(frame);
                    TriangleDetail? detail = Detail(material);
                    float brightness = detail == null ? material.Properties.Floats.GetValueOrDefault("_Brightness", 1) : 1;
                    Vector4 color = new(view.Weather.SurfaceLight * brightness, 1);
                    Submit(target, view, matrix, layer.Vertices, layer.Uvs, layer.Indices, material.Shader, texture, true, color, 0, scale, offset, view.TerrainFog, detail);
                }
            }
        }

        static int Wrap(int coordinate, int size) => (coordinate % size + size) % size;
    }

    private void DrawActors(ITriangleRenderer target, Ff9Session session, View view)
    {
        PromptAnchor = null;
        PlayerPosition = null;
        foreach ((int id, FieldActor actor) in session.State.Actors)
        {
            if (actor.Model < 0 || (actor.Flags & 1) == 0)
            {
                continue;
            }

            Vector3 position = Nearest(actor, view);
            if (actor.ParentId == null && !view.Visible(position))
            {
                continue;
            }
            WorldPose pose = Pose(session, id, actor, view);
            UnityModel model = pose.Model;
            if (!actor.ShadowDisabled && (uint)actor.Index < session.World!.Actors.Count)
            {
                DrawShadow(target, session.World, view, actor, position, session.Progress.World!.Control);
            }

            Matrix4x4 transform = pose.Root * view.Transform;
            if (session.Machine.ControlId == id)
            {
                Vector3 ground = Vector3.Transform(position, view.Transform);
                if (ground.Z >= view.Near)
                {
                    PlayerPosition = view.Project(new CameraSpaceVertex(ground, Vector2.Zero)).Position;
                }
                Vector3 top = position;
                foreach (Matrix4x4 joint in pose.Bones)
                {
                    top.Y = Math.Max(top.Y, Vector3.Transform(joint.Translation, pose.Root).Y);
                }
                Vector3 camera = Vector3.Transform(top, view.Transform);
                if (camera.Z >= view.Near)
                {
                    PromptAnchor = view.Project(new CameraSpaceVertex(camera, Vector2.Zero)).Position;
                }
            }
            bool shadowActor = actor.Model == shadowModel;
            Vector4 color = new(shadowActor ? Vector3.One : view.Weather.ActorLight, 1);
            if ((actor.Attributes & FieldActor.ColorActive) != 0 && actor.Color.Length >= 3)
            {
                color *= new Vector4(actor.Color[0], actor.Color[1], actor.Color[2], 128) / 128;
            }
            bool radial = !shadowActor && id != session.Machine.ControlId && !(actor.Index is 9 or 10 && position.Y >= 22.5f);
            string shader = shadowActor ? "WorldMap/ShadowActor" : "WorldMap/Actor";
            TriangleFogProfile? fog = radial ? view.ActorFog : view.GlobalFog;
            if (AppearanceProvider is { } provider)
            {
                int slot = resources.Catalog.Geometry.FieldPartySlot(actor.Model, resources.Party);
                if (provider.HasCharacter(slot))
                {
                    CrossoverActorMesh mesh = provider.Sample(slot, pose.Moving ? CrossoverMotion.Running : CrossoverMotion.Standing, session.State.Frame);
                    Matrix4x4 placement = mesh.Fit(CrossoverUnityActor.HostHeight(model)) * transform;
                    foreach (CrossoverActorPart part in mesh.Parts)
                    {
                        Submit(target, view, placement, part.Positions, part.Uvs, part.Indices, shader, null, false, color, part.Material.MinimumAlpha, Vector2.One, Vector2.Zero, fog, guest: part);
                    }
                    continue;
                }
            }
            foreach (UnityModelPart part in skins.Update(model, pose.Bones))
            {
                UnityTexture2D? texture = part.Texture;
                if (actor.Index is >= 3 and <= 7)
                {
                    int index = Ff9ModelVisibility.MeshIndex(model.Nodes[part.NodeIndex].Name);
                    if (index is >= 0 and <= 2)
                    {
                        texture = session.World!.ChocoboTexture(actor.Index, index);
                    }
                }
                float cutoff = shadowActor ? 0 : part.Material?.Properties?.Floats.GetValueOrDefault("_Cutoff", 0.5f) ?? 0.5f;
                Submit(target, view, transform, part.Vertices, part.Uvs, part.Indices, shader, texture, false, color, cutoff, Vector2.One, Vector2.Zero, fog);
            }
        }
    }

    private readonly record struct WorldPose(UnityModel Model, Matrix4x4[] Bones, Matrix4x4 Root, bool Moving);

    private WorldPose Pose(Ff9Session session, int id, FieldActor actor, View view)
    {

        int modelId = actor.Index is >= 3 and <= 7 ? chocoboModel : actor.Model;
        if (!models.TryGetValue(modelId, out UnityModel? model))
        {
            models.Add(modelId, model = resources.ReadModel(modelId));
        }
        int orientationId = actor.ParentId ?? id;
        FieldActor orientation = session.State.Actors.GetValueOrDefault(orientationId, actor);
        Vector3 position = Nearest(actor, view);
        Vector3 scale = new(-(sbyte)actor.Scale.X, -(sbyte)actor.Scale.Y, (sbyte)actor.Scale.Z);
        float heading = (orientation.Direction * 16 + orientation.WalkRemainder) * MathF.Tau / 4096;
        float bank = session.Machine.ControlId == orientationId ? session.Progress.World!.Bank : 0;
        Matrix4x4 rotation = Matrix4x4.CreateFromYawPitchRoll(heading, orientation.Pitch * MathF.Tau / 256, (orientation.Roll * 16 + bank) * MathF.Tau / 4096);
        if (actor.Index == 8)
        {
            position += Vector3.TransformNormal(Vector3.UnitZ, rotation);
        }
        Matrix4x4 root = Matrix4x4.CreateScale(scale / (64 * WorldGrid.FixedPointScale)) * rotation * Matrix4x4.CreateTranslation(position);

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
            seconds = actor.Animation.SampleTime(clip, session.State.Frame);
        }
        return new WorldPose(model, model.Transforms(clip, seconds), root, walking || clipId > 0 && clipId == actor.Walk);
    }

    private static Vector3 Nearest(FieldActor actor, View view)
    {
        Vector3 position = WorldPosition(actor);
        position.X -= MathF.Round((position.X - view.Eye.X) / WorldGrid.Width) * WorldGrid.Width;
        position.Z -= MathF.Round((position.Z - view.Eye.Z) / WorldGrid.Depth) * WorldGrid.Depth;
        return position;
    }

    internal UnityRenderState Pass(string shader)
    {
        if (!passes.TryGetValue(shader, out UnityRenderState pass))
        {
            pass = UnityRenderState.From(resources.ReadShaderPass(shader), reciprocalDepth: false);
            passes.Add(shader, pass);
        }
        return pass;
    }

    private void Submit(ITriangleRenderer target, View view, Matrix4x4 transform, Vector3[] source, Vector2[] uvs, int[] indices, string shader, UnityTexture2D? texture, bool flipV, Vector4 color, float cutoff, Vector2 scale, Vector2 offset, TriangleFogProfile? fog, TriangleDetail? detail = null, CrossoverActorPart? guest = null)
    {
        UnityRenderState pass = Pass(shader);
        TriangleMaterial material = pass.Material with
        {
            Texture = texture == null ? guest?.Material.Texture : textures.Get(texture),
            Sampler = texture?.Sampler() ?? guest?.Material.Sampler ?? pass.Material.Sampler,
            MinimumAlpha = cutoff,
            TextureSelectsAlpha = false,
            Detail = detail,
            FogColor = view.Weather.Fog,
            FogStart = view.FogStart,
            FogEnd = view.FogEnd,
            FogProfile = fog
        };
        DrawMesh(target, view, transform, source, uvs, indices, color, flipV, scale, offset, material, view.Radius, pass.Cull && guest is null, colors: guest?.Colors);
    }

    internal static bool FacesCamera(Vector3 a, Vector3 b, Vector3 c, bool reflected)
    {
        float facing = Vector3.Dot(a, Vector3.Cross(b - a, c - a));
        return reflected ? facing > 0 : facing < 0;
    }

    private void DrawMesh(ITriangleRenderer target, View view, Matrix4x4 transform, Vector3[] source, Vector2[] uvs, int[] indices, Vector4 color, bool flipV, Vector2 scale, Vector2 offset, TriangleMaterial material, float far, bool cull, bool reflected = false, Vector4[]? colors = null)
    {
        ReadOnlySpan<CameraSpaceVertex> vertices = cameraMesh.Transform(source, uvs, transform, color, scale, offset, flipV, colors);

        for (int i = 0; i < indices.Length; i += 3)
        {
            CameraSpaceVertex a = vertices[indices[i]];
            CameraSpaceVertex b = vertices[indices[i + 1]];
            CameraSpaceVertex c = vertices[indices[i + 2]];
            if (cull && !FacesCamera(a.Position, b.Position, c.Position, reflected))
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
        int count = CameraSpaceTriangleSubmission.ClipNear([a, b, c], clipped, view.Near);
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
