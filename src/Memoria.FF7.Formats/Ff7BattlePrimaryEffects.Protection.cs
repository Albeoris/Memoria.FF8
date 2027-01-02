using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleProtectionAnchor(Ff7BattlePrimaryFamily Family, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis);
public sealed record Ff7BattlePrimaryProtectionController(int Target, Ff7BattleProtectionAnchor Anchor) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryProtectionLayer(Ff7BattleProtectionAnchor Anchor, int Start) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryProtectionDraw(Ff7BattleProtectionAnchor Anchor, int Start, int Age, int Scale, byte Weight, byte Reflection = 0, int DepthScale = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleProtection(Ff7BattlePrimaryState state, ushort targets, Ff7BattlePrimaryFamily family, int owner = 0)
    {
        ValidateTargets(targets);
        int step = family switch
        {
            Ff7BattlePrimaryFamily.Barrier => 4,
            Ff7BattlePrimaryFamily.MBarrier or Ff7BattlePrimaryFamily.Reflect or Ff7BattlePrimaryFamily.Wall => 0,
            _ => throw new ArgumentOutOfRangeException(nameof(family))
        };
        return ScheduleGroup(state, new(family, targets, step) { Owner = owner });
    }

    private static void InitializeProtectionTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII barriers require the target's effect joint.");
        Vector3 point = joint(target, 0);
        BattleRotationWords rotation = context.ActorRotation(target);
        int radius = context.UnscaledRadius(target);
        int x = (int)point.X - (Ff7BattleSearchScopeEffect.Sine(rotation.Y) * radius >> 12);
        int z = (int)point.Z - (Ff7BattleSearchScopeEffect.Sine(rotation.Y + 1024) * radius >> 12);
        Ff7BattleProtectionAnchor anchor = new(group.Family, new((short)x, (short)point.Y, (short)z), Ff7BattleEffectMatrix.RotateYxz(rotation));
        pass.Allocate(new Ff7BattlePrimaryProtectionController(target, anchor) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteProtection(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryProtectionController controller)
        {
            int age = controller.Age;
            (bool emit, int contact) = controller.Anchor.Family switch
            {
                Ff7BattlePrimaryFamily.Barrier => (age < 8, 17),
                Ff7BattlePrimaryFamily.Reflect => (age is 0 or 8 or 16, 24),
                Ff7BattlePrimaryFamily.MBarrier or Ff7BattlePrimaryFamily.Wall => (age is 0 or 4 or 8, 16),
                _ => throw new InvalidDataException("Unknown FFVII barrier controller.")
            };
            if (emit)
            {
                pass.Allocate(new Ff7BattlePrimaryProtectionLayer(controller.Anchor, age) { Owner = controller.Owner });
            }
            if (age == contact)
            {
                pass.Contact(controller.Target);
                return null;
            }
            return controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryProtectionLayer layer = (Ff7BattlePrimaryProtectionLayer)callback;
        int frame = layer.Age;
        int start = layer.Start;
        int scale;
        int transparency;
        int duration = 16;
        switch (layer.Anchor.Family)
        {
            case Ff7BattlePrimaryFamily.Barrier:
                // All eight quadrants enter the expanding phase together, regardless of birth order.
                int elapsed = frame + start;
                if (elapsed >= 25)
                {
                    return null;
                }
                ReadOnlySpan<byte> reflections = [0, 1, 3, 2];
                int fade = Math.Max(0, elapsed - 17);
                int depth = 9216 + fade * 1152;
                scale = (start & 1) != 0 && frame < 6 ? frame * 1536 : depth;
                pass.Emit(new Ff7BattlePrimaryProtectionDraw(layer.Anchor, start, frame, scale, Ff7BattleStageFade.Alpha((short)(fade << 9)), reflections[start / 2], depth));
                return layer with { Age = frame + 1 };
            case Ff7BattlePrimaryFamily.MBarrier:
                scale = (1024 + frame * 0x3BFF / 16) * 2;
                transparency = Math.Max(0, frame - 8) << 9;
                break;
            case Ff7BattlePrimaryFamily.Reflect:
                scale = (512 + frame * (352 + start * 4)) * 2;
                transparency = Math.Max(0, frame - 8) << 9;
                break;
            case Ff7BattlePrimaryFamily.Wall:
                duration = start == 0 ? 32 : 16;
                scale = 18432 - Math.Min(frame, 16) * 768;
                int fadeIn = Math.Max(0, 8 - frame);
                int fadeOut = Math.Max(0, frame - (duration - 8));
                transparency = 2048 + ((fadeIn + fadeOut) << 8);
                break;
            default:
                throw new InvalidDataException("Unknown FFVII barrier layer.");
        }
        pass.Emit(new Ff7BattlePrimaryProtectionDraw(layer.Anchor, start, frame, scale, Ff7BattleStageFade.Alpha((short)transparency)));
        return frame + 1 == duration ? null : layer with { Age = frame + 1 };
    }
}
