using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryNapalmController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryNapalmTrail(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryNapalmFlight(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, short Yaw) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryNapalmSprite(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Velocity = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryNapalmBlast(Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryNapalmMeshDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Alpha) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryNapalmSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, int Scale, byte Brightness, short Roll = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis NapalmMissileBasis = Ff7BattleEffectMatrix.RotateXyz(new(-1024, -1024, 0));

    public static Ff7BattlePrimaryState ScheduleNapalm(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        if (!BitOperations.IsPow2(targets))
        {
            throw new InvalidDataException("FFVII Napalm requires a single target for the shared blast fade.");
        }
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Napalm, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeNapalmTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Napalm requires the original launch and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 9));
        Ff7BattleBraverPoint destination = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryNapalmController(target, origin, destination) { Owner = group.Owner });
        pass.PositionedSounds.Add(new(130, group.Source, 64));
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
                pass.Allocate(new Ff7BattlePrimaryNapalmSprite(next) { Owner = trail.Owner });
                return age == 9 ? null : trail with { Age = age + 1, Position = next, Velocity = trail.Velocity with { Y = (short)(trail.Velocity.Y + 10) } };
            case Ff7BattlePrimaryNapalmSprite sprite:
                bool drifting = sprite.Velocity is not null;
                pass.Emit(new Ff7BattlePrimaryNapalmSpriteDraw(drifting ? 8 : 9, sprite.Position, age, drifting ? 6144 : 8192, 255));
                Ff7BattleBraverPoint position = sprite.Velocity is { } velocity ? Ff7BattleEffectMatrix.Add(sprite.Position, velocity) : sprite.Position;
                return age == 15 ? null : sprite with { Age = age + 1, Position = position };
            case Ff7BattlePrimaryNapalmFlight flight:
                return AdvanceNapalmFlight(flight, pass);
            case Ff7BattlePrimaryNapalmBlast blast:
                int scale = 4096 + age * 400;
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(new(0, (short)(age * 32), 0)), scale, scale, scale);
                int strength = 8 - Math.Max(0, age - 23);
                byte alpha = ExpandEffectBrightness(strength << 4);
                pass.Emit(new Ff7BattlePrimaryNapalmMeshDraw(2, blast.Position, basis, alpha));
                pass.Emit(new Ff7BattlePrimaryNapalmMeshDraw(3, blast.Position, basis, alpha));
                pass.Emit(new Ff7BattlePrimaryNapalmMeshDraw(4, blast.Position, basis, Ff7BattleStageFade.Alpha((short)(4096 - (strength << 9)))));
                EmitBlastSparks(pass, blast.Position, age, napalm: true);
                return age == 29 ? null : blast with { Age = age + 1 };
            default:
                throw new InvalidDataException("FFVII Napalm has an unknown callback.");
        }
    }

    private static Ff7BattlePrimaryNapalmController? AdvanceNapalmController(Ff7BattlePrimaryNapalmController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        Func<int> random = pass.Context!.NextCrt;
        if (age < 10)
        {
            for (int i = 0; i < 4; i++)
            {
                int angle = random() & 4095;
                short x = (short)(WaveCosine(angle) * 80 >> 12);
                short z = (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 80 >> 12);
                Ff7BattleBraverPoint velocity = new(x, (short)(-random() % 80), z);
                pass.Allocate(new Ff7BattlePrimaryNapalmSprite(controller.Origin, velocity) { Owner = controller.Owner });
            }
        }
        if (age is 5 or 10)
        {
            int dx = controller.Destination.X - controller.Origin.X;
            int dy = controller.Destination.Y - controller.Origin.Y;
            int dz = controller.Destination.Z - controller.Origin.Z;
            short yaw = (short)(int)((double)(float)Math.Atan2(dx, dz) * (180 / Math.PI) * 11.377778f);
            if (age == 5)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    int angle = yaw + side * 300;
                    short x = (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 150 >> 12);
                    short z = (short)(WaveCosine(angle) * 150 >> 12);
                    Ff7BattleBraverPoint velocity = new(x, (short)(-random() % 50 - 50), z);
                    pass.Allocate(new Ff7BattlePrimaryNapalmTrail(controller.Origin, velocity) { Owner = controller.Owner });
                }
            }
            else
            {
                Ff7BattleBraverPoint velocity = new((short)(dx / 10), (short)(dy / 10), (short)(dz / 10));
                pass.Allocate(new Ff7BattlePrimaryNapalmFlight(controller.Origin, velocity, yaw) { Owner = controller.Owner });
            }
        }
        if (age == 20)
        {
            Ff7BattleBraverPoint center = controller.Destination with { Y = 0 };
            pass.Allocate(new Ff7BattlePrimaryNapalmBlast(center) { Owner = controller.Owner });
            LaunchBlastFragments(pass, center, controller.Target, controller.Owner, napalm: true);
        }
        if (age == 40)
        {
            pass.Contact(controller.Target);
        }
        return age == 54 ? null : controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryNapalmFlight? AdvanceNapalmFlight(Ff7BattlePrimaryNapalmFlight flight, PrimaryPass pass)
    {
        int age = flight.Age;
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
