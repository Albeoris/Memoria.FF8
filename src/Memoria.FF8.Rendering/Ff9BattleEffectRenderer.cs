using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed record Ff9BattleEffectPose(Vector3 Position, float Heading, int Motion, int MotionFrame, bool Hidden, int HiddenMeshes, int? AnimationId = null);

/// <summary>Plays installed battle effects on the battle clock, independent of how often the scene is drawn.</summary>
public sealed partial class Ff9BattleEffectRenderer(Ff9Resources resources) : IDisposable
{
    private sealed record Playback(int Start, int Duration, bool Overlay, int TargetSlot, Vector3 Target, bool Miss, IReadOnlyList<Ff9BattleEffectFrame> Frames);

    private readonly Ff9BattleEffectRig rig = new(resources);
    private readonly List<Playback> effects = [];
    private readonly List<(int Start, Ff9BattleEffectSequence Track)> sequences = [];
    private readonly Ff9BattleEffectPose?[] poses = new Ff9BattleEffectPose?[8];
    private Ff9Battle? current;
    private int actionIndex;
    private bool disposed;

    public Ff9BattleEffectPose? ActorPose(int slot) => poses[slot];

    internal Ff9BattleEffectRig Rig => rig;

    /// <summary>Returns the active overlay's 3x3 fixed-point orientation, translation and projection distance.</summary>
    public ReadOnlyMemory<float> Prepare(Ff9Battle battle)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (current != battle)
        {
            effects.Clear();
            sequences.Clear();
            rig.Clear();
            current = battle;
            actionIndex = 0;
        }

        while (actionIndex < battle.Actions.Count)
        {
            Enqueue(battle, battle.Actions[actionIndex]);
            actionIndex++;
        }

        Array.Clear(poses);
        ReadOnlyMemory<float> camera = default;
        int now = battle.Frame - 1;
        sequences.RemoveAll(sequence => now >= sequence.Start + sequence.Track.Count);
        foreach ((int start, Ff9BattleEffectSequence track) in sequences)
        {
            if (now >= start)
            {
                poses[track.Slot] = track[now - start];
            }
        }
        effects.RemoveAll(effect => now >= effect.Start + effect.Duration);
        foreach (Playback effect in effects)
        {
            if (now < effect.Start)
            {
                continue;
            }

            Ff9BattleEffectFrame frame = effect.Frames[now - effect.Start];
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

    private void Enqueue(Ff9Battle battle, BattleAction action)
    {
        if (action.TargetMask == 0)
        {
            return;
        }

        BattleEffectCue cue;
        Ff9BattleEffectSequence? track = null;
        if (action.Kind == BattleActionKind.Attack)
        {
            BattleUnit actor = battle.Units.First(unit => unit.Slot == action.Slot);
            cue = new BattleEffectCue(100 + actor.Member!.SerialId);
        }
        else if (action.Kind is BattleActionKind.EnemyCommand or BattleActionKind.ScriptSequence or BattleActionKind.Counter or BattleActionKind.Death)
        {
            BattleVisualSequence sequence = BattleVisualSequence.Read(resources.BattleSequence(battle.Resources.Id).Span, action.Ability);
            track = new Ff9BattleEffectSequence(rig, sequence, battle, action);
            if (sequence.Effect is not BattleEffectCue request)
            {
                sequences.Add((action.Frame, track));
                return;
            }
            cue = request;
        }
        else
        {
            return;
        }

        Ff9BattleEffectNative execution = new(resources, rig, battle, action, cue);
        IReadOnlyList<Ff9BattleEffectFrame> frames = execution.Capture(track);
        int start = action.Frame + (track?.Request ?? 0);
        int duration = frames.Count;
        if (action.Kind == BattleActionKind.ScriptSequence && battle.Resources.SequenceSignals.TryGetValue(action.Ability, out BattleSequenceSignal? signal))
        {
            if (execution.SignalFrame - execution.StartFrame != signal.TriggerFrame)
            {
                throw new InvalidDataException($"Effect {cue.Id} callback differs from the event schedule.");
            }
            start -= execution.StartFrame;
            duration = Math.Min(duration, execution.StartFrame + signal.FinishFrame);
        }
        if (track != null)
        {
            track.Finish(duration);
            sequences.Add((start - track.Request, track));
        }
        effects.Add(new Playback(start, duration, execution.Overlay, execution.TargetSlot, execution.Target, action.Miss, frames));
    }

    public void Draw(ITriangleRenderer renderer, Ff9Battle battle, int width, int height, Func<int, Vector2> actorCenter)
    {
        Prepare(battle);
        float scale = Math.Min(width / 320f, height / 220f);
        Vector2 viewport = new(width * 0.5f - 160 * scale, height * 0.5f - 110 * scale);
        foreach (Playback effect in effects)
        {
            int elapsed = battle.Frame - 1 - effect.Start;
            if (elapsed < 0 || effect.Miss && !effect.Overlay)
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
            DrawPackets(renderer, frame, origin, scale);
        }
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

    public void Dispose()
    {
        effects.Clear();
        sequences.Clear();
        rig.Clear();
        Array.Clear(poses);
        current = null;
        disposed = true;
    }
}
