namespace Memoria.FF7.Formats;

public enum Ff7BattleUltimaPart
{
    Spark,
    Light,
    Flash,
    Curtain,
    Cylinder
}

public sealed record Ff7BattlePrimaryUltimaController(ushort Targets, bool Initialize = true) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryUltimaLayer(Ff7BattleUltimaPart Part, int Index = -1, int Scale = 0, short StepX = 0, short StepY = 0, short StepZ = 0, ushort Targets = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryUltimaDraw(Ff7BattleUltimaPart Part, int Frame, int Scale, int Index, short X, short Y, short Z, byte Weight, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw
{
    public int SparkFrame() => ((Scale & 8) == 0 ? Frame : 15 - Frame) >> 2;
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleUltima(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryUltimaController(targets) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteUltima(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryUltimaController controller)
        {
            if (controller.Initialize)
            {
                pass.Allocate(controller with { Initialize = false });
                return null;
            }
            Func<int> random = pass.Context!.NextCrt;
            bool table = controller.Age == 0;
            for (int i = 0; i < 24; i++)
            {
                short x = table ? (short)0 : (short)((random() & 127) * 2 - 128);
                short y = table ? (short)0 : (short)((random() & 127) * 2 - 128);
                short z = table ? (short)0 : (short)(40 + 4 * (x & 15));
                int scale = (random() & 4095) + 2048;
                pass.Allocate(new Ff7BattlePrimaryUltimaLayer(Ff7BattleUltimaPart.Spark, table ? i : -1, scale, x, y, z) { Owner = controller.Owner });
            }
            if (controller.Age < 2)
            {
                return controller with { Age = controller.Age + 1 };
            }
            pass.Allocate(new Ff7BattlePrimaryUltimaLayer(Ff7BattleUltimaPart.Light) { Owner = controller.Owner });
            pass.Allocate(new Ff7BattlePrimaryUltimaLayer(Ff7BattleUltimaPart.Flash, Targets: controller.Targets) { Owner = controller.Owner });
            return null;
        }

        Ff7BattlePrimaryUltimaLayer layer = (Ff7BattlePrimaryUltimaLayer)callback;
        int age = layer.Age;
        switch (layer.Part)
        {
            case Ff7BattleUltimaPart.Spark:
                pass.Emit(new Ff7BattlePrimaryUltimaDraw(layer.Part, age, layer.Scale, layer.Index, layer.StepX, layer.StepY, layer.StepZ, 255));
                return age == 14 ? null : layer with { Age = age + 1 };
            case Ff7BattleUltimaPart.Light:
                pass.Emit(new Ff7BattlePrimaryUltimaDraw(layer.Part, age, Math.Min(20, age) * 18, -1, 0, -30, 512, 255));
                return age == 32 ? null : layer with { Age = age + 1 };
            case Ff7BattleUltimaPart.Flash:
                return AdvanceUltimaScreen(layer, pass);
            case Ff7BattleUltimaPart.Cylinder:
                short yaw = (short)(-500 - age * layer.Index);
                // The native rotation replaces the preceding scale, including on the second cylinder.
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateXyz(new(0, yaw, 0));
                byte weight = ExpandEffectBrightness(128 - Math.Max(0, age - 28) * 10);
                pass.Emit(new Ff7BattlePrimaryUltimaDraw(layer.Part, age, 4096, layer.Index, 0, -40, 750, weight, basis));
                return age == 40 ? null : layer with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Ultima layer.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceUltimaScreen(Ff7BattlePrimaryUltimaLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        if (age < 32)
        {
            pass.Emit(new Ff7BattlePrimaryUltimaDraw(Ff7BattleUltimaPart.Flash, age, 0, -1, 0, 0, 0, (byte)(age * 8)));
        }
        else if (age < 62)
        {
            int step = Math.Max(1, 36 - 2 * (age - 32));
            pass.Emit(new Ff7BattlePrimaryUltimaDraw(Ff7BattleUltimaPart.Curtain, age - 32, 0, -1, 0, 0, 0, (byte)step));
        }

        if (age == 32)
        {
            pass.Allocate(new Ff7BattlePrimaryUltimaLayer(Ff7BattleUltimaPart.Cylinder, 10) { Owner = layer.Owner });
            pass.Allocate(new Ff7BattlePrimaryUltimaLayer(Ff7BattleUltimaPart.Cylinder, 4) { Owner = layer.Owner });
            pass.StageRed = 0;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
            pass.HideScene = true;
        }
        if (age == 75)
        {
            pass.HideScene = false;
        }
        pass.StageTransparency = (short)(age < 32 ? 0 : 4096 - Math.Max(0, age - 74) * 409);
        if (age == 78)
        {
            pass.ContactMask(layer.Targets);
        }
        if (age == 84)
        {
            pass.StageTransparency = 0;
            pass.ReleaseSound(310, 15);
            pass.ReleaseSound(311, 15);
            return null;
        }
        return layer with { Age = age + 1 };
    }
}
