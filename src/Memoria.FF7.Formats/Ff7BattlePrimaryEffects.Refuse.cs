using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryRefuseController(ushort Targets, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Step, Ff7BattleSearchScopeBasis Aim) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRefuseLayer(int Resource, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Velocity = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRefuseModelDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryRefuseSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, byte Gray, int Phase = 0) : Ff7BattlePrimaryDraw
{
    public Ff7BattleSearchScopeBasis Rotation()
    {
        return Ff7BattleEffectMatrix.RotateYxz(new(0, 0, (short)Phase));
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleRefuse(Ff7BattlePrimaryState state, ushort targets, Vector3 start, Vector3 center, int owner = 0)
    {
        ValidateTargets(targets);
        Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(start);
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(center);
        Ff7BattleBraverPoint step = new((short)((end.X - source.X) / 30), (short)((end.Y - source.Y) / 30), (short)((end.Z - source.Z) / 30));
        Ff7BattleSearchScopeBasis aim = Ff7BattleEffectMatrix.RotateYxz(new(0, Ff7BattleEffectMatrix.ProjectileYaw(source, end), 0));
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryRefuseController(targets, source, step, aim) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteRefuse(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        if (callback is Ff7BattlePrimaryRefuseLayer layer)
        {
            return AdvanceRefuseLayer(layer, pass);
        }
        var controller = (Ff7BattlePrimaryRefuseController)callback;
        int age = controller.Age;
        int owner = controller.Owner;
        if (age < 12)
        {
            int angle = context.NextCrt() & 4095;
            Ff7BattleBraverPoint local = new((short)(WaveCosine(angle) * 80 >> 12), (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 80 >> 12), 0);
            Ff7BattleBraverPoint velocity = Ff7BattleEffectMatrix.Add(controller.Step, Ff7BattleEffectMatrix.Transform(local, controller.Aim));
            pass.Allocate(new Ff7BattlePrimaryRefuseLayer(4, controller.Origin, velocity) { Owner = owner });
        }
        if (age == 30)
        {
            pass.Allocate(new Ff7BattlePrimaryRefuseLayer(5, new(0, 0, 2000)) { Owner = owner });
            pass.Allocate(new Ff7BattlePrimaryRefuseLayer(0, new(0, -400, 8000)) { Owner = owner });
        }
        if (age is >= 31 and < 40)
        {
            Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Refuse requires the target joints.");
            for (int mask = controller.Targets; mask != 0; mask &= mask - 1)
            {
                int target = BitOperations.TrailingZeroCount(mask);
                Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(joint(target, 0));
                pass.Allocate(new Ff7BattlePrimaryRefuseLayer(2, ScatterPoint(center, 400, context.NextCrt)) { Owner = owner });
                Ff7BattleBraverPoint point = ScatterPoint(Ff7BattleBraverPoint.At(joint(target, 0)), 600, context.NextCrt);
                pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.Refuse, point, 3));
            }
        }
        if (age == 80)
        {
            pass.ContactMask(controller.Targets);
        }
        return age == 99 ? null : controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryRefuseLayer? AdvanceRefuseLayer(Ff7BattlePrimaryRefuseLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        Ff7BattleBraverPoint position = layer.Position;
        switch (layer.Resource)
        {
            case 4:
                int level = Math.Min(8, 35 - age);
                pass.Emit(new Ff7BattlePrimaryRefuseSpriteDraw(6, position, 0, (byte)(level * 4), 50 + age * 256));
                pass.Emit(new Ff7BattlePrimaryRefuseSpriteDraw(4, position, age & 7, (byte)(level * 12)));
                return age == 34 ? null : layer with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(position, layer.Velocity!) };
            case 2:
                pass.Emit(new Ff7BattlePrimaryRefuseSpriteDraw(2, position, age, 32));
                return age == 15 ? null : layer with { Age = age + 1 };
            case 5:
                int shade = Math.Min(Math.Min(age, 16), 61 - age);
                pass.Emit(new Ff7BattlePrimaryRefuseSpriteDraw(5, position, 0, (byte)(shade * 6), age << 4));
                return age == 59 ? null : layer with { Age = age + 1 };
            case 0:
                Ff7BattleSearchScopeBasis turn = Ff7BattleEffectMatrix.RotateXyz(new(1056, (short)(age << 4), 0));
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(turn, 6144, 8192 + age * 300, 6144);
                int weight = Math.Min(Math.Min(age, 8), 51 - age);
                pass.Emit(new Ff7BattlePrimaryRefuseModelDraw(position, basis, ExpandEffectBrightness(weight << 4)));
                return age == 49 ? null : layer with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Refuse layer.");
        }
    }
}
