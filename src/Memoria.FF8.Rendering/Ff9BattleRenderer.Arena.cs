using System.Globalization;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleRenderer
{
    private sealed record Layer(UnityModelPart Part, bool Sky, UnityRenderState State, FieldTextureTrack? Scroll, int Object, bool Affine, float Brightness, bool CutoffIntensity)
    {
        public Vector2 TextureOffset(int frame)
        {
            if (Scroll is not { } track || Part.Texture is not { } texture)
            {
                return Vector2.Zero;
            }
            Vector2 pixel = track.Frames.Length == 0
                ? new Vector2(0, (long)frame * track.Rate >> 12)
                : track.Frames[track.Sample(frame % track.Duration)] - track.Target;
            return pixel / new Vector2(texture.Width, texture.Height);
        }
    }

    private readonly List<Layer> ground = [];

    private readonly List<Layer> arena = [];
    private BattleEnvironment environment;
    private ArenaMotion[] motion = [];
    private Matrix4x4[] objectCameras = [];
    private float skyScale;
    private PixelImage? shadow;

    private void LoadArena(int battle)
    {
        arena.Clear();
        ground.Clear();
        environment = resources.ReadBattleEnvironment(battle);
        UnityModel background = resources.ReadBattleBackground(battle);
        ArenaProfiles profiles = resources.Catalog.BattleModels.Arena;
        skyScale = profiles.SkyScale(environment.Number);
        UnityModel[] objects = new UnityModel[environment.ObjectCount];
        motion = new ArenaMotion[objects.Length];
        objectCameras = new Matrix4x4[objects.Length];
        for (int i = 0; i < objects.Length; i++)
        {
            objects[i] = resources.ReadArenaObject(environment.Number, i);
            motion[i] = profiles.Animation(environment.Number, i);
        }

        Dictionary<UnityModelMaterial, FieldTextureTrack> animated = new(ReferenceEqualityComparer.Instance);
        if (environment.TextureCount > 0)
        {
            FieldTextureTrack[] tracks = resources.ReadArenaTracks(environment.Number);
            var mappings = resources.Catalog.BattleModels.ArenaMaterials[environment.Number];
            if (tracks.Length != mappings.Length || tracks.Length < environment.TextureCount)
            {
                throw new InvalidDataException($"Arena {environment.Number} has inconsistent texture animation bindings.");
            }
            for (int i = 0; i < environment.TextureCount; i++)
            {
                (int group, int material) = mappings[i];
                // When a single track is provided per model the base mesh is first.
                UnityModel owner = i > 0 && tracks.Length == objects.Length + 1 ? objects[i - 1] : background;
                animated.Add(owner.Renderers[group].Materials[material], tracks[i]);
            }
        }

        AddLayers(background, -1);
        for (int i = 0; i < objects.Length; i++)
        {
            AddLayers(objects[i], i);
        }
        // Keep mesh and submesh order within a queue, including coincident surfaces.
        Layer[] ordered = arena.OrderBy(layer => layer.State.Queue).ToArray();
        arena.Clear();
        arena.AddRange(ordered);

        void AddLayers(UnityModel model, int index)
        {
            int previous = -1;
            int material = -1;
            foreach (UnityModelPart part in model.Pose())
            {
                material = previous == part.NodeIndex ? material + 1 : 0;
                previous = part.NodeIndex;
                string group = model.Nodes[part.NodeIndex].Path switch
                {
                    "Group_0" => "Plus",
                    "Group_2" => "Ground",
                    "Group_4" => "Minus",
                    "Group_8" => "Sky",
                    string path => throw new InvalidDataException($"Unsupported arena group {path}.")
                };
                string name = part.Material?.Name ?? "";
                string suffix = name.EndsWith('a') ? "_Abr_1" : name.EndsWith('s') ? "_Abr_0" : "";
                string shader = profiles.Shader(environment.Number, index, group, material, suffix);
                UnityShaderPass pass = resources.ReadShaderPass(shader);
                UnityRenderState state = UnityRenderState.From(pass);
                bool projected = shader == "PSX/BattleMap_Plus_Abr_1_Off";
                bool crystal = shader == "PSX/BattleMap_Cystal";
                float brightness = shader is "PSX/BattleMap_Plus_Abr_1_h" or "PSX/BattleMap_Plus_Abr_1_Off" ? 0.5f : 1;
                if (state.Material.Blend == TriangleBlend.Alpha)
                {
                    state = state with { Material = state.Material with { MinimumAlpha = 0, AlphaMultiplier = 110f / 255 } };
                }
                else if (crystal || state.Material.Blend is TriangleBlend.Screen or TriangleBlend.AlphaAdd)
                {
                    // These programs write the animated intensity in place of texture alpha.
                    state = state with { Material = state.Material with { MinimumAlpha = 0, ActorOpacityReplacesAlpha = true } };
                }
                FieldTextureTrack? scroll = part.Material != null ? animated.GetValueOrDefault(part.Material) : null;
                Layer layer = new(part, group == "Sky", state, scroll, index, !projected, brightness, crystal);
                arena.Add(layer);
                if (group == "Ground" && index < 0)
                {
                    ground.Add(layer);
                }
            }
        }
    }

    private void DrawScene(ITriangleRenderer renderer, View view, Ff9Battle battle, int frame)
    {
        float angle = ((long)environment.SkyRotation * frame >> 3) * MathF.Tau / 4096;
        Matrix4x4 sky = Matrix4x4.CreateScale(skyScale) * Matrix4x4.CreateRotationY(angle) * view.Camera;
        for (int i = 0; i < motion.Length; i++)
        {
            objectCameras[i] = ObjectTransform(motion[i], frame) * view.Camera;
        }
        // The ground, shadows, actors and foreground objects share one ordered queue.
        int next = 0;
        foreach (int queue in passes.Queues)
        {
            DrawThrough(queue);
            foreach (BattleUnit unit in battle.Units)
            {
                if (unit.Active && (!victoryFrame.HasValue || unit.IsPlayer))
                {
                    DrawActor(renderer, view, battle, unit, queue);
                }
            }
        }
        DrawThrough(int.MaxValue);

        void DrawThrough(int queue)
        {
            while (next < arena.Count && arena[next].State.Queue <= queue)
            {
                Layer layer = arena[next++];
                Matrix4x4 camera = layer.Object >= 0 ? objectCameras[layer.Object] : layer.Sky ? sky : view.Camera;
                DrawLayer(renderer, view, layer, camera, frame, effects.BackgroundIntensity);
            }
        }
    }

    private void DrawLayer(ITriangleRenderer renderer, View view, Layer layer, Matrix4x4 camera, int frame, float intensity, bool capture = false)
    {
        if (layer.CutoffIntensity && intensity < 0.5f)
        {
            return;
        }
        TriangleMaterial material = layer.State.Material;
        if (material.ActorOpacityReplacesAlpha)
        {
            material = material with { ActorOpacity = intensity };
        }
        if (capture)
        {
            material = material with { PreserveTargetAlpha = false };
        }
        Vector4 tint = (layer.Part.Material?.Color ?? Vector4.One) * new Vector4(new Vector3(intensity * layer.Brightness), 1);
        DrawMesh(renderer, view, layer.Part, camera, tint, layer.TextureOffset(frame), layer.State with { Material = material }, layer.Affine);
    }

    private static Matrix4x4 ObjectTransform(ArenaMotion track, int frame)
    {
        const float unit = MathF.Tau / 4096;
        Vector3 center = track.Center;
        float time = track.PerFrame ? frame : frame / (float)Ff9Session.FieldTicksPerSecond;
        float yaw = track.Yaw + MathF.Truncate(track.YawRate * time);
        float roll = track.Roll + MathF.Truncate(track.RollRate * time);
        if (track.WaveRate != 0)
        {
            int angle = (int)((time + track.WavePhase) * track.WaveRate) & 4095;
            int wave = (int)(MathF.Sin(angle * unit) * 4096);
            if (track.HeightDivisor != 0)
            {
                center.Y -= wave / track.HeightDivisor;
            }
            if (track.RollDivisor != 0)
            {
                roll += wave / track.RollDivisor;
            }
        }
        if (track.IntervalMask != 0)
        {
            // This ambient jitter is sampled by time so rendering twice or skipping
            // frames never advances the combat random stream.
            int epoch = ((frame + track.PhaseOffset) & ~track.IntervalMask) - track.PhaseOffset;
            int basis = epoch > 0 ? (int)(GameplayRandom.Sample((uint)epoch) & track.HeadingMask) : 0;
            yaw = basis + (GameplayRandom.Sample((uint)(frame + track.HeadingMask)) & track.NoiseMask);
        }
        Matrix4x4 rotation = Matrix4x4.CreateRotationZ(roll * unit) * Matrix4x4.CreateRotationY(yaw * unit);
        if (track.Inverse)
        {
            rotation = Matrix4x4.Transpose(rotation);
        }
        rotation.Translation = center;
        return rotation;
    }

    private void DrawShadow(ITriangleRenderer renderer, View view, BattleUnit unit, Pose pose)
    {
        BattleShadow plate = unit.Monster?.Shadow ?? resources.Catalog.BattleModels.PlayerShadow(unit.Member!.SerialId);
        int joint = pose.Model.FindNode("bone" + plate.Bone.ToString("D3", CultureInfo.InvariantCulture));
        if (joint < 0 || plate.Width == 0 || plate.Depth == 0)
        {
            return;
        }
        Vector3 position = (pose.Transforms[joint] * pose.World).Translation;
        position.Y = 2.5f;
        int divisor = unit.Has(BattleCondition.Mini) ? 2 : 1;
        int rx = plate.Width / divisor * 16 / 224;
        int rz = plate.Depth / divisor * 16 / 192;
        Matrix4x4 camera = Matrix4x4.CreateScale(rx * 14, 1, rz * 12) * Matrix4x4.CreateTranslation(position) * view.Camera;
        shadow ??= UnityTextureCache.Decode(resources.ReadShadowPlate());
        bool dissolving = unit.Knockout?.FadeRate != null;
        UnityRenderState pass = dissolving ? passes.Fade : passes.Shadow;
        TriangleMaterial material = pass.Material with { Texture = shadow, Sampler = TriangleSampler.LinearClamp };
        Vector3 color = dissolving ? environment.Light / 255 : new Vector3(64 * 2 * 0.6f / 255);
        Vector4 tint = new(color * pose.Intensity, 1);
        Span<CameraSpaceVertex> vertices = stackalloc CameraSpaceVertex[4];
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i] = new CameraSpaceVertex(Vector3.Transform(Ff9Shadow.Corners[i], camera), Ff9Shadow.Uvs[i], tint);
        }
        for (int i = 0; i < Ff9Shadow.Indices.Length; i += 3)
        {
            int[] indices = Ff9Shadow.Indices;
            CameraSpaceTriangleSubmission.Draw(renderer, vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]], view.Width, view.Height, view.Focal, material, affine: true);
        }
    }
}
