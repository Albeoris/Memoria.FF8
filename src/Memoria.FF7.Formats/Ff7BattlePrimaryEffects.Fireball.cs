using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryFireballController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination, int Source = 0, Ff7BattleBillboardBank Bank = Ff7BattleBillboardBank.Fireball) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFireballFlight(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Step, Ff7BattleSearchScopeBasis Basis, Ff7BattleBillboardBank Bank = Ff7BattleBillboardBank.Fireball) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFireballFragment(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, int Frame, short Roll = 0, Ff7BattleBillboardBank Bank = Ff7BattleBillboardBank.Fireball) : Ff7BattlePrimaryBlastFragment(Position, Velocity, Frame, Roll);
public sealed record Ff7BattlePrimaryFireballMeshDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, Ff7BattleBillboardBank Bank = Ff7BattleBillboardBank.Fireball) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryFireballSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, short Roll, byte Brightness, Ff7BattleBillboardBank Bank = Ff7BattleBillboardBank.Fireball) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis FireballTilt = Ff7BattleEffectMatrix.RotateXyz(new(-1024, 0, 0));

    public static Ff7BattlePrimaryState ScheduleFireball(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Fireball, targets, 4, Source: source) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleFireShell(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Fireball, targets, 4, Source: source, Variant: 1) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleGas(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Fireball, targets, 4, Source: source, Variant: 2) { Owner = owner });
    }

    private static void InitializeFireballTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Fireball requires source and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 8));
        Ff7BattleBraverPoint destination = Ff7BattleBraverPoint.At(joint(target, 0));
        Ff7BattleBillboardBank bank = group.Variant switch
        {
            0 => Ff7BattleBillboardBank.Fireball,
            1 => Ff7BattleBillboardBank.FireShell,
            2 => Ff7BattleBillboardBank.Gas,
            _ => throw new InvalidDataException("Unknown FFVII Fireball variant.")
        };
        if (bank == Ff7BattleBillboardBank.Gas)
        {
            pass.PositionedSounds.Add(new(355, group.Source, 0));
        }
        pass.Allocate(new Ff7BattlePrimaryFireballController(target, origin, destination, group.Source, bank) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteFireball(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryFireballController controller:
                AdvanceFireball(controller, pass);
                int last = controller.Bank switch
                {
                    Ff7BattleBillboardBank.Gas => 44,
                    Ff7BattleBillboardBank.FireShell => 39,
                    _ => 29
                };
                return age == last ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryFireballFlight flight:
                pass.Emit(new Ff7BattlePrimaryFireballMeshDraw(age, flight.Position, flight.Basis, flight.Bank));
                pass.Emit(new Ff7BattlePrimaryFireballSpriteDraw(flight.Bank == Ff7BattleBillboardBank.FireShell ? 9 : 8, flight.Position, 0, 0, 255, flight.Bank));
                Ff7BattleBraverPoint next = Ff7BattleEffectMatrix.Add(flight.Position, flight.Step);
                if (age == 7)
                {
                    Ff7BattleBraverPoint scatter = ScatterPoint(next, 400, pass.Context!.NextCrt);
                    pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(flight.Bank, scatter, flight.Bank == Ff7BattleBillboardBank.FireShell ? 10 : 9));
                    return null;
                }
                return flight with { Age = age + 1, Position = next };
            case Ff7BattlePrimaryFireballFragment fragment:
                byte brightness = ExpandEffectBrightness(Math.Min(8, 20 - age) << 4);
                pass.Emit(new Ff7BattlePrimaryFireballSpriteDraw(12, fragment.Position, fragment.Frame, fragment.Roll, brightness, fragment.Bank));
                return AdvanceBlastFragment(fragment, 20);
            default:
                throw new InvalidDataException("Unknown FFVII Fireball callback.");
        }
    }

    private static void AdvanceFireball(Ff7BattlePrimaryFireballController controller, PrimaryPass pass)
    {
        Ff7BattleBraverPoint origin = controller.Origin;
        Ff7BattleBraverPoint target = controller.Destination;
        Ff7BattleBillboardBank bank = controller.Bank;
        bool shell = bank == Ff7BattleBillboardBank.FireShell;
        bool gas = bank == Ff7BattleBillboardBank.Gas;
        if (controller.Age == 0 || shell && controller.Age is 4 or 8)
        {
            pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(bank, origin, shell ? 8 : 11));
            Ff7BattleBraverPoint step = new((short)((target.X - origin.X) / 8), (short)((target.Y - origin.Y) / 8), (short)((target.Z - origin.Z) / 8));
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(FireballTilt, Ff7BattleSearchScopeEffect.AimFromDirection(step));
            pass.Allocate(new Ff7BattlePrimaryFireballFlight(origin, step, Ff7BattleEffectMatrix.Scale(basis, 2048, gas ? 4608 : 3072, 2048), bank) { Owner = controller.Owner });
            if (shell)
            {
                pass.PositionedSounds.Add(new(355, controller.Source, 0));
            }
        }
        if (controller.Age == (shell ? 14 : 8))
        {
            Func<int> random = WaveRandom(pass);
            for (int i = 0; i < (gas ? 12 : 8); i++)
            {
                Ff7BattleBraverPoint point = new((short)(target.X + random() % 400 - 200), 0, (short)(target.Z + random() % 400 - 200));
                pass.Allocate(new Ff7BattlePrimaryFireballFragment(point, BlastVelocity(random), random() % 20, Bank: bank) { Owner = controller.Owner });
            }
            pass.PositionedSounds.Add(new((ushort)(shell ? 124 : 250), controller.Target, 0));
        }
        if (controller.Age is >= 12 and <= 18)
        {
            Func<int> random = WaveRandom(pass);
            for (int i = 0; i < (shell ? 2 : 1); i++)
            {
                Ff7BattleBraverPoint point = ScatterPoint(target, 600, random);
                Ff7BattleBraverPoint? velocity = null;
                if (shell)
                {
                    BattleRotationWords rotation = new((short)(random() % 1200 - 600), 0, (short)(random() % 1200 - 600));
                    velocity = Ff7BattleEffectMatrix.Transform(new(0, -160, 0), Ff7BattleEffectMatrix.RotateYxz(rotation));
                }
                pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(bank, point, shell ? 11 : 10) { Velocity = velocity });
            }
        }
        if (controller.Age == 15)
        {
            pass.Contact(controller.Target);
        }
    }
}
