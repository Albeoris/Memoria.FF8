using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryMeteorainController(int Source, ImmutableArray<byte> Rows, int Radius, Ff7BattleCometPoint Origin) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryMeteorainStrike(int Row, int Delay, Ff7BattleCometPoint Origin, Ff7BattleCometPoint Impact, int Size) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryMeteorainFlight(Ff7BattleCometPoint Point, Ff7BattleCometPoint Step, Ff7BattleSearchScopeBasis Aim) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleMeteorainFlare(Ff7BattleCometPoint Point, int Scale);
public sealed record Ff7BattlePrimaryMeteorainBurst(Ff7BattleCometPoint Point, int Radius, ImmutableArray<Ff7BattleMeteorainFlare> Flares) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryMeteorainLayer(int Resource, Ff7BattleCometPoint Point, int Scale, int Delta = 0, int Angle = 0, int Spin = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryMeteorainDraw(int Resource, Ff7BattleCometPoint Point, int Scale, int Frame = 0, int Height = 0, byte Weight = 255, BattleRotationWords Rotation = default, Ff7BattleSearchScopeBasis? Basis = null, ImmutableArray<Ff7BattleMeteorainFlare>? Flares = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleMeteorain(Ff7BattlePrimaryState state, int source, ImmutableArray<byte> rows, Ff7BattlePrimaryContext context)
    {
        Ff7BattlePrimaryIndexedReaction contacts = new(rows, 51, 3);
        contacts.Validate();
        if (rows.Length > 8)
        {
            throw new InvalidDataException("Meteorain supports up to eight strikes.");
        }
        PrimaryPass pass = new(state, context);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease());
        pass.Allocate(new Ff7BattlePrimaryMeteorainController(source, rows, context.UnscaledRadius(source), MeteorainAnchor(context, source)));
        pass.Allocate(contacts);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattleCometPoint MeteorainAnchor(Ff7BattlePrimaryContext context, int actor)
    {
        Vector3 point = context.JointPoint!(actor, 0);
        return new((short)point.X, (short)point.Y, (short)point.Z);
    }

    private static Ff7BattlePrimaryCallback? ExecuteMeteorain(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryMeteorainController controller:
                return AdvanceMeteorain(controller, pass);
            case Ff7BattlePrimaryMeteorainStrike strike:
                return AdvanceMeteorainStrike(strike, pass);
            case Ff7BattlePrimaryMeteorainFlight flight:
                byte step = pass.CometSpin.Meteorain;
                pass.CometSpin = pass.CometSpin with { Meteorain = (byte)((step + 1) & 31) };
                BattleRotationWords rotation = new((short)(step * 128), (short)(step * 256), (short)(step * 384));
                pass.Emit(new Ff7BattlePrimaryMeteorainDraw(6, flight.Point, 4096, Weight: Ff7BattleStageFade.Alpha((short)((step & 1) * 128)), Basis: flight.Aim));
                pass.Emit(new Ff7BattlePrimaryMeteorainDraw(5, flight.Point, 4096, Rotation: rotation, Basis: flight.Aim));
                EmitCometSparks(pass, flight.Point, flight.Aim, 1, 5);
                return flight.Age == 5 ? null : flight with { Point = flight.Point.Offset(flight.Step), Age = flight.Age + 1 };
            case Ff7BattlePrimaryMeteorainBurst burst:
                return AdvanceMeteorainBurst(burst, pass);
            case Ff7BattlePrimaryMeteorainLayer layer:
                return AdvanceMeteorainLayer(layer, pass);
            default:
                throw new InvalidDataException("Unknown FFVII Meteorain callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceMeteorain(Ff7BattlePrimaryMeteorainController controller, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        int age = controller.Age;
        int source = controller.Source;
        Func<int> random = context.NextCrt;
        if (age < 16)
        {
            pass.StageRed = 84;
            pass.StageGreen = 28;
            pass.StageBlue = 4;
        }
        pass.StageTransparency = (short)(age < 16 ? age * 144 : age < 67 ? 2304 : 2304 - (age - 67) * 288);
        switch (age)
        {
            case 1:
                Ff7BattleCometPoint ground = controller.Origin with { Y = 0 };
                int radius = ((controller.Radius + 288) << 12) / 750;
                pass.Allocate(new Ff7BattlePrimaryMeteorainLayer(7, ground, radius, radius / 9, Spin: -288));
                Play(539, ground);
                break;
            case 25:
                Ff7BattleCometPoint dust = MeteorainAnchor(context, source);
                for (int i = 0; i < 8; i++)
                {
                    Ff7BattleCometPoint position = dust with { X = (short)(dust.X + random() % 400 - 200), Z = (short)(dust.Z + random() % 400 - 200) };
                    dust = dust with { Y = (short)(dust.Y + random() % 60 + i * 4 + 150) };
                    pass.Allocate(new Ff7BattlePrimaryMeteorainLayer(8, position, 8192 - i * 512, random() % 30 + i + 80));
                    if (i == 7)
                    {
                        Play(48, position, 2);
                    }
                }
                break;
            case 28:
                Ff7BattleCometPoint flash = MeteorainAnchor(context, source);
                int size = controller.Radius + 576;
                pass.Allocate(new Ff7BattlePrimaryMeteorainLayer(4, flash, (size * 8 << 12) / 1000, (size * 7 << 12) / 1000 / 8));
                Play(392, flash);
                break;
            case 40:
                Ff7BattleCometPoint origin = MeteorainAnchor(context, source);
                for (int i = 0; i < controller.Rows.Length; i++)
                {
                    int target = controller.Rows[i];
                    Ff7BattleCometPoint joint = MeteorainAnchor(context, target);
                    int spread = Math.Min(1900, context.UnscaledRadius(target) + 288);
                    Ff7BattleCometPoint impact = new((short)(joint.X + random() % (spread * 2) - spread), 0, (short)(joint.Z + random() % (spread * 2) - spread));
                    int delay = random() % 9 + (i >> 1) + 1;
                    pass.Allocate(new Ff7BattlePrimaryMeteorainStrike(i, delay, origin, impact, random() % 768 + 1280));
                }
                break;
            case 75:
                pass.ReleaseSound(48, 15);
                pass.ReleaseSound(392, 15);
                pass.ReleaseSound(250, 15);
                return null;
        }
        return controller with { Age = age + 1 };

        void Play(ushort id, Ff7BattleCometPoint point, int channel = 1)
        {
            pass.PositionedSounds.Add(new(id, -1, 64, channel, Point: new(point.X, point.Y, point.Z)));
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceMeteorainStrike(Ff7BattlePrimaryMeteorainStrike strike, PrimaryPass pass)
    {
        int age = strike.Age - strike.Delay;
        Ff7BattleCometPoint end = strike.Impact;
        switch (age)
        {
            case 0:
                Ff7BattleCometPoint start = strike.Origin;
                Ff7BattleCometPoint step = new((short)((end.X - start.X) / 6), (short)((end.Y - start.Y) / 6), (short)((end.Z - start.Z) / 6));
                Ff7BattleSearchScopeBasis aim = Ff7BattleSearchScopeEffect.AimFromDirection(new((short)-step.X, (short)-step.Y, (short)-step.Z));
                pass.Allocate(new Ff7BattlePrimaryMeteorainFlight(start, step, Ff7BattleEffectMatrix.Scale(aim, strike.Size, strike.Size, strike.Size)));
                break;
            case 5:
                Func<int> random = pass.Context!.NextCrt;
                int radius = strike.Size * 700 / 2560;
                radius += radius >> 1;
                for (int i = 1; i <= 2; i++)
                {
                    int angle = random() & 4095;
                    int spin = (random() % 240 + 300) * (i == 1 ? 1 : -1);
                    pass.Allocate(new Ff7BattlePrimaryMeteorainLayer(i, end, 0, (radius << 12) / 600 / 2, angle, spin));
                }
                int delta = (radius << 12) / 700 / 3;
                pass.Allocate(new Ff7BattlePrimaryMeteorainLayer(3, end, delta, delta));
                pass.PositionedSounds.Add(new(250, -1, 64, Point: new(end.X, end.Y, end.Z)));
                break;
            case 7:
                pass.Allocate(new Ff7BattlePrimaryMeteorainBurst(end, strike.Size / 2, []));
                break;
        }
        return age >= strike.Row * 3 + 20 ? null : strike with { Age = strike.Age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceMeteorainBurst(Ff7BattlePrimaryMeteorainBurst burst, PrimaryPass pass)
    {
        int age = burst.Age;
        if (age is >= 1 and <= 13)
        {
            pass.Emit(new Ff7BattlePrimaryMeteorainDraw(0, burst.Point, 4096, age - 1, Flares: burst.Flares));
        }

        // Each impact owns a particle array. Updates never overwrite a previous draw or allocate callback slots per particle.
        if (age < 6)
        {
            Func<int> random = pass.Context!.NextCrt;
            Ff7BattleCometPoint point = burst.Point;
            int radius = burst.Radius;
            ImmutableArray<Ff7BattleMeteorainFlare>.Builder batch = ImmutableArray.CreateBuilder<Ff7BattleMeteorainFlare>(burst.Flares.Length + 2);
            batch.AddRange(burst.Flares);
            for (int i = 0; i < 2; i++)
            {
                Ff7BattleCometPoint position = new((short)(point.X + random() % (2 * radius) - radius), (short)(point.Y - random() % radius), (short)(point.Z + random() % (2 * radius) - radius));
                batch.Add(new(position, (random() & 2047) + 8192));
            }
            return burst with { Age = age + 1, Flares = batch.MoveToImmutable() };
        }
        return age == 16 ? null : burst with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceMeteorainLayer(Ff7BattlePrimaryMeteorainLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        int resource = layer.Resource;
        int scale = layer.Scale;
        int delta = layer.Delta;
        Ff7BattleCometPoint point = layer.Point;
        byte weight;
        switch (resource)
        {
            case 7:
                weight = (byte)(255 - Math.Max(0, age - 12) * 255 / 8);
                pass.Emit(new Ff7BattlePrimaryMeteorainDraw(7, point, scale, Height: layer.Angle, Weight: weight, Rotation: new(0, (short)point.Y, 0)));
                return age == 20 ? null : layer with { Age = age + 1, Point = point with { Y = (short)(point.Y + layer.Spin) }, Spin = layer.Spin - (layer.Spin >> 6), Scale = scale + delta, Angle = layer.Angle + (age < 9 ? delta * 2 : 0) };
            case 8:
                pass.Emit(new Ff7BattlePrimaryMeteorainDraw(8, point, scale, age));
                return age == 7 ? null : layer with { Age = age + 1, Point = point with { Y = (short)(point.Y + delta) }, Delta = delta - (delta >> 4) };
            case 4:
                int fade = age < 6 ? 4096 - age * 682 : Math.Max(0, age - 17) * 409;
                pass.Emit(new Ff7BattlePrimaryMeteorainDraw(4, point, scale, Weight: Ff7BattleStageFade.Alpha((short)fade)));
                return age == 27 ? null : layer with { Age = age + 1, Scale = scale - (age < 8 ? delta : 0) };
            case 1:
            case 2:
                weight = (byte)(255 - Math.Max(0, age - 8) * 255 / 8);
                pass.Emit(new Ff7BattlePrimaryMeteorainDraw(resource, point, scale, Weight: weight, Rotation: new(0, (short)layer.Angle, 0)));
                return age == 16 ? null : layer with { Age = age + 1, Scale = scale + delta, Delta = delta - (delta >> 2), Angle = layer.Angle + layer.Spin, Spin = layer.Spin - layer.Spin / 5 };
            case 3:
                pass.Emit(new Ff7BattlePrimaryMeteorainDraw(3, point, scale, Weight: Ff7BattleStageFade.Alpha((short)(Math.Max(0, age - 4) * 512))));
                return age == 12 ? null : layer with { Age = age + 1, Scale = scale + delta };
            default:
                throw new InvalidDataException("Unknown FFVII Meteorain layer.");
        }
    }
}
