using System.Globalization;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleRenderer
{
    private sealed record Layer(UnityModelPart Part, bool Sky, UnityRenderState State, FieldTextureTrack? Scroll);

    private readonly List<Layer> arena = [];
    private BattleEnvironment environment;
    private PixelImage? shadow;

    private void LoadArena(int battle)
    {
        arena.Clear();
        environment = resources.ReadBattleEnvironment(battle);
        UnityModel background = resources.ReadBattleBackground(battle);
        UnityModel[] objects = new UnityModel[environment.ObjectCount];
        for (int i = 0; i < objects.Length; i++)
        {
            objects[i] = resources.ReadArenaObject(environment.Number, i);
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

        AddLayers(background);
        foreach (UnityModel model in objects)
        {
            AddLayers(model);
        }
        // Keep mesh and submesh order within a queue, including coincident surfaces.
        Layer[] ordered = arena.OrderBy(layer => layer.State.Queue).ToArray();
        arena.Clear();
        arena.AddRange(ordered);

        void AddLayers(UnityModel model)
        {
            foreach (UnityModelPart part in model.Pose())
            {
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
                UnityShaderPass pass = resources.ReadShaderPass("PSX/BattleMap_" + group + suffix);
                UnityRenderState state = UnityRenderState.From(pass);
                if (suffix == "_Abr_0")
                {
                    state = state with { Material = state.Material with { AlphaMultiplier = 110f / 255 } };
                }
                FieldTextureTrack? scroll = part.Material != null ? animated.GetValueOrDefault(part.Material) : null;
                arena.Add(new Layer(part, group == "Sky", state, scroll));
            }
        }
    }

    private void DrawArena(ITriangleRenderer renderer, View view, int frame)
    {
        float angle = ((long)environment.SkyRotation * frame >> 3) * MathF.Tau / 4096;
        Matrix4x4 sky = Matrix4x4.CreateRotationY(angle) * view.Camera;
        foreach (Layer layer in arena)
        {
            Vector2 offset = Vector2.Zero;
            if (layer.Scroll is { } track && layer.Part.Texture is { } texture)
            {
                Vector2 pixel = track.Frames.Length == 0
                    ? new Vector2(0, (long)frame * track.Rate >> 12)
                    : track.Frames[track.Sample(frame % track.Duration)] - track.Target;
                offset = pixel / new Vector2(texture.Width, texture.Height);
            }
            DrawMesh(renderer, view, layer.Part, layer.Sky ? sky : view.Camera, Vector3.One, offset, layer.State);
        }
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
        int rx = plate.Width * 16 / 224;
        int rz = plate.Depth * 16 / 192;
        Matrix4x4 camera = Matrix4x4.CreateScale(rx * 14, 1, rz * 12) * Matrix4x4.CreateTranslation(position) * view.Camera;
        shadow ??= UnityTextureCache.Decode(resources.ReadShadowPlate());
        TriangleMaterial material = new(shadow, TriangleBlend.Subtract, TriangleDepthComparison.GreaterEqual, false, 0, TriangleSampler.LinearClamp);
        Vector4 tint = new(new Vector3(64 * 2 * 0.6f / 255), 1);
        Span<CameraSpaceVertex> vertices = stackalloc CameraSpaceVertex[4];
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i] = new CameraSpaceVertex(Vector3.Transform(Ff9Shadow.Corners[i], camera), Ff9Shadow.Uvs[i], tint);
        }
        for (int i = 0; i < Ff9Shadow.Indices.Length; i += 3)
        {
            int[] indices = Ff9Shadow.Indices;
            CameraSpaceTriangleSubmission.Draw(renderer, vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]], view.Width, view.Height, view.Focal, material);
        }
    }
}
