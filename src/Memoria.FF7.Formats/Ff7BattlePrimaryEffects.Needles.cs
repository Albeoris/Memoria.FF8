using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryNeedlesController(int Target, int PrimaryTarget, Ff7BattleBraverPoint Source, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryNeedlesMesh(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, Ff7BattleSearchScopeBasis? FlightBasis, short Pitch = 0, short Yaw = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryNeedlesSpark(Ff7BattleBraverPoint Position, int Radius) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryNeedlesMeshDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, int Model, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryNeedlesSparkDraw(Ff7BattleBraverPoint Position, int Radius, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleNeedles(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Needles, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeNeedlesTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII needles require original model joint selectors.");
        Ff7BattleBraverPoint start = Ff7BattleBraverPoint.At(joint(group.Source, 0));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryNeedlesController(target, BitOperations.TrailingZeroCount(group.Targets), start, end) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteNeedles(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryNeedlesController controller:
                if (age == 0)
                {
                    LaunchNeedles(controller, pass);
                }
                if (age == 8)
                {
                    pass.Contact(controller.Target);
                }
                if (age is >= 9 and <= 11)
                {
                    Ff7BattlePrimaryContext context = pass.Context!;
                    int bone = context.JointSelector?.Invoke(controller.PrimaryTarget, 0) ?? throw new InvalidOperationException("FFVII needles require the primary target joint selector.");
                    Ff7BattleBraverPoint anchor = Ff7BattleBraverPoint.At(context.ActorPoint(controller.Target, bone, Vector3.Zero));
                    Func<int> random = context.NextCrt;
                    Ff7BattleBraverPoint offset = new((short)(random() % 1000 - 500), (short)(random() % 1000 - 500), (short)(random() % 1000 - 500));
                    pass.Allocate(new Ff7BattlePrimaryNeedlesSpark(Ff7BattleEffectMatrix.Add(anchor, offset), context.UnscaledRadius(controller.PrimaryTarget)) { Owner = controller.Owner });
                }
                return age == 39 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryNeedlesMesh mesh:
                return AdvanceNeedle(mesh, pass);
            case Ff7BattlePrimaryNeedlesSpark spark:
                pass.Emit(new Ff7BattlePrimaryNeedlesSparkDraw(spark.Position, spark.Radius, age));
                return age == 7 ? null : spark with { Age = age + 1 };
            default:
                throw new InvalidDataException("FFVII needles have an unsupported callback.");
        }
    }

    private static void LaunchNeedles(Ff7BattlePrimaryNeedlesController controller, PrimaryPass pass)
    {
        int dx = controller.Destination.X - controller.Source.X;
        int dy = controller.Destination.Y - controller.Source.Y;
        int dz = controller.Destination.Z - controller.Source.Z;
        short yaw = (short)(int)((double)(float)Math.Atan2(dx, dz) * (180 / Math.PI) * 11.377778f);
        Ff7BattleBraverPoint velocity = new((short)(dx / 8), (short)(dy / 8), (short)(dz / 8));
        Ff7BattleSearchScopeBasis direction = Ff7BattleEffectMatrix.RotateYxz(new(0, yaw, 0));
        Ff7BattleSearchScopeBasis flight = NeedleBasis(-1024, yaw);
        Func<int> random = pass.Context!.NextCrt;
        for (int i = 0; i < 30; i++)
        {
            int angle = random() & 4095;
            short x = (short)(WaveCosine(angle) * i / 30 * 320 >> 12);
            short y = (short)(Ff7BattleSearchScopeEffect.Sine(angle) * i / 30 * 320 >> 12);
            int depth = random() % (WaveCosine(i * 1024 / 30) / 6);
            short z = (short)((random() & 1) == 0 ? -depth : depth);
            Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(x, y, z), direction);
            Ff7BattleBraverPoint position = Ff7BattleEffectMatrix.Add(controller.Source, offset);
            pass.Allocate(new Ff7BattlePrimaryNeedlesMesh(position, velocity, flight) { Owner = controller.Owner });
        }
    }

    private static Ff7BattleSearchScopeBasis NeedleBasis(short pitch, short yaw)
    {
        return Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateYxz(new(pitch, yaw, 0)), 1536, 1536, 1536);
    }

    private static Ff7BattlePrimaryNeedlesMesh? AdvanceNeedle(Ff7BattlePrimaryNeedlesMesh mesh, PrimaryPass pass)
    {
        int age = mesh.Age;
        Ff7BattleSearchScopeBasis basis = mesh.FlightBasis ?? NeedleBasis(mesh.Pitch, mesh.Yaw);
        byte weight = ExpandEffectBrightness(age < 18 ? 128 : (26 - age) << 4);
        pass.Emit(new Ff7BattlePrimaryNeedlesMeshDraw(mesh.Position, basis, age < 18 ? 0 : 1, weight));
        if (age == 25)
        {
            return null;
        }
        Ff7BattleBraverPoint velocity = mesh.Velocity;
        short pitch = mesh.Pitch;
        short yaw = mesh.Yaw;
        if (age == 8)
        {
            Func<int> random = pass.Context!.NextCrt;
            // The launch callback rolls a horizontal deflection before replacing all three velocity components.
            random();
            random();
            Ff7BattleBraverPoint lift = new(0, (short)(-306 + 2 * (random() % 50)), 0);
            BattleRotationWords turn = new((short)(random() % 800 - 400), 0, (short)(random() % 800 - 400));
            velocity = Ff7BattleEffectMatrix.Transform(lift, Ff7BattleEffectMatrix.RotateXyz(turn));
            pitch = (short)(random() & 4095);
            yaw = (short)(random() & 4095);
        }
        else if (age > 8)
        {
            pitch += 128;
            velocity = velocity with { Y = (short)(velocity.Y + 32) };
        }
        return mesh with
        {
            Age = age + 1,
            Position = Ff7BattleEffectMatrix.Add(mesh.Position, velocity),
            Velocity = velocity,
            FlightBasis = age < 8 ? mesh.FlightBasis : null,
            Pitch = pitch,
            Yaw = yaw
        };
    }
}
