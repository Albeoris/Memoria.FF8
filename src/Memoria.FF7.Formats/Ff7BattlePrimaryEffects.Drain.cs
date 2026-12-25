using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleDrainLayer
{
    Model,
    Spiral,
    Return,
    Spark,
    FallingSpark,
    Hit
}

public sealed record Ff7BattlePrimaryDrainController(Ff7BattlePrimaryFamily Family, int Source, int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint End) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDrainOrb(Ff7BattlePrimaryFamily Family, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Step, int Divisor = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDrainParticle(Ff7BattlePrimaryFamily Family, Ff7BattleDrainLayer Layer, Ff7BattleBraverPoint Position, int Angle = 0, int Radius = 0, int Sprite = 1) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDrainDraw(Ff7BattlePrimaryFamily Family, Ff7BattleDrainLayer Layer, Ff7BattleBraverPoint Position, int Frame, int Scale, Ff7BattleSearchScopeBasis? Basis = null, byte Weight = 0, int Sprite = 1) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleDrain(Ff7BattlePrimaryState state, int source, ushort targets, Ff7BattlePrimaryFamily family, int owner = 0)
    {
        ValidateTargets(targets);
        if (source is < 0 or > 9 or 3)
        {
            throw new ArgumentOutOfRangeException(nameof(source));
        }
        if (family is not (Ff7BattlePrimaryFamily.HpDrain or Ff7BattlePrimaryFamily.MpDrain))
        {
            throw new ArgumentOutOfRangeException(nameof(family));
        }
        // The original fade word belongs to one flight and reaches zero only once.
        if (!BitOperations.IsPow2(targets))
        {
            throw new NotSupportedException("FFVII Drain requires a single target for the shared model fade.");
        }
        return ScheduleGroup(state, new(family, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeDrainTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Drain requires the original effect joints.");
        Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(joint(group.Source, 0));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryDrainController(group.Family, group.Source, target, source, end) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteDrain(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Drain requires its actor and presentation random owners.");
        switch (callback)
        {
            case Ff7BattlePrimaryDrainController controller:
                if (controller.Age == 0)
                {
                    Ff7BattleBraverPoint start = controller.Origin with { Y = (short)(controller.Origin.Y - 400) };
                    Ff7BattleBraverPoint end = controller.End;
                    Ff7BattleBraverPoint step = new((short)((end.X - start.X) / 20), (short)((end.Y - 800 - start.Y) / 20), (short)((end.Z - start.Z) / 20));
                    pass.Allocate(new Ff7BattlePrimaryDrainOrb(controller.Family, start, step) { Owner = controller.Owner });
                }
                if (controller.Age == 90)
                {
                    pass.Contact(controller.Target);
                    ushort sound = controller.Family == Ff7BattlePrimaryFamily.MpDrain ? (ushort)31 : (ushort)7;
                    pass.PositionedSounds.Add(new(sound, controller.Source, 64));
                }
                if (controller.Age is >= 87 and <= 101)
                {
                    int count = BoneCount(context, controller.Source);
                    for (int index = 0; index < 4; index++)
                    {
                        int bone = context.NextCrt() % count;
                        Vector3 point = context.ActorPoint(controller.Source, bone, Vector3.Zero);
                        Ff7BattleBraverPoint position = ScatterDrain(context, (short)point.X, (short)point.Y, (short)point.Z, 300);
                        pass.Allocate(new Ff7BattlePrimaryDrainParticle(controller.Family, Ff7BattleDrainLayer.Hit, position) { Owner = controller.Owner });
                    }
                }
                return controller.Age == 109 ? null : controller with { Age = controller.Age + 1 };
            case Ff7BattlePrimaryDrainOrb { Divisor: 0 } orb:
                return ExecuteDrainModel(orb, pass, context);
            case Ff7BattlePrimaryDrainOrb orb:
                return ExecuteDrainReturn(orb, pass, context);
            case Ff7BattlePrimaryDrainParticle particle:
                return ExecuteDrainParticle(particle, pass);
            default:
                throw new InvalidDataException("Unknown FFVII Drain callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? ExecuteDrainModel(Ff7BattlePrimaryDrainOrb orb, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = orb.Age;
        int weight = 12 * Math.Min(Math.Min(age, 20), 71 - age);
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age << 7), 0));
        pass.Emit(new Ff7BattlePrimaryDrainDraw(orb.Family, Ff7BattleDrainLayer.Model, orb.Position, age % 5 * 3, 12288, basis, (byte)weight));
        if (age is >= 20 and < 50)
        {
            int angle = context.NextCrt() & 4095;
            pass.Allocate(new Ff7BattlePrimaryDrainParticle(orb.Family, Ff7BattleDrainLayer.Spiral, orb.Position, angle, 1000) { Owner = orb.Owner });
        }
        if (age is 38 or 40 or 42)
        {
            Ff7BattleBraverPoint start = orb.Position with { Y = (short)(orb.Position.Y - 500) };
            Ff7BattleBraverPoint step = new((short)(-2 * orb.Step.X), (short)(-2 * orb.Step.Y), (short)(-2 * orb.Step.Z));
            pass.Allocate(new Ff7BattlePrimaryDrainOrb(orb.Family, start, step, 5 + (age - 38) / 2) { Owner = orb.Owner });
        }
        return age == 70 ? null : orb with { Age = age + 1, Position = age < 20 ? Add(orb.Position, orb.Step) : orb.Position };
    }

    private static Ff7BattlePrimaryCallback? ExecuteDrainReturn(Ff7BattlePrimaryDrainOrb orb, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = orb.Age;
        int travel = Math.Clamp(age - 30, 0, 10);
        int angle = travel * 512;
        int radius = SilkSine(travel * 204) * 400 >> 12;
        Ff7BattleBraverPoint center = orb.Position;
        Ff7BattleBraverPoint point = new((short)(center.X + (SilkSine(angle) * radius >> 12)), (short)(center.Y + (SilkCosine(angle) * radius >> 12)), center.Z);
        int size = 256 + Math.Min(age, 30) * 192 - Math.Max(age - 41, 0) * 256;
        pass.Emit(new Ff7BattlePrimaryDrainDraw(orb.Family, Ff7BattleDrainLayer.Return, point, 0, size * 5 / orb.Divisor));
        if (age is >= 30 and < 40)
        {
            center = Add(center, orb.Step);
            Ff7BattleBraverPoint position = ScatterDrain(context, center.X, center.Y, center.Z, 400);
            pass.Allocate(new Ff7BattlePrimaryDrainParticle(orb.Family, Ff7BattleDrainLayer.Spark, position) { Owner = orb.Owner });
        }
        else if (age > 40)
        {
            Ff7BattleBraverPoint position = ScatterDrain(context, center.X, center.Y, center.Z, 300);
            int sprite = 1 + (context.NextCrt() & 1);
            pass.Allocate(new Ff7BattlePrimaryDrainParticle(orb.Family, Ff7BattleDrainLayer.FallingSpark, position, Sprite: sprite) { Owner = orb.Owner });
        }
        return age == 59 ? null : orb with { Age = age + 1, Position = center };
    }

    private static Ff7BattlePrimaryCallback? ExecuteDrainParticle(Ff7BattlePrimaryDrainParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        Ff7BattleBraverPoint center = particle.Position;
        if (particle.Layer == Ff7BattleDrainLayer.Spiral)
        {
            int angle = particle.Angle;
            int radius = particle.Radius;
            Ff7BattleBraverPoint point = new((short)(center.X + (SilkSine(angle) * radius >> 12)), (short)(center.Y + 1000 - 50 * age), (short)(center.Z + (SilkCosine(angle) * radius >> 12)));
            pass.Emit(new Ff7BattlePrimaryDrainDraw(particle.Family, particle.Layer, point, age % 8, 8192));
            return age == 19 ? null : particle with { Age = age + 1, Angle = angle + 128, Radius = radius - radius / 10 };
        }
        int duration = particle.Layer switch
        {
            Ff7BattleDrainLayer.Spark => 6,
            Ff7BattleDrainLayer.FallingSpark => 10,
            Ff7BattleDrainLayer.Hit => 8,
            _ => throw new InvalidDataException("Invalid FFVII Drain particle.")
        };
        int frame = particle.Layer == Ff7BattleDrainLayer.FallingSpark ? age % (particle.Sprite == 1 ? 6 : 8) : age;
        pass.Emit(new Ff7BattlePrimaryDrainDraw(particle.Family, particle.Layer, center, frame, 8192, Sprite: particle.Sprite));
        if (age + 1 == duration)
        {
            return null;
        }
        return particle with { Age = age + 1, Position = particle.Layer == Ff7BattleDrainLayer.FallingSpark ? center with { Y = (short)(center.Y + 100) } : center };
    }

    private static Ff7BattleBraverPoint ScatterDrain(Ff7BattlePrimaryContext context, short x, short y, short z, int radius)
    {
        int width = radius * 2;
        return new((short)(x + context.NextCrt() % width - radius), (short)(y + context.NextCrt() % width - radius), (short)(z + context.NextCrt() % width - radius));
    }
}
