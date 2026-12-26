using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryUngarmaxController(int Source, ImmutableArray<byte> Rows, int Row = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryUngarmaxLayer(int Resource, Ff7BattleBraverPoint Position, int Radius, int Source = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryUngarmaxSpark(Ff7BattleBraverPoint Position, Ff7BattleParticlePoint Velocity, byte Green) : Ff7BattlePrimaryCallback;

public static partial class Ff7BattlePrimaryEffects
{
    private static ReadOnlySpan<byte> UngarmaxTimes => [8, 10, 12, 14, 16, 18, 22, 24, 26, 28, 30, 32, 35, 37, 39, 41, 43, 45, 46];

    public static Ff7BattlePrimaryState ScheduleUngarmax(Ff7BattlePrimaryState state, int source, ImmutableArray<byte> rows)
    {
        if (rows.IsDefaultOrEmpty || rows.Length >= UngarmaxTimes.Length)
        {
            throw new InvalidDataException("FFVII Ungarmax requires up to eighteen ordered hits.");
        }
        return Schedule(state, new Ff7BattlePrimaryUngarmaxController(source, rows));
    }

    private static Ff7BattlePrimaryCallback? ExecuteUngarmax(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryUngarmaxController controller:
                if (age == 8)
                {
                    pass.PositionedSounds.Add(new(273, -1, 64, Point: Ff7BattleBraverPoint.At(pass.Context!.ActorRoot!(controller.Source))));
                }
                if (age == UngarmaxTimes[controller.Row])
                {
                    if (controller.Row == controller.Rows.Length)
                    {
                        pass.PositionedSounds.Add(new(0, -1, 64));
                        return null;
                    }
                    FireUngarmax(controller, pass);
                    return controller with { Row = controller.Row + 1, Age = age + 1 };
                }
                return controller with { Age = age + 1 };
            case Ff7BattlePrimaryUngarmaxLayer layer:
                if (layer.Resource == 2)
                {
                    EmitUngarmaxWeapon(layer.Source, pass);
                    return null;
                }
                pass.Emit(new Ff7BattlePrimaryBarretDraw(0x8C, layer.Resource, layer.Position, layer.Resource == 0 ? 2048 : 8192, Frame: age, DepthOffset: layer.Radius));
                return layer.Resource == 0 || age == 7 ? null : layer with { Age = age + 1 };
            case Ff7BattlePrimaryUngarmaxSpark spark:
                int remaining = 4096 - age * 4096 / 5;
                pass.Emit(new Ff7BattlePrimaryBarretDraw(0x8C, 4, spark.Position, 4096, (byte)(255 * remaining >> 12), Green: (byte)(spark.Green * remaining >> 12)));
                if (age == 4)
                {
                    return null;
                }
                Ff7BattleBraverPoint p = spark.Position;
                Ff7BattleParticlePoint v = spark.Velocity;
                return spark with
                {
                    Age = age + 1,
                    Position = new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z)),
                    Velocity = new((short)(v.X * 7 >> 3), (short)((v.Y * 7 >> 3) + 10), (short)(v.Z * 7 >> 3))
                };
            default:
                throw new InvalidDataException("FFVII Ungarmax has an unknown callback.");
        }
    }

    private static void FireUngarmax(Ff7BattlePrimaryUngarmaxController controller, PrimaryPass pass)
    {
        int target = controller.Rows[controller.Row];
        int source = controller.Source;
        Ff7BattlePrimaryContext context = pass.Context!;
        Func<int> random = context.NextCrt;
        Ff7BattleBraverPoint joint = Ff7BattleBraverPoint.At(context.JointPoint!(target, 0));
        int radius = context.UnscaledRadius(target);
        int half = radius / 2;
        if (half <= 0)
        {
            throw new InvalidDataException("FFVII Ungarmax requires a target with a positive half radius.");
        }
        Ff7BattleBraverPoint impact = new(Offset(joint.X), Offset(joint.Y), Offset(joint.Z));
        pass.Allocate(new Ff7BattlePrimaryUngarmaxLayer(2, impact, radius, source) { Owner = controller.Owner });
        pass.Allocate(new Ff7BattlePrimaryUngarmaxLayer(0, impact, radius) { Owner = controller.Owner });
        pass.Allocate(new Ff7BattlePrimaryUngarmaxLayer(3, impact, radius) { Owner = controller.Owner });
        short yaw = (short)(context.ActorRotation(source).Y - 1024);
        for (int i = 0; i < 15; i++)
        {
            byte green = (byte)random();
            BattleRotationWords rotation = new((short)(random() & 4095), yaw, (short)(768 + random() % 256));
            short speed = (short)(300 + random() % 200);
            Ff7BattleBraverPoint v = Ff7BattleEffectMatrix.Transform(new(speed, 0, 0), Ff7BattleEffectMatrix.RotateYxz(rotation));
            pass.Allocate(new Ff7BattlePrimaryUngarmaxSpark(impact, new(v.X, v.Y, v.Z), green) { Owner = controller.Owner });
        }
        pass.TargetReactions.Add(new(target, false) { Row = (byte)controller.Row });
        pass.PositionedSounds.Add(new(15, -1, 64, Channel: 2, Point: Ff7BattleBraverPoint.At(context.ActorRoot!(target))));

        short Offset(short value) => (short)(value + random() % (half * 2) - half);
    }

    private static void EmitUngarmaxWeapon(int source, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        Func<int, Vector3, Vector3> weapon = context.WeaponPoint ?? throw new InvalidOperationException("FFVII Ungarmax requires the source weapon matrix.");
        Vector3 muzzle = weapon(source, Vector3.Zero);
        Ff7BattleSearchScopeBasis frame = new(Axis(Vector3.UnitX), Axis(Vector3.UnitY), Axis(Vector3.UnitZ));
        Ff7BattleBraverPoint flash = Ff7BattleBraverPoint.At(weapon(source, new(0, 0, -150)));
        Ff7BattleBraverPoint barrel = Ff7BattleBraverPoint.At(weapon(source, new(0, 0, -650)));
        pass.Emit(new Ff7BattlePrimaryBarretDraw(0x8C, 2, flash, 12288, Basis: Ff7BattleEffectMatrix.Compose(UngarmaxFlash, frame)));
        pass.Emit(new Ff7BattlePrimaryBarretDraw(0x8C, 1, barrel, 1024, Basis: Ff7BattleEffectMatrix.Compose(UngarmaxBarrel, frame)));

        Ff7BattleBraverPoint Axis(Vector3 direction) => Ff7BattleBraverPoint.At(weapon(source, direction * 4096) - muzzle);
    }

    private static readonly Ff7BattleSearchScopeBasis UngarmaxFlash = new(new(12288, 0, 0), new(0, 0, -12288), new(0, 12288, 0));
    private static readonly Ff7BattleSearchScopeBasis UngarmaxBarrel = new(new(0, 0, -1024), new(0, 1024, 0), new(1024, 0, 0));
}
