using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleFlarePart
{
    Incoming,
    Sparks,
    Outgoing,
    Ring,
    Core,
    Ground,
    Blast
}

public sealed record Ff7BattleFlareTables(ImmutableArray<Ff7BattleBraverPoint> Offsets, ImmutableArray<short> Frames)
{
    public static Ff7BattleBraverPoint Offset(short x, short y)
    {
        return Ff7BattleEffectMatrix.Transform(new(5200, 0, 0), Ff7BattleEffectMatrix.RotateXyz(new(x, y, 0)));
    }
}

public sealed record Ff7BattlePrimaryFlareController(int Target, Ff7BattleBraverPoint? Position = null, int Radius = 0, bool Explosion = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFlareParticle(Ff7BattleFlarePart Part, Ff7BattleBraverPoint Position, int Index = 0, int Radius = 0, int Scale = 0, int Growth = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFlareDraw(Ff7BattleFlarePart Part, Ff7BattleBraverPoint Position, int Index, int Frame, int Scale, int Radius, byte Weight, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw
{
    public Vector3 ParticlePosition(Ff7BattleFlareTables tables)
    {
        Ff7BattleBraverPoint offset = tables.Offsets[Index];
        short Component(short center, short delta)
        {
            short outer = (short)(center + delta);
            return Part == Ff7BattleFlarePart.Incoming
                ? (short)(outer + Frame * ((center - outer) / 8))
                : (short)(center + Frame * ((outer - center) / 21));
        }
        return new(Component(Position.X, offset.X), Component(Position.Y, offset.Y), Component(Position.Z, offset.Z));
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleFlare(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryFlareController(BitOperations.TrailingZeroCount(targets)) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteFlare(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryFlareParticle particle)
        {
            return AdvanceFlareParticle(particle, pass);
        }

        Ff7BattlePrimaryFlareController controller = (Ff7BattlePrimaryFlareController)callback;
        Ff7BattlePrimaryContext context = pass.Context!;
        int age = controller.Age;
        int target = controller.Target;
        if (controller.Position is null)
        {
            Vector3 joint = context.JointPoint?.Invoke(target, 0) ?? throw new InvalidOperationException("FFVII Flare requires the target joint.");
            int radius = Math.Min(1900, (int)(short)(context.UnscaledRadius(target) + 512));
            Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(joint with { Y = -radius });
            pass.Allocate(controller with { Position = center, Radius = radius });
            pass.Allocate(controller with { Position = center, Radius = radius, Explosion = true });
            return null;
        }
        if (controller.Explosion)
        {
            if (age < 44)
            {
                return controller with { Age = age + 1 };
            }
            StartFlareExplosion(controller.Position, controller.Radius, controller.Owner, pass);
            return null;
        }

        Ff7BattleBraverPoint point = controller.Position;
        if (age < 18)
        {
            pass.Allocate(new Ff7BattlePrimaryFlareParticle(Ff7BattleFlarePart.Incoming, point, age, controller.Radius >> 2) { Owner = controller.Owner });
        }
        if (age is >= 25 and < 37)
        {
            short Jitter(short value) => (short)(value + context.NextCrt() % 2600 - 1300);
            for (int i = 0; i < 2; i++)
            {
                Ff7BattleBraverPoint spark = new(Jitter(point.X), Jitter(point.Y), Jitter(point.Z));
                pass.Allocate(new Ff7BattlePrimaryFlareParticle(Ff7BattleFlarePart.Sparks, spark) { Owner = controller.Owner });
            }
        }
        if (age is >= 46 and < 57)
        {
            for (int i = 0; i < 4; i++)
            {
                int index = (age - 46) * 4 + i;
                int scale = context.NextCrt() % 7168 + 1024;
                pass.Allocate(new Ff7BattlePrimaryFlareParticle(Ff7BattleFlarePart.Outgoing, point, index, Scale: scale) { Owner = controller.Owner });
            }
        }
        if (age is 24 or 45)
        {
            pass.PositionedSounds.Add(new((ushort)(age == 24 ? 373 : 374), -1, 64, Point: point));
        }
        if (age < 10)
        {
            pass.StageRed = 32;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
        }
        pass.StageTransparency = (short)(age < 10 ? age * 358 : 3584 - Math.Max(0, age - 64) * 597);
        if (age == 58)
        {
            pass.Contact(target);
        }
        if (age == 70)
        {
            pass.StageTransparency = 0;
            pass.StageRed = 0;
            return null;
        }
        return controller with { Age = age + 1 };
    }

    private static void StartFlareExplosion(Ff7BattleBraverPoint point, int radius, int owner, PrimaryPass pass)
    {
        int diameter = 2 * radius;
        Ff7BattleBraverPoint ground = new(point.X, 0, point.Z);
        pass.Allocate(new Ff7BattlePrimaryFlareParticle(Ff7BattleFlarePart.Ground, ground, Growth: diameter * 4096 / 288 / 24) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryFlareParticle(Ff7BattleFlarePart.Ring, ground, Growth: diameter * 4096 / 1075 / 16) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryFlareParticle(Ff7BattleFlarePart.Ring, ground, 1, Growth: diameter * 4096 / 1475 / 16) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryFlareParticle(Ff7BattleFlarePart.Core, point, Growth: diameter * 4096 / 750 / 24) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryFlareParticle(Ff7BattleFlarePart.Core, point, 1, Growth: diameter * 4096 / 800 / 24) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryFlareParticle(Ff7BattleFlarePart.Blast, point, Radius: diameter >> 3, Growth: diameter * 4096 / 384 / 24) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? AdvanceFlareParticle(Ff7BattlePrimaryFlareParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        int scale = particle.Scale;
        int last;
        int shade = 128;
        Ff7BattleSearchScopeBasis? basis = null;
        switch (particle.Part)
        {
            case Ff7BattleFlarePart.Incoming:
                scale = 8192 - age * 512;
                last = 7;
                // Both directions use one color register. Only the outgoing callback writes it.
                shade = pass.FlareDimmed ? 2 : 128;
                break;
            case Ff7BattleFlarePart.Sparks:
                scale = 6144;
                last = 11;
                break;
            case Ff7BattleFlarePart.Outgoing:
                last = 14;
                shade = 128 - Math.Max(0, age - 8) * 21;
                pass.FlareDimmed = age == last;
                break;
            case Ff7BattleFlarePart.Core:
            case Ff7BattleFlarePart.Ring:
            case Ff7BattleFlarePart.Ground:
            case Ff7BattleFlarePart.Blast:
                last = particle.Part == Ff7BattleFlarePart.Ring && particle.Index == 1 ? 26 : 24;
                shade = Math.Min(128, (last - age) * 16);
                if (particle.Part is Ff7BattleFlarePart.Core or Ff7BattleFlarePart.Ring)
                {
                    int yaw = age * (particle.Index == 0 ? -128 : -64);
                    if (particle.Part == Ff7BattleFlarePart.Core && particle.Index == 1)
                    {
                        yaw += 512;
                    }
                    basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(new(0, (short)yaw, 0)), scale, scale, scale);
                }
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Flare particle.");
        }
        pass.Emit(new Ff7BattlePrimaryFlareDraw(particle.Part, particle.Position, particle.Index, age, scale, particle.Radius, ExpandEffectBrightness(shade), basis));
        if (age == last)
        {
            return null;
        }
        short next = (short)(scale + particle.Growth);
        return particle with { Age = age + 1, Scale = next < 0 ? 28672 : next };
    }
}
