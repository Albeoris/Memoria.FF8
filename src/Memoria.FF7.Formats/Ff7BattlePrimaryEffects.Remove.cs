using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleRemoveLayer
{
    Floor,
    Glow,
    Particle,
    Vortex
}

public sealed record Ff7BattlePrimaryRemoveController(ushort HitTargets, Ff7BattleBraverPoint Center) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRemoveFloor(Ff7BattleBraverPoint Center) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRemoveParticle(Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Step, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRemoveVortex(Ff7BattleBraverPoint Center) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRemoveActor(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Step, short Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRemoveDraw(Ff7BattleRemoveLayer Layer, Ff7BattleBraverPoint Position, int Scale, int Frame = 0, byte Weight = 255, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleRemove(Ff7BattlePrimaryState state, ushort targets, ushort hitMask, Vector3 center, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryRemoveController((ushort)(targets & hitMask), Ff7BattleBraverPoint.At(center)) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteRemove(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryRemoveController controller:
                if (age == 0)
                {
                    pass.Allocate(new Ff7BattlePrimaryRemoveFloor(controller.Center with { Y = 0 }) { Owner = controller.Owner });
                }
                if (age < 30)
                {
                    EmitRemoveParticles(controller, pass);
                }
                if (age == 2)
                {
                    pass.Allocate(new Ff7BattlePrimaryRemoveVortex(controller.Center with { Y = 0 }) { Owner = controller.Owner });
                }
                if (age == 20)
                {
                    StartRemoveActors(controller, pass);
                }
                return age == 30 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryRemoveFloor floor:
                if (age == 70)
                {
                    return null;
                }
                int scale = age < 20 ? age * 9472 / 20 : 9472 - Math.Max(0, age - 60) * 9472 / 10;
                pass.Emit(new Ff7BattlePrimaryRemoveDraw(Ff7BattleRemoveLayer.Floor, floor.Center, scale, age % 14));
                pass.Emit(new Ff7BattlePrimaryRemoveDraw(Ff7BattleRemoveLayer.Glow, floor.Center, scale));
                return floor with { Age = age + 1 };
            case Ff7BattlePrimaryRemoveParticle particle:
                if (age == 27)
                {
                    return null;
                }
                int rise = Ff7BattleSearchScopeEffect.Sine(age * 2048 / 27) * 1000 >> 12;
                Ff7BattleBraverPoint point = new((short)(particle.Origin.X + particle.Step.X * age), (short)(particle.Origin.Y + particle.Step.Y * age - rise), (short)(particle.Origin.Z + particle.Step.Z * age));
                pass.Emit(new Ff7BattlePrimaryRemoveDraw(Ff7BattleRemoveLayer.Particle, point, particle.Scale, Weight: (byte)Math.Min(255, age * 128)));
                return particle with { Age = age + 1 };
            case Ff7BattlePrimaryRemoveVortex vortex:
                if (age == 60)
                {
                    return null;
                }
                int width = Math.Min(20, age) * 12288 / 20;
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(new(0, (short)(age * 32), 0)), width, 4096, width);
                int intensity = 128 - Math.Max(0, age - 50) * 128 / 10;
                pass.Emit(new Ff7BattlePrimaryRemoveDraw(Ff7BattleRemoveLayer.Vortex, vortex.Center, width, Weight: (byte)Math.Min(255, intensity * 2), Basis: basis));
                return vortex with { Age = age + 1 };
            case Ff7BattlePrimaryRemoveActor actor:
                return MoveRemoveActor(actor, pass);
            default:
                throw new InvalidDataException("Unknown FFVII Remove callback.");
        }
    }

    private static void EmitRemoveParticles(Ff7BattlePrimaryRemoveController controller, PrimaryPass pass)
    {
        Func<int> random = pass.Context?.NextCrt ?? throw new InvalidOperationException("FFVII Remove requires the presentation random stream.");
        for (int i = 0; i < 3; i++)
        {
            short x = (short)(controller.Center.X + random() % 10000 - 5000);
            short y = (short)(-(random() % 5000));
            short z = (short)(controller.Center.Z + random() % 10000 - 5000);
            Ff7BattleBraverPoint step = new((short)((controller.Center.X - x) / 27), (short)(-y / 27), (short)((controller.Center.Z - z) / 27));
            pass.Allocate(new Ff7BattlePrimaryRemoveParticle(new(x, y, z), step, 1280 + random() % 3328) { Owner = controller.Owner });
        }
    }

    private static void StartRemoveActors(Ff7BattlePrimaryRemoveController controller, PrimaryPass pass)
    {
        uint targets = controller.HitTargets;
        while (targets != 0)
        {
            int target = BitOperations.TrailingZeroCount(targets);
            targets &= targets - 1;
            Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(pass.Context?.ActorRoot?.Invoke(target) ?? throw new InvalidOperationException("FFVII Remove requires the target root position."));
            short scale = checked((short)(pass.Context?.ActorScale?.Invoke(target) ?? throw new InvalidOperationException("FFVII Remove requires the target scale.")));
            Ff7BattleBraverPoint step = new((short)((controller.Center.X - origin.X) / 30), (short)((controller.Center.Y - origin.Y) / 30), (short)((controller.Center.Z - origin.Z) / 30));
            pass.Allocate(new Ff7BattlePrimaryRemoveActor(target, origin, step, scale) { Owner = controller.Owner });
        }
    }

    private static Ff7BattlePrimaryCallback? MoveRemoveActor(Ff7BattlePrimaryRemoveActor actor, PrimaryPass pass)
    {
        if (actor.Age == 30)
        {
            Ff7BattleActorModelModifiers model = pass.ReadActorModel(actor.Target) with { Visible = false, ScaleOverride = false, NativeScale = actor.Scale };
            pass.WriteActorModel(new(actor.Target, model, WorldX: actor.Origin.X, WorldY: actor.Origin.Y, WorldZ: actor.Origin.Z, ActorScale: actor.Scale));
            return null;
        }
        int count = actor.Age + 1;
        short x = (short)(actor.Origin.X + count * actor.Step.X);
        short y = (short)(actor.Origin.Y + count * actor.Step.Y);
        short z = (short)(actor.Origin.Z + count * actor.Step.Z);
        short scale = (short)(actor.Scale - actor.Scale * actor.Age / 30);
        pass.WriteActorModel(new(actor.Target, WorldX: x, WorldY: y, WorldZ: z, ActorScale: scale));
        return actor with { Age = count };
    }
}
