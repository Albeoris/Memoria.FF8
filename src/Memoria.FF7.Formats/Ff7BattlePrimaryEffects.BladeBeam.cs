using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryBladeBeamController(int Source, int Target, ushort Reflections, Ff7BattleBraverPoint? ContactPoint = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBladeBeamFlight(int Target, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Step, Ff7BattleSearchScopeBasis Aim, bool Reflected) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBladeBeamWake(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBladeBeamBurst(Ff7BattleBraverPoint Position, Ff7BattleBladeBeamSpark[] Sparks, bool Split) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleBladeBeamSpark(Ff7BattleParticlePoint Point, Ff7BattleParticlePoint Velocity, int Frame, int Scale);
public sealed record Ff7BattlePrimaryBladeBeamDraw(int Resource, Ff7BattleBraverPoint Point, int Frame, int Scale, Ff7BattleSearchScopeBasis? Basis = null, int Weight = 128, Ff7BattleBladeBeamSpark[]? Sparks = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBladeBeam(Ff7BattlePrimaryState state, int source, ushort targets, ushort reflections, int owner = 0)
    {
        ValidateTargets(targets);
        if (!BitOperations.IsPow2(targets) || (reflections & (targets | ~0x3FF)) != 0)
        {
            throw new InvalidDataException("Blade Beam requires one primary target and distinct reflected contacts.");
        }
        ushort victims = (reflections & (1 << source)) != 0 ? (ushort)0 : reflections;
        return Schedule(state, new Ff7BattlePrimaryBladeBeamController(source, BitOperations.TrailingZeroCount(targets), victims) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteBladeBeam(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryBladeBeamController controller:
                return AdvanceBladeBeam(controller, pass);
            case Ff7BattlePrimaryBladeBeamFlight flight:
                return AdvanceBladeFlight(flight, pass);
            case Ff7BattlePrimaryBladeBeamWake wake:
                pass.Emit(new Ff7BattlePrimaryBladeBeamDraw(2, wake.Position, wake.Age / 2, wake.Scale, wake.Basis));
                return wake.Age >= 8 ? null : wake with { Age = wake.Age + 2 };
            case Ff7BattlePrimaryBladeBeamBurst burst:
                return AdvanceBladeBurst(burst, pass);
            default:
                throw new InvalidDataException("Unknown FFVII Blade Beam callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceBladeBeam(Ff7BattlePrimaryBladeBeamController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int target = controller.Target;
        switch (age)
        {
            case 29:
                pass.PositionedSounds.Add(new(371, controller.Source, 0));
                Ff7BattleBraverPoint contact = Anchor(target);
                Launch(Anchor(controller.Source), contact, target, false);
                controller = controller with { ContactPoint = contact };
                break;
            case 37:
                StartBladeBurst(controller.ContactPoint!, Anchor(target), controller.Reflections != 0, pass);
                pass.Contact(target);
                pass.PositionedSounds.Add(new(27, target, 0));
                break;
            case 49:
                if (controller.Reflections == 0)
                {
                    return null;
                }
                pass.PositionedSounds.Add(new(419, target, 0));
                break;
            case 51:
                for (int mask = controller.Reflections; mask != 0; mask &= mask - 1)
                {
                    int next = BitOperations.TrailingZeroCount(mask);
                    Launch(controller.ContactPoint!, Anchor(next), next, true);
                }
                break;
            case 59:
                pass.ContactMask(controller.Reflections);
                break;
            case 71:
                return null;
        }
        return controller with { Age = age + 1 };

        Ff7BattleBraverPoint Anchor(int actor)
        {
            return Ff7BattleBraverPoint.At(pass.Context!.JointPoint!(actor, 0));
        }

        void Launch(Ff7BattleBraverPoint start, Ff7BattleBraverPoint end, int actor, bool reflected)
        {
            Ff7BattleBraverPoint step = Ff7BattleBraverPoint.At((end.Position - start.Position) / 8);
            Ff7BattleSearchScopeBasis aim = Ff7BattleSearchScopeEffect.AimFromDirection(new((short)-step.X, (short)-step.Y, (short)-step.Z));
            pass.Allocate(new Ff7BattlePrimaryBladeBeamFlight(actor, start, step, aim, reflected) { Owner = controller.Owner });
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceBladeFlight(Ff7BattlePrimaryBladeBeamFlight flight, PrimaryPass pass)
    {
        int age = flight.Age;
        Ff7BattleBraverPoint point = flight.Position;
        Ff7BattleBraverPoint step = flight.Step;
        pass.Emit(new Ff7BattlePrimaryBladeBeamDraw(0, point, 0, 4096, flight.Aim));
        Func<int> random = pass.Context!.NextCrt;
        Ff7BattleSearchScopeBasis ground = Ff7BattleSearchScopeEffect.AimFromDirection(new((short)-step.X, 0, (short)-step.Z));
        for (int half = 0; half < 2; half++)
        {
            int scale = 4096 + (random() & 2047);
            int x = point.X - step.X * half / 2;
            int z = point.Z - step.Z * half / 2;
            for (int side = 1; side >= -1; side -= 2)
            {
                Ff7BattleBraverPoint origin = new((short)(x + side * (-step.Z >> 6)), 0, (short)(z + side * (-step.X >> 6)));
                Ff7BattleSearchScopeBasis roll = Ff7BattleEffectMatrix.RotateYxz(new(0, 0, (short)(side * 512)));
                pass.Allocate(new Ff7BattlePrimaryBladeBeamWake(origin, Ff7BattleEffectMatrix.Compose(roll, ground), scale) { Owner = flight.Owner, Age = half });
            }
        }
        if (!flight.Reflected && age > 0)
        {
            Ff7BattleSearchScopeBasis line = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateYxz(new(0, 1024, 0)), flight.Aim);
            for (int i = 0; i < 6; i++)
            {
                int frame = random() % 3;
                int distance = random() & 4095;
                int height = random() % 600 - 300;
                Ff7BattleBraverPoint position = new((short)(point.X - (step.X * distance >> 12)), (short)(point.Y + height), (short)(point.Z - (step.Z * distance >> 12)));
                pass.Emit(new Ff7BattlePrimaryBladeBeamDraw(1, position, frame, 4096, line));
                // The secondary traversal already ran this tick. Preserve the first visible frame and queue only the remaining lifetime.
                int next = Math.Abs(height) * 5 / 300 + 1;
                if (next < 5)
                {
                    pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.BladeBeam, position, 1) { FixedFrame = frame, Basis = line, InitialAge = (byte)next });
                }
            }
        }
        return age + 1 == (flight.Reflected ? 12 : 8) ? null : flight with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(point, step) };
    }

    private static void StartBladeBurst(Ff7BattleBraverPoint point, Ff7BattleBraverPoint anchor, bool split, PrimaryPass pass)
    {
        Func<int> random = pass.Context!.NextCrt;
        Ff7BattleBladeBeamSpark[] sparks = new Ff7BattleBladeBeamSpark[split ? 100 : 50];
        for (int i = 0; i < sparks.Length; i++)
        {
            int frame = split ? 0 : (random() & 1) + 1;
            int scale = split ? 0 : 8192 + (random() & 4095);
            int speed = 200 + random() % 600;
            Ff7BattleSearchScopeBasis axes = Ff7BattleEffectMatrix.RotateYxz(new((short)(random() % 2304 - 128), (short)(random() & 4095), 0));
            Ff7BattleBraverPoint direction = axes.Forward;
            Ff7BattleParticlePoint velocity = new((short)(direction.X * speed >> 12), (short)(direction.Y * speed >> 12), (short)(direction.Z * speed >> 12));
            sparks[i] = new(new(point.X, point.Y, point.Z), velocity, frame, scale);
        }
        pass.Allocate(new Ff7BattlePrimaryBladeBeamBurst(anchor, sparks, split) { Owner = pass.CurrentOwner });
    }

    private static Ff7BattlePrimaryCallback? AdvanceBladeBurst(Ff7BattlePrimaryBladeBeamBurst burst, PrimaryPass pass)
    {
        int age = burst.Age;
        if (burst.Split)
        {
            if (age < 10)
            {
                pass.Emit(new Ff7BattlePrimaryBladeBeamDraw(4, burst.Position, age, 0, Weight: 255 - age * 255 / 10, Sparks: burst.Sparks));
            }
        }
        else
        {
            pass.Emit(new Ff7BattlePrimaryBladeBeamDraw(3, burst.Position, 0, 0, Weight: 128 - age * 128 / 15, Sparks: burst.Sparks));
        }
        for (int ring = 0; ring < 3; ring++)
        {
            int frame = age - ring * 2;
            if (frame is >= 0 and < 8)
            {
                pass.Emit(new Ff7BattlePrimaryBladeBeamDraw(3, burst.Position, 0, frame * 2048, Weight: 128 - frame * 16));
            }
        }
        if (burst.Split)
        {
            return age == 11 ? null : burst with { Age = age + 1 };
        }
        if (age == 14)
        {
            return null;
        }
        Ff7BattleBladeBeamSpark[] next = new Ff7BattleBladeBeamSpark[burst.Sparks.Length];
        for (int i = 0; i < next.Length; i++)
        {
            Ff7BattleBladeBeamSpark spark = burst.Sparks[i];
            Ff7BattleParticlePoint p = spark.Point;
            Ff7BattleParticlePoint v = spark.Velocity;
            next[i] = spark with
            {
                Point = new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z)),
                Velocity = new((short)(v.X - (v.X >> 2)), (short)(v.Y - (v.Y >> 2)), (short)(v.Z - (v.Z >> 2)))
            };
        }
        return burst with { Sparks = next, Age = age + 1 };
    }
}
