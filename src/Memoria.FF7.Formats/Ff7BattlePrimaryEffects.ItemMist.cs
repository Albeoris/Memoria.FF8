using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryItemMistController(int Target, Ff7BattleBraverPoint? Anchor, int Radius) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryItemMistParticle(int StartTick, Ff7BattleBraverPoint? Anchor, short X, short Y, int Scale, int Radius) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryItemMistDraw(Ff7BattleBraverPoint? Anchor, short X, short Y, int Scale, int Radius, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public const int ItemMistFrames = 12;

    public static Ff7BattlePrimaryState ScheduleSmokeBomb(Ff7BattlePrimaryState state, int owner = 0)
    {
        return Schedule(state, new Ff7BattlePrimaryItemMistController(-1, null, 0) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleEchoScreen(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.EchoScreen, targets, 0) { Owner = owner });
    }

    private static void InitializeEchoScreenTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Echo Screen requires the target joint.");
        Ff7BattleBraverPoint anchor = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryItemMistController(target, anchor, context.UnscaledRadius(target)) { Owner = group.Owner });
        pass.PositionedSounds.Add(new(308, -1, 64, Point: anchor));
    }

    private static Ff7BattlePrimaryCallback? ExecuteItemMist(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryItemMistParticle particle)
        {
            // The camera offset and scale stay fixed for the entire strip.
            int frame = pass.Tick - particle.StartTick;
            pass.Emit(new Ff7BattlePrimaryItemMistDraw(particle.Anchor, particle.X, particle.Y, particle.Scale, particle.Radius, frame));
            return frame + 1 == ItemMistFrames ? null : particle;
        }

        Ff7BattlePrimaryItemMistController controller = (Ff7BattlePrimaryItemMistController)callback;
        bool screenSpace = controller.Anchor is null;
        if (controller.Age == (screenSpace ? 30 : 15))
        {
            if (!screenSpace)
            {
                pass.Contact(controller.Target);
            }
            return null;
        }
        Func<int> next = pass.Context!.NextCrt;
        int range = (short)(controller.Radius * 3 >> 1);
        for (int index = 0; index < 7; index++)
        {
            short x = screenSpace ? (short)(next() % 320 - 160) : EchoOffset(next(), range);
            short y = screenSpace ? (short)(next() % 92 - 120) : EchoOffset(next(), range);
            int scale = screenSpace ? 4096 : 8192 + (next() & 4095);
            pass.Allocate(new Ff7BattlePrimaryItemMistParticle(pass.Tick, controller.Anchor, x, y, scale, controller.Radius) { Owner = controller.Owner });
        }
        return controller with { Age = controller.Age + 1 };
    }

    private static short EchoOffset(int random, int range)
    {
        int angle = random & 2047;
        int offset = 4096 - Ff7BattleSearchScopeEffect.Sine(angle);
        return (short)(range * (angle < 1024 ? -offset : offset) >> 12);
    }
}
