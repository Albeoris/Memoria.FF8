using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryBolt3Controller(ushort Targets, bool Area, Ff7BattleBraverPoint? Position = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBolt3Lightning(Ff7BattleBraverPoint Position, int Radius, bool Area) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBolt3Spark(Ff7BattleBraverPoint Position, bool Area) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBolt3Ring(Ff7BattleBraverPoint Position, bool Area) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBolt3Column(Ff7BattleBraverPoint Position, bool Area) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBolt3Stone(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, BattleRotationWords Rotation, BattleRotationWords Spin, int Scale, bool Area, int FadeAge = -1) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBolt3MeshDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, bool Area, int Resource, byte Weight, ushort UvOffset = 0, bool AlternateTexture = false) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryBolt3SpriteDraw(Ff7BattleBraverPoint Position, int Radius, bool Area, int Resource, int Frame, byte Brightness, bool Mirror = false) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBolt3(Ff7BattlePrimaryState state, ushort targets, bool area, Func<ushort, Vector3>? center = null, int owner = 0)
    {
        ValidateTargets(targets);
        Ff7BattleBraverPoint? position = null;
        if (area)
        {
            position = Ff7BattleBraverPoint.At(center?.Invoke(targets) ?? throw new InvalidOperationException("FFVII area Bolt3 requires the original mask center."));
        }
        else if (BitOperations.PopCount(targets) != 1)
        {
            throw new InvalidDataException("FFVII single Bolt3 requires one target.");
        }
        return Schedule(state, new Ff7BattlePrimaryBolt3Controller(targets, area, position) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteBolt3(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryBolt3Controller controller:
                return AdvanceBolt3Controller(controller, pass);
            case Ff7BattlePrimaryBolt3Stone stone:
                return AdvanceBolt3Stone(stone, pass);
            case Ff7BattlePrimaryBolt3Lightning lightning:
                int duration = lightning.Area ? 4 : 8;
                if (age > duration)
                {
                    return null;
                }
                int brightness = 128 - Math.Max(0, age - 1) * (128 / duration);
                pass.Emit(new Ff7BattlePrimaryBolt3SpriteDraw(lightning.Position, lightning.Radius, lightning.Area, 0, 0, ExpandEffectBrightness(brightness)));
                if (lightning.Area)
                {
                    EmitBolt3Dust(lightning.Position, pass);
                }
                return lightning with { Age = age + 1 };
            case Ff7BattlePrimaryBolt3Spark spark:
                pass.Emit(new Ff7BattlePrimaryBolt3SpriteDraw(spark.Position, 0, spark.Area, 3, age, 255));
                return age == 6 ? null : spark with { Age = age + 1 };
            case Ff7BattlePrimaryBolt3Ring ring:
                if (age == 16)
                {
                    return null;
                }
                short scale = (short)(age * (ring.Area ? 0x4800 : 0x6000) / 16);
                Ff7BattleSearchScopeBasis basis = new(new(scale, 0, 0), new(0, 0, scale), new(0, (short)-scale, 0));
                pass.Emit(new Ff7BattlePrimaryBolt3MeshDraw(ring.Position, basis, ring.Area, ring.Area ? 6 : 5, ExpandEffectBrightness(128 - Math.Max(0, age - 8) * 16)));
                return ring with { Age = age + 1 };
            case Ff7BattlePrimaryBolt3Column column:
                if (age == 23)
                {
                    return null;
                }
                if (column.Area)
                {
                    int light = 32 * Math.Min(4, Math.Min(age, 23 - age));
                    pass.Emit(new Ff7BattlePrimaryBolt3SpriteDraw(column.Position, 0, true, 4 + ((age >> 1) & 1), age & 1, ExpandEffectBrightness(light), (age & 4) != 0));
                }
                else
                {
                    short growth = (short)(age * 0x2800 / 23);
                    Ff7BattleSearchScopeBasis orb = new(new(growth, 0, 0), new(0, growth, 0), new(0, 0, growth));
                    ushort uv = (ushort)(((age & 1) << 7) | ((age & 6) << 13));
                    pass.Emit(new Ff7BattlePrimaryBolt3MeshDraw(column.Position, orb, false, 4, ExpandEffectBrightness(128 - Math.Max(0, age - 15) * 16), uv, (age & 8) != 0));
                }
                return column with { Age = age + 1 };
            default:
                throw new InvalidDataException("FFVII Bolt3 has an unknown callback.");
        }
    }

    private static Ff7BattlePrimaryBolt3Controller? AdvanceBolt3Controller(Ff7BattlePrimaryBolt3Controller controller, PrimaryPass pass)
    {
        int age = controller.Age;
        Ff7BattlePrimaryContext context = pass.Context!;
        if (age == 0)
        {
            if (!controller.Area)
            {
                controller = controller with { Position = Bolt3Joint(context, BitOperations.TrailingZeroCount(controller.Targets)) };
            }
            pass.StageRed = 0;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
            pass.FadeTo(2048, 4);
        }
        Ff7BattleBraverPoint origin = controller.Position ?? throw new InvalidDataException("FFVII Bolt3 lost its strike origin.");
        if (controller.Area)
        {
            AdvanceAreaBolt3(controller, pass, origin);
        }
        else
        {
            AdvanceSingleBolt3(controller, pass, origin);
        }
        if (age == (controller.Area ? 68 : 34))
        {
            pass.FadeTo(0, 4);
            return null;
        }
        return controller with { Age = age + 1 };
    }

    private static Ff7BattleBraverPoint Bolt3Joint(Ff7BattlePrimaryContext context, int target)
    {
        return Ff7BattleBraverPoint.At(context.JointPoint?.Invoke(target, 0) ?? throw new InvalidOperationException("FFVII Bolt3 requires the target joint."));
    }

    private static void AdvanceSingleBolt3(Ff7BattlePrimaryBolt3Controller controller, PrimaryPass pass, Ff7BattleBraverPoint origin)
    {
        int age = controller.Age;
        int target = BitOperations.TrailingZeroCount(controller.Targets);
        if (age == 4)
        {
            pass.Allocate(new Ff7BattlePrimaryBolt3Lightning(origin with { Y = 0 }, pass.Context!.UnscaledRadius(target), false) { Owner = controller.Owner });
        }
        if (age == 8)
        {
            pass.Contact(target);
        }
        if (age == 6)
        {
            EmitBolt3Stones(controller, pass, origin with { Y = 0 });
        }
        if (age is >= 4 and < 20)
        {
            EmitBolt3Dust(origin, pass);
        }
        if (age is >= 5 and < 20)
        {
            EmitBolt3Spark(controller, pass, origin, 1000);
        }
        if (age == 6)
        {
            pass.Allocate(new Ff7BattlePrimaryBolt3Column(origin, false) { Owner = controller.Owner });
            pass.Allocate(new Ff7BattlePrimaryBolt3Ring(origin with { Y = 0 }, false) { Owner = controller.Owner });
        }
    }

    private static void AdvanceAreaBolt3(Ff7BattlePrimaryBolt3Controller controller, PrimaryPass pass, Ff7BattleBraverPoint center)
    {
        int age = controller.Age;
        if (age is >= 6 and < 26 && (age - 6) % 4 == 0)
        {
            Func<int> random = pass.Context!.NextCrt;
            Ff7BattleBraverPoint point = new((short)(center.X + 2 * (random() % 3000) - 3000), 0, (short)(center.Z + 2 * (random() % 1500) - 1500));
            pass.Allocate(new Ff7BattlePrimaryBolt3Lightning(point, 500, true) { Owner = controller.Owner });
            EmitBolt3Stones(controller, pass, point);
            pass.Allocate(new Ff7BattlePrimaryBolt3Ring(point, true) { Owner = controller.Owner });
        }
        if (age is >= 24 and < 28)
        {
            ushort targets = controller.Targets;
            while (targets != 0)
            {
                EmitBolt3Spark(controller, pass, Bolt3Joint(pass.Context!, BitOperations.TrailingZeroCount(targets)), 1200);
                targets &= (ushort)(targets - 1);
            }
        }
        if (age == 36)
        {
            pass.Allocate(new Ff7BattlePrimaryBolt3Column(center, true) { Owner = controller.Owner });
        }
        if (age == 40)
        {
            pass.ContactMask(controller.Targets);
        }
    }

    private static void EmitBolt3Dust(Ff7BattleBraverPoint origin, PrimaryPass pass)
    {
        Func<int> random = pass.Context!.NextCrt;
        for (int i = 0; i < 3; i++)
        {
            Ff7BattleBraverPoint dust = new((short)(origin.X + random() % 1600 - 800), 0, (short)(origin.Z + random() % 1600 - 800));
            pass.SecondaryCallbacks.Add(new Ff7BattleGunDustCallback(dust, 0x3000, 0x3000));
        }
    }

    private static void EmitBolt3Spark(Ff7BattlePrimaryBolt3Controller controller, PrimaryPass pass, Ff7BattleBraverPoint origin, int radius)
    {
        Func<int> random = pass.Context!.NextCrt;
        short Offset(short coordinate) => (short)(coordinate + random() % (radius * 2) - radius);
        Ff7BattleBraverPoint spark = new(Offset(origin.X), Offset(origin.Y), Offset(origin.Z));
        pass.Allocate(new Ff7BattlePrimaryBolt3Spark(spark, controller.Area) { Owner = controller.Owner });
    }

    private static void EmitBolt3Stones(Ff7BattlePrimaryBolt3Controller controller, PrimaryPass pass, Ff7BattleBraverPoint origin)
    {
        Func<int> random = pass.Context!.NextCrt;
        int count = controller.Area ? 3 : 10;
        short Spin(int range) => (byte)(random() % range - range / 2);
        for (int i = 0; i < count; i++)
        {
            Ff7BattleBraverPoint velocity = new((short)(random() % 200 - 100), (short)(-200 - random() % 200), (short)(random() % 200 - 100));
            BattleRotationWords spin = new(Spin(controller.Area ? 10 : 40), Spin(20), Spin(controller.Area ? 40 : 10));
            int scale = controller.Area ? random() % 0x2400 + 1024 : random() % 0x1E00 + 512;
            pass.Allocate(new Ff7BattlePrimaryBolt3Stone(origin, velocity, default, spin, scale, controller.Area) { Owner = controller.Owner });
        }
    }

    private static Ff7BattlePrimaryBolt3Stone? AdvanceBolt3Stone(Ff7BattlePrimaryBolt3Stone stone, PrimaryPass pass)
    {
        int frames = stone.Area ? 4 : 8;
        BattleRotationWords angle = stone.Rotation;
        BattleRotationWords rotation = new((short)(angle.X << 4), (short)(angle.Y << 4), (short)(angle.Z << 4));
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateYxz(rotation), stone.Scale, stone.Scale, stone.Scale);
        byte weight = Ff7BattleStageFade.Alpha((short)(Math.Max(0, stone.FadeAge) * 4096 / frames));
        pass.Emit(new Ff7BattlePrimaryBolt3MeshDraw(stone.Position, basis, stone.Area, stone.FadeAge < 0 ? 1 : 2, weight));
        if (stone.FadeAge == frames - 1)
        {
            return null;
        }

        Ff7BattleBraverPoint velocity = stone.Velocity;
        Ff7BattleBraverPoint position = Ff7BattleEffectMatrix.Add(stone.Position, velocity);
        velocity = velocity with { Y = (short)(velocity.Y + 30) };
        BattleRotationWords spin = stone.Spin;
        int fadeAge = stone.FadeAge < 0 ? -1 : stone.FadeAge + 1;
        if (position.Y > 0)
        {
            position = position with { Y = (short)-position.Y };
            velocity = new((short)(velocity.X >> 1), (short)(-velocity.Y / 4), (short)(velocity.Z >> 1));
            // The spin is stored as three unsigned bytes, including when its initial increment was negative.
            spin = new((short)(spin.X >> 1), (short)(spin.Y >> 1), (short)(spin.Z >> 1));
            fadeAge = Math.Max(0, fadeAge);
        }
        angle = new((byte)(angle.X + spin.X), (byte)(angle.Y + spin.Y), (byte)(angle.Z + spin.Z));
        return stone with { Age = stone.Age + 1, Position = position, Velocity = velocity, Rotation = angle, Spin = spin, FadeAge = fadeAge };
    }
}
