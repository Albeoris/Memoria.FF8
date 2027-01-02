using System.Numerics;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

/// <summary>Projects the current battle clock sample. Drawing cannot advance the command or its effects.</summary>
public sealed partial class Ff9BattleEffectRenderer(Ff9Resources resources, Func<ITriangleRenderer>? createRenderer = null) : IDisposable
{
    private readonly Ff9BattleEffectPose?[] poses = new Ff9BattleEffectPose?[8];
    private readonly Func<ITriangleRenderer>? captureFactory = createRenderer;
    private Ff9Battle? current;
    private readonly Dictionary<int, IReadOnlyDictionary<EffectPageKey, EffectTexture>?> pageBindings = [];
    private readonly UnityTextureCache boundTextures = new();
    private bool statusTextureInUse;
    private bool disposed;

    public float BackgroundIntensity { get; private set; } = 1;

    public Ff9BattleEffectPose? ActorPose(int slot) => poses[slot];

    internal Ff9BattleEffectRig Rig => current?.Rig ?? throw new InvalidOperationException("No battle is prepared.");

    /// <summary>Returns the active overlay's 3x3 fixed-point orientation, translation and projection distance.</summary>
    public ReadOnlyMemory<float> Prepare(Ff9Battle battle)
    {
        return Prepare(new BattleSceneFrame(battle));
    }

    internal ReadOnlyMemory<float> Prepare(BattleSceneFrame sample)
    {
        Ff9Battle battle = sample.Battle;
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!battle.RetainEffectGraphics)
        {
            throw new InvalidOperationException("The selected battle has no retained rendering commands. Restore it with graphics enabled before drawing.");
        }
        if (!ReferenceEquals(battle.Resources.Assets, resources))
        {
            throw new InvalidOperationException("Battle and renderer must share the selected installation.");
        }

        if (battle != current)
        {
            Unload();
            current = battle;
        }
        if (battle.Performance != targetOwner)
        {
            pages.Clear();
            targets.Clear();
            targetOwner = battle.Performance;
            ReleaseScreens();
        }
        statusTextureInUse = false;
        BackgroundIntensity = 1;
        Array.Clear(poses);
        ReadOnlyMemory<float> camera = battle.ActionCamera;
        if (battle.Performance is not BattlePerformance performance)
        {
            return camera;
        }
        int now = sample.Frame - 1;
        int sequenceFrame = now - performance.Timing.Start;
        if (performance.RowChange is BattleChange change && (uint)sequenceFrame < change.Duration)
        {
            poses[performance.Timing.Slot] = change.Sample(sequenceFrame);
        }
        if (performance.Sequence is Ff9BattleEffectSequence track && (uint)sequenceFrame < track.Count)
        {
            poses[track.Slot] = track[sequenceFrame];
        }
        foreach (BattlePerformance.Playback effect in performance.Effects)
        {
            int elapsed = now - effect.Start;
            if ((uint)elapsed >= effect.Frames.Count)
            {
                continue;
            }

            Ff9BattleEffectFrame frame = effect.Frames[elapsed];
            statusTextureInUse |= frame.StatusTextureInUse;
            BackgroundIntensity *= frame.BackgroundIntensity / 128f;
            if (effect.Overlay)
            {
                camera = frame.Camera;
            }
            foreach ((int slot, Ff9BattleEffectPose pose) in frame.Poses)
            {
                poses[slot] = pose;
            }
        }
        return camera;
    }

    public void Draw(ITriangleRenderer renderer, Ff9Battle battle, int width, int height, Func<int, Vector2> actorCenter)
    {
        Prepare(battle);
        if (battle.Performance is not BattlePerformance performance)
        {
            return;
        }
        PrepareSnapshots(renderer, battle, performance, width, height);
        PrepareScreen(renderer, battle, performance, width, height);
        float scale = Math.Min(width / 320f, height / 220f);
        Vector2 viewport = new(width * 0.5f - 160 * scale, height * 0.5f - 110 * scale);
        foreach (BattlePerformance.Playback effect in performance.Effects)
        {
            int elapsed = battle.Frame - 1 - effect.Start;
            if ((uint)elapsed >= effect.Frames.Count || performance.Miss && !effect.Overlay)
            {
                continue;
            }

            Ff9BattleEffectFrame frame = effect.Frames[elapsed];
            Vector2 origin = viewport;
            if (!effect.Overlay)
            {
                Vector2 center = actorCenter(effect.TargetSlot);
                if (!float.IsFinite(center.X) || !float.IsFinite(center.Y))
                {
                    continue;
                }

                origin = center - Project(frame.Camera, effect.Target) * scale;
            }
            targets.TryGetValue(effect, out TargetState? state);
            if ((frame.WritesArea || frame.Ground != null) && state?.Frame != elapsed)
            {
                throw new InvalidOperationException("The selected battle effect requires an offscreen pass before drawing the scene.");
            }
            DrawPackets(renderer, effect.EffectId, frame, origin, scale, state, writing: false);
        }
        KeepScreen(renderer, battle, performance, width, height);
        ReleaseUnusedCaptures();
    }

    private static Vector2 Project(float[] matrix, Vector3 point)
    {
        float x = Transform(0);
        float y = Transform(1);
        float z = Transform(2);
        return new Vector2(160, 120) + new Vector2(x, y) * (matrix[12] / Math.Max(1, z));

        float Transform(int row)
        {
            return matrix[9 + row] + (point.X * matrix[row * 3] + point.Y * matrix[row * 3 + 1] + point.Z * matrix[row * 3 + 2]) / 4096;
        }
    }

    internal void Unload()
    {
        Array.Clear(poses);
        ReleaseScreens();
        pageBindings.Clear();
        boundTextures.Clear();
        ResetDraws();
        pool.Clear();
        pages.Clear();
        targets.Clear();
        targetOwner = null;
        (offscreen as IDisposable)?.Dispose();
        offscreen = null;
        statusTextures.Clear();
        current = null;
    }

    public void Dispose()
    {
        Unload();
        disposed = true;
    }
}
