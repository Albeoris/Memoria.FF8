using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryRecoveryController(Ff7BattlePrimaryFamily Family, int Target, Ff7BattleBraverPoint Origin, int Count) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRecoveryParticle(Ff7BattlePrimaryFamily Family, Ff7BattleBraverPoint Position, BattleRotationWords Rotation, int Scale, int Speed, int PitchDelta) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRecoveryDraw(Ff7BattlePrimaryFamily Family, Ff7BattleBraverPoint Position, int Scale, int Frame, byte Brightness) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleRecoveryMagic(Ff7BattlePrimaryState state, ushort targets, Ff7BattlePrimaryFamily family, int owner = 0)
    {
        ValidateTargets(targets);
        if (family is not (Ff7BattlePrimaryFamily.Esuna or Ff7BattlePrimaryFamily.Resist or Ff7BattlePrimaryFamily.Remedy))
        {
            throw new ArgumentOutOfRangeException(nameof(family));
        }
        int step = BitOperations.PopCount(targets) > 3 ? 10 : 0;
        return ScheduleGroup(state, new(family, targets, step) { Owner = owner });
    }

    private static void InitializeRecoveryTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII recovery magic requires the target's effect joint.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(target, 0) with { Y = 0 });
        int count = BitOperations.IsPow2(group.Targets) ? 6 : 3;
        pass.Allocate(new Ff7BattlePrimaryRecoveryController(group.Family, target, origin, count) { Owner = group.Owner });
        if (group.Step > 0 || group.Family == Ff7BattlePrimaryFamily.Remedy)
        {
            ushort sound = group.Family == Ff7BattlePrimaryFamily.Resist ? (ushort)128 : (ushort)139;
            pass.PositionedSounds.Add(new(sound, -1, 64, Point: origin));
        }
    }

    private static Ff7BattlePrimaryCallback? ExecuteRecoveryMagic(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryRecoveryController controller)
        {
            if (controller.Age >= 10)
            {
                pass.Contact(controller.Target);
                return null;
            }
            EmitRecoveryBurst(pass, controller.Family, controller.Origin, controller.Count, controller.Owner);
            return controller with { Age = controller.Age + 1 };
        }

        Ff7BattlePrimaryRecoveryParticle particle = (Ff7BattlePrimaryRecoveryParticle)callback;
        if (particle.Age >= 17)
        {
            return null;
        }
        bool remedy = particle.Family == Ff7BattlePrimaryFamily.Remedy;
        byte brightness = remedy || particle.Age <= 13 ? byte.MaxValue : (byte)((17 - particle.Age) * 64);
        pass.Emit(new Ff7BattlePrimaryRecoveryDraw(particle.Family, particle.Position, particle.Scale, particle.Age, brightness));
        if (remedy && particle.Age == 16)
        {
            return null;
        }

        BattleRotationWords rotation = particle.Rotation;
        (short x, short y, short z) = Ff7BattleEffectMatrix.RotateYxzRight(rotation);
        int speed = particle.Speed;
        Ff7BattleBraverPoint point = particle.Position;
        bool resist = particle.Family == Ff7BattlePrimaryFamily.Resist;
        int rollStep = particle.Family switch
        {
            Ff7BattlePrimaryFamily.WhiteWind => 512,
            Ff7BattlePrimaryFamily.Resist => 768,
            _ => 1024
        };
        int rollDelta = (-1024 - rotation.Z) * rollStep >> 12;
        return particle with
        {
            Age = particle.Age + 1,
            Position = new((short)(point.X + (x * speed / 4096 >> 4)), (short)(point.Y + (y * speed / 4096 >> 4)), (short)(point.Z + (z * speed / 4096 >> 4))),
            Rotation = new((short)(rotation.X + particle.PitchDelta), rotation.Y, (short)(rotation.Z + rollDelta)),
            Speed = speed - (resist ? speed * 768 >> 12 : speed >> 3)
        };
    }

    private static void EmitRecoveryBurst(PrimaryPass pass, Ff7BattlePrimaryFamily family, Ff7BattleBraverPoint origin, int count, int owner)
    {
        Func<int> random = pass.Context?.NextCrt ?? throw new InvalidOperationException("FFVII recovery particles require the presentation random stream.");
        int yaw = random() & 4095;
        for (int index = 0; index < count; index++)
        {
            int scale = family switch
            {
                Ff7BattlePrimaryFamily.Esuna => 2048 + random() % 2048,
                Ff7BattlePrimaryFamily.Resist => 256 + random() % 768,
                Ff7BattlePrimaryFamily.Remedy => 4096 + random() % 8192,
                Ff7BattlePrimaryFamily.WhiteWind => 1024 + random() % 3072,
                _ => throw new InvalidDataException("Invalid FFVII recovery particle family.")
            };
            int initialSpeed = (family == Ff7BattlePrimaryFamily.WhiteWind ? 200 + random() % 600 : 100 + random() % 400) << 4;
            int pitchDelta = random() % 100 - 50;
            pass.Allocate(new Ff7BattlePrimaryRecoveryParticle(family, origin, new(0, (short)yaw, 0), scale, initialSpeed, pitchDelta) { Owner = owner });
            yaw += 4096 / count;
        }
    }
}
