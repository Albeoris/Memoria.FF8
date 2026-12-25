using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryConfusionInitializer(int Source, ushort Targets) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryConfusionController(ushort Targets, Ff7BattleBraverPoint Origin, short Yaw) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryConfusionEmitter(Ff7BattleBraverPoint Position, bool Group) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryConfusionParticle(Ff7BattleBraverPoint Position, short Yaw, short Spin, bool Group, short StepX = 0, short StepY = 0, short StepZ = 0, short Acceleration = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryConfusionDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis? Basis, byte Brightness, short Yaw, int ScriptAge, int FadeOut = -1) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleConfusion(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        if (source is < 0 or > 9 or 3)
        {
            throw new ArgumentOutOfRangeException(nameof(source));
        }
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryConfusionInitializer(source, targets) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteConfusion(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryConfusionInitializer initializer:
                InitializeConfusion(initializer, pass);
                return null;
            case Ff7BattlePrimaryConfusionController controller:
                if (age == 1)
                {
                    pass.PositionedSounds.Add(new(415, -1, 64, Point: controller.Origin));
                }
                // Both actor events are consumed on the next pass. The entire exit fits inside this controller.
                if (age is >= 2 and <= 42 or >= 44 and <= 58)
                {
                    int steps = Math.Min(15, age - 1) - Math.Clamp(age - 41, 0, 16);
                    Ff7BattleBraverPoint position = controller.Origin with { Y = (short)(controller.Origin.Y + steps * 42) };
                    pass.Emit(new Ff7BattlePrimaryConfusionDraw(position, null, 255, controller.Yaw, age - 2, age >= 44 ? age - 44 : -1));
                }
                if (age == 54)
                {
                    pass.ContactMask(controller.Targets);
                }
                return age == 60 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryConfusionEmitter emitter:
                if (emitter.Group && age is >= 17 and <= 20)
                {
                    Func<int> random = pass.Context!.NextCrt;
                    for (int index = 0; index < 18; index++)
                    {
                        pass.Allocate(CreateConfusionParticle(emitter, random));
                    }
                }
                else if (!emitter.Group && age == 17)
                {
                    for (int index = 0; index < 8; index++)
                    {
                        pass.Allocate(new Ff7BattlePrimaryConfusionParticle(emitter.Position, (short)(index * 512), 85, false) { Owner = emitter.Owner });
                    }
                }
                if (age == 17)
                {
                    pass.PositionedSounds.Add(new(414, -1, 64, Point: emitter.Position));
                }
                return age == 60 ? null : emitter with { Age = age + 1 };
            case Ff7BattlePrimaryConfusionParticle particle:
                return AdvanceConfusionParticle(particle, pass);
            default:
                throw new InvalidDataException("Unknown FFVII Confu callback.");
        }
    }

    private static void InitializeConfusion(Ff7BattlePrimaryConfusionInitializer initializer, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Confu requires original actor geometry.");
        bool group = BitOperations.PopCount(initializer.Targets) > 1;
        Ff7BattleBraverPoint point;
        if (group)
        {
            Vector3 center = context.TargetMaskCenter?.Invoke(initializer.Targets) ?? throw new InvalidOperationException("FFVII group Confu requires the selected actor roots.");
            point = new((short)center.X, -1568, (short)center.Z);
        }
        else
        {
            int target = BitOperations.TrailingZeroCount(initializer.Targets);
            Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Confu requires the target's effect joints.");
            Vector3 root = joint(target, 0);
            point = new((short)root.X, (short)((int)joint(target, 10).Y - 448), (short)root.Z);
        }
        short yaw = (short)((context.ActorRotation(initializer.Source).Y + 2048) & 4095);
        pass.Allocate(new Ff7BattlePrimaryConfusionController(initializer.Targets, point with { Y = (short)(point.Y - 672) }, yaw) { Owner = initializer.Owner });
        pass.Allocate(new Ff7BattlePrimaryConfusionEmitter(point, group) { Owner = initializer.Owner });
    }

    private static Ff7BattlePrimaryConfusionParticle CreateConfusionParticle(Ff7BattlePrimaryConfusionEmitter emitter, Func<int> random)
    {
        (short x, _, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(random() % 4096 - 2048, 0, random() % 4096 - 2048), out _);
        int sine = (int)Math.Sqrt((x * x >> 12) * 4096);
        int angle = (int)((double)(float)Math.Atan2(sine, z) * (180 / Math.PI) * 11.377778f);
        int radius = 2688 + random() % 448;
        short Step(short coordinate, short component) => (short)(((short)(coordinate + (component * radius >> 12)) - coordinate) / 16);
        Ff7BattleBraverPoint origin = emitter.Position;
        short speed = (short)(-250 - random() % 60);
        return new(origin, (short)(x < 0 ? -angle : angle), 0, true, Step(origin.X, x), speed, Step(origin.Z, z), (short)(-origin.Y / 24)) { Owner = emitter.Owner };
    }

    private static Ff7BattlePrimaryCallback? AdvanceConfusionParticle(Ff7BattlePrimaryConfusionParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        (short cosine, _, short negativeSine) = Ff7BattleEffectMatrix.RotateYxzRight(new(0, particle.Yaw, 0));
        Ff7BattleBraverPoint point = particle.Position;
        if (!particle.Group)
        {
            point = new((short)(point.X - negativeSine * 1120 / 4096), point.Y, (short)(point.Z + cosine * 1120 / 4096));
        }
        short x = (short)(cosine * 2730 / 4096);
        short z = (short)(negativeSine * 2730 / 4096);
        Ff7BattleSearchScopeBasis basis = new(new(x, 0, z), new(0, 2730, 0), new((short)-z, 0, x));
        int brightness = age >= 21 ? (29 - age) * 13 : particle.Group ? age < 6 ? age * 17 : 104 : Math.Min(age, 8) * 13;
        pass.Emit(new Ff7BattlePrimaryConfusionDraw(point, basis, (byte)(brightness * 2), particle.Yaw, age));
        short yaw = (short)(particle.Yaw + particle.Spin);
        if (!particle.Group)
        {
            return age == 29 ? null : particle with { Age = age + 1, Yaw = yaw };
        }

        short y = (short)(point.Y + particle.StepY);
        short speed = (short)(particle.StepY + particle.Acceleration);
        short acceleration = (short)(particle.Acceleration - (particle.Acceleration >> 4));
        short spin = particle.Spin;
        if (y >= 0)
        {
            // The final draw can still consume a bounce, including its three random values.
            Func<int> random = pass.Context!.NextCrt;
            speed = (short)(-250 - random() % 80);
            acceleration += (short)(random() % 50);
            spin = (short)((16 + random() % 48) * (yaw < 0 ? -1 : 1));
        }
        return age == 29 ? null : particle with
        {
            Age = age + 1,
            Position = new((short)(point.X + particle.StepX), y, (short)(point.Z + particle.StepZ)),
            Yaw = yaw,
            Spin = spin,
            StepY = speed,
            Acceleration = acceleration
        };
    }
}
