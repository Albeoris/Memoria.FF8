using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryWLaserController(int Source, int Target, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWLaserBeam(Ff7BattleBraverPoint Origin, Ff7BattleSearchScopeBasis Basis) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWLaserDraw(Ff7BattleBraverPoint Origin, Ff7BattleSearchScopeBasis Basis, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis WLaserTilt = Ff7BattleEffectMatrix.RotateXyz(new(0, -1024, 0));

    public static Ff7BattlePrimaryState ScheduleWLaser(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.WLaser, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeWLaserTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII W-Laser requires the target joint.");
        pass.Allocate(new Ff7BattlePrimaryWLaserController(group.Source, target, Ff7BattleBraverPoint.At(joint(target, 0))) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteWLaser(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryWLaserBeam beam)
        {
            pass.Emit(new Ff7BattlePrimaryWLaserDraw(beam.Origin, beam.Basis, age));
            return age == 7 ? null : beam with { Age = age + 1 };
        }

        Ff7BattlePrimaryWLaserController controller = (Ff7BattlePrimaryWLaserController)callback;
        Ff7BattleBraverPoint end = controller.Destination;
        if (age == 0)
        {
            Func<int, int, Vector3> joint = pass.Context!.JointPoint ?? throw new InvalidOperationException("FFVII W-Laser requires the caster joints.");
            for (int index = 6; index <= 7; index++)
            {
                Ff7BattleBraverPoint start = Ff7BattleBraverPoint.At(joint(controller.Source, index));
                Ff7BattleBraverPoint delta = new((short)(end.X - start.X), (short)(end.Y - start.Y), (short)(end.Z - start.Z));
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(WLaserTilt, Ff7BattleSearchScopeEffect.AimFromDirection(delta));
                basis = Ff7BattleEffectMatrix.Scale(basis, Length(start, end) * 4096 / 2000, 16384, 16384);
                pass.Allocate(new Ff7BattlePrimaryWLaserBeam(start, basis) { Owner = controller.Owner });
            }
        }
        if (age is >= 4 and < 8)
        {
            pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.WLaser, ScatterPoint(end, 400, pass.Context!.NextCrt), 1));
        }
        if (age is >= 8 and < 16)
        {
            pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.WLaser, ScatterPoint(end, 600, pass.Context!.NextCrt), 2));
            pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.WLaser, ScatterPoint(end, 600, pass.Context!.NextCrt), 3));
        }
        if (age == 10)
        {
            pass.Contact(controller.Target);
            pass.PositionedSounds.Add(new(250, controller.Target, 0));
        }
        return age == 34 ? null : controller with { Age = age + 1 };
    }
}
