using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleHarrierAim(Ff7BattleSearchScopeBasis Basis, Ff7BattleSearchScopeBasis Launch, Ff7BattleSearchScopeBasis Missile);
public sealed record Ff7BattlePrimaryHarrierController(int Target, int PrimaryTarget, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Step) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHarrierLaunch(Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHarrierMissile(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Step) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHarrierSprite(int Resource, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Velocity = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHarrierModelDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryHarrierLaunchDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, int Frame) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryHarrierSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleHarrier(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Harrier, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeHarrierTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Harrier requires source and target joints.");
        Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(joint(group.Source, 6));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        Ff7BattleSearchScopeBasis aim = Ff7BattleSearchScopeEffect.AimFromDirection(HarrierStep(source, end));
        Ff7BattleSearchScopeBasis launch = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateYxz(new(0, -1024, 0)), aim);
        Ff7BattleSearchScopeBasis missile = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateXyz(new(-1024, 0, 0)), aim);
        pass.HarrierAim = new(aim, Ff7BattleEffectMatrix.Scale(launch, 6144, 6144, 6144), Ff7BattleEffectMatrix.Scale(missile, 1024, 1024, 1024));
        Ff7BattleBraverPoint origin = Ff7BattleEffectMatrix.Add(source, Ff7BattleEffectMatrix.Transform(new(0, 0, 200), aim));
        pass.Allocate(new Ff7BattlePrimaryHarrierController(target, BitOperations.TrailingZeroCount(group.Targets), origin, HarrierStep(origin, end)) { Owner = group.Owner });
    }

    private static Ff7BattleBraverPoint HarrierStep(Ff7BattleBraverPoint source, Ff7BattleBraverPoint end)
    {
        return new((short)((end.X - source.X) / 8), (short)((end.Y - source.Y) / 8), (short)((end.Z - source.Z) / 8));
    }

    private static Ff7BattlePrimaryCallback? ExecuteHarrier(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        Ff7BattleHarrierAim aim = pass.HarrierAim ?? throw new InvalidDataException("FFVII Harrier lost its shared aim.");
        switch (callback)
        {
            case Ff7BattlePrimaryHarrierController controller:
                AdvanceHarrier(pass, controller, aim);
                return age == 39 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryHarrierLaunch launch:
                pass.Emit(new Ff7BattlePrimaryHarrierLaunchDraw(launch.Position, aim.Launch, age % 4));
                return age == 19 ? null : launch with { Age = age + 1 };
            case Ff7BattlePrimaryHarrierMissile missile:
                pass.Emit(new Ff7BattlePrimaryHarrierModelDraw(0, missile.Position, aim.Missile));
                pass.Emit(new Ff7BattlePrimaryHarrierModelDraw(1, missile.Position, aim.Missile));
                return age == 7 ? null : missile with { Position = Ff7BattleEffectMatrix.Add(missile.Position, missile.Step), Age = age + 1 };
            case Ff7BattlePrimaryHarrierSprite sprite:
                pass.Emit(new Ff7BattlePrimaryHarrierSpriteDraw(sprite.Resource, sprite.Position, age));
                if (age == (sprite.Resource == 2 ? 15 : 7))
                {
                    return null;
                }
                Ff7BattleBraverPoint position = sprite.Velocity is { } velocity ? Ff7BattleEffectMatrix.Add(sprite.Position, velocity) : sprite.Position;
                return sprite with { Position = position, Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Harrier callback.");
        }
    }

    private static void AdvanceHarrier(PrimaryPass pass, Ff7BattlePrimaryHarrierController controller, Ff7BattleHarrierAim aim)
    {
        int age = controller.Age;
        Ff7BattlePrimaryContext context = pass.Context!;
        Func<int> random = context.NextCrt;
        if (age == 0)
        {
            pass.Allocate(new Ff7BattlePrimaryHarrierLaunch(controller.Origin) { Owner = controller.Owner });
        }
        if (age < 15)
        {
            for (int i = 0; i < 3; i++)
            {
                int angle = age * 512 + i * 1365;
                Ff7BattleBraverPoint local = new((short)(WaveCosine(angle) >> 5), (short)(Ff7BattleSearchScopeEffect.Sine(angle) >> 5), (short)(random() % 100 - 50));
                Ff7BattleBraverPoint point = Ff7BattleEffectMatrix.Add(controller.Origin, Ff7BattleEffectMatrix.Transform(local, aim.Basis));
                pass.Allocate(new Ff7BattlePrimaryHarrierMissile(point, controller.Step) { Owner = controller.Owner });
            }
        }
        if (age is >= 5 and <= 14)
        {
            int bone = context.JointSelector?.Invoke(controller.PrimaryTarget, 0) ?? throw new InvalidOperationException("FFVII Harrier requires the primary target joint selector.");
            Ff7BattleBraverPoint first = Ff7BattleBraverPoint.At(context.ActorPoint(controller.Target, bone, Vector3.Zero));
            pass.Allocate(new Ff7BattlePrimaryHarrierSprite(3, ScatterPoint(first, 400, random)) { Owner = controller.Owner });
            Ff7BattleBraverPoint second = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Target, 0));
            pass.Allocate(new Ff7BattlePrimaryHarrierSprite(4, ScatterPoint(second, 400, random)) { Owner = controller.Owner });
        }
        if (age == 15)
        {
            pass.Contact(controller.Target);
        }
        if (age is >= 16 and <= 18)
        {
            for (int i = 0; i < 2; i++)
            {
                Ff7BattleBraverPoint point = ScatterPoint(Ff7BattleBraverPoint.At(context.JointPoint!(controller.Target, 0)), 400, random);
                int angle = random() & 4095;
                Ff7BattleBraverPoint step = new((short)(WaveCosine(angle) * 50 >> 12), (short)(-random() % 100), (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 50 >> 12));
                pass.Allocate(new Ff7BattlePrimaryHarrierSprite(2, point, step) { Owner = controller.Owner });
            }
        }
    }
}
