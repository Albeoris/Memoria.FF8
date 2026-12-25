using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryBigGuardController(int Target, Ff7BattleBraverPoint Anchor, int Radius, short Yaw) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBigGuardSpark(short X, short Y, short Z, int Speed, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBigGuardMesh(Ff7BattleBraverPoint Position, BattleRotationWords Rotation, BattleRotationWords Spin, int Growth, bool Shield) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBigGuardSparkDraw(short X, short Y, short Z, int Scale, int Frame) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryBigGuardMeshDraw(Ff7BattleBraverPoint Position, BattleRotationWords Rotation, int Scale, byte Weight, bool Shield) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBigGuard(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.BigGuard, targets, 3) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeBigGuardTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Big Guard requires the selected actor joints.");
        Ff7BattleBraverPoint anchor = Ff7BattleBraverPoint.At(joint(target, 0));
        int radius = Math.Min(context.UnscaledRadius(target) + 224, 1900);
        if (radius <= 0)
        {
            throw new InvalidDataException("FFVII Big Guard requires a positive radius.");
        }
        pass.Allocate(new Ff7BattlePrimaryBigGuardController(target, anchor, radius, context.ActorRotation(target).Y) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteBigGuard(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryBigGuardController controller:
                return AdvanceBigGuard(controller, pass);
            case Ff7BattlePrimaryBigGuardSpark spark:
                pass.Emit(new Ff7BattlePrimaryBigGuardSparkDraw(spark.X, spark.Y, spark.Z, spark.Scale, spark.Age));
                return spark.Age == 7 ? null : spark with { Y = (short)(spark.Y - spark.Speed), Age = spark.Age + 1 };
            case Ff7BattlePrimaryBigGuardMesh mesh:
                byte weight = mesh.Shield
                    ? (byte)Math.Min(255, (16 - mesh.Age) * 32)
                    : Ff7BattleStageFade.Alpha((short)(Math.Max(mesh.Age - 2, 0) << 9));
                pass.Emit(new Ff7BattlePrimaryBigGuardMeshDraw(mesh.Position, mesh.Rotation, mesh.Age * mesh.Growth, weight, mesh.Shield));
                if (mesh.Age == (mesh.Shield ? 16 : 10))
                {
                    return null;
                }
                BattleRotationWords rotation = new((short)(mesh.Rotation.X + mesh.Spin.X), (short)(mesh.Rotation.Y + mesh.Spin.Y), (short)(mesh.Rotation.Z + mesh.Spin.Z));
                return mesh with { Rotation = rotation, Age = mesh.Age + 1 };
            default:
                throw new InvalidOperationException("Unknown FFVII Big Guard callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceBigGuard(Ff7BattlePrimaryBigGuardController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int radius = controller.Radius;
        Ff7BattleBraverPoint anchor = controller.Anchor;
        if (age <= 44 && (age & 1) != 0)
        {
            Func<int> next = pass.Context!.NextCrt;
            int scale = (radius << 12) / 350;
            for (int index = 0; index < 3; index++)
            {
                short x = (short)(anchor.X + next() % (radius * 2) - radius);
                short y = (short)-(next() % radius);
                short z = (short)(anchor.Z + next() % (radius * 2) - radius);
                // The fourth sample supplies both the upward speed and the sprite size.
                int sample = next();
                int size = (((sample & 4095) + 2048) * scale) >> 12;
                pass.Allocate(new Ff7BattlePrimaryBigGuardSpark(x, y, z, sample % 90 + 50, size) { Owner = controller.Owner });
            }
        }
        if (age is 6 or 12 or 18)
        {
            Func<int> next = pass.Context!.NextCrt;
            short pitch = (short)(100 + next() % 48);
            BattleRotationWords spin = new(pitch, (short)(20 + next() % 48), (short)(-70 - (next() & 31)));
            BattleRotationWords rotation = new(0, (short)(pitch * age), 0);
            pass.Allocate(new Ff7BattlePrimaryBigGuardMesh(anchor, rotation, spin, (radius << 12) / 750 / 3, false) { Owner = controller.Owner });
        }
        if (age == 26)
        {
            BattleRotationWords rotation = new(0, controller.Yaw, 0);
            Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(0, 0, (short)-radius), Ff7BattleEffectMatrix.RotateXyz(rotation));
            Ff7BattleBraverPoint position = Ff7BattleEffectMatrix.Add(anchor, offset);
            pass.Allocate(new Ff7BattlePrimaryBigGuardMesh(position, rotation, default, (radius << 12) / 700 / 10, true) { Owner = controller.Owner });
        }
        if (age == 48)
        {
            pass.Contact(controller.Target);
        }
        return age >= 55 ? null : controller with { Age = age + 1 };
    }
}
