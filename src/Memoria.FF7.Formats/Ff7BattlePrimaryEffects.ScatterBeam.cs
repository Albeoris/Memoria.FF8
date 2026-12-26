using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryScatterBeamController(ushort Targets, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Center) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryScatterBeamLayer(int Resource, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis? Basis = null, int Phase = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryScatterBeamModelDraw(int Model, Ff7BattleBraverPoint Position, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryScatterBeamSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, byte Brightness, Ff7BattleSearchScopeBasis? Basis) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleScatterBeam(Ff7BattlePrimaryState state, int source, ushort targets, Ff7BattlePrimaryContext context, int owner = 0)
    {
        ValidateTargets(targets);
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Scatter Beam requires the source and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(source, 9));
        Ff7BattleBraverPoint center = BeamTargetCenter(targets, joint);
        PrimaryPass pass = new(state, context) { StageRed = 0, StageGreen = 0, StageBlue = 0 };
        pass.Allocate(new Ff7BattlePrimaryScatterBeamController(targets, origin, center) { Owner = owner });
        pass.FadeTo(3072, 10);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteScatterBeam(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        if (callback is Ff7BattlePrimaryScatterBeamLayer layer)
        {
            return AdvanceScatterBeamLayer(layer, pass);
        }
        var controller = (Ff7BattlePrimaryScatterBeamController)callback;
        int age = controller.Age;
        if (age == 0)
        {
            StartScatterRays(controller, pass, context.NextCrt);
        }
        if (age < 40 && (age & 1) == 0)
        {
            for (int mask = controller.Targets; mask != 0; mask &= mask - 1)
            {
                int target = BitOperations.TrailingZeroCount(mask);
                Ff7BattleBraverPoint anchor = Ff7BattleBraverPoint.At(context.JointPoint!(target, 0));
                pass.Allocate(new Ff7BattlePrimaryScatterBeamLayer(9, ScatterPoint(anchor, 700, context.NextCrt)) { Owner = controller.Owner });
            }
        }
        if (age == 40)
        {
            for (int mask = controller.Targets; mask != 0; mask &= mask - 1)
            {
                int target = BitOperations.TrailingZeroCount(mask);
                pass.Hitmarks.Add(new(target, 58));
                pass.Contact(target);
            }
            pass.PositionedSounds.Add(new(149, -1, 64));
        }
        if (age == 49)
        {
            pass.FadeTo(0, 20);
            return null;
        }
        return controller with { Age = age + 1 };
    }

    private static void StartScatterRays(Ff7BattlePrimaryScatterBeamController controller, PrimaryPass pass, Func<int> random)
    {
        Ff7BattleBraverPoint start = controller.Origin;
        Ff7BattleBraverPoint center = controller.Center;
        Ff7BattleSearchScopeBasis aim = BeamAim(start, center);
        int length = Length(start, center);
        int extent = (short)(length * 6144 / 2000);
        for (int i = 0; i < 20; i++)
        {
            BattleRotationWords rotation = new((short)((random() & 511) - 256), (short)((random() & 511) + 768), 1024);
            Ff7BattleSearchScopeBasis ray = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateXyz(rotation), aim);
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(ray, 12288, extent, 12288);
            pass.Allocate(new Ff7BattlePrimaryScatterBeamLayer(7 + (i & 1), start, basis, random() & 7) { Owner = controller.Owner });
        }
        Ff7BattleSearchScopeBasis line = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateXyz(new(0, -1024, 0)), aim);
        pass.Allocate(new Ff7BattlePrimaryScatterBeamLayer(6, start, Ff7BattleEffectMatrix.Scale(line, length * 4096 / 2000, 16384, 16384)) { Owner = controller.Owner });
        pass.Allocate(new Ff7BattlePrimaryScatterBeamLayer(4, start) { Owner = controller.Owner });
        short yaw = Ff7BattleEffectMatrix.ProjectileYaw(start, center);
        Ff7BattleSearchScopeBasis ground = Ff7BattleEffectMatrix.RotateYxz(new(1024, yaw, 0));
        pass.Allocate(new Ff7BattlePrimaryScatterBeamLayer(5, start with { Y = 0 }, Ff7BattleEffectMatrix.Scale(ground, 8192, 8192, 8192)) { Owner = controller.Owner });
    }

    private static Ff7BattlePrimaryScatterBeamLayer? AdvanceScatterBeamLayer(Ff7BattlePrimaryScatterBeamLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        int resource = layer.Resource;
        int phase = layer.Phase;
        int frame = age;
        int duration = 40;
        byte brightness = 255;
        if (resource is 7 or 8)
        {
            int count = resource == 7 ? 16 : 8;
            frame = Math.Min(phase + 1, count - 1);
            if (++phase == count)
            {
                phase -= 4;
            }
            brightness = ExpandEffectBrightness(Math.Min(8, 40 - age) << 4);
        }
        else if (resource is 4 or 5)
        {
            brightness = ExpandEffectBrightness(Math.Min(8, 41 - age) << 4);
            frame = age % (resource == 4 ? 2 : 3);
            if (resource == 4)
            {
                pass.Emit(new Ff7BattlePrimaryScatterBeamModelDraw(age & 3, layer.Position, brightness));
            }
        }
        else
        {
            duration = resource == 6 ? 6 : 8;
        }
        pass.Emit(new Ff7BattlePrimaryScatterBeamSpriteDraw(resource, layer.Position, frame, brightness, layer.Basis));
        return age + 1 == duration ? null : layer with { Age = age + 1, Phase = phase };
    }
}
