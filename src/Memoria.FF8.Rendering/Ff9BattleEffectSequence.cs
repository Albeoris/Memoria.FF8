using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

/// <summary>Samples the sequence owner's animation, facing and displacement against effect loading and playback.</summary>
internal sealed class Ff9BattleEffectSequence
{
    private readonly Ff9BattleEffectRig rig;
    private readonly BattleVisualSequence sequence;
    private readonly BattleUnit unit;
    private readonly Vector3 origin;
    private readonly Vector3 target;
    private readonly List<Ff9BattleEffectPose> frames = [];
    private int? loaded;

    public int Slot => unit.Slot;
    public int Request { get; private set; }
    public int Start { get; private set; }
    public int Count => frames.Count;
    public Ff9BattleEffectPose this[int index] => frames[index];

    public Ff9BattleEffectSequence(Ff9BattleEffectRig rig, BattleVisualSequence sequence, Ff9Battle battle, BattleAction action)
    {
        this.rig = rig;
        this.sequence = sequence;
        unit = battle.Units.First(actor => actor.Slot == action.Slot);
        int players = battle.Units.Count(actor => actor.IsPlayer);
        BattlePattern formation = battle.Resources.Scene.Patterns[battle.PatternIndex];
        origin = Ff9BattlePose.Origin(unit, players, formation);
        int count = 0;
        foreach (BattleUnit actor in battle.Units)
        {
            if ((action.TargetMask & actor.Mask) != 0)
            {
                target += Ff9BattlePose.Origin(actor, players, formation);
                count++;
            }
        }
        if (count > 0)
        {
            target /= count;
        }
        Sample();
    }

    public void Ready(int frame)
    {
        if (loaded == null)
        {
            loaded = frame;
            Sample();
        }
    }

    public void Finish(int frame)
    {
        if (sequence.Steps.Any(step => step.Operation == BattleVisualOperation.Finish))
        {
            Sample(frame);
        }
    }

    private void Sample(int finish = 0)
    {
        frames.Clear();
        int animation = -1;
        int animationStart = 0;
        int animationLength = 0;
        int hidden = unit.HiddenMeshes;
        Vector3 position = origin;
        float heading = unit.Heading;
        float turnFrom = heading;
        float turnBy = 0;
        int turnTime = 0;
        int turnStart = 0;

        foreach (BattleVisualStep step in sequence.Steps)
        {
            int value = step.Value;
            switch (step.Operation)
            {
                case BattleVisualOperation.Wait:
                    Advance(value, position);
                    break;
                case BattleVisualOperation.Approach:
                case BattleVisualOperation.AdvanceZ:
                    Vector3 direction = new(target.X - position.X, 0, target.Z - position.Z);
                    if (direction != Vector3.Zero)
                    {
                        Vector3 axis = step.Operation == BattleVisualOperation.Approach ? Vector3.Normalize(direction) : -Vector3.UnitZ;
                        Advance(value, position + direction + Vector3.Truncate(axis * step.Z));
                    }
                    else
                    {
                        Advance(value, position);
                    }
                    break;
                case BattleVisualOperation.Return:
                    Advance(value, origin);
                    break;
                case BattleVisualOperation.Animation:
                    animation = value;
                    animationStart = frames.Count;
                    animationLength = animation < 0 ? rig.Clip(unit, unit.StandAnimation).FrameCount : rig.Clip(animation).FrameCount;
                    break;
                case BattleVisualOperation.WaitAnimation:
                    Advance(animationStart + animationLength - frames.Count, position);
                    break;
                case BattleVisualOperation.Effect:
                    Request = frames.Count + value;
                    break;
                case BattleVisualOperation.WaitLoaded:
                    Advance(Request + loaded.GetValueOrDefault() - frames.Count, position);
                    break;
                case BattleVisualOperation.Start:
                    Start = frames.Count - Request;
                    break;
                case BattleVisualOperation.Finish:
                    Advance(Request + finish - frames.Count, position);
                    break;
                case BattleVisualOperation.Turn:
                    turnFrom = heading;
                    turnStart = frames.Count;
                    turnTime = value;
                    float angle = step.X switch
                    {
                        0x8000 => unit.Heading,
                        0x8001 when target.X != position.X || target.Z != position.Z => MathF.Atan2(position.X - target.X, position.Z - target.Z) * (180 / MathF.PI),
                        >= 0x8000 => heading,
                        _ => step.X * (360f / 4096)
                    };
                    turnBy = MathF.IEEERemainder(angle + step.Y * (360f / 4096) - heading, 360);
                    if (turnTime == 0)
                    {
                        heading += turnBy;
                    }
                    break;
                case BattleVisualOperation.Move:
                case BattleVisualOperation.MoveBy:
                    Vector3 endpoint = new(step.X, step.Y, step.Z);
                    Advance(value, step.Operation == BattleVisualOperation.MoveBy ? position + endpoint : endpoint);
                    break;
                case BattleVisualOperation.Hide:
                    hidden |= value;
                    break;
                case BattleVisualOperation.Show:
                    hidden &= ~value;
                    break;
            }
        }

        void Advance(int ticks, Vector3 destination)
        {
            if (ticks > 4096 - frames.Count)
            {
                throw new InvalidDataException("Battle animation sequence exceeds the effect timeline.");
            }
            Vector3 from = position;
            for (int tick = 1; tick <= ticks; tick++)
            {
                if (turnTime > 0)
                {
                    float progress = Math.Min(1, (frames.Count + 1 - turnStart) / (float)turnTime);
                    heading = turnFrom + turnBy * progress;
                }
                position = Vector3.Lerp(from, destination, tick / (float)ticks);
                int local = Math.Min(frames.Count - animationStart, Math.Max(0, animationLength - 1));
                frames.Add(new Ff9BattleEffectPose(position, heading, unit.StandAnimation, local, unit.Hidden, hidden, animation < 0 ? null : animation));
            }
        }
    }
}
