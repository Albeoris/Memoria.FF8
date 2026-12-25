using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7ChocobucklePart
{
    Actor,
    Smoke,
    Spark
}

public enum Ff7ChocobucklePhase
{
    Entry,
    Descend,
    Approach,
    Leap,
    Rebound,
    Exit
}

public sealed record Ff7BattlePrimaryChocobuckleInitializer(int Source, int Target) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryChocobuckleController(int Source, int Target, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Destination, short Yaw, short DirectionX, short DirectionZ) : Ff7BattlePrimaryCallback
{
    public Ff7ChocobucklePhase Phase { get; init; }
    public int Speed { get; init; } = 90;
    public short StepX { get; init; }
    public short StepY { get; init; }
    public short StepZ { get; init; }
    public short Gravity { get; init; }
    public short PitchStep { get; init; }
    public short RollStep { get; init; }
    public int ReboundAge { get; init; } = -1;
}

public sealed record Ff7BattlePrimaryChocobuckleEmitter(Ff7BattleBraverPoint Position, bool Smoke) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryChocobuckleParticle(Ff7BattleBraverPoint Position, short StepX, short StepY, short StepZ, short Scale, int Flash = -1, short Gravity = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryChocobuckleDraw(Ff7ChocobucklePart Kind, Ff7BattleBraverPoint Position, int Frame, short Scale = 0, ushort Brightness = 0, short Yaw = 0, short Pitch = 0, short Roll = 0, int FadeOut = -1) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleChocobuckle(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        if (source is < 0 or > 9 or 3)
        {
            throw new ArgumentOutOfRangeException(nameof(source));
        }
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryChocobuckleInitializer(source, BitOperations.TrailingZeroCount(targets)) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteChocobuckle(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryChocobuckleInitializer initializer:
                InitializeChocobuckle(initializer, pass);
                return null;
            case Ff7BattlePrimaryChocobuckleController controller:
                return AdvanceChocobuckle(controller, pass);
            case Ff7BattlePrimaryChocobuckleEmitter emitter:
                if (emitter.Age == 0)
                {
                    return emitter with { Age = 1 };
                }
                EmitChocobuckle(emitter, pass);
                return null;
            case Ff7BattlePrimaryChocobuckleParticle particle:
                return AdvanceChocobuckleParticle(particle, pass);
            default:
                throw new InvalidDataException("Unknown FFVII Chocobuckle callback.");
        }
    }

    private static void InitializeChocobuckle(Ff7BattlePrimaryChocobuckleInitializer initializer, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Chocobuckle requires actor geometry.");
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Chocobuckle requires joint selectors zero and ten.");
        int source = initializer.Source;
        Vector3 root = joint(source, 0);
        Ff7BattleBraverPoint point = new((short)root.X, (short)((int)joint(source, 10).Y - 1120), (short)root.Z);
        Ff7BattleBraverPoint destination = Ff7BattleBraverPoint.At(joint(initializer.Target, 10));
        if (destination.Y >= 0)
        {
            destination = destination with { Y = -100 };
        }
        short yaw = context.ActorRotation(source).Y;
        (short cosine, _, short negativeSine) = Ff7BattleEffectMatrix.RotateYxzRight(new(0, yaw, 0));
        short x = negativeSine;
        short z = (short)-cosine;
        if (source != initializer.Target)
        {
            (x, _, z) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(destination.X - point.X, 0, destination.Z - point.Z), out _);
        }
        // The reference direction is rotated in place, independently of the direction to the target.
        int facingX = pass.ChocobuckleFacingX;
        int facingZ = pass.ChocobuckleFacingZ;
        pass.ChocobuckleFacingX = (short)((cosine * facingX - negativeSine * facingZ) / 4096);
        pass.ChocobuckleFacingZ = (short)((negativeSine * facingX + cosine * facingZ) / 4096);
        pass.Allocate(new Ff7BattlePrimaryChocobuckleController(source, initializer.Target, point, destination, yaw, x, z) { Owner = initializer.Owner });
    }

    private static Ff7BattlePrimaryCallback? AdvanceChocobuckle(Ff7BattlePrimaryChocobuckleController current, PrimaryPass pass)
    {
        Ff7BattleBraverPoint point = current.Position;
        Ff7BattleBraverPoint destination = current.Destination;
        Ff7ChocobucklePhase phase = current.Phase;
        short dx = current.StepX;
        short dy = current.StepY;
        short dz = current.StepZ;
        short gravity = current.Gravity;
        short x = current.DirectionX;
        short z = current.DirectionZ;
        short pitch = current.PitchStep;
        short roll = current.RollStep;
        int speed = current.Speed;
        int bounce = current.ReboundAge;
        int sound = 0;
        Func<int> random = pass.Context!.NextCrt;
        switch (phase)
        {
            case Ff7ChocobucklePhase.Entry:
                phase = Ff7ChocobucklePhase.Descend;
                sound = 417;
                break;
            case Ff7ChocobucklePhase.Descend:
                point = point with { Y = (short)(point.Y + 42) };
                if (current.Age >= 17)
                {
                    dx = (short)(speed * x >> 12);
                    dz = (short)(speed * z >> 12);
                    dy = -300;
                    gravity = 68;
                    speed += 20;
                    phase = Ff7ChocobucklePhase.Approach;
                    sound = 415;
                }
                break;
            case Ff7ChocobucklePhase.Approach when point.Y < 0:
                Step(0);
                break;
            case Ff7ChocobucklePhase.Approach:
                if (current.Source == current.Target)
                {
                    destination = Ff7BattleBraverPoint.At(pass.Context.JointPoint!(current.Target, 10));
                }
                int range = ChocobuckleFlight(-380, 96, 0) * speed * 2;
                (x, _, z) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(destination.X - point.X, 0, destination.Z - point.Z), out int squared);
                if (squared > range * range)
                {
                    Launch(speed, -380, 96);
                    speed += 20;
                    sound = 153;
                }
                else
                {
                    int duration = Math.Max(1, ChocobuckleFlight(-1800, 220, destination.Y));
                    Launch((int)Math.Sqrt(squared) / duration, -1800, 220);
                    phase = Ff7ChocobucklePhase.Leap;
                    sound = 425;
                }
                break;
            case Ff7ChocobucklePhase.Leap when point.Y < destination.Y || dy < 0:
                Step(destination.Y);
                break;
            case Ff7ChocobucklePhase.Leap:
                int dot = x * pass.ChocobuckleFacingX + z * pass.ChocobuckleFacingZ;
                pitch = (short)((132 + random() % 66) * (dot < 0 ? -1 : 1));
                roll = (short)((48 + random() % 24) * (random() % 2 - 1));
                Launch(160 + random() % 80, -400 - random() % 120, 70 + random() % 40);
                phase = Ff7ChocobucklePhase.Rebound;
                bounce = 0;
                break;
            case Ff7ChocobucklePhase.Rebound:
                if (bounce < 20)
                {
                    Step(-160);
                }
                else
                {
                    phase = Ff7ChocobucklePhase.Exit;
                }
                if (bounce == 4)
                {
                    pass.Contact(current.Target);
                }
                if (point.Y >= -160)
                {
                    dy = (short)(-250 - random() % 50);
                    gravity = (short)(50 + random() % 30);
                    point = point with { Y = (short)(point.Y + dy) };
                    dy += gravity;
                }
                bounce++;
                break;
            case Ff7ChocobucklePhase.Exit:
                return null;
        }
        if (sound != 0)
        {
            pass.PositionedSounds.Add(new((ushort)sound, -1, 64, Point: point));
        }
        if (current.Age > 0 && bounce != 6)
        {
            int turns = Math.Clamp(bounce + 1, 0, 20);
            pass.Emit(new Ff7BattlePrimaryChocobuckleDraw(Ff7ChocobucklePart.Actor, point, current.Age - 1, Yaw: current.Yaw, Pitch: (short)(turns * pitch), Roll: (short)(turns * roll), FadeOut: bounce >= 7 ? bounce - 7 : -1));
        }
        if (point.Y >= 0 || bounce == 0)
        {
            pass.Allocate(new Ff7BattlePrimaryChocobuckleEmitter(point, point.Y >= 0) { Owner = current.Owner });
        }
        return current with
        {
            Age = current.Age + 1,
            Phase = phase,
            Position = point,
            Destination = destination,
            DirectionX = x,
            DirectionZ = z,
            StepX = dx,
            StepY = dy,
            StepZ = dz,
            Gravity = gravity,
            PitchStep = pitch,
            RollStep = roll,
            Speed = speed,
            ReboundAge = bounce
        };

        void Launch(int horizontal, int vertical, int acceleration)
        {
            dx = (short)(horizontal * x >> 12);
            dz = (short)(horizontal * z >> 12);
            gravity = (short)acceleration;
            point = point with { Y = (short)(point.Y + vertical) };
            dy = (short)(vertical + acceleration);
        }

        void Step(short floor)
        {
            point = new((short)(point.X + dx), (short)Math.Min(floor, point.Y + dy), (short)(point.Z + dz));
            dy += gravity;
            gravity -= (short)(gravity >> 4);
        }
    }

    private static int ChocobuckleFlight(int vertical, int acceleration, int floor)
    {
        int y = vertical;
        vertical += acceleration;
        for (int tick = 0; tick < 99; tick++)
        {
            y += vertical;
            vertical += acceleration;
            acceleration -= acceleration >> 4;
            if (y >= floor && vertical > 0)
            {
                return tick;
            }
        }
        return 99;
    }

    private static void EmitChocobuckle(Ff7BattlePrimaryChocobuckleEmitter emitter, PrimaryPass pass)
    {
        Func<int> random = pass.Context!.NextCrt;
        Ff7BattleBraverPoint point = emitter.Smoke ? emitter.Position with { Y = (short)(emitter.Position.Y - 60) } : emitter.Position;
        int count = emitter.Smoke ? 22 : 24;
        int available = 96 - pass.Slots.Count(slot => slot is not null);
        for (int index = 0; index < count && index < available; index++)
        {
            (short x, _, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(random() % 4096 - 2048, 0, random() % 4096 - 2048), out _);
            if (emitter.Smoke)
            {
                int radius = 1120 + random() % 448;
                short scale = (short)(5461 * (2560 + random() % 2048) >> 12);
                pass.Allocate(new Ff7BattlePrimaryChocobuckleParticle(point, (short)((radius * x >> 12) / 12), 0, (short)((radius * z >> 12) / 12), scale) { Owner = emitter.Owner });
            }
            else
            {
                int radius = 1344 + random() % 672;
                short dy = (short)(-60 - random() % 380);
                short scale = (short)(2730 * (2560 + random() % 3072) >> 12);
                pass.Allocate(new Ff7BattlePrimaryChocobuckleParticle(point, (short)((radius * x >> 12) / 10), dy, (short)((radius * z >> 12) / 10), scale, random() % 4, (short)(28 + random() % 72)) { Owner = emitter.Owner });
            }
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceChocobuckleParticle(Ff7BattlePrimaryChocobuckleParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        Ff7BattleBraverPoint point = particle.Position;
        if (particle.Flash < 0)
        {
            pass.Emit(new Ff7BattlePrimaryChocobuckleDraw(Ff7ChocobucklePart.Smoke, point, age, particle.Scale, 128));
            return age == 11 ? null : particle with { Age = age + 1, Position = new((short)(point.X + particle.StepX), point.Y, (short)(point.Z + particle.StepZ)) };
        }
        int brightness = age < 6 ? age * 17 : age < 12 ? 104 : (20 - age) * 13;
        if (age % 4 == particle.Flash)
        {
            brightness *= 2;
        }
        pass.Emit(new Ff7BattlePrimaryChocobuckleDraw(Ff7ChocobucklePart.Spark, point, 0, particle.Scale, (ushort)(2 * brightness)));
        short y = (short)(point.Y + particle.StepY);
        short dy = (short)(particle.StepY + particle.Gravity);
        short gravity = (short)(particle.Gravity - (particle.Gravity >> 4));
        if (y >= 0)
        {
            Func<int> random = pass.Context!.NextCrt;
            dy = (short)(-40 - random() % 300);
            gravity += (short)(random() % 50);
        }
        return age == 20 ? null : particle with
        {
            Age = age + 1,
            Position = new((short)(point.X + particle.StepX), y, (short)(point.Z + particle.StepZ)),
            StepY = dy,
            Gravity = gravity
        };
    }
}
