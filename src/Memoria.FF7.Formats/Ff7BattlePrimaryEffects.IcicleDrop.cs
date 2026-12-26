using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryIcicleDropController(int Target, Ff7BattleBraverPoint Origin) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIcicleDropLayer(int Resource, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, short Yaw = 0, short Pitch = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIcicleDropDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, byte Weight, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleIcicleDrop(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner, RestoreStageFrames = 10 });
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.IcicleDrop, targets, 4, Source: source) { Owner = owner });
        pass.StageRed = 0;
        pass.StageGreen = 0;
        pass.StageBlue = 64;
        pass.FadeTo(4096, 10);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeIcicleDropTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Icicle Drop requires the actor joints.");
        joint(group.Source, 0);
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryIcicleDropController(target, origin) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteIcicleDrop(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryIcicleDropController controller)
        {
            if (age == 0)
            {
                LaunchIcicles(controller, pass);
            }
            if (age == 10)
            {
                pass.Allocate(new Ff7BattlePrimaryIcicleDropLayer(3, controller.Origin with { Y = 0 }, new(0, 0, 0)) { Owner = controller.Owner });
            }
            if (age is >= 10 and <= 13)
            {
                LaunchIceDebris(controller, pass);
            }
            if (age == 30)
            {
                pass.Contact(controller.Target);
            }
            return age == 44 ? null : controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryIcicleDropLayer layer = (Ff7BattlePrimaryIcicleDropLayer)callback;
        if (layer.Resource == 4)
        {
            pass.Emit(new Ff7BattlePrimaryIcicleDropDraw(4, layer.Position, age, 255));
            return age == 15 ? null : layer with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(layer.Position, layer.Velocity) };
        }
        if (layer.Resource == 3)
        {
            short scale = (short)(age * 2000);
            Ff7BattleSearchScopeBasis basis = new(new(scale, 0, 0), new(0, scale, 0), new(0, 0, scale));
            pass.Emit(new Ff7BattlePrimaryIcicleDropDraw(3, layer.Position, age, Ff7BattleStageFade.Alpha((short)(age * 273)), basis));
            return age == 14 ? null : layer with { Age = age + 1 };
        }

        Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateYxz(new(layer.Pitch, layer.Yaw, 0));
        pass.Emit(new Ff7BattlePrimaryIcicleDropDraw(layer.Resource, layer.Position, age, ExpandEffectBrightness(16 * Math.Min(8, 25 - age)), rotation));
        if (age == 24)
        {
            return null;
        }
        if (layer.Position.Y >= 100)
        {
            return layer with { Age = age + 1, Pitch = (short)(layer.Pitch + 64) };
        }
        Ff7BattleBraverPoint step = layer.Velocity with { Y = (short)(layer.Velocity.Y + 50) };
        return layer with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(layer.Position, step), Velocity = step };
    }

    private static void LaunchIcicles(Ff7BattlePrimaryIcicleDropController controller, PrimaryPass pass)
    {
        Func<int> random = WaveRandom(pass);
        short yaw = (short)(random() & 4095);
        Ff7BattleBraverPoint origin = controller.Origin;
        for (int i = 0; i < 5; i++)
        {
            short x = (short)(origin.X + (WaveCosine(yaw) * 500 >> 12));
            short z = (short)(origin.Z + (Ff7BattleSearchScopeEffect.Sine(yaw) * 500 >> 12));
            short y = (short)(-3000 - random() % 2000);
            pass.Allocate(new Ff7BattlePrimaryIcicleDropLayer(random() % 3, new(x, y, z), new(0, 100, 0), yaw) { Owner = controller.Owner });
            yaw = (short)(yaw + 720 + random() % 200);
        }
    }

    private static void LaunchIceDebris(Ff7BattlePrimaryIcicleDropController controller, PrimaryPass pass)
    {
        Func<int> random = WaveRandom(pass);
        Ff7BattleBraverPoint origin = controller.Origin;
        for (int i = 0; i < 4; i++)
        {
            int angle = random() & 4095;
            short x = (short)(WaveCosine(angle) * 100 >> 12);
            short z = (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 100 >> 12);
            short y = (short)(i < 2 ? -random() % 100 : -300 - random() % 200);
            Ff7BattleBraverPoint start = new((short)(origin.X + 4 * x), 0, (short)(origin.Z + 4 * z));
            Ff7BattleBraverPoint step = new(x, y, z);
            if (i < 2)
            {
                pass.Allocate(new Ff7BattlePrimaryIcicleDropLayer(4, start, step) { Owner = controller.Owner });
            }
            else
            {
                pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.IcicleDrop, start, i + 3) { Velocity = step });
            }
        }
    }
}
