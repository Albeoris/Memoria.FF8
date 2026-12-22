using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public enum Ff7BattleSummonCameraMotion
{
    Linear,
    Hold,
    Orbit,
    Eased,
    Arc,
    Preserve
}

public readonly record struct Ff7BattleSummonCameraContext(byte Attack, Ff7BattleCameraMath Angles, int VariableDelay = 0, Ff7BattleCameraPoint Root = default, Ff7BattleCameraPoint Joint = default)
{
    public Ff7BattleCameraPoint Anchor(int bone) => bone < 0 ? Root : Joint;
}

public readonly record struct Ff7BattleChocoMogCameraTrack(Ff7BattleCameraPoint Point = default, Ff7BattleCameraPoint Step = default, int Remaining = 0, int Actor = -1, int Bone = -1)
{
    public Ff7BattleChocoMogCameraTrack() : this(default, default, 0, -1, -1)
    {
    }

    public Ff7BattleSummonCameraMotion Motion { get; init; }
    public Ff7BattleCameraPoint Origin { get; init; }
    public int Progress { get; init; }
    public int Increment { get; init; }
    public short Easing { get; init; }
    public short Bend { get; init; }
}

public sealed record Ff7BattleChocoMogCameraState(Ff7BattleChocoMogCameraTrack Position, Ff7BattleChocoMogCameraTrack Focus, int ProgramCounter = 0, bool Retired = false)
{
    public Ff7BattleChocoMogCameraState() : this(new(), new())
    {
    }

    public ushort? FocalLength { get; init; }
}

public static partial class Ff7BattleChocoMogCamera
{
    public static Ff7BattleChocoMogCameraState Advance(Ff7BattleChocoMogCameraState state, IReadOnlyList<short> script, Ff7BattleSummonCameraContext context = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(script);
        if (state.Retired)
        {
            return state;
        }

        int pc = state.ProgramCounter;
        Ff7BattleChocoMogCameraTrack position = state.Position;
        Ff7BattleChocoMogCameraTrack focus = state.Focus;
        ushort? focalLength = state.FocalLength;
        bool knights = context.Attack == 0x47;
        bool relativeAnchor = context.Attack is 0x46 or 0x47;
        bool retired = false;
        while (position.Remaining == 0 || focus.Remaining == 0)
        {
            int instruction = Read();
            if (instruction == -1)
            {
                retired = true;
                break;
            }
            if ((instruction & ~0xCF) != 0)
            {
                throw new NotSupportedException($"FFVII summon camera instruction {instruction:X4} is unsupported.");
            }
            bool eye = (instruction & 0x40) != 0;
            Ff7BattleChocoMogCameraTrack track = eye ? position : focus;
            int opcode = instruction & 15;
            if (knights && opcode >= 8)
            {
                opcode -= 2;
            }
            else if (opcode == 8 && context.Attack is 0x3D or 0x60 or 0)
            {
                opcode = 9;
            }
            else if (knights && opcode == 6)
            {
                opcode = 10;
            }
            switch (opcode)
            {
                case 0:
                case 9:
                    track = track with { Motion = opcode == 0 ? Ff7BattleSummonCameraMotion.Hold : Ff7BattleSummonCameraMotion.Preserve, Remaining = Duration(allowZero: true), Step = default };
                    break;
                case 1:
                    track = track with { Point = Point() };
                    break;
                case 2:
                    int remaining = Duration();
                    Ff7BattleCameraPoint destination = Point();
                    track = track with { Motion = Ff7BattleSummonCameraMotion.Linear, Remaining = remaining, Step = Delta(track.Point, destination, remaining) };
                    break;
                case 3:
                    track = BeginOrbit(track, eye ? focus : position, Duration(), Point());
                    break;
                case 5:
                case 10:
                    int duration = Duration();
                    short easing = Read();
                    short bend = opcode == 10 ? Read() : (short)0;
                    track = track with
                    {
                        Motion = opcode == 10 ? Ff7BattleSummonCameraMotion.Arc : Ff7BattleSummonCameraMotion.Eased,
                        Origin = track.Point,
                        Step = Delta(track.Point, Point(), 1),
                        Remaining = duration,
                        Progress = 0,
                        Increment = 4096 / duration,
                        Easing = easing,
                        Bend = bend
                    };
                    break;
                case 6:
                    int actor = Read();
                    int bone = Read();
                    if (actor is < 0 or > 9 || bone < -1)
                    {
                        throw new InvalidDataException("FFVII summon camera anchor is outside its native actor bank.");
                    }
                    track = track with { Actor = actor, Bone = bone, Point = relativeAnchor ? Delta(context.Anchor(bone), track.Point, 1) : track.Point };
                    break;
                case 7:
                    track = track with { Actor = -1, Bone = -1, Point = relativeAnchor ? Add(track.Point, context.Anchor(track.Bone)) : track.Point };
                    break;
                case 8:
                    short focal = Read();
                    if (focal <= 0)
                    {
                        throw new InvalidDataException("FFVII summon camera requires a positive focal length.");
                    }
                    focalLength = (ushort)focal;
                    break;
                default:
                    throw new NotSupportedException($"FFVII summon camera instruction {instruction:X4} is unsupported.");
            }
            if (eye)
            {
                position = track;
            }
            else
            {
                focus = track;
            }
        }

        if (!retired)
        {
            position = Step(position, focus.Point, context);
            focus = Step(focus, position.Point, context);
        }
        return new(position, focus, pc, retired) { FocalLength = focalLength };

        short Read()
        {
            if ((uint)pc >= script.Count)
            {
                throw new InvalidDataException("FFVII summon camera crossed its original program boundary.");
            }
            return script[pc++];
        }

        int Duration(bool allowZero = false)
        {
            int duration = Read();
            if (duration == -1 && context.Attack is 0x3D or 0x45)
            {
                duration = context.VariableDelay;
            }
            if (duration < 0 || !allowZero && duration == 0)
            {
                throw new InvalidDataException("FFVII summon camera duration is outside its native delay table.");
            }
            return duration;
        }

        Ff7BattleCameraPoint Point() => new(Read(), Read(), Read());
    }

    public static Ff7BattleCameraView View(Ff7BattleChocoMogCameraState state, int source, Func<int, int, Ff7BattleCameraPoint> joint)
    {
        return new(World(state.Position), World(state.Focus)) { FocalLength = state.FocalLength };

        Ff7BattleCameraPoint World(Ff7BattleChocoMogCameraTrack track) => track.Actor >= 0 ? Add(track.Point, joint(track.Actor == 0 ? source : track.Actor, track.Bone)) : track.Point;
    }

    private static Ff7BattleCameraPoint Add(Ff7BattleCameraPoint left, Ff7BattleCameraPoint right) => new(unchecked((short)(left.X + right.X)), unchecked((short)(left.Y + right.Y)), unchecked((short)(left.Z + right.Z)));

    private static Ff7BattleCameraPoint Delta(Ff7BattleCameraPoint point, Ff7BattleCameraPoint destination, int duration) => new(unchecked((short)((destination.X - point.X) / duration)), unchecked((short)((destination.Y - point.Y) / duration)), unchecked((short)((destination.Z - point.Z) / duration)));
}
