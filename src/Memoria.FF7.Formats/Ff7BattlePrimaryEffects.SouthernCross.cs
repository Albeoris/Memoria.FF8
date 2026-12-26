using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimarySouthernCrossController(ushort Targets, Ff7BattleBraverPoint Origin, bool Northern = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySouthernCrossLayer(int Resource, Ff7BattleBraverPoint Origin, int Phase = 0, int Radius = 0, int Turn = 0, bool Northern = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySouthernCrossDraw(int Resource, Ff7BattleBraverPoint Position, int Scale, byte Weight, Ff7BattleSearchScopeBasis? Basis = null, bool Northern = false) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleSouthernCross(Ff7BattlePrimaryState state, ushort targets, Vector3 center, int owner = 0, bool northern = false)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        Ff7BattleBraverPoint origin = new((short)center.X, -4000, (short)center.Z);
        pass.Allocate(new Ff7BattlePrimarySouthernCrossController(targets, origin, northern) { Owner = owner });
        pass.StageRed = 0;
        pass.StageGreen = 0;
        pass.StageBlue = 0;
        pass.FadeTo(4096, 20);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteSouthernCross(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimarySouthernCrossController controller)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            Func<int> random = context.NextCrt;
            if (age < 30)
            {
                for (int i = 0; i < 2; i++)
                {
                    pass.Allocate(new Ff7BattlePrimarySouthernCrossLayer(4, controller.Origin, random() & 4095, random() % 4000, 64 - 128 * i, controller.Northern) { Owner = controller.Owner });
                }
                if (age >= 16 && (age & 1) == 0)
                {
                    pass.Allocate(new Ff7BattlePrimarySouthernCrossLayer(0, controller.Origin, random() & 4095, random() % 4000, 64 - 128 * (random() & 1), controller.Northern) { Owner = controller.Owner });
                }
            }
            bool burst = controller.Northern ? age is 68 or 70 or 72 : age is 69 or 72;
            if (age is >= 21 and <= 59 || burst)
            {
                Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Southern Cross requires the target joints.");
                Ff7BattleBillboardBank bank = controller.Northern ? Ff7BattleBillboardBank.NorthernCross : Ff7BattleBillboardBank.SouthernCross;
                for (int target = 0; target < 10; target++)
                {
                    if ((controller.Targets & (1 << target)) == 0)
                    {
                        continue;
                    }
                    Ff7BattleBraverPoint Impact(int radius) => ScatterPoint(Ff7BattleBraverPoint.At(joint(target, 0)), radius, random);
                    if (age < 60)
                    {
                        pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(bank, Impact(500), 5));
                    }
                    else
                    {
                        pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(bank, Impact(700), 10));
                        pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(bank, Impact(300), 6 + (random() & 3)));
                    }
                }
            }
            if (age == 70)
            {
                pass.ContactMask(controller.Targets);
                pass.PositionedSounds.Add(new(250, -1, 64));
            }
            if (age == 79)
            {
                pass.FadeTo(0, 20);
                return null;
            }
            return controller with { Age = age + 1 };
        }

        Ff7BattlePrimarySouthernCrossLayer layer = (Ff7BattlePrimarySouthernCrossLayer)callback;
        Ff7BattleBraverPoint origin = layer.Origin;
        if (layer.Resource == 2)
        {
            int scale = 4096 + age * 512;
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age * 256), 0));
            basis = Ff7BattleEffectMatrix.Scale(basis, scale, scale, scale);
            byte weight = ExpandEffectBrightness(128 - 6 * age);
            pass.Emit(new Ff7BattlePrimarySouthernCrossDraw(2, origin, scale, weight, basis, layer.Northern));
            pass.Emit(new Ff7BattlePrimarySouthernCrossDraw(1, origin, scale, weight, basis, layer.Northern));
            return age == 19 ? null : layer with { Age = age + 1 };
        }

        int angle = layer.Phase + layer.Turn * age;
        int x = Ff7BattleSearchScopeEffect.Sine(angle) * layer.Radius >> 12;
        int z = WaveCosine(angle) * layer.Radius >> 12;
        Ff7BattleBraverPoint point = new((short)(origin.X + x), (short)(origin.Y + age * 133), (short)(origin.Z + z));
        if (layer.Resource == 4)
        {
            int scale = 4096 + (Ff7BattleSearchScopeEffect.Sine(age * 768) >> 1);
            byte weight = ExpandEffectBrightness(Math.Min(8, 30 - age) * 16);
            pass.Emit(new Ff7BattlePrimarySouthernCrossDraw(4, point, scale, weight, Northern: layer.Northern));
        }
        else
        {
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new((short)(age * 256), (short)(age * 512), 0));
            pass.Emit(new Ff7BattlePrimarySouthernCrossDraw(0, point, 4096, 255, basis, layer.Northern));
            if (age == 29)
            {
                pass.Allocate(new Ff7BattlePrimarySouthernCrossLayer(2, point, Northern: layer.Northern) { Owner = layer.Owner });
            }
        }
        return age == 29 ? null : layer with { Age = age + 1 };
    }
}
