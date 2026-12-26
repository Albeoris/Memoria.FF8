using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleGrandSparkState(Ff7BattleBraverPoint Origin, short Red, bool Swamp = false);
public sealed record Ff7BattlePrimaryGrandSparkController(int Target, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGrandSparkTrail(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Step) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGrandSparkModel(Ff7BattleBraverPoint Position, int Segment, bool Blast = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGrandSparkShard(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, int Frame, short Roll = 0) : Ff7BattlePrimaryBlastFragment(Position, Velocity, Frame, Roll);
public sealed record Ff7BattlePrimaryGrandSparkSmoke(Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGrandSparkModelDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Alpha, bool Blast, bool Swamp = false) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryGrandSparkSpriteDraw(Ff7BattleBraverPoint Position, int Frame, short Roll, byte Brightness, bool Swamp = false, bool Smoke = false) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryGrandSparkFlashDraw(byte Red) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis GrandSparkTilt = Ff7BattleEffectMatrix.RotateYxz(new(1024, -1024, 0));

    public static Ff7BattlePrimaryState ScheduleGrandSpark(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0, bool swamp = false)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.GrandSpark, targets, 4, Source: source, Variant: (byte)(swamp ? 1 : 0)) { Owner = owner });
    }

    private static void InitializeGrandSparkTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Grand Spark requires source and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 0));
        pass.GrandSpark = new(origin, pass.GrandSpark?.Red ?? 0, group.Variant != 0);
        pass.Allocate(new Ff7BattlePrimaryGrandSparkController(target, Ff7BattleBraverPoint.At(joint(target, 0))) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteGrandSpark(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        bool swamp = pass.GrandSpark?.Swamp == true;
        switch (callback)
        {
            case Ff7BattlePrimaryGrandSparkController controller:
                AdvanceGrandSpark(pass, controller);
                return age == (swamp ? 34 : 29) ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryGrandSparkTrail trail:
                pass.Allocate(new Ff7BattlePrimaryGrandSparkModel(trail.Position, age) { Owner = trail.Owner });
                Ff7BattleBraverPoint next = Ff7BattleEffectMatrix.Add(trail.Position, trail.Step);
                SpawnGrandSparkShard(pass, next, trail.Owner, true);
                Func<int> random = pass.Context!.NextCrt;
                Ff7BattleBraverPoint smokePoint = new((short)(next.X + random() % 600 - 300), 0, (short)(next.Z + random() % 600 - 300));
                pass.Allocate(new Ff7BattlePrimaryGrandSparkSmoke(smokePoint) { Owner = trail.Owner });
                return age == 11 ? null : trail with { Age = age + 1, Position = next };
            case Ff7BattlePrimaryGrandSparkModel model:
                DrawGrandSparkModel(pass, model);
                return age == (model.Blast ? 29 : 3) ? null : model with { Age = age + 1 };
            case Ff7BattlePrimaryGrandSparkShard shard:
                byte brightness = ExpandEffectBrightness(Math.Min(8, 15 - age) << 4);
                pass.Emit(new Ff7BattlePrimaryGrandSparkSpriteDraw(shard.Position, shard.Frame, shard.Roll, brightness, swamp));
                return AdvanceBlastFragment(shard, 15);
            case Ff7BattlePrimaryGrandSparkSmoke smoke:
                // Only Swamp Shoot binds a texture to the primary smoke slot.
                if (swamp)
                {
                    pass.Emit(new Ff7BattlePrimaryGrandSparkSpriteDraw(smoke.Position, age, 0, 255, Swamp: true, Smoke: true));
                }
                return age == 7 ? null : smoke with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Grand Spark callback.");
        }
    }

    private static void AdvanceGrandSpark(PrimaryPass pass, Ff7BattlePrimaryGrandSparkController controller)
    {
        int age = controller.Age;
        Ff7BattleGrandSparkState shared = pass.GrandSpark ?? throw new InvalidDataException("FFVII Grand Spark lost the shared origin.");
        if (!shared.Swamp)
        {
            pass.Emit(new Ff7BattlePrimaryGrandSparkFlashDraw((byte)shared.Red));
            int delta = age < 15 ? 4 : age > 15 ? -4 : 0;
            pass.GrandSpark = shared with { Red = (short)(shared.Red + delta) };
        }
        Ff7BattleBraverPoint end = controller.Destination;
        if (age == 0)
        {
            Ff7BattleBraverPoint start = shared.Origin with { Y = 0 };
            Ff7BattleBraverPoint step = new((short)((end.X - start.X) / 10), 0, (short)((end.Z - start.Z) / 10));
            pass.Allocate(new Ff7BattlePrimaryGrandSparkTrail(start, step) { Owner = controller.Owner });
            if (!shared.Swamp)
            {
                pass.PositionedSounds.Add(new(371, -1, 64));
            }
        }
        if (age == 10)
        {
            Ff7BattleBraverPoint center = end with { Y = 0 };
            for (int i = 0; i < 8; i++)
            {
                SpawnGrandSparkShard(pass, center, controller.Owner, false);
            }
            if (!shared.Swamp)
            {
                pass.Allocate(new Ff7BattlePrimaryGrandSparkModel(center, 0, true) { Owner = controller.Owner });
            }
            pass.PositionedSounds.Add(new((ushort)(shared.Swamp ? 20 : 250), -1, 64, Channel: 2));
        }
        if (age is >= 7 and <= 13)
        {
            Func<int> random = pass.Context!.NextCrt;
            Ff7BattleBillboardBank bank = shared.Swamp ? Ff7BattleBillboardBank.SwampShoot : Ff7BattleBillboardBank.GrandSpark;
            pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(bank, ScatterPoint(end, 600, random), shared.Swamp ? 1 : 2));
            pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(bank, ScatterPoint(end, 800, random), shared.Swamp ? 2 : 3));
            pass.CameraFocusYDelta += (short)(32 - (age & 1) * 64);
        }
        if (age == 12)
        {
            pass.Contact(controller.Target);
        }
    }

    private static void SpawnGrandSparkShard(PrimaryPass pass, Ff7BattleBraverPoint center, int owner, bool trail)
    {
        Func<int> random = pass.Context!.NextCrt;
        Ff7BattleBraverPoint position = trail ? center : new((short)(center.X + random() % 400 - 200), 0, (short)(center.Z + random() % 400 - 200));
        int angle = random() & 4095;
        Ff7BattleBraverPoint velocity = new((short)(WaveCosine(angle) * 100 >> 12), (short)(-random() % 200 - 100), (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 100 >> 12));
        int frame = trail ? (random() & 15) + 4 : random() % 20;
        pass.Allocate(new Ff7BattlePrimaryGrandSparkShard(position, velocity, frame) { Owner = owner });
    }

    private static void DrawGrandSparkModel(PrimaryPass pass, Ff7BattlePrimaryGrandSparkModel model)
    {
        int age = model.Age;
        Ff7BattleSearchScopeBasis basis;
        if (model.Blast)
        {
            basis = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age << 6), 0));
            int width = 12288 + (age << 8);
            basis = Ff7BattleEffectMatrix.Scale(basis, width, 8192 + (age << 8), width);
        }
        else
        {
            Ff7BattleBraverPoint origin = pass.GrandSpark!.Origin;
            Ff7BattleBraverPoint direction = new((short)(model.Position.X - origin.X), 0, (short)(model.Position.Z - origin.Z));
            basis = Ff7BattleEffectMatrix.Compose(GrandSparkTilt, Ff7BattleSearchScopeEffect.AimFromDirection(direction));
            int scale = 3584 + model.Segment * 384;
            basis = Ff7BattleEffectMatrix.Scale(basis, scale, scale, scale);
        }
        byte alpha = ExpandEffectBrightness(model.Blast ? 128 - (age << 2) : 96 - age * 24);
        pass.Emit(new Ff7BattlePrimaryGrandSparkModelDraw(model.Position, basis, alpha, model.Blast, pass.GrandSpark!.Swamp));
    }
}
