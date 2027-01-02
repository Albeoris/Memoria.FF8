using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryClimhazzardController(int Source, ushort Targets) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryClimhazzardSpark(Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryClimhazzardTrail(int Source, Ff7BattleBraverTrail? Previous = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryClimhazzardSegment(Ff7BattleBraverTrail From, Ff7BattleBraverTrail To) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryClimhazzardSparkDraw(Ff7BattleBraverPoint Position, int Frame) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryClimhazzardSegmentDraw(Ff7BattleBraverTrail From, Ff7BattleBraverTrail To, int Fade) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleClimhazzard(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryClimhazzardController(source, targets) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteClimhazzard(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryClimhazzardController controller:
                switch (age)
                {
                    case 36:
                        pass.Allocate(new Ff7BattlePrimaryGoblinPunchFlash(5) { Owner = controller.Owner });
                        break;
                    case 37:
                        Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(PrimaryWeaponAnchor(pass, controller.Source, -500));
                        pass.Allocate(new Ff7BattlePrimaryClimhazzardSpark(point) { Owner = controller.Owner });
                        pass.PositionedSounds.Add(new(18, -1, 64, Point: point));
                        break;
                    case 56:
                        pass.Allocate(new Ff7BattlePrimaryClimhazzardTrail(controller.Source) { Owner = controller.Owner });
                        break;
                    case 59:
                        pass.PositionedSounds.Add(new(27, controller.Source, 0));
                        break;
                    case 79:
                        pass.ContactMask(controller.Targets);
                        return null;
                }
                return controller with { Age = age + 1 };
            case Ff7BattlePrimaryClimhazzardSpark spark:
                pass.Emit(new Ff7BattlePrimaryClimhazzardSparkDraw(spark.Position, age));
                return age == 5 ? null : spark with { Age = age + 1 };
            case Ff7BattlePrimaryClimhazzardTrail trail:
                return SampleClimhazzardTrail(trail, pass);
            case Ff7BattlePrimaryClimhazzardSegment segment:
                pass.Emit(new Ff7BattlePrimaryClimhazzardSegmentDraw(segment.From, segment.To, age));
                return age + 4 >= 40 ? null : segment with { Age = age + 4 };
            default:
                throw new InvalidDataException("Unknown FFVII Climhazzard callback.");
        }
    }

    private static Vector3 PrimaryWeaponAnchor(PrimaryPass pass, int source, int z)
    {
        return pass.Context?.WeaponPoint?.Invoke(source, new(0, 0, z)) ?? throw new InvalidOperationException("FFVII sword effects require the linked weapon matrix.");
    }

    private static Ff7BattlePrimaryCallback? SampleClimhazzardTrail(Ff7BattlePrimaryClimhazzardTrail trail, PrimaryPass pass)
    {
        Vector3 start = PrimaryWeaponAnchor(pass, trail.Source, 0);
        Vector3 tip = PrimaryWeaponAnchor(pass, trail.Source, -1000);
        if (trail.Previous is not { } previous)
        {
            return trail with { Previous = new(Ff7BattleBraverPoint.At(start), Ff7BattleBraverPoint.At(tip)), Age = 1 };
        }

        // Interpolate from the same corrected edge for all four substeps, then keep the last edge for the next sample.
        Ff7BattleBraverTrail from = previous;
        for (int step = 1; step <= 4; step++)
        {
            Vector3 a = Interpolate(previous.Base.Position, start, step);
            Vector3 b = Interpolate(previous.Tip.Position, tip, step);
            (short x, short y, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(b - a, out _);
            Vector3 correction = a + new Vector3(x * 1000 >> 12, y * 1000 >> 12, z * 1000 >> 12) - b;
            Ff7BattleBraverTrail to = new(Ff7BattleBraverPoint.At(a + correction), Ff7BattleBraverPoint.At(b + correction * 2));
            pass.Allocate(new Ff7BattlePrimaryClimhazzardSegment(from, to) { Age = 4 - step, Owner = trail.Owner });
            from = to;
        }
        return trail.Age == 14 ? null : trail with { Age = trail.Age + 1, Previous = from };

        static Vector3 Interpolate(Vector3 previous, Vector3 current, int step)
        {
            Vector3 point = previous * (4 - step) + current * step;
            return new((int)point.X >> 2, (int)point.Y >> 2, (int)point.Z >> 2);
        }
    }
}
