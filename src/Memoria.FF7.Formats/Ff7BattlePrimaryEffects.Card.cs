using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryCardOutcome(byte Selector, ushort Targets, int Source, int Target, Ff7BattleBraverPoint Position, short Yaw, ushort HitMask = 0) : Ff7BattlePrimaryCallback;

public enum Ff7BattleCardPhase
{
    Launch,
    Reveal,
    Flight
}

public sealed record Ff7BattlePrimaryCardInitializer(byte Selector, int Source, ushort Targets, ushort HitMask) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCardController(byte Selector, int Source, int Target, Ff7BattleBraverPoint Origin, short Yaw) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCardLaunch(byte Selector, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Heading, int Height, int Speed = -300) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCardReveal(byte Selector, int Height = -266, int Speed = 33, short Yaw = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCardFlight(byte Selector, int Target, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, short StepX, short StepZ) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCardModelDraw(byte Selector, Ff7BattleCardPhase Phase, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight = 255) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis CardFaceDown = Ff7BattleEffectMatrix.RotateXyz(new(0, 0, 2048));
    private static readonly Ff7BattleSearchScopeBasis CardFacingCamera = Ff7BattleEffectMatrix.RotateXyz(new(1024, 0, 0));

    public static Ff7BattlePrimaryState ScheduleCard(Ff7BattlePrimaryState state, int source, ushort targets, byte selector, ushort hitMask = 0, int owner = 0)
    {
        ValidateTargets(targets);
        if (selector is < 0x2E or > 0x37)
        {
            throw new ArgumentOutOfRangeException(nameof(selector));
        }
        return ScheduleWithRelease(state, new Ff7BattlePrimaryCardInitializer(selector, source, targets, hitMask) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteCard(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryCardInitializer start:
                Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII card effects require actor joints.");
                int target = BitOperations.TrailingZeroCount(start.Targets);
                Ff7BattleBraverPoint position = Ff7BattleBraverPoint.At(joint(target, 0));
                Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(start.Source, 10));
                origin = origin with { Y = (short)(origin.Y - 224) };
                short yaw = context.ActorRotation(start.Source).Y;
                pass.Allocate(new Ff7BattlePrimaryCardController(start.Selector, start.Source, target, origin, yaw) { Owner = start.Owner });
                pass.Allocate(new Ff7BattlePrimaryCardOutcome(start.Selector, start.Targets, start.Source, target, position, yaw, start.HitMask) { Owner = start.Owner });
                return null;
            case Ff7BattlePrimaryCardController controller:
                return AdvanceCardController(controller, pass, context);
            case Ff7BattlePrimaryCardLaunch launch:
                return AdvanceCardLaunch(launch, pass);
            case Ff7BattlePrimaryCardReveal reveal:
                return AdvanceCardReveal(reveal, pass);
            case Ff7BattlePrimaryCardFlight flight:
                return AdvanceCardFlight(flight, pass, context);
            case Ff7BattlePrimaryCardOutcome outcome:
                return AdvanceCardOutcome(outcome, pass, context);
            default:
                throw new ArgumentOutOfRangeException(nameof(callback));
        }
    }

    private static Ff7BattlePrimaryCardController? AdvanceCardController(Ff7BattlePrimaryCardController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        switch (controller.Age)
        {
            case 2:
                pass.PositionedSounds.Add(new(469, -1, 64, Point: controller.Origin));
                int height = Math.Abs((short)context.ActorRoot!(controller.Source).Y - controller.Origin.Y);
                Ff7BattleSearchScopeBasis heading = Ff7BattleEffectMatrix.RotateXyz(new(0, controller.Yaw, 0));
                pass.Allocate(new Ff7BattlePrimaryCardLaunch(controller.Selector, controller.Origin, heading, height) { Owner = controller.Owner });
                break;
            case 24:
                pass.PositionedSounds.Add(new(470, -1, 64));
                pass.Allocate(new Ff7BattlePrimaryCardReveal(controller.Selector) { Owner = controller.Owner });
                break;
            case 72:
                Ff7BattleBraverPoint target = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Target, 0));
                Ff7BattleBraverPoint camera = Ff7BattleBraverPoint.At(context.ScriptCamera!().Position);
                short angle = Ff7BattleEffectMatrix.HeadingXZ(target.Position - camera.Position, out int squared);
                int stride = (int)Math.Sqrt(squared) / 12;
                short stepX = (short)(-Ff7BattleSearchScopeEffect.Sine(angle) * stride >> 12);
                short stepZ = (short)(-WaveCosine(angle) * stride >> 12);
                Ff7BattleSearchScopeBasis orientation = Ff7BattleEffectMatrix.RotateXyz(new(0, angle, 2048));
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(orientation, 9830, 9830, 9830);
                pass.PositionedSounds.Add(new(471, -1, 64, Point: target));
                pass.Allocate(new Ff7BattlePrimaryCardFlight(controller.Selector, controller.Target, camera with { Y = target.Y }, basis, stepX, stepZ) { Owner = controller.Owner });
                break;
            case 90:
                return null;
        }
        return controller with { Age = controller.Age + 1 };
    }

    private static Ff7BattlePrimaryCardLaunch? AdvanceCardLaunch(Ff7BattlePrimaryCardLaunch launch, PrimaryPass pass)
    {
        int age = launch.Age;
        int angle = -Math.Min(age, 8) * 128;
        short c = (short)WaveCosine(angle);
        short s = (short)Ff7BattleSearchScopeEffect.Sine(angle);
        Ff7BattleSearchScopeBasis tilt = new(new(4096, 0, 0), new(0, c, s), new(0, (short)-s, c));
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(tilt, launch.Heading);
        Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(0, (short)launch.Height, 0), basis);
        Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(launch.Position.Position + offset.Position);
        Ff7BattleSearchScopeBasis face = Ff7BattleEffectMatrix.Compose(CardFaceDown, basis);
        pass.Emit(new Ff7BattlePrimaryCardModelDraw(launch.Selector, Ff7BattleCardPhase.Launch, point, Ff7BattleEffectMatrix.Scale(face, 8192, 8192, 8192)));
        if (age == 18)
        {
            return null;
        }
        if (age < 8)
        {
            return launch with { Age = age + 1 };
        }
        return launch with { Age = age + 1, Position = launch.Position with { Y = (short)(launch.Position.Y + launch.Speed) }, Speed = launch.Speed + launch.Speed / 6 };
    }

    private static Ff7BattlePrimaryCardReveal? AdvanceCardReveal(Ff7BattlePrimaryCardReveal reveal, PrimaryPass pass)
    {
        int age = reveal.Age;
        Ff7BattleSearchScopeBasis turn = Ff7BattleEffectMatrix.RotateXyz(new(0, reveal.Yaw, 0));
        Ff7BattleSearchScopeBasis face = Ff7BattleEffectMatrix.Compose(turn, CardFacingCamera);
        pass.Emit(new Ff7BattlePrimaryCardModelDraw(reveal.Selector, Ff7BattleCardPhase.Reveal, new(0, (short)(reveal.Height - 40), 896), face));
        if (age == 48)
        {
            return null;
        }
        if (age < 8)
        {
            return reveal with { Age = age + 1, Height = reveal.Height + reveal.Speed, Speed = Math.Max(1, reveal.Speed - (reveal.Speed >> 5)) };
        }
        if (age < 40)
        {
            int hover = Ff7BattleSearchScopeEffect.Sine((age - 8) << 7) * 24 >> 12;
            short yaw = age is >= 22 and < 34 ? (short)(reveal.Yaw - 170) : reveal.Yaw;
            return reveal with { Age = age + 1, Height = hover, Yaw = yaw };
        }
        return reveal with { Age = age + 1, Height = reveal.Height + reveal.Speed, Speed = reveal.Speed + (reveal.Speed >> 2) };
    }

    private static Ff7BattlePrimaryCardFlight? AdvanceCardFlight(Ff7BattlePrimaryCardFlight flight, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = flight.Age;
        byte weight = ExpandEffectBrightness(128 - Math.Max(0, age - 12) * 16);
        pass.Emit(new Ff7BattlePrimaryCardModelDraw(flight.Selector, Ff7BattleCardPhase.Flight, flight.Position, flight.Basis, weight));
        if (age == 10)
        {
            pass.PositionedSounds.Add(new(472, -1, 64, Point: flight.Position));
            byte pan = context.PointPan!(flight.Position.Position);
            pass.Hitmarks.Add(new(flight.Target, pan > 64 ? 0x118 : 0x18));
        }
        if (age == 20)
        {
            return null;
        }
        Ff7BattleBraverPoint next = new((short)(flight.Position.X + flight.StepX), flight.Position.Y, (short)(flight.Position.Z + flight.StepZ));
        return flight with { Age = age + 1, Position = next, StepX = (short)(flight.StepX + (flight.StepX >> 4)), StepZ = (short)(flight.StepZ + (flight.StepZ >> 4)) };
    }

    private static Ff7BattlePrimaryCardOutcome? AdvanceCardOutcome(Ff7BattlePrimaryCardOutcome outcome, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        if (outcome.Selector is 0x34 or 0x35)
        {
            return AdvanceTarotStar(outcome, pass, context);
        }
        int age = outcome.Age;
        if (age == 90)
        {
            if (outcome.Selector is 0x36 or 0x37)
            {
                StartTarotTime(outcome, pass, context);
                return null;
            }
            if (outcome.Selector is 0x30 or 0x31)
            {
                StartCardSuit(outcome, pass, context);
                return null;
            }
            if (outcome.Selector == 0x32)
            {
                pass.Allocate(new Ff7BattlePrimaryDeathSentenceInitializer(outcome.Target, 0) { Owner = outcome.Owner });
                return null;
            }
            if (outcome.Selector is 0x2F or 0x33)
            {
                bool heart = outcome.Selector == 0x2F;
                Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(context.TargetMaskCenter!(outcome.Targets));
                pass.PositionedSounds.Add(new((ushort)(heart ? 6 : 8), -1, 64, Point: center));
                pass.Allocate(new Ff7BattlePrimaryCureController(outcome.Target, heart ? Ff7BattleCureKind.Cure : Ff7BattleCureKind.XPotion) { Owner = outcome.Owner });
                return null;
            }
            pass.Hitmarks.Add(new(outcome.Target, outcome.Yaw is >= 1024 and < 3072 ? 0x115 : 0x15));
            pass.PositionedSounds.Add(new(227, -1, 64, Point: outcome.Position));
        }
        if (age == 91)
        {
            pass.Contact(outcome.Target);
        }
        return age == 96 ? null : outcome with { Age = age + 1 };
    }
}
