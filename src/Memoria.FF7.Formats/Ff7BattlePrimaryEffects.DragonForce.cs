using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleDragonForcePart
{
    Light,
    Inward,
    Outward
}

public sealed record Ff7BattlePrimaryDragonForceController(int Target, Ff7BattleBraverPoint? Center = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDragonForceLayer(Ff7BattleDragonForcePart Part, Ff7BattleBraverPoint Center, int Index = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDragonForceDraw(Ff7BattleDragonForcePart Part, Ff7BattleBraverPoint Center, int Index, Ff7BattleSearchScopeBasis Basis, int Scale, byte Weight) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleDragonForce(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryDragonForceController(BitOperations.TrailingZeroCount(targets)) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteDragonForce(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryDragonForceController controller)
        {
            if (controller.Center is null)
            {
                Vector3 joint = pass.Context?.JointPoint?.Invoke(controller.Target, 0) ?? throw new InvalidOperationException("FFVII Dragon Force requires the target joint.");
                Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(joint);
                pass.Allocate(controller with { Center = center });
                pass.Allocate(new Ff7BattlePrimaryDragonForceLayer(Ff7BattleDragonForcePart.Light, center) { Owner = controller.Owner });
                return null;
            }

            ReadOnlySpan<byte> launches = [1, 5, 9, 13, 18, 22, 26, 30];
            int launch = launches.IndexOf((byte)age);
            if (launch >= 0)
            {
                Ff7BattleDragonForcePart part = launch < 4 ? Ff7BattleDragonForcePart.Inward : Ff7BattleDragonForcePart.Outward;
                pass.Allocate(new Ff7BattlePrimaryDragonForceLayer(part, controller.Center, launch & 3) { Owner = controller.Owner });
            }
            if (age == 55)
            {
                pass.Contact(controller.Target);
            }
            return age == 60 ? null : controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryDragonForceLayer layer = (Ff7BattlePrimaryDragonForceLayer)callback;
        int scale;
        int last;
        short fade;
        BattleRotationWords rotation;
        if (layer.Part == Ff7BattleDragonForcePart.Light)
        {
            // The last rising step and the first hold step differ by the division remainder.
            scale = age <= 12 ? age * 409 : 4915 - Math.Max(0, age - 40) * 409;
            rotation = new(0, 0, (short)(age * 32));
            last = 52;
            fade = 0;
        }
        else
        {
            bool inward = layer.Part == Ff7BattleDragonForcePart.Inward;
            scale = inward ? 4096 - age * 341 : age * 341;
            rotation = new(0, (short)((inward ? 0 : 512) - age * 288), 0);
            last = 12;
            fade = (short)(Math.Clamp(inward ? 8 - age : age - 4, 0, 8) * 512);
        }
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(rotation), scale, scale, scale);
        pass.Emit(new Ff7BattlePrimaryDragonForceDraw(layer.Part, layer.Center, layer.Index, basis, scale, Ff7BattleStageFade.Alpha(fade)));
        return age == last ? null : layer with { Age = age + 1 };
    }
}
