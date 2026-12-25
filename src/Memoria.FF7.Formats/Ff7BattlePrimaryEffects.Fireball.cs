using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryFireballController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFireballFlight(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Step, Ff7BattleSearchScopeBasis Basis) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFireballFragment(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, int Frame, short Roll = 0) : Ff7BattlePrimaryBlastFragment(Position, Velocity, Frame, Roll);
public sealed record Ff7BattlePrimaryFireballMeshDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryFireballSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, short Roll, byte Brightness) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis FireballTilt = Ff7BattleEffectMatrix.RotateXyz(new(-1024, 0, 0));

    public static Ff7BattlePrimaryState ScheduleFireball(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Fireball, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeFireballTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Fireball requires source and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 8));
        Ff7BattleBraverPoint destination = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryFireballController(target, origin, destination) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteFireball(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryFireballController controller:
                AdvanceFireball(controller, pass);
                return age == 29 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryFireballFlight flight:
                pass.Emit(new Ff7BattlePrimaryFireballMeshDraw(age, flight.Position, flight.Basis));
                pass.Emit(new Ff7BattlePrimaryFireballSpriteDraw(8, flight.Position, 0, 0, 255));
                Ff7BattleBraverPoint next = Ff7BattleEffectMatrix.Add(flight.Position, flight.Step);
                if (age == 7)
                {
                    SpawnFireballBurst(pass, next, 400, 9);
                    return null;
                }
                return flight with { Age = age + 1, Position = next };
            case Ff7BattlePrimaryFireballFragment fragment:
                byte brightness = ExpandEffectBrightness(Math.Min(8, 20 - age) << 4);
                pass.Emit(new Ff7BattlePrimaryFireballSpriteDraw(12, fragment.Position, fragment.Frame, fragment.Roll, brightness));
                return AdvanceBlastFragment(fragment, 20);
            default:
                throw new InvalidDataException("Unknown FFVII Fireball callback.");
        }
    }

    private static void AdvanceFireball(Ff7BattlePrimaryFireballController controller, PrimaryPass pass)
    {
        Ff7BattleBraverPoint origin = controller.Origin;
        Ff7BattleBraverPoint target = controller.Destination;
        if (controller.Age == 0)
        {
            pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.Fireball, origin, 11));
            Ff7BattleBraverPoint step = new((short)((target.X - origin.X) / 8), (short)((target.Y - origin.Y) / 8), (short)((target.Z - origin.Z) / 8));
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(FireballTilt, Ff7BattleSearchScopeEffect.AimFromDirection(step));
            pass.Allocate(new Ff7BattlePrimaryFireballFlight(origin, step, Ff7BattleEffectMatrix.Scale(basis, 2048, 3072, 2048)) { Owner = controller.Owner });
        }
        if (controller.Age == 8)
        {
            Func<int> random = WaveRandom(pass);
            for (int i = 0; i < 8; i++)
            {
                Ff7BattleBraverPoint point = new((short)(target.X + random() % 400 - 200), 0, (short)(target.Z + random() % 400 - 200));
                pass.Allocate(new Ff7BattlePrimaryFireballFragment(point, BlastVelocity(random), random() % 20) { Owner = controller.Owner });
            }
            pass.PositionedSounds.Add(new(250, controller.Target, 0));
        }
        if (controller.Age is >= 12 and <= 18)
        {
            SpawnFireballBurst(pass, target, 600, 10);
        }
        if (controller.Age == 15)
        {
            pass.Contact(controller.Target);
        }
    }

    private static void SpawnFireballBurst(PrimaryPass pass, Ff7BattleBraverPoint origin, int radius, int resource)
    {
        Ff7BattleBraverPoint point = ScatterPoint(origin, radius, pass.Context!.NextCrt);
        pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.Fireball, point, resource));
    }
}
