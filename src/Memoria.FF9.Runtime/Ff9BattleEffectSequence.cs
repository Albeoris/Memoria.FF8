using System.Numerics;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

/// <summary>Samples the sequence owner's animation, facing and displacement against effect loading and playback.</summary>
internal sealed class Ff9BattleEffectSequence
{
    private readonly Ff9BattleEffectRig rig;
    private readonly BattleVisualSequence sequence;
    private readonly BattleUnit unit;
    private readonly Vector3 origin;
    private readonly int startingTick;
    private readonly Vector3 target;
    private readonly List<Ff9BattleEffectPose> frames = [];
    private readonly CueTiming[] timings;
    private readonly Dictionary<int, List<BattleVisualStep>> changes = [];
    private readonly List<(int Tick, int Number, BattleVisualOperation Operation)> cameras = [];
    private readonly bool defaultCamera;
    public bool? OpeningCamera { get; set; }
    public bool HasOptionalOpeningCamera => !defaultCamera && cameras.Any(camera => camera.Tick == 0 && camera.Operation == BattleVisualOperation.Camera);
    public HashSet<int> AnimationEnds { get; } = [];

    internal sealed class CueTiming
    {
        public int Request;
        public int Start;
        public int? Loaded;
        public int Finish;
    }

    public int Slot => unit.Slot;
    public List<int> Calculations { get; } = [];
    public Dictionary<int, BattleVisualStep> Sounds { get; } = [];
    public CueTiming Timing(int effect) => timings[effect];
    public int Count => frames.Count;
    public int Duration => changes.Count == 0 ? Count : Math.Max(Count, changes.Keys.Max() + 1);
    public IReadOnlyList<BattleVisualStep> ChangesAt(int frame) => changes.TryGetValue(frame, out List<BattleVisualStep>? steps) ? steps : [];
    public Ff9BattleEffectPose this[int index] => frames[index];

    public Ff9BattleEffectSequence(Ff9BattleEffectRig rig, BattleVisualSequence sequence, Ff9Battle battle, BattleAction action)
    {
        this.rig = rig;
        this.sequence = sequence;
        var attacks = battle.Resources.Scene.Attacks;
        defaultCamera = (uint)action.Ability < attacks.Count && attacks[action.Ability].DefaultCamera;
        timings = sequence.Effects.Select(_ => new CueTiming()).ToArray();
        unit = battle.Units.First(actor => actor.Slot == action.Slot);
        int players = battle.Units.Count(actor => actor.IsPlayer);
        BattlePattern formation = battle.Resources.Scene.Patterns[battle.PatternIndex];
        origin = Placement(unit);
        startingTick = Ff9BattlePose.AnimationTick(unit, battle.OpeningFrame);
        int count = 0;
        foreach (BattleUnit actor in battle.Units)
        {
            if ((action.TargetMask & actor.Mask) != 0)
            {
                target += Placement(actor);
                count++;
            }
        }
        if (count > 0)
        {
            target /= count;
        }
        Sample();

        Vector3 Placement(BattleUnit actor)
        {
            if (actor.MasterSlot == actor.Slot)
            {
                return Ff9BattlePose.Origin(actor, players, formation, battle.Frame);
            }
            BattleUnit main = battle.Units.Single(candidate => candidate.Slot == actor.MasterSlot);
            Vector3 position = Ff9BattlePose.Origin(main, players, formation, battle.Frame);
            int tick = Ff9BattlePose.AnimationTick(main, battle.OpeningFrame);
            Ff9BattleEffectPose owner = new(position, main.Heading, Ff9BattlePose.StandMotion(main), tick, main.Hidden, main.HiddenMeshes);
            return rig.JointMatrix(main, owner, actor.TargetBone).Translation with { Y = 0 };
        }
    }

    public int CameraAt(int tick, out bool run)
    {
        run = false;
        for (int i = cameras.Count - 1; i >= 0; i--)
        {
            var camera = cameras[i];
            if (camera.Tick <= tick && (camera.Operation != BattleVisualOperation.Camera || defaultCamera || camera.Tick == 0 && OpeningCamera == true))
            {
                run = camera.Tick == tick && camera.Operation != BattleVisualOperation.CameraNumber;
                return camera.Number;
            }
        }
        return 0;
    }

    public void Ready(int index, int frame)
    {
        if (timings[index].Loaded == null)
        {
            timings[index].Loaded = frame;
            Sample();
        }
    }

    public void Finish(int index, int frame)
    {
        timings[index].Finish = frame;
        Sample();
    }

    private void Sample()
    {
        frames.Clear();
        changes.Clear();
        cameras.Clear();
        AnimationEnds.Clear();
        Calculations.Clear();
        Sounds.Clear();
        int due = -1;
        bool cameraTimeKnown = true;
        CueTiming current = new();
        int animation = -1;
        int animationStart = 0;
        int animationLength = 0;
        Ff9BattleEffectPose? held = null;
        int hidden = unit.HiddenMeshes;
        int idle = unit.StandAnimation;
        int scale = unit.Scale;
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
                case BattleVisualOperation.Calculate:
                    Calculations.Add(frames.Count);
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
                    // An absent clip still consumes one animation tick. Only
                    // the sampled joints hold their pose while movement,
                    // facing, sounds and subsequent instructions continue.
                    bool hold;
                    (animationLength, hold) = animation < 0 ? (rig.Clip(unit, idle).FrameCount, false) : rig.MotionTiming(animation);
                    if (hold)
                    {
                        held = frames.Count > 0 ? frames[^1] : new Ff9BattleEffectPose(origin, unit.Heading, Ff9BattlePose.StandMotion(unit), startingTick, unit.Hidden, unit.HiddenMeshes);
                    }
                    else
                    {
                        held = null;
                    }
                    break;
                case BattleVisualOperation.WaitAnimation:
                    Advance(animationStart + animationLength - frames.Count, position);
                    if (value != 0)
                    {
                        AnimationEnds.Add(frames.Count);
                    }
                    break;
                case BattleVisualOperation.Effect:
                    current = timings[value];
                    current.Request = frames.Count + sequence.Effects[value].Delay;
                    break;
                case BattleVisualOperation.WaitLoaded:
                    cameraTimeKnown &= current.Loaded.HasValue;
                    Advance(current.Request + current.Loaded.GetValueOrDefault() - frames.Count, position);
                    break;
                case BattleVisualOperation.Start:
                    current.Start = frames.Count - current.Request;
                    break;
                case BattleVisualOperation.Finish:
                    cameraTimeKnown &= current.Finish != 0;
                    Advance(current.Request + current.Finish - frames.Count, position);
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
                case BattleVisualOperation.Scale:
                    if (step.X == 0)
                    {
                        throw new InvalidDataException("A battle scale transition requires a nonzero duration.");
                    }
                    int originalScale = scale;
                    int finalScale = value == -1 ? 4096 : originalScale * value / 4096;
                    for (int tick = 1; tick <= step.X; tick++)
                    {
                        scale = originalScale + (finalScale - originalScale) * tick / step.X;
                        Change(new BattleVisualStep(BattleVisualOperation.Scale, scale));
                        Advance(1, position);
                    }
                    break;
                case BattleVisualOperation.Sound:
                    // There is one countdown per sequence. Reassigning it
                    // before playback replaces the pending sound.
                    if (due >= frames.Count)
                    {
                        Sounds.Remove(due);
                    }
                    if (step.X < byte.MaxValue && value != ushort.MaxValue)
                    {
                        due = frames.Count + step.X;
                        Sounds[due] = step;
                    }
                    break;
                case BattleVisualOperation.Hide:
                    hidden |= value;
                    Change(step);
                    break;
                case BattleVisualOperation.Show:
                    hidden &= ~value;
                    Change(step);
                    break;
                case BattleVisualOperation.Idle:
                    idle = value;
                    Change(step);
                    break;
                case BattleVisualOperation.CameraNumber:
                case BattleVisualOperation.Camera:
                case BattleVisualOperation.ForcedCamera:
                    // A provisional sample places unresolved waits at zero. Never
                    // send those shots to the module before it signals readiness.
                    if (cameraTimeKnown)
                    {
                        cameras.Add((frames.Count, value, step.Operation));
                    }
                    if (step.Operation != BattleVisualOperation.CameraNumber)
                    {
                        Change(step);
                    }
                    break;
                case BattleVisualOperation.Fade:
                    for (int i = 0; i < value; i++)
                    {
                        Change(new BattleVisualStep(BattleVisualOperation.Fade, (value - i - 1) * 32 / value), i);
                    }
                    break;
                case BattleVisualOperation.Message:
                case BattleVisualOperation.Title:
                case BattleVisualOperation.TexturePlay:
                case BattleVisualOperation.TextureOnce:
                case BattleVisualOperation.TextureStop:
                case BattleVisualOperation.TargetBone:
                case BattleVisualOperation.Shadow:
                    Change(step);
                    break;
            }
        }

        void Change(BattleVisualStep step, int offset = 0)
        {
            int frame = frames.Count + offset;
            if (!changes.TryGetValue(frame, out List<BattleVisualStep>? values))
            {
                changes.Add(frame, values = []);
            }
            values.Add(step);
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
                int? clip = held != null ? held.AnimationId : animation < 0 ? null : animation;
                frames.Add(new Ff9BattleEffectPose(position, heading, held?.Motion ?? idle, held?.MotionFrame ?? local, unit.Hidden, hidden, clip, scale));
            }
        }
    }
}
