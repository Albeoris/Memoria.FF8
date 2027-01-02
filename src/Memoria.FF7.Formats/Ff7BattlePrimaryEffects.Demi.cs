using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleDemiLayer
{
    Trail,
    Lightning,
    Orb
}

public sealed record Ff7BattlePrimaryDemiController(int Target, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Step) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDemiParticle(Ff7BattleDemiLayer Layer, Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDemiDraw(Ff7BattleDemiLayer Layer, Ff7BattleBraverPoint Position, int Frame, int Scale) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleDemi(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        if (source is < 0 or > 9 or 3)
        {
            throw new ArgumentOutOfRangeException(nameof(source));
        }
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Demi, targets, 8, Source: source) { Owner = owner });
    }

    private static void InitializeDemiTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Demi requires the original effect joints.");
        Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(joint(group.Source, 0));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        Ff7BattleBraverPoint step = new((short)((end.X - source.X) / 24), (short)((end.Y - source.Y) / 24), (short)((end.Z - source.Z) / 24));
        pass.Allocate(new Ff7BattlePrimaryDemiController(target, source, step) { Owner = group.Owner });
        EmitDemiSound(pass, 80, group.Source);
    }

    private static void EmitDemiSound(PrimaryPass pass, ushort sound, int slot)
    {
        Func<int, Vector3> root = pass.Context?.ActorRoot ?? throw new InvalidOperationException("FFVII Demi requires the actor translation for its sound.");
        pass.PositionedSounds.Add(new(sound, -1, 64, Point: Ff7BattleBraverPoint.At(root(slot))));
    }

    private static Ff7BattlePrimaryCallback? ExecuteDemi(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryDemiController controller)
        {
            Ff7BattleBraverPoint position = controller.Position;
            for (int frame = 2; frame >= 0; frame--)
            {
                pass.Allocate(new Ff7BattlePrimaryDemiParticle(Ff7BattleDemiLayer.Trail, position) { Owner = controller.Owner, Age = frame });
                position = Ff7BattleEffectMatrix.Add(position, controller.Step);
            }
            if (controller.Age < 7)
            {
                return controller with { Age = controller.Age + 1, Position = position };
            }
            pass.Allocate(new Ff7BattlePrimaryDemiParticle(Ff7BattleDemiLayer.Lightning, position) { Owner = controller.Owner });
            pass.Allocate(new Ff7BattlePrimaryDemiParticle(Ff7BattleDemiLayer.Orb, position) { Owner = controller.Owner });
            pass.Contact(controller.Target);
            EmitDemiSound(pass, 30, controller.Target);
            return null;
        }

        Ff7BattlePrimaryDemiParticle particle = (Ff7BattlePrimaryDemiParticle)callback;
        int age = particle.Age;
        (int frameIndex, int scale, int next, int duration) = particle.Layer switch
        {
            Ff7BattleDemiLayer.Trail => (age, 2048, age + 3, 5),
            Ff7BattleDemiLayer.Lightning => (age % 12, 4096, age + 1, 36),
            // The initial increment of 720 decreases by 40 after every draw.
            Ff7BattleDemiLayer.Orb => (1, 512 + 720 * age - 20 * age * (age - 1), age + 1, 36),
            _ => throw new InvalidDataException("Unknown FFVII Demi particle.")
        };
        pass.Emit(new Ff7BattlePrimaryDemiDraw(particle.Layer, particle.Position, frameIndex, scale));
        return next >= duration ? null : particle with { Age = next };
    }
}
