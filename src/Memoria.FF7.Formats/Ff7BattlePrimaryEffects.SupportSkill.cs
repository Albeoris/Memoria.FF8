using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryWhiteWindController(ushort Targets, Ff7BattleBraverPoint Origin, int Count) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDeathForceStart(int Target) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDeathForceController(int Target, Ff7BattleBraverPoint Origin, int Radius) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDeathForceLight(Ff7BattleBraverPoint Origin, int Radius) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDeathForceSpark(Ff7BattleBraverPoint Position, int Scale) : Ff7BattlePrimaryCallback;

public enum Ff7BattleDeathForcePart
{
    Screen,
    Light,
    Spark
}

public sealed record Ff7BattlePrimaryDeathForceDraw(Ff7BattleDeathForcePart Part, int Frame, byte Weight, Ff7BattleBraverPoint Position, int Scale, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleWhiteWind(Ff7BattlePrimaryState state, int source, ushort targets, Func<int, Vector3> impactAnchor, int owner = 0)
    {
        ValidateTargets(targets);
        ArgumentNullException.ThrowIfNull(impactAnchor);
        int count = BitOperations.PopCount(targets);
        int center = source;
        if ((targets & 1 << source) == 0)
        {
            int remaining = targets;
            for (int index = 0; index < (count - 1) / 2; index++)
            {
                remaining &= remaining - 1;
            }
            center = BitOperations.TrailingZeroCount((uint)remaining);
        }
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(impactAnchor(center) with { Y = 0 });
        return Schedule(state, new Ff7BattlePrimaryWhiteWindController(targets, origin, count == 1 ? 6 : 3) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleDeathForce(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryDeathForceStart(BitOperations.TrailingZeroCount(targets)) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteSupportSkill(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryWhiteWindController wind:
                if (age == 10)
                {
                    pass.ContactMask(wind.Targets);
                    return null;
                }
                EmitRecoveryBurst(pass, Ff7BattlePrimaryFamily.WhiteWind, wind.Origin, wind.Count, wind.Owner);
                return wind with { Age = age + 1 };
            case Ff7BattlePrimaryDeathForceStart start:
                Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Death Force requires the target model.");
                Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Death Force requires the selected actor joints.");
                Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(start.Target, 0));
                int radius = Math.Min(context.UnscaledRadius(start.Target) + 384, 1900);
                if (radius <= 0)
                {
                    throw new InvalidDataException("FFVII Death Force requires a positive radius.");
                }
                pass.Allocate(new Ff7BattlePrimaryDeathForceController(start.Target, origin, radius) { Owner = start.Owner });
                return null;
            case Ff7BattlePrimaryDeathForceController controller:
                return AdvanceDeathForce(controller, pass);
            case Ff7BattlePrimaryDeathForceLight light:
                return AdvanceDeathForceLight(light, pass);
            case Ff7BattlePrimaryDeathForceSpark spark:
                pass.Emit(new Ff7BattlePrimaryDeathForceDraw(Ff7BattleDeathForcePart.Spark, age, 255, spark.Position, spark.Scale));
                return age == 7 ? null : spark with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII support skill callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceDeathForce(Ff7BattlePrimaryDeathForceController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int amplitude = age switch
        {
            <= 20 => Ff7BattleSearchScopeEffect.Sine(1024 + age * 51) * 128 >> 12,
            >= 50 => Ff7BattleSearchScopeEffect.Sine((age - 50) * 51) * 256 >> 12,
            _ => 0
        };
        int brightness = Math.Min(age * 8, 128 - Math.Max(age - 58, 0) * 10);
        if (age == 21)
        {
            pass.Allocate(new Ff7BattlePrimaryDeathForceLight(controller.Origin, controller.Radius) { Owner = controller.Owner });
        }
        pass.Emit(new Ff7BattlePrimaryDeathForceDraw(Ff7BattleDeathForcePart.Screen, age, (byte)Math.Min(255, brightness * 2), controller.Origin, amplitude));
        if (age < 12)
        {
            pass.StageRed = 0;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
        }
        pass.StageTransparency = (short)(age < 12 ? age * 256 : 3072 - Math.Max(age - 62, 0) * 384);
        if (age == 55)
        {
            pass.Contact(controller.Target);
        }
        return age == 70 ? null : controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceDeathForceLight(Ff7BattlePrimaryDeathForceLight light, PrimaryPass pass)
    {
        int age = light.Age;
        int radius = light.Radius;
        int scale = (radius << 12) / 800;
        Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateXyz(new((short)(age * 132), (short)(age * 48), (short)(age * -82)));
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(rotation, scale, scale, scale);
        byte weight = Ff7BattleStageFade.Alpha((short)(Math.Max(0, Math.Max(8 - age, age - 16)) << 9));
        pass.Emit(new Ff7BattlePrimaryDeathForceDraw(Ff7BattleDeathForcePart.Light, age, weight, light.Origin, scale, basis));
        if (age < 20)
        {
            Func<int> random = pass.Context?.NextCrt ?? throw new InvalidOperationException("FFVII Death Force requires the presentation random stream.");
            int size = (radius << 12) / 350;
            for (int index = 0; index < 4; index++)
            {
                short x = (short)(light.Origin.X + random() % (radius * 2) - radius);
                short y = (short)(light.Origin.Y + random() % (radius * 2) - radius);
                short z = (short)(light.Origin.Z + random() % (radius * 2) - radius);
                int sparkScale = ((random() % 4096 + 2048) * size) >> 12;
                pass.Allocate(new Ff7BattlePrimaryDeathForceSpark(new(x, y, z), sparkScale) { Owner = light.Owner });
            }
        }
        return age == 24 ? null : light with { Age = age + 1 };
    }
}
