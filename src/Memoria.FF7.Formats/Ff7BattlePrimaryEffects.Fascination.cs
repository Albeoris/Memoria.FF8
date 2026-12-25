using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryFascinationFade : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFascinationController(int Target, Ff7BattleBraverPoint Source, Ff7BattleBraverPoint End) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFascinationFlight(Ff7BattleBraverPoint Position, short StepX, short StepZ) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFascinationSprite(Ff7BattleParticlePoint Position, int Sprite, short Phase, bool Trail, Ff7BattleParticlePoint Step = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFascinationModelDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryFascinationSpriteDraw(int Sprite, Ff7BattleParticlePoint Position, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleFascination(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null) { StageRed = 64, StageGreen = 32, StageBlue = 96 };
        pass.Allocate(new Ff7BattlePrimaryFascinationFade { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.Fascination, targets, 4, Source: source) { Owner = owner });
        pass.FadeTo(4096, 10);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeFascinationTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Fascination requires the selected actor joints.");
        Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(joint(group.Source, 0));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryFascinationController(target, source, end) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteFascination(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryFascinationFade fade:
                return ReleaseWhenIdle(fade with { Age = age ^ 1 }, pass, 10);
            case Ff7BattlePrimaryFascinationController controller:
                if (age == 0)
                {
                    short dx = (short)((controller.End.X - controller.Source.X) / 20);
                    short dz = (short)((controller.End.Z - controller.Source.Z) / 20);
                    pass.Allocate(new Ff7BattlePrimaryFascinationFlight(controller.Source with { Y = -1600 }, dx, dz) { Owner = controller.Owner });
                }
                if (age == 40)
                {
                    EmitFascinationBurst(controller, pass);
                    pass.Contact(controller.Target);
                }
                return age == 59 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryFascinationFlight flight:
                return AdvanceFascinationFlight(flight, pass);
            case Ff7BattlePrimaryFascinationSprite sprite:
                return AdvanceFascinationSprite(sprite, pass);
            default:
                throw new InvalidDataException("Unknown FFVII Fascination callback.");
        }
    }

    private static Ff7BattlePrimaryFascinationFlight? AdvanceFascinationFlight(Ff7BattlePrimaryFascinationFlight flight, PrimaryPass pass)
    {
        int age = flight.Age;
        int travel = Math.Min(20, age);
        int fall = age - travel;
        short yaw = (short)(128 * travel + 512 * fall);
        int scale = 4096 - fall * 200;
        int outer = scale * 18 >> 3;
        Ff7BattleBraverPoint center = flight.Position;
        Ff7BattleBraverPoint position = center with { X = (short)(center.X + (Ff7BattleSearchScopeEffect.Sine((travel << 12) / 20) >> 2)) };
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(-1024, yaw, 0));
        pass.Emit(new Ff7BattlePrimaryFascinationModelDraw(0, position, Ff7BattleEffectMatrix.Scale(basis, outer, outer, outer)));
        pass.Emit(new Ff7BattlePrimaryFascinationModelDraw(1 + age % 7, position, Ff7BattleEffectMatrix.Scale(basis, scale, scale, scale)));

        Func<int> next = pass.Context!.NextCrt;
        bool trail = age < 20;
        if (trail)
        {
            center = center with { X = (short)(center.X + flight.StepX), Z = (short)(center.Z + flight.StepZ) };
        }
        else
        {
            center = center with { Y = (short)(center.Y + 40) };
            scale -= 200;
        }
        for (int i = 0; i < 2; i++)
        {
            Ff7BattleParticlePoint spark;
            if (trail)
            {
                spark = new((short)(center.X + next() % 400 - 200), (short)(center.Y + next() % 400 - 200), (short)(center.Z + next() % 400 - 200));
            }
            else
            {
                int angle = next() & 4095;
                short x = (short)(center.X + (Ff7BattleSearchScopeEffect.Sine(angle) * scale / 12 >> 12));
                short z = (short)(center.Z + (WaveCosine(angle) * scale / 12 >> 12));
                spark = new(x, (short)(center.Y + next() % 200 - 100), z);
            }
            int sprite = 8 + (next() & 3);
            short phase = trail ? (short)next() : (short)0;
            pass.Allocate(new Ff7BattlePrimaryFascinationSprite(spark, sprite, phase, trail) { Owner = flight.Owner });
        }
        return age == 39 ? null : flight with { Age = age + 1, Position = center };
    }

    private static void EmitFascinationBurst(Ff7BattlePrimaryFascinationController controller, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        for (int i = 0; i < 16; i++)
        {
            Ff7BattleBraverPoint target = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Target, 0));
            Ff7BattleBraverPoint direction = Ff7BattleEffectMatrix.RotateYxz(new((short)(i << 8), (short)context.NextCrt(), 0)).Forward;
            Ff7BattleParticlePoint step = new((short)(direction.X * 80 / 4096), (short)(direction.Y * 80 / 4096), (short)(direction.Z * 80 / 4096));
            Ff7BattleParticlePoint origin = new((short)(target.X + step.X * 4), (short)(target.Y + step.Y * 4), (short)(target.Z + step.Z * 4));
            pass.Allocate(new Ff7BattlePrimaryFascinationSprite(origin, 12, 0, false, step) { Owner = controller.Owner });
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceFascinationSprite(Ff7BattlePrimaryFascinationSprite sprite, PrimaryPass pass)
    {
        int age = sprite.Age;
        Ff7BattleParticlePoint point = sprite.Position;
        pass.Emit(new Ff7BattlePrimaryFascinationSpriteDraw(sprite.Sprite, point, sprite.Trail ? age % 6 : age));
        if (sprite.Sprite == 12)
        {
            Ff7BattleParticlePoint step = sprite.Step;
            Ff7BattleParticlePoint next = new((short)(point.X + step.X), (short)(point.Y + step.Y), (short)(point.Z + step.Z));
            Ff7BattleParticlePoint slower = new(Decay(step.X), Decay(step.Y), Decay(step.Z));
            return age == 15 ? null : sprite with { Age = age + 1, Position = next, Step = slower };
        }
        if (sprite.Trail)
        {
            short phase = (short)(sprite.Phase + 1);
            short y = (short)(point.Y + (Ff7BattleSearchScopeEffect.Sine(phase << 9) * 50 >> 12));
            return age == 11 ? null : sprite with { Age = age + 1, Position = point with { Y = y }, Phase = phase };
        }
        return age == 5 ? null : sprite with { Age = age + 1, Position = point with { Y = (short)(point.Y + 180) } };

        static short Decay(short value) => (short)(value - value / 8);
    }
}
