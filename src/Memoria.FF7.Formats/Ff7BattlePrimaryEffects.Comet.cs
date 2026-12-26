using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleCometSpin(byte Single, byte Multiple, byte Meteorain = 0);
public readonly record struct Ff7BattleCometPoint(short X, short Y, short Z)
{
    public Ff7BattleCometPoint Offset(Ff7BattleCometPoint step, int count = 1) => new((short)(X + step.X * count), (short)(Y + step.Y * count), (short)(Z + step.Z * count));
}

public sealed record Ff7BattlePrimaryCometFlash : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCometShower(int Source, Ff7BattleCometPoint Center) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCometController(int Source, int Target, Ff7BattleCometPoint Center) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCometFlight(bool Multiple, Ff7BattleCometPoint Position, Ff7BattleCometPoint Step, Ff7BattleSearchScopeBasis Basis) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCometSpark(int Start, Ff7BattleCometPoint Position, Ff7BattleCometPoint Step) : Ff7BattlePrimaryCallback
{
    public int Duration { get; init; } = 8;
}
public sealed record Ff7BattlePrimaryCometImpact(int Start, bool Multiple, Ff7BattleCometPoint Center) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCometStone(bool Multiple, int Model, int Scale, Ff7BattleCometPoint Position, Ff7BattleCometPoint Velocity, BattleRotationWords Rotation, BattleRotationWords Spin, int Bounces = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCometExplosion(int Start, bool Multiple, Ff7BattleCometPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCometMeshDraw(bool Multiple, int Resource, Ff7BattleCometPoint Position, int Scale, byte Weight, BattleRotationWords Rotation = default, Ff7BattleSearchScopeBasis? Basis = null, bool White = false) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryCometSparkDraw(Ff7BattleCometPoint Position, byte Green) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryCometExplosionDraw(bool Multiple, Ff7BattleCometPoint Position, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleComet(Ff7BattlePrimaryState state, int source, ushort targets)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { RestoreStageFrames = 4 });
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.Comet, targets, 0, Source: source));
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    public static Ff7BattlePrimaryState ScheduleComet2(Ff7BattlePrimaryState state, int source, Vector3 center, ImmutableArray<byte> rows)
    {
        // Six visual impacts have an independent clock from the ordered damage rows.
        Ff7BattlePrimaryIndexedReaction contacts = new(rows, 28, 8);
        contacts.Validate();
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { RestoreStageFrames = 4 });
        pass.Allocate(contacts);
        pass.Allocate(new Ff7BattlePrimaryCometShower(source, new((short)center.X, 0, (short)center.Z)));
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeCometTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Vector3 joint = context.JointPoint?.Invoke(target, 0) ?? throw new InvalidOperationException("FFVII Comet requires the target joint.");
        pass.Allocate(new Ff7BattlePrimaryCometController(group.Source, target, new((short)joint.X, 0, (short)joint.Z)));
    }

    private static Ff7BattlePrimaryCallback? ExecuteComet(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        Func<int> random = pass.Context!.NextCrt;
        switch (callback)
        {
            case Ff7BattlePrimaryCometFlash flash:
                int brightness = 65535 - age * (65535 / 8);
                if (brightness <= 0)
                {
                    return null;
                }
                pass.Emit(new Ff7BattlePrimaryMindblowPulseDraw((byte)(brightness >> 8)));
                return flash with { Age = age + 1 };
            case Ff7BattlePrimaryCometShower shower:
                if (age == 0)
                {
                    DarkenForComet(pass, 8);
                }
                if (age == 68)
                {
                    pass.ReleaseSound(148, 15);
                    pass.ReleaseSound(412, 15);
                    return null;
                }
                if (age >= 8 && (age - 8) % 10 == 0)
                {
                    Ff7BattleCometPoint point = new((short)(shower.Center.X + random() % 6000 - 3000), 0, (short)(shower.Center.Z + random() % 6000 - 3000));
                    pass.Allocate(new Ff7BattlePrimaryCometController(shower.Source, -1, point));
                }
                return shower with { Age = age + 1 };
            case Ff7BattlePrimaryCometController controller:
                return AdvanceComet(controller, pass);
            case Ff7BattlePrimaryCometFlight flight:
                return AdvanceCometFlight(flight, pass);
            case Ff7BattlePrimaryCometSpark spark:
                int frame = pass.Tick - spark.Start;
                pass.Emit(new Ff7BattlePrimaryCometSparkDraw(spark.Position.Offset(spark.Step, Math.Min(frame, spark.Duration - 2)), (byte)(random() & 255)));
                return frame >= spark.Duration - 1 ? null : spark;
            case Ff7BattlePrimaryCometStone stone:
                return AdvanceCometStone(stone, pass);
            case Ff7BattlePrimaryCometImpact impact:
                int elapsed = pass.Tick - impact.Start;
                int fade = impact.Multiple ? 10 : 15;
                if (elapsed >= 10 + fade)
                {
                    return null;
                }
                int scale = impact.Multiple ? 2048 + elapsed * 4608 / 10 : 2560 + elapsed * 5632 / 25;
                byte weight = Ff7BattleStageFade.Alpha((short)(elapsed < 10 ? 4096 - elapsed * 4096 / 10 : (elapsed - 10) * 4096 / fade));
                pass.Emit(new Ff7BattlePrimaryCometMeshDraw(impact.Multiple, 2, impact.Center, scale, weight, White: elapsed < 10));
                pass.Emit(new Ff7BattlePrimaryCometMeshDraw(impact.Multiple, 3, impact.Center, scale, weight, White: elapsed < 10));
                return impact;
            case Ff7BattlePrimaryCometExplosion explosion:
                int index = pass.Tick - explosion.Start;
                pass.Emit(new Ff7BattlePrimaryCometExplosionDraw(explosion.Multiple, explosion.Position, index));
                return index >= 7 ? null : explosion;
            default:
                throw new InvalidDataException("Unknown FFVII Comet callback.");
        }
    }

    private static void DarkenForComet(PrimaryPass pass, int frames)
    {
        pass.StageRed = 0;
        pass.StageGreen = 0;
        pass.StageBlue = 0;
        pass.FadeTo(2048, frames);
    }

    private static Ff7BattlePrimaryCometController? AdvanceComet(Ff7BattlePrimaryCometController controller, PrimaryPass pass)
    {
        bool multiple = controller.Target < 0;
        int age = controller.Age;
        Ff7BattleCometPoint center = controller.Center;
        if (!multiple && age == 0)
        {
            DarkenForComet(pass, 4);
        }
        if (age == (multiple ? 0 : 4))
        {
            LaunchComet(controller, pass, multiple);
            if (!multiple)
            {
                pass.PositionedSounds.Add(new(76, -1, 64, PlayCached: true));
                pass.PositionedSounds.Add(new(77, -1, 64, PlayCached: true));
            }
        }
        Func<int> random = pass.Context!.NextCrt;
        if (age == (multiple ? 9 : 19))
        {
            pass.Allocate(new Ff7BattlePrimaryCometImpact(pass.Tick, multiple, center));
            for (int i = 0; i < (multiple ? 5 : 10); i++)
            {
                Ff7BattleCometPoint velocity = new((short)(random() % 500 - 250), (short)(-300 - random() % 200), (short)(random() % 500 - 250));
                BattleRotationWords spin = new((byte)((random() & 63) - 32), (byte)((random() & 63) - 32), (byte)((random() & 63) - 32));
                int scale = 512 + random() % (multiple ? 3584 : 3072);
                pass.Allocate(new Ff7BattlePrimaryCometStone(multiple, 4 + (random() & 1), scale, center, velocity, default, spin));
            }
            if (!multiple)
            {
                pass.Allocate(new Ff7BattlePrimaryCometFlash());
                pass.Contact(controller.Target);
            }
        }
        if (age >= (multiple ? 10 : 19) && age < (multiple ? 25 : 39))
        {
            int range = multiple ? 1280 : 1000;
            Ff7BattleCometPoint point = new((short)(center.X + random() % (range * 2) - range), (short)-(random() % range), (short)(center.Z + random() % (range * 2) - range));
            pass.Allocate(new Ff7BattlePrimaryCometExplosion(pass.Tick, multiple, point));
        }
        if (age == (multiple ? 25 : 39))
        {
            if (!multiple)
            {
                pass.ReleaseSound(76, 15);
                pass.ReleaseSound(77, 15);
            }
            return null;
        }
        return controller with { Age = age + 1 };
    }

    private static void LaunchComet(Ff7BattlePrimaryCometController controller, PrimaryPass pass, bool multiple)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        Vector3 root = context.ActorRoot?.Invoke(controller.Source) ?? throw new InvalidOperationException("FFVII Comet requires the caster position.");
        int yaw = context.ActorRotation(controller.Source).Y;
        int radius = multiple ? 3000 : 2000;
        int duration = multiple ? 10 : 15;
        int gap = multiple ? 500 : 300;
        int x = (int)root.X + (radius * Ff7BattleSearchScopeEffect.Sine(yaw) >> 12);
        int y = multiple ? -6000 : -5000;
        int z = (int)root.Z + (radius * WaveCosine(yaw) >> 12);
        Ff7BattleCometPoint step = new((short)((controller.Center.X - x) / duration), (short)(-y / duration), (short)((controller.Center.Z - z) / duration));
        Ff7BattleSearchScopeBasis basis = Ff7BattleSearchScopeEffect.AimFromDirection(new((short)-step.X, (short)-step.Y, (short)-step.Z));
        Ff7BattleBraverPoint direction = Ff7BattleSearchScopeEffect.Normalize(new(step.X, step.Y, step.Z));
        Ff7BattleCometPoint position = new((short)(x - (gap * direction.X >> 12)), (short)(y - (gap * direction.Y >> 12)), (short)(z - (gap * direction.Z >> 12)));
        pass.Allocate(new Ff7BattlePrimaryCometFlight(multiple, position, step, Ff7BattleEffectMatrix.Scale(basis, 2560, 2560, 2560)));
    }

    private static Ff7BattlePrimaryCometFlight? AdvanceCometFlight(Ff7BattlePrimaryCometFlight flight, PrimaryPass pass)
    {
        Ff7BattleCometSpin spin = pass.CometSpin;
        byte step = flight.Multiple ? spin.Multiple : spin.Single;
        byte next = (byte)((step + 1) & 31);
        pass.CometSpin = flight.Multiple ? spin with { Multiple = next } : spin with { Single = next };
        BattleRotationWords rotation = new((short)(step * 128), (short)(step * 256), (short)(step * 384));
        pass.Emit(new Ff7BattlePrimaryCometMeshDraw(flight.Multiple, 1, flight.Position, 4096, Ff7BattleStageFade.Alpha((short)((step & 1) * 128)), Basis: flight.Basis));
        pass.Emit(new Ff7BattlePrimaryCometMeshDraw(flight.Multiple, 0, flight.Position, 4096, 255, rotation, flight.Basis));
        EmitCometSparks(pass, flight.Position, flight.Basis, 3, 8);
        return flight.Age == (flight.Multiple ? 9 : 14) ? null : flight with { Age = flight.Age + 1, Position = flight.Position.Offset(flight.Step) };
    }

    private static void EmitCometSparks(PrimaryPass pass, Ff7BattleCometPoint position, Ff7BattleSearchScopeBasis basis, int count, int duration)
    {
        Func<int> random = pass.Context!.NextCrt;
        int travel = duration - 2;
        for (int i = 0; i < count; i++)
        {
            int angle = i * 4096 / count + random() % (4096 / count);
            short x = (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 1000 >> 12);
            short y = (short)(WaveCosine(angle) * 1000 >> 12);
            Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(x, y, (short)(random() % 1000)), basis);
            Ff7BattleBraverPoint radial = Ff7BattleEffectMatrix.Transform(new(x, y, 0), basis);
            Ff7BattleCometPoint start = position.Offset(new(offset.X, offset.Y, offset.Z));
            Ff7BattleCometPoint velocity = new((short)(-radial.X / travel), (short)(-radial.Y / travel), (short)(-radial.Z / travel));
            pass.Allocate(new Ff7BattlePrimaryCometSpark(pass.Tick, start, velocity) { Owner = pass.CurrentOwner, Duration = duration });
        }
    }

    private static Ff7BattlePrimaryCometStone? AdvanceCometStone(Ff7BattlePrimaryCometStone stone, PrimaryPass pass)
    {
        bool fading = stone.Bounces >= 2;
        byte weight = fading ? Ff7BattleStageFade.Alpha((short)(stone.Age * 512)) : (byte)255;
        pass.Emit(new Ff7BattlePrimaryCometMeshDraw(stone.Multiple, stone.Model + (fading ? 2 : 0), stone.Position, stone.Scale, weight, stone.Rotation));
        if (fading && stone.Age == 7)
        {
            return null;
        }
        Ff7BattleCometPoint position = stone.Position.Offset(stone.Velocity);
        Ff7BattleCometPoint velocity = stone.Velocity with { Y = (short)(stone.Velocity.Y + 50) };
        BattleRotationWords spin = stone.Spin;
        bool bounce = position.Y > 0;
        if (bounce)
        {
            position = position with { Y = (short)-position.Y };
            velocity = new((short)(velocity.X >> 1), (short)(-velocity.Y / 4), (short)(velocity.Z >> 1));
            spin = new((short)(spin.X >> 1), (short)(spin.Y >> 1), (short)(spin.Z >> 1));
        }
        BattleRotationWords rotation = new((short)((stone.Rotation.X + (spin.X << 4)) & 4095), (short)((stone.Rotation.Y + (spin.Y << 4)) & 4095), (short)((stone.Rotation.Z + (spin.Z << 4)) & 4095));
        return stone with { Age = fading ? stone.Age + 1 : 0, Bounces = stone.Bounces + (bounce ? 1 : 0), Position = position, Velocity = velocity, Rotation = rotation, Spin = spin };
    }
}
