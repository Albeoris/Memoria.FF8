namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryBoostJumpController(int Source, int Target, Ff7BattleParticlePoint Origin) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCidJumpSprite(bool Hyper, bool Hit, Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCidJumpSpriteDraw(bool Hyper, bool Hit, Ff7BattleParticlePoint Position, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBoostJump(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.BoostJump, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeBoostJumpTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        var anchor = context.JointPoint?.Invoke(target, 0) ?? throw new InvalidOperationException("FFVII Boost Jump requires the target joint.");
        pass.Allocate(new Ff7BattlePrimaryBoostJumpController(group.Source, target, new((short)anchor.X, (short)anchor.Y, (short)anchor.Z)) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteCidJump(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryCidJumpSprite sprite)
        {
            Ff7BattleParticlePoint p = sprite.Position;
            pass.Emit(new Ff7BattlePrimaryCidJumpSpriteDraw(sprite.Hyper, sprite.Hit, p, age));
            if (age == (sprite.Hit ? 5 : 7))
            {
                return null;
            }
            return sprite with { Age = age + 1, Position = AddCidParticleStep(p, sprite.Velocity) };
        }

        var controller = (Ff7BattlePrimaryBoostJumpController)callback;
        switch (age)
        {
            case 32:
                pass.PositionedSounds.Add(new(48, controller.Source, 0));
                break;
            case 58:
                Ff7BattleParticlePoint ground = controller.Origin with { Y = 0 };
                for (int i = 0; i < 16; i++)
                {
                    LaunchCidJumpSpark(pass, ground, i * 256, 200, -pass.Context!.NextCrt() % 200, false);
                }
                pass.Hitmarks.Add(new(controller.Target, 33));
                pass.PositionedSounds.Add(new(346, controller.Source, 0));
                break;
            case 68:
                pass.Allocate(new Ff7BattlePrimaryCidJumpSprite(false, true, controller.Origin) { Owner = controller.Owner });
                pass.Contact(controller.Target);
                pass.PositionedSounds.Add(new(321, controller.Source, 0));
                break;
        }
        return age == 99 ? null : controller with { Age = age + 1 };
    }

    private static void LaunchCidJumpSpark(PrimaryPass pass, Ff7BattleParticlePoint position, int angle, int speed, int vertical, bool hyper)
    {
        pass.Allocate(new Ff7BattlePrimaryCidJumpSprite(hyper, false, position, CidParticleStep(angle, speed, vertical)) { Owner = pass.CurrentOwner });
    }

    private static Ff7BattleParticlePoint CidParticleStep(int angle, int speed, int vertical = 0)
    {
        short x = (short)(Ff7BattleSearchScopeEffect.Sine(angle) * speed >> 12);
        short z = (short)(WaveCosine(angle) * speed >> 12);
        return new(x, (short)vertical, z);
    }

    private static Ff7BattleParticlePoint AddCidParticleStep(Ff7BattleParticlePoint point, Ff7BattleParticlePoint step)
    {
        return new((short)(point.X + step.X), (short)(point.Y + step.Y), (short)(point.Z + step.Z));
    }
}
