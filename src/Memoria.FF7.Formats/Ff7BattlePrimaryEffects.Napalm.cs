using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryNapalmController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination, bool HellBomber = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryNapalmTrail(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, bool HellBomber = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryNapalmFlight(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, short Yaw, bool HellBomber = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryNapalmSprite(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Velocity = null, bool HellBomber = false, bool Exhaust = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryNapalmBlast(Ff7BattleBraverPoint Position, bool HellBomber = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryNapalmMeshDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Alpha, bool HellBomber = false) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryNapalmSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, int Scale, byte Brightness, short Roll = 0, bool HellBomber = false) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis NapalmMissileBasis = Ff7BattleEffectMatrix.RotateXyz(new(-1024, -1024, 0));

    public static Ff7BattlePrimaryState ScheduleNapalm(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0, bool hellBomber = false)
    {
        ValidateTargets(targets);
        if (!BitOperations.IsPow2(targets))
        {
            throw new InvalidDataException("FFVII Napalm requires a single target for the shared blast fade.");
        }
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Napalm, targets, 4, Source: source, Variant: (byte)(hellBomber ? 1 : 0)) { Owner = owner });
    }

    private static void InitializeNapalmTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Napalm requires the original launch and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 9));
        Ff7BattleBraverPoint destination = Ff7BattleBraverPoint.At(joint(target, 0));
        bool hellBomber = group.Variant != 0;
        pass.Allocate(new Ff7BattlePrimaryNapalmController(target, origin, destination, hellBomber) { Owner = group.Owner });
        if (!hellBomber)
        {
            pass.PositionedSounds.Add(new(130, group.Source, 64));
        }
    }

    private static Ff7BattlePrimaryCallback? ExecuteNapalm(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryNapalmController controller:
                return AdvanceNapalmController(controller, pass);
            case Ff7BattlePrimaryNapalmTrail trail:
                Ff7BattleBraverPoint next = Ff7BattleEffectMatrix.Add(trail.Position, trail.Velocity);
                pass.Allocate(new Ff7BattlePrimaryNapalmSprite(next, HellBomber: trail.HellBomber) { Owner = trail.Owner });
                short dy = (short)(trail.Velocity.Y + (trail.HellBomber ? 40 : 10));
                return age == 9 ? null : trail with { Age = age + 1, Position = next, Velocity = trail.Velocity with { Y = dy } };
            case Ff7BattlePrimaryNapalmSprite sprite:
                if (sprite.Exhaust)
                {
                    pass.Emit(new Ff7BattlePrimaryNapalmSpriteDraw(10, sprite.Position, age, 12288, 255, HellBomber: true));
                    return age == 5 ? null : sprite with { Age = age + 1 };
                }
                bool drifting = sprite.Velocity is not null;
                int resource = (sprite.HellBomber ? 7 : 8) + (drifting ? 0 : 1);
                pass.Emit(new Ff7BattlePrimaryNapalmSpriteDraw(resource, sprite.Position, age, drifting ? 6144 : 8192, 255, HellBomber: sprite.HellBomber));
                Ff7BattleBraverPoint position = sprite.Velocity is { } velocity ? Ff7BattleEffectMatrix.Add(sprite.Position, velocity) : sprite.Position;
                return age == 15 ? null : sprite with { Age = age + 1, Position = position };
            case Ff7BattlePrimaryNapalmFlight flight:
                return AdvanceNapalmFlight(flight, pass);
            case Ff7BattlePrimaryNapalmBlast blast:
                int scale = 4096 + age * 400;
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(new(0, (short)(age * 32), 0)), scale, scale, scale);
                int strength = 8 - Math.Max(0, age - 23);
                byte alpha = ExpandEffectBrightness(strength << 4);
                pass.Emit(new Ff7BattlePrimaryNapalmMeshDraw(2, blast.Position, basis, alpha, blast.HellBomber));
                pass.Emit(new Ff7BattlePrimaryNapalmMeshDraw(3, blast.Position, basis, alpha, blast.HellBomber));
                pass.Emit(new Ff7BattlePrimaryNapalmMeshDraw(4, blast.Position, basis, Ff7BattleStageFade.Alpha((short)(4096 - (strength << 9))), blast.HellBomber));
                EmitBlastSparks(pass, blast.Position, age, napalm: true, hellBomber: blast.HellBomber);
                return age == 29 ? null : blast with { Age = age + 1 };
            default:
                throw new InvalidDataException("FFVII Napalm has an unknown callback.");
        }
    }

    private static Ff7BattlePrimaryNapalmController? AdvanceNapalmController(Ff7BattlePrimaryNapalmController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        bool hellBomber = controller.HellBomber;
        Func<int> random = pass.Context!.NextCrt;
        if (age < 10)
        {
            for (int i = 0; i < 4; i++)
            {
                int angle = random() & 4095;
                short x = (short)(WaveCosine(angle) * 80 >> 12);
                short z = (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 80 >> 12);
                Ff7BattleBraverPoint velocity = new(x, (short)(-random() % 80), z);
                pass.Allocate(new Ff7BattlePrimaryNapalmSprite(controller.Origin, velocity, hellBomber) { Owner = controller.Owner });
            }
        }
        if (age is 5 or 10)
        {
            int dx = controller.Destination.X - controller.Origin.X;
            int dz = controller.Destination.Z - controller.Origin.Z;
            short yaw = (short)(int)((double)(float)Math.Atan2(dx, dz) * (180 / Math.PI) * 11.377778f);
            if (age == 5)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    int angle = yaw + side * 300;
                    short x = (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 150 >> 12);
                    short z = (short)(WaveCosine(angle) * 150 >> 12);
                    int speed = hellBomber ? 200 : 50;
                    Ff7BattleBraverPoint velocity = new(x, (short)(-random() % speed - speed), z);
                    pass.Allocate(new Ff7BattlePrimaryNapalmTrail(controller.Origin, velocity, hellBomber) { Owner = controller.Owner });
                }
            }
            else
            {
                Ff7BattleBraverPoint velocity = hellBomber
                    ? new((short)(dx / 20), -300, (short)(dz / 20))
                    : Ff7BattleEffectMatrix.ProjectileStep(controller.Origin, controller.Destination, 10);
                pass.Allocate(new Ff7BattlePrimaryNapalmFlight(controller.Origin, velocity, yaw, hellBomber) { Owner = controller.Owner });
            }
        }
        if (age == (hellBomber ? 30 : 20))
        {
            Ff7BattleBraverPoint center = controller.Destination with { Y = 0 };
            pass.Allocate(new Ff7BattlePrimaryNapalmBlast(center, hellBomber) { Owner = controller.Owner });
            LaunchBlastFragments(pass, center, controller.Target, controller.Owner, napalm: true, hellBomber: hellBomber);
            if (hellBomber)
            {
                pass.FadeTo(4096, 10);
                pass.StageRed = 32;
                pass.StageGreen = 0;
                pass.StageBlue = 0;
            }
        }
        if (age == (hellBomber ? 50 : 40))
        {
            pass.Contact(controller.Target);
        }
        if (hellBomber && age == 59)
        {
            pass.FadeTo(0, 10);
        }
        return age == (hellBomber ? 59 : 54) ? null : controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryNapalmFlight? AdvanceNapalmFlight(Ff7BattlePrimaryNapalmFlight flight, PrimaryPass pass)
    {
        int age = flight.Age;
        if (flight.HellBomber)
        {
            Ff7BattleSearchScopeBasis aim = Ff7BattleEffectMatrix.Compose(WaveTurn, Ff7BattleSearchScopeEffect.AimFromDirection(flight.Velocity));
            pass.Emit(new Ff7BattlePrimaryNapalmMeshDraw(0, flight.Position, aim, 255, HellBomber: true));
            pass.Emit(new Ff7BattlePrimaryNapalmSpriteDraw(6, flight.Position, age % 3, 8192, 255, HellBomber: true));
            pass.Allocate(new Ff7BattlePrimaryNapalmSprite(flight.Position, HellBomber: true, Exhaust: true) { Owner = flight.Owner });
            Ff7BattleBraverPoint next = Ff7BattleEffectMatrix.Add(flight.Position, flight.Velocity);
            return age == 19 ? null : flight with { Age = age + 1, Position = next, Velocity = flight.Velocity with { Y = (short)(flight.Velocity.Y + 30) } };
        }
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(NapalmMissileBasis, Ff7BattleEffectMatrix.RotateXyz(new(0, flight.Yaw, 0)));
        pass.Emit(new Ff7BattlePrimaryNapalmMeshDraw(0, flight.Position, basis, 255));
        pass.Emit(new Ff7BattlePrimaryNapalmSpriteDraw(7, flight.Position, age % 3, 8192, 255));
        int distance = (age % 2 + 1) * 80;
        short dx = (short)(-Ff7BattleSearchScopeEffect.Sine(flight.Yaw) * distance >> 12);
        short dz = (short)(-WaveCosine(flight.Yaw) * distance >> 12);
        Ff7BattleBraverPoint position = flight.Position;
        for (int index = 0; index < 12; index++)
        {
            pass.Emit(new Ff7BattlePrimaryNapalmSpriteDraw(11, position, index >> 1, 8192, 255));
            position = position with { X = (short)(position.X + dx), Z = (short)(position.Z + dz) };
        }
        return age == 9 ? null : flight with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(flight.Position, flight.Velocity) };
    }
}
