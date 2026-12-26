using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleRenderer(Ff9Resources resources) : IDisposable
{
    private readonly Ff9BattleEffectRenderer effects = new(resources);
    private readonly Dictionary<string, IReadOnlyList<UnityModelPart>> weapons = [];
    private readonly UnityTextureCache textures = new();
    private readonly Dictionary<int, Pose?> actors = [];
    private readonly Vector2[] centers = new Vector2[8];
    private Ff9Battle? current;
    private IReadOnlyList<UnityModelPart> arena = [];
    private IReadOnlyList<float[]> cameraTrack = [];
    private int players;
    private int openingFrame;

    public bool Opening => current?.Frame == 0 && openingFrame < cameraTrack.Count - 1;

    public bool AdvanceOpening(Ff9Battle battle)
    {
        Load(battle);
        if (!Opening)
        {
            return false;
        }
        openingFrame++;
        return true;
    }

    private void Load(Ff9Battle battle)
    {
        if (battle != current)
        {
            UnityModel background = resources.ReadBattleBackground(battle.Resources.Id);
            cameraTrack = Ff9BattleEffectNative.CaptureCamera(resources, battle);
            arena = background.Pose().OrderBy(part => background.Nodes[part.NodeIndex].Path == "Group_8" ? 0 : 1).ToArray();
            players = battle.Units.Count(unit => unit.IsPlayer);
            openingFrame = 0;
            weapons.Clear();
            textures.Clear();
            current = battle;
        }
    }

    public void Draw(ITriangleRenderer renderer, Ff9Battle battle, int width, int height)
    {
        Load(battle);
        actors.Clear();
        Array.Fill(centers, new Vector2(width * 0.5f, height * 0.5f));
        ReadOnlySpan<float> effectCamera = effects.Prepare(battle).Span;
        ReadOnlySpan<float> camera = effectCamera.IsEmpty ? cameraTrack[Opening ? openingFrame : cameraTrack.Count - 1] : effectCamera;
        View view = View.Create(width, height, camera);
        renderer.Begin(width, height, new Vector4(0, 0, 0, 1), 0);
        try
        {
            foreach (UnityModelPart part in arena)
            {
                DrawMesh(renderer, view, part, view.Camera);
            }
            foreach (BattleUnit unit in battle.Units)
            {
                if (unit.Active)
                {
                    DrawActor(renderer, view, battle, unit);
                }
            }
            effects.Draw(renderer, battle, width, height, slot => centers[slot]);
        }
        finally
        {
            renderer.End();
        }
    }

    private void DrawMesh(ITriangleRenderer renderer, View view, UnityModelPart part, Matrix4x4 camera)
    {
        PixelImage? image = part.Texture == null ? null : textures.Get(part.Texture);
        TriangleMaterial material = new(image, TriangleBlend.Alpha, TriangleDepthComparison.GreaterEqual, true, 0.5f, TriangleSampler.LinearWrap);
        Vector4 tint = part.Material?.Color ?? Vector4.One;
        CameraSpaceVertex Vertex(int i)
        {
            return new CameraSpaceVertex(Vector3.Transform(part.Vertices[i], camera), part.Uvs[i], tint);
        }

        int[] indices = part.Indices;
        for (int i = 0; i < indices.Length; i += 3)
        {
            CameraSpaceTriangleSubmission.Draw(renderer, Vertex(indices[i]), Vertex(indices[i + 1]), Vertex(indices[i + 2]), view.Width, view.Height, view.Focal, material, cull: true, clockwiseFront: true);
        }
    }

    private readonly record struct View(int Width, int Height, float Focal, Matrix4x4 Camera)
    {
        public static View Create(int width, int height, ReadOnlySpan<float> values)
        {
            if (values.Length != 13 || !float.IsFinite(values[12]) || values[12] <= 0)
            {
                throw new InvalidDataException("Invalid FFIX battle projection.");
            }
            float near = values[12];
            const float scale = 1f / 4096;
            Matrix4x4 camera = new(
                values[0] * scale, -values[3] * scale, values[6] * scale, 0,
                -values[1] * scale, values[4] * scale, -values[7] * scale, 0,
                values[2] * scale, -values[5] * scale, values[8] * scale, 0,
                values[9], -values[10], values[11], 1);

            // The battle frustum spans -100..120 vertically at the projection plane.
            // Normalize to the shared clipper's Z=1 near plane and offset the principal point.
            Matrix4x4 projection = Matrix4x4.CreateScale(1 / near);
            projection.M32 = -10 / (near * near);
            return new View(width, height, near * Math.Min(width / 320f, height / 220f), camera * projection);
        }

        public Vector2 Project(Vector3 point)
        {
            return new Vector2(Width * 0.5f, Height * 0.5f) + new Vector2(point.X, -point.Y) * (Focal / Math.Max(1, point.Z));
        }
    }

    public void Dispose()
    {
        effects.Dispose();
    }
}
