using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryTranquilizerController(int Target, Ff7BattleBraverPoint Origin) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTranquilizerDrop(short X, short Y, short Z, int Phase) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTranquilizerDraw(short X, short Y, short Z, int Frame, byte Brightness) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleTranquilizer(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Tranquilizer, targets, 0) { Owner = owner });
    }

    private static void InitializeTranquilizerTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Tranquilizer requires the target's effect joint.");
        pass.Allocate(new Ff7BattlePrimaryTranquilizerController(target, Ff7BattleBraverPoint.At(joint(target, 0))) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteTranquilizer(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryTranquilizerController controller)
        {
            if (controller.Age == 30)
            {
                pass.Contact(controller.Target);
                return null;
            }
            Func<int> next = pass.Context!.NextCrt;
            for (int index = 0; index < 3; index++)
            {
                int angle = next() & 4095;
                int distance = next() % 1000;
                short x = (short)(controller.Origin.X + (Ff7BattleSearchScopeEffect.Sine(angle) * distance >> 12));
                short y = (short)(next() % 100 - 2100);
                short z = (short)(controller.Origin.Z + (Ff7BattleSearchScopeEffect.Sine(angle + 1024) * distance >> 12));
                pass.Allocate(new Ff7BattlePrimaryTranquilizerDrop(x, y, z, next() & 7) { Owner = controller.Owner });
            }
            return controller with { Age = controller.Age + 1 };
        }

        Ff7BattlePrimaryTranquilizerDrop drop = (Ff7BattlePrimaryTranquilizerDrop)callback;
        byte brightness = (byte)Math.Min(128, drop.Age * 128 / 5);
        pass.Emit(new Ff7BattlePrimaryTranquilizerDraw(drop.X, drop.Y, drop.Z, (drop.Phase + drop.Age) & 7, brightness));
        short height = (short)(drop.Y + 100);
        return height > 0 ? null : drop with { Y = height, Age = drop.Age + 1 };
    }
}
