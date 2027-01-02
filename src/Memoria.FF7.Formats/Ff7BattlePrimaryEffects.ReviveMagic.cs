using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryReviveInitializer(int Source, ushort Targets, bool Heartless, bool Life2 = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryReviveController(ushort Targets, Ff7BattleBraverPoint Origin, short Yaw) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryReviveEmitter(Ff7BattleBraverPoint Position, int Radius, bool Group, ushort Clut) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryReviveParticle(short X, short Y, short Z, short StepX, short StepY, short StepZ, int Acceleration, int Scale, bool Group, ushort Clut) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryReviveParticleDraw(short X, short Y, short Z, int Scale, int Frame, ushort Clut) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryReviveModelDraw(Ff7BattleBraverPoint Position, short Yaw, int ScriptAge, int FadeOut = -1, int? Transparency = null) : Ff7BattlePrimaryDraw
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleEffectActor Actor { get; init; }
}

public sealed record Ff7BattleReviveFade(Ff7BattleBraverPoint Position, short Yaw, short Life2Step = 0) : Ff7BattleSecondaryCallback
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleEffectActor Actor { get; init; }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleReviveMagic(Ff7BattlePrimaryState state, int source, ushort targets, bool heartless, int owner = 0)
    {
        return ScheduleRevive(state, new(source, targets, heartless) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleLife2(Ff7BattlePrimaryState state, int source, ushort targets, bool descending, int owner = 0)
    {
        return ScheduleRevive(state, new(source, targets, descending, Life2: true) { Owner = owner });
    }

    private static Ff7BattlePrimaryState ScheduleRevive(Ff7BattlePrimaryState state, Ff7BattlePrimaryReviveInitializer initializer)
    {
        ValidateTargets(initializer.Targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = initializer.Owner });
        pass.Allocate(initializer);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteReviveMagic(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryReviveInitializer { Life2: true } initializer:
                InitializeLife2(initializer, pass);
                return null;
            case Ff7BattlePrimaryLife2Controller controller:
                return AdvanceLife2Controller(controller, pass);
            case Ff7BattlePrimaryLife2Fade fade:
                return AdvanceLife2Fade(fade, pass);
            case Ff7BattlePrimaryLife2Angel angel:
                return AdvanceLife2Angel(angel, pass);
            case Ff7BattlePrimaryLife2Mesh mesh:
                return AdvanceLife2Mesh(mesh, pass);
            case Ff7BattlePrimaryLife2Spark spark:
                return AdvanceLife2Spark(spark, pass);
            case Ff7BattlePrimaryReviveInitializer initializer:
                InitializeRevive(initializer, pass);
                return null;
            case Ff7BattlePrimaryReviveController controller:
                if (age is >= 2 and <= 33)
                {
                    int descent = Math.Min(15, age - 2) * 42;
                    Ff7BattleBraverPoint position = controller.Origin with { Y = (short)(controller.Origin.Y + descent) };
                    if (age == 33)
                    {
                        pass.SecondaryCallbacks.Add(new Ff7BattleReviveFade(position, controller.Yaw));
                    }
                    else
                    {
                        pass.Emit(new Ff7BattlePrimaryReviveModelDraw(position, controller.Yaw, age - 2));
                    }
                }
                if (age == 40)
                {
                    pass.ContactMask(controller.Targets);
                }
                return age == 45 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryReviveEmitter emitter:
                if (age >= 18 && age <= (emitter.Group ? 21 : 28))
                {
                    Func<int> random = pass.Context!.NextCrt;
                    int count = emitter.Group ? 16 : 2;
                    for (int i = 0; i < count; i++)
                    {
                        pass.Allocate(CreateReviveParticle(emitter, random));
                    }
                }
                return age == 45 ? null : emitter with { Age = age + 1 };
            case Ff7BattlePrimaryReviveParticle particle:
                int frame = particle.Group ? age >> 1 : age & 7;
                pass.Emit(new Ff7BattlePrimaryReviveParticleDraw(particle.X, particle.Y, particle.Z, particle.Scale, frame, particle.Clut));
                if (particle.Group ? age == 14 || particle.Y > 0 : age == 10)
                {
                    return null;
                }
                short step = (short)(particle.Group ? particle.StepY + particle.Acceleration : particle.StepY - (particle.StepY >> 3));
                return particle with
                {
                    Age = age + 1,
                    X = (short)(particle.X + particle.StepX),
                    Y = (short)(particle.Y + particle.StepY),
                    Z = (short)(particle.Z + particle.StepZ),
                    StepY = step,
                    Acceleration = particle.Acceleration - (particle.Acceleration >> 4)
                };
            default:
                throw new InvalidOperationException("FFVII revival magic has no matching callback.");
        }
    }

    private static void InitializeRevive(Ff7BattlePrimaryReviveInitializer initializer, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII revival magic requires the original actor geometry.");
        bool group = BitOperations.PopCount(initializer.Targets) > 1;
        Ff7BattleBraverPoint point;
        int radius;
        if (group)
        {
            Vector3 center = context.TargetMaskCenter?.Invoke(initializer.Targets) ?? throw new InvalidOperationException("FFVII group revival requires the selected actor roots.");
            point = new((short)center.X, -1568, (short)center.Z);
            radius = 2688;
        }
        else
        {
            int target = BitOperations.TrailingZeroCount(initializer.Targets);
            Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII revival magic requires the selected actor joints.");
            point = Ff7BattleBraverPoint.At(joint(target, 0));
            point = point with { Y = (short)((int)joint(target, 10).Y - 448) };
            radius = Math.Min(950, (short)context.UnscaledRadius(target) + 224);
            if (radius <= 0)
            {
                throw new InvalidDataException("FFVII revival magic requires a positive particle radius.");
            }
        }
        short yaw = (short)((context.ActorRotation(initializer.Source).Y + 2048) & 4095);
        pass.Allocate(new Ff7BattlePrimaryReviveController(initializer.Targets, point with { Y = (short)(point.Y - 672) }, yaw) { Owner = initializer.Owner });
        pass.Allocate(new Ff7BattlePrimaryReviveEmitter(point, radius, group, initializer.Heartless ? (ushort)0x7947 : (ushort)0x78C7) { Owner = initializer.Owner });
    }

    private static Ff7BattlePrimaryReviveParticle CreateReviveParticle(Ff7BattlePrimaryReviveEmitter emitter, Func<int> random)
    {
        Ff7BattleBraverPoint origin = emitter.Position;
        int Scale() => (8874 * (random() % 3072 + 2560)) >> 12;
        if (!emitter.Group)
        {
            int scale = Scale();
            short x = (short)(origin.X + random() % (emitter.Radius * 2) - emitter.Radius);
            short y = (short)(origin.Y + random() % 100 - 300);
            short z = (short)(origin.Z + random() % (emitter.Radius * 2) - emitter.Radius);
            short step = (short)(emitter.Radius / 6 + random() % 100);
            return new(x, y, z, 0, step, 0, 0, scale, false, emitter.Clut) { Owner = emitter.Owner };
        }
        Ff7BattleBraverPoint direction = Ff7BattleSearchScopeEffect.Normalize(new(random() % 4096 - 2048, 0, random() % 4096 - 2048));
        int radius = emitter.Radius + random() % 448;
        short Step(short coordinate, short component) => (short)(((short)(coordinate + ((component * radius) >> 12)) - coordinate) / 16);
        short speed = (short)(-250 - random() % 60);
        return new(origin.X, origin.Y, origin.Z, Step(origin.X, direction.X), speed, Step(origin.Z, direction.Z), -origin.Y / 24, Scale(), true, emitter.Clut) { Owner = emitter.Owner };
    }
}

public static partial class Ff7BattleSecondaryEffects
{
    private static Ff7BattleReviveFade? ExecuteReviveFade(Ff7BattleReviveFade fade, out Ff7BattlePrimaryReviveModelDraw? model)
    {
        if (fade.Age == 15)
        {
            model = null;
            return null;
        }
        if (fade.Actor != Ff7BattleEffectActor.Angel)
        {
            int scriptAge = fade.Actor switch
            {
                Ff7BattleEffectActor.ToySoldiers => 66,
                Ff7BattleEffectActor.Mog => 44,
                _ => throw new InvalidDataException("Unknown FFVII effect actor.")
            };
            model = new(fade.Position, fade.Yaw, scriptAge + fade.Age, fade.Age) { Actor = fade.Actor };
            return fade with { Age = fade.Age + 1 };
        }
        if (fade.Life2Step != 0)
        {
            short y = (short)(fade.Position.Y + (fade.Age + 1) * fade.Life2Step);
            // The stage controller writes the angel slot again after its fade on the final three passes.
            int? transparency = fade.Age >= 12 ? 4096 - ((fade.Age - 12) << 9) + 4096 / 14 : null;
            model = new(fade.Position with { Y = y }, fade.Yaw, 26 + fade.Age, fade.Age, transparency);
            return fade with { Age = fade.Age + 1 };
        }
        // The ascent stops with the primary controller. The final three draws keep that position.
        int ascent = Math.Min(13, fade.Age + 1) * 42;
        Ff7BattleBraverPoint position = fade.Position with { Y = (short)(fade.Position.Y - ascent) };
        model = new(position, fade.Yaw, 32 + fade.Age, fade.Age);
        return fade with { Age = fade.Age + 1 };
    }
}
