using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleShieldThrowGlobals(bool DualShield, short ShieldSpent, short RocketSpent);
public sealed record Ff7BattlePrimaryShieldThrowController(int Source, int Target, Ff7BattleBraverPoint End, byte Selector) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShieldThrowFlight(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Step, Ff7BattleSearchScopeBasis Basis, bool Rocket, int Side) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShieldThrowTrail(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, bool Rocket, int Side) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShieldThrowFlash(bool Rocket) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShieldThrowDraw(bool Rocket, int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis RocketPunchTurn = Ff7BattleEffectMatrix.RotateYxz(new(0, 2048, 0));

    public static Ff7BattlePrimaryState ScheduleShieldThrow(Ff7BattlePrimaryState state, int source, ushort targets, byte selector, int owner = 0)
    {
        ValidateTargets(targets);
        Ff7BattleShieldThrowGlobals levels = state.ShieldThrow;
        // The single shield entry preserves the preceding cast's second arm and flash counter.
        levels = selector switch
        {
            0x7F => levels,
            0x80 => levels with { DualShield = true },
            0x81 or 0x82 => levels with { RocketSpent = 0 },
            _ => throw new ArgumentOutOfRangeException(nameof(selector))
        };
        return ScheduleGroup(state with { ShieldThrow = levels }, new(Ff7BattlePrimaryFamily.ShieldThrow, targets, 4, Source: source, Variant: selector) { Owner = owner });
    }

    private static void InitializeShieldThrowTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Vector3 position = context.JointPoint?.Invoke(target, 0) ?? throw new InvalidOperationException("FFVII Shield Throw requires the selected actor joints.");
        pass.Allocate(new Ff7BattlePrimaryShieldThrowController(group.Source, target, Ff7BattleBraverPoint.At(position), group.Variant) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteShieldThrow(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryShieldThrowController controller:
                bool rocket = controller.Selector >= 0x81;
                if (age == 0)
                {
                    LaunchShieldThrow(controller, pass, context, rocket, 0);
                    if (rocket ? controller.Selector == 0x82 : pass.ShieldThrow.DualShield)
                    {
                        LaunchShieldThrow(controller, pass, context, rocket, 1);
                    }
                }
                if (age == 6)
                {
                    pass.Allocate(new Ff7BattlePrimaryShieldThrowFlash(rocket) { Owner = controller.Owner });
                    pass.Hitmarks.Add(new(controller.Target, rocket ? 0x3A : 0x46));
                    pass.Contact(controller.Target);
                    pass.PositionedSounds.Add(new(20, controller.Target, 0));
                }
                return age == 29 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryShieldThrowFlight flight:
                Ff7BattleBraverPoint position = Ff7BattleEffectMatrix.Add(flight.Position, flight.Step);
                pass.Allocate(new Ff7BattlePrimaryShieldThrowTrail(position, flight.Basis, flight.Rocket, flight.Side) { Owner = flight.Owner });
                return age == 5 ? null : flight with { Age = age + 1, Position = position };
            case Ff7BattlePrimaryShieldThrowTrail trail:
                int model = trail.Side + (age == 0 ? 2 : 0);
                pass.Emit(new Ff7BattlePrimaryShieldThrowDraw(trail.Rocket, model, trail.Position, trail.Basis, Ff7BattleStageFade.Alpha((short)(age * 768))));
                return age == 3 ? null : trail with { Age = age + 1 };
            case Ff7BattlePrimaryShieldThrowFlash flash:
                Ff7BattleShieldThrowGlobals levels = pass.ShieldThrow;
                int spent = flash.Rocket ? levels.RocketSpent : levels.ShieldSpent;
                byte shade = unchecked((byte)((8 - spent) << 4));
                pass.Emit(flash.Rocket ? new Ff7BattlePrimaryGeyserFlashDraw(shade, 0, 0) : new Ff7BattlePrimaryGeyserFlashDraw(0, shade, shade));
                pass.CameraFocusYDelta += (short)((4 - age) * ((age & 1) == 0 ? 20 : -20));
                pass.ShieldThrow = flash.Rocket ? levels with { RocketSpent = (short)(spent + 2) } : levels with { ShieldSpent = (short)(spent + 2) };
                return age == 3 ? null : flash with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Shield Throw callback.");
        }
    }

    private static void LaunchShieldThrow(Ff7BattlePrimaryShieldThrowController controller, PrimaryPass pass, Ff7BattlePrimaryContext context, bool rocket, int side)
    {
        Ff7BattleBraverPoint start = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Source, 6 + side));
        Ff7BattleBraverPoint end = controller.End;
        Ff7BattleBraverPoint step = new((short)((end.X - start.X) / 6), (short)((end.Y - start.Y) / 6), (short)((end.Z - start.Z) / 6));
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(rocket ? RocketPunchTurn : UltimaBeamTilt, Ff7BattleSearchScopeEffect.AimFromDirection(step));
        pass.Allocate(new Ff7BattlePrimaryShieldThrowFlight(start, step, basis, rocket, side) { Owner = controller.Owner });
        Ff7BattleHitmarkDefinition definition = context.Hitmarks?[0x27] ?? throw new InvalidOperationException("FFVII Shield Throw requires the original hitmark table.");
        pass.SecondaryCallbacks.Add(new Ff7BattleHitmarkOwnerCallback(-1, definition, start, 0, false));
    }
}
