using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryTrineController(ushort Targets, Ff7BattleBraverPoint? Center = null, bool Outer = true) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTrineDraw(bool Outer, Ff7BattleBraverPoint Center, Ff7BattleSearchScopeBasis Basis, byte Weight) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleTrine(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryTrineController(targets) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteTrine(Ff7BattlePrimaryTrineController controller, PrimaryPass pass)
    {
        if (controller.Center is null)
        {
            Vector3 center = pass.Context?.TargetMaskCenter?.Invoke(controller.Targets) ?? throw new InvalidOperationException("FFVII Trine requires the selected actor roots.");
            Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(center with { Y = -896 });
            pass.Allocate(controller with { Center = origin });
            pass.Allocate(controller with { Center = origin, Outer = false });
            return null;
        }

        int age = controller.Age;
        int direction = controller.Outer ? -1 : 1;
        short rotation = (short)(direction * age * 40);
        int radius = controller.Outer ? 1728 : 720;
        int scale = Math.Min(18, age) * ((radius << 12) / 750 / 18);
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateXyz(new(rotation, (short)(-direction * age * 8), rotation));
        basis = Ff7BattleEffectMatrix.Scale(basis, scale, scale, scale);
        int shade = Math.Clamp(128 - (age - 44) * 10, 0, 128);
        pass.Emit(new Ff7BattlePrimaryTrineDraw(controller.Outer, controller.Center, basis, ExpandEffectBrightness(shade)));
        if (controller.Outer)
        {
            if (age < 8)
            {
                pass.StageRed = 48;
                pass.StageGreen = 48;
                pass.StageBlue = 0;
            }
            if (age == 49)
            {
                pass.ContactMask(controller.Targets);
            }
            if (age == 60)
            {
                pass.StageRed = 0;
                pass.StageGreen = 0;
            }
            pass.StageTransparency = (short)(384 * Math.Min(8, Math.Min(age, 60 - age)));
        }
        return age == 60 ? null : controller with { Age = age + 1 };
    }
}
