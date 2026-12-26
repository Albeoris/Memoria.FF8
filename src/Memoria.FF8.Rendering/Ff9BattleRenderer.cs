using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleRenderer(Ff9Resources resources, Func<ITriangleRenderer>? createRenderer = null) : IDisposable
{
    private readonly Ff9BattleEffectRenderer effects = new(resources, createRenderer);
    private readonly Dictionary<string, IReadOnlyList<UnityModelPart>> weapons = [];
    private readonly Ff9ModelTextures textures = new(resources);
    private readonly Dictionary<int, Pose?> actors = [];
    private readonly Vector2[] centers = new Vector2[8];
    private readonly Vector3?[] figureJoints = new Vector3?[8];
    private View figureView;
    private Ff9Battle? current;
    private IReadOnlyList<float[]> cameraTrack = [];
    private int players;
    private int openingFrame;
    private int? resultFrame;
    private IReadOnlyList<BattleCameraSample> victoryTrack = [];
    private int? victoryFade;

    private int OpeningLength => Math.Max(cameraTrack.Count - 1, Ff9BattleEffectNative.WipeFrames);
    public bool Opening => current is { Entering: true } && openingFrame + current.Frame < OpeningLength;

    public int ResultDelay(Ff9Battle battle)
    {
        Load(battle);
        if (victoryFade == null)
        {
            if (battle.VictoryPose)
            {
                (victoryTrack, victoryFade) = Ff9BattleEffectNative.CaptureVictoryCamera(battle);
            }
            else
            {
                victoryFade = 0;
            }
        }
        return victoryFade.Value + Ff9BattleEffectNative.WipeFrames;
    }

    public Vector2 ActorCenter(int slot) => centers[slot];
    public Vector2? FigureAnchor(int slot, bool periodic = false)
    {
        if (figureJoints[slot] is not { } joint)
        {
            return null;
        }
        joint.Y += periodic ? -12 : 4;
        Vector3 point = Vector3.Transform(joint, figureView.Camera);
        return point.Z > 0 ? figureView.Project(point) : null;
    }

    public bool AdvanceOpening(Ff9Battle battle, Ff9Session? session = null)
    {
        Load(battle);
        if (!battle.AdvanceOpening(OpeningLength, session))
        {
            return false;
        }
        openingFrame = battle.OpeningFrame;
        return true;
    }

    public void Unload()
    {
        if (current == null)
        {
            return;
        }
        effects.Unload();
        current = null;
        cameraTrack = [];
        victoryTrack = [];
        victoryFade = null;
        resultFrame = null;
        weapons.Clear();
        textures.Clear();
        actors.Clear();
        countdowns.Clear();
        Array.Clear(figureJoints);
        Array.Clear(centers);
        arena.Clear();
        ground.Clear();
        motion = [];
        objectCameras = [];
        shadow = null;
    }

    private void Load(Ff9Battle battle)
    {
        if (battle != current)
        {
            Unload();
            LoadArena(battle.Resources.Id);
            cameraTrack = Ff9BattleEffectNative.CaptureCamera(resources, battle);
            players = battle.Units.Count(unit => unit.IsPlayer);
            openingFrame = battle.Entering || battle.OpeningFrame > 0 ? Math.Clamp(battle.OpeningFrame, 0, OpeningLength) : OpeningLength;
            current = battle;
        }
    }

    public void Draw(ITriangleRenderer renderer, Ff9Battle battle, int width, int height, int? ending = null)
    {
        Load(battle);
        if (ending == null && effects.MissingScreen(battle, width, height) is { } still)
        {
            DrawFrame(renderer, still.Project(battle), width, height, null, frozen: true);
        }
        DrawFrame(renderer, new BattleSceneFrame(battle), width, height, ending, frozen: false);
    }

    private void DrawFrame(ITriangleRenderer renderer, BattleSceneFrame sample, int width, int height, int? ending, bool frozen)
    {
        Ff9Battle battle = sample.Battle;
        resultFrame = ending;
        actors.Clear();
        countdowns.Clear();
        Array.Fill(centers, new Vector2(width * 0.5f, height * 0.5f));
        Array.Clear(figureJoints);
        ScreenFade? wipe = null;
        int cameraFrame = sample.Frame + openingFrame;
        const int fadeTicks = Ff9BattleEffectNative.WipeFrames;
        ReadOnlySpan<float> camera = effects.Prepare(sample).Span;
        if (ending is int elapsed)
        {
            int fadeStart = ResultDelay(battle) - fadeTicks;
            if (battle.Result != 5 && elapsed >= fadeStart)
            {
                wipe = new ScreenFade(2, fadeTicks, 0, 255, 255, 255) { StartFrame = fadeStart };
            }
            if (victoryTrack.Count != 0)
            {
                camera = victoryTrack.Last(sample => sample.Frame <= elapsed).Matrix;
            }
        }
        else if (Opening && cameraFrame < fadeTicks)
        {
            wipe = new ScreenFade(2, fadeTicks, 0, 0, 0, 0) { StartFrame = 0, Origin = new Vector3(255) };
        }
        if (camera.IsEmpty)
        {
            camera = cameraTrack[Opening ? Math.Min(cameraFrame, cameraTrack.Count - 1) : cameraTrack.Count - 1];
        }
        View view = View.Create(width, height, camera);
        figureView = view;
        if (!frozen)
        {
            PrepareCapture(renderer, battle);
        }
        renderer.Begin(width, height, new Vector4(0, 0, 0, 1), 0);
        try
        {
            int sceneFrame = cameraFrame + ending.GetValueOrDefault();
            DrawScene(renderer, view, sample, sceneFrame);
            if (wipe == null)
            {
                DrawRain(renderer, view, battle, sceneFrame);
            }
            if (!ending.HasValue)
            {
                effects.DrawStatuses(renderer, sample, view, Joint);
                if (frozen)
                {
                    effects.Freeze(renderer, battle, battle.Performance!, sample.Frame - 1, width, height);
                    return;
                }
                effects.Draw(renderer, battle, width, height, ActorCenter);
                Ff9ScreenFilter.Draw(renderer, battle.Fade, battle.Frame, Vector2.Zero, new Vector2(width, height));
            }
            Ff9ScreenFilter.Draw(renderer, wipe, ending ?? cameraFrame, Vector2.Zero, new Vector2(width, height));
        }
        finally
        {
            renderer.End();
        }

        Vector3 Joint(int slot, int bone)
        {
            if (!actors.TryGetValue(slot, out Pose? actor) || actor == null)
            {
                throw new InvalidDataException($"Missing battle actor for status marker at slot {slot}.");
            }
            return actor.Bone(bone).Translation;
        }
    }

    private readonly CameraSpaceMesh cameraMesh = new();

    private void DrawMesh(ITriangleRenderer renderer, View view, UnityModelPart part, Matrix4x4 camera, Vector4 tint, Vector2 uvOffset, UnityRenderState state, bool affine)
    {
        PixelImage? image = textures.Image(part);
        TriangleMaterial material = state.Material with { Texture = image };
        ReadOnlySpan<CameraSpaceVertex> vertices = cameraMesh.Transform(part.Vertices, part.Uvs, camera, tint, Vector2.One, uvOffset);

        int[] indices = part.Indices;
        for (int i = 0; i < indices.Length; i += 3)
        {
            CameraSpaceTriangleSubmission.Draw(renderer, vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]], view.Width, view.Height, view.Focal, material, cull: state.Cull, clockwiseFront: true, affine: affine);
        }
    }

    internal readonly record struct View(int Width, int Height, float Near, float Focal, Matrix4x4 Camera)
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
            return new View(width, height, near, near * Math.Min(width / 320f, height / 220f), camera * projection);
        }

        public float CameraDistance(Vector3 point)
        {
            // Undo the principal point shift before measuring the distance in model units.
            point.Y += point.Z * 10 / Near;
            return point.Length() * Near;
        }

        public Vector2 Project(Vector3 point)
        {
            return new Vector2(Width * 0.5f, Height * 0.5f) + new Vector2(point.X, -point.Y) * (Focal / Math.Max(1, point.Z));
        }
    }

    public void Dispose()
    {
        Unload();
        effects.Dispose();
    }
}
