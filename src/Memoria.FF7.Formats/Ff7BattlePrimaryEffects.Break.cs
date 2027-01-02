using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleBreakLayer
{
    Wind,
    Rock,
    Ring
}

public sealed record Ff7BattlePrimaryBreakController(int Target, Ff7BattleBraverPoint Position, int Size) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBreakLayer(Ff7BattleBreakLayer Layer, Ff7BattleBraverPoint Position, int Size) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBreakDraw(Ff7BattleBreakLayer Layer, Ff7BattleBraverPoint Position, int Frame, int Scale, int Height, short Yaw, byte Weight, bool Solid) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBreak(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Break, targets, 0) { Owner = owner });
    }

    private static void InitializeBreakTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int scale = context.ActorScale?.Invoke(target) ?? throw new InvalidOperationException("FFVII Break requires the original target scale.");
        int size = unchecked((short)((context.UnscaledRadius(target) * 16 * scale >> 12) / 2));
        Vector3 joint = context.JointPoint?.Invoke(target, 0) ?? throw new InvalidOperationException("FFVII Break requires the selected actor joints.");
        pass.Allocate(new Ff7BattlePrimaryBreakController(target, Ff7BattleBraverPoint.At(joint with { Y = 0 }), size) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteBreak(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryBreakController controller)
        {
            if (age is 0 or 15 or 20)
            {
                Ff7BattleBreakLayer next = age switch { 0 => Ff7BattleBreakLayer.Wind, 15 => Ff7BattleBreakLayer.Rock, _ => Ff7BattleBreakLayer.Ring };
                pass.Allocate(new Ff7BattlePrimaryBreakLayer(next, controller.Position, controller.Size) { Owner = controller.Owner });
            }
            if (age == 20)
            {
                pass.Contact(controller.Target);
                return null;
            }
            return controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryBreakLayer layer = (Ff7BattlePrimaryBreakLayer)callback;
        int scale;
        int height;
        short yaw = 0;
        int weight;
        bool solid = false;
        switch (layer.Layer)
        {
            case Ff7BattleBreakLayer.Wind:
                if (age >= 25)
                {
                    return null;
                }
                scale = BreakScale(256 + age * 848 / 25, layer.Size);
                height = BreakScale(age * 896 / 25, layer.Size);
                weight = Math.Min(255, (128 - Math.Max(0, age - 15) * 128 / 10) * 2);
                yaw = pass.BreakYaw;
                pass.BreakYaw = unchecked((short)(yaw - 192));
                break;
            case Ff7BattleBreakLayer.Rock:
                if (age >= 30)
                {
                    return null;
                }
                scale = height = BreakScale(768, layer.Size);
                solid = age is >= 5 and < 20;
                int fade = age < 5 ? 4096 - age * 4096 / 5 : solid ? 0 : (age - 20) * 4096 / 10;
                weight = Math.Max(0, 255 - (fade >> 4));
                break;
            case Ff7BattleBreakLayer.Ring:
                if (age >= 20)
                {
                    return null;
                }
                scale = BreakScale(1024 + age * 4352 / 20, layer.Size);
                height = 4096;
                weight = 255 - (age * 4096 / 20 >> 4);
                break;
            default:
                throw new InvalidOperationException("Unexpected FFVII Break layer.");
        }
        pass.Emit(new Ff7BattlePrimaryBreakDraw(layer.Layer, layer.Position, age, scale, height, yaw, (byte)weight, solid));
        return layer with { Age = age + 1 };
    }

    private static int BreakScale(int value, int size) => Math.Min(short.MaxValue, value * size >> 12);
}
