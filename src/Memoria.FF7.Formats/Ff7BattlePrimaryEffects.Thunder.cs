using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryThunderController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Point) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryThunderSweep(Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Point, Ff7BattleBraverPoint Step) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryThunderBeam(Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Point, int Frame) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryThunderBlast(Ff7BattleBraverPoint Point) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryThunderModelDraw(int Resource, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight, int Frame = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis ThunderBeamTurn = Ff7BattleEffectMatrix.RotateXyz(new(0, -1024, 0));
    private static readonly Ff7BattleSearchScopeBasis ThunderGroundTurn = Ff7BattleEffectMatrix.RotateYxz(new(1024, -1024, 0));

    public static Ff7BattlePrimaryState ScheduleThunder(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner, RestoreStageFrames = 10 });
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.Thunder, targets, 4, Source: source) { Owner = owner });
        pass.StageRed = 0;
        pass.StageGreen = 0;
        pass.StageBlue = 0;
        pass.FadeTo(3072, 10);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeThunderTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Thunder requires its original joints.");
        Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(joint(group.Source, 9));
        Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(joint(target, 0));
        // Later targets refresh the one shared origin. Existing sweeps keep their ground positions and steps.
        for (int i = 0; i < pass.Slots.Length; i++)
        {
            switch (pass.Slots[i])
            {
                case Ff7BattlePrimaryThunderSweep sweep when sweep.Origin != source:
                    pass.Slots[i] = sweep with { Origin = source };
                    break;
                case Ff7BattlePrimaryThunderBeam beam when beam.Origin != source:
                    pass.Slots[i] = beam with { Origin = source };
                    break;
            }
        }
        pass.Allocate(new Ff7BattlePrimaryThunderController(target, source, point) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteThunder(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryThunderController controller:
                return AdvanceThunderController(controller, pass);
            case Ff7BattlePrimaryThunderSweep sweep:
                pass.Allocate(new Ff7BattlePrimaryThunderBeam(sweep.Origin, sweep.Point, 3 + age % 4) { Owner = sweep.Owner });
                Ff7BattleBraverPoint next = Ff7BattleEffectMatrix.Add(sweep.Point, sweep.Step);
                if ((age & 1) == 0)
                {
                    SpawnLaserFragment(next, sweep.Owner, pass, true);
                }
                return age == 13 ? null : sweep with { Age = age + 1, Point = next };
            case Ff7BattlePrimaryThunderBeam beam:
                DrawThunderBeam(beam, pass);
                return age == 3 ? null : beam with { Age = age + 1 };
            case Ff7BattlePrimaryThunderBlast blast:
                Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age * 64), 0));
                int spread = 0x3000 + age * 256;
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(rotation, spread, 0x2000 + age * 256, spread);
                pass.Emit(new Ff7BattlePrimaryThunderModelDraw(1, blast.Point, basis, ExpandEffectBrightness(128 - age * 4)));
                return age == 29 ? null : blast with { Age = age + 1 };
            default:
                throw new InvalidDataException("FFVII Thunder has an unknown callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceThunderController(Ff7BattlePrimaryThunderController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        Ff7BattleBraverPoint point = controller.Point;
        if (age == 0)
        {
            Ff7BattleBraverPoint origin = controller.Origin;
            Ff7BattleBraverPoint step = new((short)((point.X - origin.X) / 10), 0, (short)((point.Z - origin.Z) / 10));
            pass.Allocate(new Ff7BattlePrimaryThunderSweep(origin, origin with { Y = 0 }, step) { Owner = controller.Owner });
        }
        if (age == 10)
        {
            SpawnLaserSparks(point, pass, true);
        }
        if (age is 12 or 16 or 20)
        {
            int angle = ((age - 10) >> 2) * 1365;
            Ff7BattleBraverPoint blast = new((short)(point.X + (SilkSine(angle) * 600 >> 12)), 0, (short)(point.Z + (SilkCosine(angle) * 600 >> 12)));
            pass.Allocate(new Ff7BattlePrimaryThunderBlast(blast) { Owner = controller.Owner });
        }
        if (age is >= 11 and <= 13)
        {
            SpawnLaserSmoke(point, controller.Owner, pass, true);
            pass.PositionedSounds.Add(new(124, controller.Target, 64));
        }
        if (age is >= 27 and <= 33)
        {
            Func<int> random = pass.Context!.NextCrt;
            pass.SecondaryCallbacks.Add(TailLaserFlash(point, 7, random, true));
            pass.SecondaryCallbacks.Add(TailLaserFlash(point, 5, random, true));
        }
        if (age == 30)
        {
            pass.Contact(controller.Target);
        }
        return age == 59 ? null : controller with { Age = age + 1 };
    }

    private static void DrawThunderBeam(Ff7BattlePrimaryThunderBeam beam, PrimaryPass pass)
    {
        int age = beam.Age;
        Ff7BattleBraverPoint origin = beam.Origin;
        Ff7BattleBraverPoint point = beam.Point;
        Ff7BattleBraverPoint delta = new((short)(point.X - origin.X), (short)-origin.Y, (short)(point.Z - origin.Z));
        Ff7BattleSearchScopeBasis aim = Ff7BattleSearchScopeEffect.AimFromDirection(delta);
        Ff7BattleSearchScopeBasis beamBasis = Ff7BattleEffectMatrix.Compose(ThunderBeamTurn, aim);
        int length = (Length(origin, point) << 12) / 2000;
        pass.Emit(new Ff7BattlePrimaryThunderModelDraw(2, origin, Ff7BattleEffectMatrix.Scale(beamBasis, length, 8192, 8192), ExpandEffectBrightness(128 - age * 32), beam.Frame));
        Ff7BattleSearchScopeBasis horizontal = Ff7BattleSearchScopeEffect.AimFromDirection(delta with { Y = 0 });
        Ff7BattleSearchScopeBasis groundBasis = Ff7BattleEffectMatrix.Compose(ThunderGroundTurn, horizontal);
        int scale = 4096 - age * 512;
        pass.Emit(new Ff7BattlePrimaryThunderModelDraw(0, point, Ff7BattleEffectMatrix.Scale(groundBasis, scale, scale, scale), (byte)(192 - age * 48)));
    }
}
