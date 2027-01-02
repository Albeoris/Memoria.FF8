using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public enum Ff7BattleRemoveLayer
{
    Floor,
    Glow,
    Particle,
    Vortex
}

public sealed record Ff7BattlePrimaryRemoveController(ushort HitTargets, Ff7BattleBraverPoint Center, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int CardRadius = 0, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ushort MissedTargets = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRemoveFloor(Ff7BattleBraverPoint Center, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int CardScale = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRemoveParticle(Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Step, int Scale, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HiddenOne = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRemoveVortex(Ff7BattleBraverPoint Center, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int CardScale = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRemoveActor(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Step, short Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRemoveDraw(Ff7BattleRemoveLayer Layer, Ff7BattleBraverPoint Position, int Scale, int Frame = 0, byte Weight = 255, Ff7BattleSearchScopeBasis? Basis = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HiddenOne = false) : Ff7BattlePrimaryDraw;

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
                int cardScale = controller.CardRadius * 4096 / 560;
                if (age == 0)
                {
                    pass.Allocate(new Ff7BattlePrimaryRemoveFloor(controller.Center with { Y = 0 }, cardScale) { Owner = controller.Owner });
                }
                if (age < 30)
                {
                    EmitRemoveParticles(controller, pass);
                }
                if (age == 2)
                {
                    pass.Allocate(new Ff7BattlePrimaryRemoveVortex(controller.Center with { Y = 0 }, cardScale * 12288 / 9472) { Owner = controller.Owner });
                }
                if (age == 20)
                {
                    StartRemoveActors(controller, pass);
                    if (controller.MissedTargets != 0)
                    {
                        pass.ContactMask(controller.MissedTargets);
                    }
                }
                return age == 30 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryRemoveFloor floor:
                if (age == 70)
                {
                    return null;
                }
                int peak = floor.CardScale == 0 ? 9472 : floor.CardScale;
                int scale = age < 20 ? age * peak / 20 : peak - Math.Max(0, age - 60) * peak / 10;
                pass.Emit(new Ff7BattlePrimaryRemoveDraw(Ff7BattleRemoveLayer.Floor, floor.Center, scale, age % 14, HiddenOne: floor.CardScale != 0));
                pass.Emit(new Ff7BattlePrimaryRemoveDraw(Ff7BattleRemoveLayer.Glow, floor.Center, scale, HiddenOne: floor.CardScale != 0));
                return floor with { Age = age + 1 };
            case Ff7BattlePrimaryRemoveParticle particle:
                int flight = particle.HiddenOne ? 32 : 27;
                if (age == flight)
                {
                    return null;
                }
                int rise = Ff7BattleSearchScopeEffect.Sine(age * 2048 / flight) * 1000 >> 12;
                Ff7BattleBraverPoint point = new((short)(particle.Origin.X + particle.Step.X * age), (short)(particle.Origin.Y + particle.Step.Y * age - rise), (short)(particle.Origin.Z + particle.Step.Z * age));
                pass.Emit(new Ff7BattlePrimaryRemoveDraw(Ff7BattleRemoveLayer.Particle, point, particle.Scale, Weight: (byte)Math.Min(255, age * 128), HiddenOne: particle.HiddenOne));
                return particle with { Age = age + 1 };
            case Ff7BattlePrimaryRemoveVortex vortex:
                if (age == 60)
                {
                    return null;
                }
                int width = Math.Min(20, age) * (vortex.CardScale == 0 ? 12288 : vortex.CardScale) / 20;
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(new(0, (short)(age * 32), 0)), width, 4096, width);
                int intensity = 128 - Math.Max(0, age - 50) * 128 / 10;
                pass.Emit(new Ff7BattlePrimaryRemoveDraw(Ff7BattleRemoveLayer.Vortex, vortex.Center, width, Weight: (byte)Math.Min(255, intensity * 2), Basis: basis, HiddenOne: vortex.CardScale != 0));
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
        bool card = controller.CardRadius != 0;
        int distance = card ? controller.CardRadius * 5000 / 1295 : 5000;
        int flight = card ? 32 : 27;
        int scale = card ? controller.CardRadius * 4096 / 560 : 9472;
        int min = scale * 1280 / 9472;
        int max = scale * 4608 / 9472;
        for (int i = 0; i < 3; i++)
        {
            short x = (short)(controller.Center.X + random() % (distance * 2) - distance);
            short y = (short)(-(random() % distance));
            short z = (short)(controller.Center.Z + random() % (distance * 2) - distance);
            Ff7BattleBraverPoint step = new((short)((controller.Center.X - x) / flight), (short)(-y / flight), (short)((controller.Center.Z - z) / flight));
            pass.Allocate(new Ff7BattlePrimaryRemoveParticle(new(x, y, z), step, min + random() % (max - min), card) { Owner = controller.Owner });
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
