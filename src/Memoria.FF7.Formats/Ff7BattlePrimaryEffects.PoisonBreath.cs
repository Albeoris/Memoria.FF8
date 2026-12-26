using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryPoisonBreathController(int Target, Ff7BattleBraverPoint Source, Ff7BattleBraverPoint End, bool Liquid) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPoisonBreathEmitter(Ff7BattleParticlePoint Source, short Yaw, int Speed, bool Liquid) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPoisonBreathSprite(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Step, int Sprite, int Frame, bool Liquid) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPoisonBreathDraw(Ff7BattleParticlePoint Position, int Sprite, int Frame, bool Liquid) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState SchedulePoisonBreath(Ff7BattlePrimaryState state, int source, ushort targets, byte selector, int owner = 0)
    {
        ValidateTargets(targets);
        if (selector is not (0x09 or 0x7A or 0x3C))
        {
            throw new ArgumentOutOfRangeException(nameof(selector));
        }
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.PoisonBreath, targets, 4, Source: source, Variant: selector) { Owner = owner });
    }

    private static void InitializePoisonBreathTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Poison Breath requires model joints.");
        Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(joint(group.Source, group.Variant == 9 ? 6 : 8));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryPoisonBreathController(target, source, end, group.Variant == 0x3C) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecutePoisonBreath(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryPoisonBreathController controller:
                if (age == 0)
                {
                    Ff7BattleBraverPoint start = controller.Source;
                    int speed = WaterSpraySpeed(start, controller.End);
                    short yaw = Ff7BattleEffectMatrix.ProjectileYaw(start, controller.End);
                    pass.Allocate(new Ff7BattlePrimaryPoisonBreathEmitter(new(start.X, start.Y, start.Z), yaw, speed, controller.Liquid) { Owner = controller.Owner });
                }
                if (age is >= 41 and <= 47)
                {
                    EmitPoisonBreathImpact(controller, pass);
                }
                if (age == 50)
                {
                    pass.Contact(controller.Target);
                    pass.PositionedSounds.Add(new(149, -1, 64, Channel: 2));
                }
                return age == 59 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryPoisonBreathEmitter emitter:
                Ff7BattleParticlePoint step = WaterSprayStep(age, emitter.Yaw, emitter.Speed);
                pass.Allocate(new Ff7BattlePrimaryPoisonBreathSprite(emitter.Source, step, 0, age >> 1, emitter.Liquid) { Owner = emitter.Owner });
                return age == 31 ? null : emitter with { Age = age + 1 };
            case Ff7BattlePrimaryPoisonBreathSprite sprite:
                int frame = sprite.Sprite == 0 ? sprite.Frame : age;
                pass.Emit(new Ff7BattlePrimaryPoisonBreathDraw(sprite.Position, sprite.Sprite, frame, sprite.Liquid));
                if (age == (sprite.Sprite == 2 ? 7 : 15))
                {
                    return null;
                }
                Ff7BattleParticlePoint position = sprite.Position;
                if (sprite.Sprite == 0)
                {
                    position = WaterSprayAdvance(position, sprite.Step);
                }
                return sprite with { Position = position, Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Poison Breath callback.");
        }
    }

    private static void EmitPoisonBreathImpact(Ff7BattlePrimaryPoisonBreathController controller, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        Ff7BattleParticlePoint ring = WaterSprayRing(context, controller.Target, controller.Age);
        pass.Allocate(new Ff7BattlePrimaryPoisonBreathSprite(ring, default, 2, 0, controller.Liquid) { Owner = controller.Owner });
        Ff7BattleParticlePoint spray = WaterSpraySplash(context, controller.Target);
        pass.Allocate(new Ff7BattlePrimaryPoisonBreathSprite(spray, default, 1, 0, controller.Liquid) { Owner = controller.Owner });
    }
}
