using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryConfuMissileController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryConfuMissileFlight(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Step, Ff7BattleSearchScopeBasis Basis, Ff7BattleBraverPoint Exhaust) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryConfuMissileBurst(int Start, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Velocity = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryConfuMissileModelDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryConfuMissileSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryConfuMissileSparkDraw(ImmutableArray<Ff7BattleParticlePoint> Points) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis MissileOrientation = Ff7BattleEffectMatrix.RotateXyz(new(-1024, -1024, 0));

    public static Ff7BattlePrimaryState ScheduleConfuMissile(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.ConfuMissile, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeConfuMissileTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        var joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Confu Missile requires actor joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 9));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryConfuMissileController(target, origin, end) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteConfuMissile(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryConfuMissileController controller:
                return AdvanceConfuMissile(controller, pass, pass.Context!);
            case Ff7BattlePrimaryConfuMissileFlight flight:
                return AdvanceConfuMissileFlight(flight, pass, pass.Context!.NextCrt);
            case Ff7BattlePrimaryConfuMissileBurst burst:
                int frame = pass.Tick - burst.Start;
                Ff7BattleBraverPoint position = burst.Position;
                if (burst.Velocity is { } velocity)
                {
                    position = new((short)(position.X + velocity.X * frame), (short)(position.Y + velocity.Y * frame), (short)(position.Z + velocity.Z * frame));
                }
                pass.Emit(new Ff7BattlePrimaryConfuMissileSpriteDraw(burst.Velocity is null ? 13 : 12, position, frame));
                return frame == (burst.Velocity is null ? 7 : 15) ? null : burst;
            default:
                throw new ArgumentOutOfRangeException(nameof(callback));
        }
    }

    private static Ff7BattlePrimaryConfuMissileController? AdvanceConfuMissile(Ff7BattlePrimaryConfuMissileController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = controller.Age;
        switch (age)
        {
            case 0:
                short yaw = Ff7BattleEffectMatrix.ProjectileYaw(controller.Origin, controller.Destination);
                Ff7BattleSearchScopeBasis heading = Ff7BattleEffectMatrix.RotateYxz(new(0, yaw, 0));
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(MissileOrientation, heading);
                Ff7BattleBraverPoint exhaust = Ff7BattleEffectMatrix.Transform(new(0, 0, -100), heading);
                Ff7BattleBraverPoint step = Ff7BattleEffectMatrix.ProjectileStep(controller.Origin, controller.Destination, 15);
                pass.Allocate(new Ff7BattlePrimaryConfuMissileFlight(controller.Origin, step, Ff7BattleEffectMatrix.Scale(basis, 3072, 3072, 3072), exhaust) { Owner = controller.Owner });
                break;
            case 33:
                Ff7BattleBraverPoint joint = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Target, 0));
                for (int i = 0; i < 3; i++)
                {
                    pass.Allocate(new Ff7BattlePrimaryConfuMissileBurst(pass.Tick, ScatterPoint(joint, 500, context.NextCrt)) { Owner = controller.Owner });
                }
                break;
            case 35:
                for (int i = 0; i < 16; i++)
                {
                    Ff7BattleBraverPoint local = RandomRingPoint(context.NextCrt, 60);
                    Ff7BattleSearchScopeBasis direction = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(i << 8), 0));
                    // The initializer also samples a roll which the billboard never reads.
                    context.NextCrt();
                    pass.Allocate(new Ff7BattlePrimaryConfuMissileBurst(pass.Tick, controller.Destination, Ff7BattleEffectMatrix.Transform(local, direction)) { Owner = controller.Owner });
                }
                pass.Contact(controller.Target);
                pass.PositionedSounds.Add(new(250, controller.Target, 64));
                break;
        }
        return age == 44 ? null : controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryConfuMissileFlight? AdvanceConfuMissileFlight(Ff7BattlePrimaryConfuMissileFlight flight, PrimaryPass pass, Func<int> random)
    {
        int age = flight.Age;
        Ff7BattleBraverPoint position = flight.Position;
        Ff7BattleBraverPoint exhaust = Add(position, flight.Exhaust);
        pass.Emit(new Ff7BattlePrimaryConfuMissileModelDraw(Math.Clamp(age - 10, 0, 9), position, flight.Basis));
        pass.Emit(new Ff7BattlePrimaryConfuMissileSpriteDraw(10, exhaust, age % 3));
        // The extra smoke strip has no bound texture in its draw packet.
        Span<Ff7BattleParticlePoint> sparks = stackalloc Ff7BattleParticlePoint[10];
        for (int i = 0; i < sparks.Length; i++)
        {
            sparks[i] = new((short)(exhaust.X + random() % 400 - 200), (short)(exhaust.Y + random() % 400 - 200), (short)(exhaust.Z + random() % 400 - 200));
        }
        pass.Emit(new Ff7BattlePrimaryConfuMissileSparkDraw(ImmutableArray.Create(sparks)));
        if (age == 32)
        {
            return null;
        }
        Ff7BattleBraverPoint step = flight.Step;
        int dx = age < 20 ? step.X >> 3 : step.X;
        int dy = age < 20 ? (step.Y >> 3) + 20 - age : step.Y - 10;
        int dz = age < 20 ? step.Z >> 3 : step.Z;
        return flight with { Age = age + 1, Position = new((short)(position.X + dx), (short)(position.Y + dy), (short)(position.Z + dz)) };
    }
}
