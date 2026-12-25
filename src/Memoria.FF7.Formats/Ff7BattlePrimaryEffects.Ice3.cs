using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleIce3Wave(short Age, short Approach, short Pitch, short Yaw);
public readonly record struct Ff7BattleIce3Ribbon(short Start, short Height, short Yaw, short Spin, short Segments, short Growth, short Limit, short Step, short Last, short Fade, short FadeDuration, short Radius, short HalfHeight, short Thickness, short Gradient);
public sealed record Ff7BattleIce3Pattern(ImmutableArray<BattleRotationWords> Directions, ImmutableArray<Ff7BattleIce3Wave> Waves, ImmutableArray<Ff7BattleIce3Ribbon> Ribbons);
public readonly record struct Ff7BattleIce3Flare(int Frame, int Distance, int Scale);
public sealed record Ff7BattleIce3Tables(int FaceCount, Ff7BattleIce3Pattern Normal, Ff7BattleIce3Pattern Area, ImmutableArray<Ff7BattleIce3Flare> Flares, int SphereCount, int GroundCount);
public sealed record Ff7BattlePrimaryIce3Initializer(ushort Targets, bool Area = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIce3Intro(ushort Targets, Ff7BattleBraverPoint Position, ImmutableArray<ushort> Seeds) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIce3Cloud(Ff7BattleBraverPoint Position, Ff7BattleIce3Ribbon Ribbon, int Segments, short Yaw) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIce3Controller(ushort Targets, Ff7BattleBraverPoint Position, int Radius, bool Multiple, ImmutableArray<ushort> Seeds, int Wave = 0, bool Area = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIce3Spire(Ff7BattleBraverPoint Origin, BattleRotationWords Rotation, int Scale, int Distance, int Speed, int Last, bool Fading, bool Area) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIce3Crystal(ushort Targets, Ff7BattleBraverPoint Position, int Scale, bool Multiple, ImmutableArray<ushort> Seeds) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIce3Flash : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIce3ModelDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, int Resource, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryIce3ShardsDraw(Ff7BattleBraverPoint Position, int Scale, bool Multiple, int Frame, ImmutableArray<ushort> Seeds) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryIce3CloudDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, Ff7BattleSearchScopeBasis Step, int Segments, int Radius, int HalfHeight, int Thickness, int Gradient, int Fade) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleIce3(Ff7BattlePrimaryState state, ushort targets, int owner = 0) => ScheduleIce3(state, targets, false, owner);

    public static Ff7BattlePrimaryState ScheduleAreaIce3(Ff7BattlePrimaryState state, ushort targets, int owner = 0) => ScheduleIce3(state, targets, true, owner);

    private static Ff7BattlePrimaryState ScheduleIce3(Ff7BattlePrimaryState state, ushort targets, bool area, int owner)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryIce3Initializer(targets, area) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteIce3(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        Ff7BattlePrimaryContext context = pass.Context!;
        switch (callback)
        {
            case Ff7BattlePrimaryIce3Initializer initializer:
                InitializeIce3(initializer, pass, Ice3Tables(context));
                return null;
            case Ff7BattlePrimaryIce3Intro intro:
                if (age < 4)
                {
                    EmitIce3Ribbons(intro, intro.Position, Ice3Tables(context).Normal, pass);
                }
                if (age == 20)
                {
                    pass.Allocate(new Ff7BattlePrimaryIce3Controller(intro.Targets, intro.Position, 1792, true, intro.Seeds) { Owner = intro.Owner });
                    pass.PositionedSounds.Add(new(121, -1, 64, Point: Ice3Center(context, intro.Targets)));
                }
                ShadeIce3(pass, age);
                return age == 50 ? null : intro with { Age = age + 1 };
            case Ff7BattlePrimaryIce3Cloud cloud:
                return AdvanceIce3Cloud(cloud, pass);
            case Ff7BattlePrimaryIce3Controller controller:
                return AdvanceIce3Controller(controller, pass);
            case Ff7BattlePrimaryIce3Spire spire:
                Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateYxz(spire.Rotation);
                Ff7BattleBraverPoint delta = Ff7BattleEffectMatrix.Transform(new(0, (short)-spire.Distance, 0), rotation);
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(rotation, spire.Scale, spire.Scale, spire.Scale);
                int weight = 128 - (spire.Fading ? Math.Max(0, age - spire.Last + 6) * 21 : 0);
                pass.Emit(new Ff7BattlePrimaryIce3ModelDraw(Ff7BattleEffectMatrix.Add(spire.Origin, delta), basis, spire.Area ? 6 : 0, ExpandEffectBrightness(weight)));
                return age == spire.Last ? null : spire with { Age = age + 1, Distance = Math.Max(0, spire.Distance - spire.Speed) };
            case Ff7BattlePrimaryIce3Flash flash:
                int level = 65535 - Math.Max(0, age - 1) * (65535 / 4);
                if (level <= 0)
                {
                    return null;
                }
                pass.Emit(new Ff7BattlePrimaryMindblowPulseDraw((byte)(level >> 8)));
                return flash with { Age = age + 1 };
            case Ff7BattlePrimaryIce3Crystal crystal:
                return AdvanceIce3Crystal(crystal, pass);
            default:
                throw new InvalidDataException("FFVII Ice3 has an unknown callback.");
        }
    }

    private static Ff7BattleIce3Tables Ice3Tables(Ff7BattlePrimaryContext context)
    {
        return context.Ice3Tables?.Invoke() ?? throw new InvalidOperationException("FFVII Ice3 requires the original emission tables.");
    }

    private static Ff7BattleBraverPoint Ice3Center(Ff7BattlePrimaryContext context, ushort targets)
    {
        return Ff7BattleBraverPoint.At(context.TargetMaskCenter?.Invoke(targets) ?? throw new InvalidOperationException("FFVII Ice3 requires the target mask center."));
    }

    private static void InitializeIce3(Ff7BattlePrimaryIce3Initializer initializer, PrimaryPass pass, Ff7BattleIce3Tables tables)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        bool multiple = !BitOperations.IsPow2(initializer.Targets);
        Ff7BattleBraverPoint center = Ice3Center(context, initializer.Targets);
        if (initializer.Area)
        {
            pass.Allocate(new Ff7BattlePrimaryIce3Area(initializer.Targets, center with { Y = -1536 }, []) { Owner = initializer.Owner });
            pass.PositionedSounds.Add(new(163, -1, 64, Channel: 2, Point: center));
            return;
        }
        int draws = tables.FaceCount * (multiple ? 2 : 1);
        ImmutableArray<ushort>.Builder random = ImmutableArray.CreateBuilder<ushort>(draws);
        for (int i = 0; i < draws; i++)
        {
            random.Add((ushort)context.NextCrt());
        }
        if (multiple)
        {
            pass.Allocate(new Ff7BattlePrimaryIce3Intro(initializer.Targets, center with { Y = -1280 }, random.MoveToImmutable()) { Owner = initializer.Owner });
            pass.PositionedSounds.Add(new(163, -1, 64, Channel: 2, Point: center));
        }
        else
        {
            int target = BitOperations.TrailingZeroCount(initializer.Targets);
            Ff7BattleBraverPoint position = Ff7BattleBraverPoint.At(context.JointPoint?.Invoke(target, 0) ?? throw new InvalidOperationException("FFVII Ice3 requires the selected actor's joint."));
            int radius = Math.Min(1644, (int)(short)(context.UnscaledRadius(target) + 256));
            pass.Allocate(new Ff7BattlePrimaryIce3Controller(initializer.Targets, position, radius, false, random.MoveToImmutable()) { Owner = initializer.Owner });
            pass.PositionedSounds.Add(new(121, -1, 64, Point: center, PlayCached: true));
        }
    }

    private static void ShadeIce3(PrimaryPass pass, int age)
    {
        if (age < 10)
        {
            pass.StageRed = 0;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
        }
        pass.StageTransparency = (short)(age < 10 ? age * 204 : 2048);
    }

    private static void EmitIce3Ribbons(Ff7BattlePrimaryCallback callback, Ff7BattleBraverPoint position, Ff7BattleIce3Pattern pattern, PrimaryPass pass)
    {
        foreach (Ff7BattleIce3Ribbon ribbon in pattern.Ribbons)
        {
            if (ribbon.Start == callback.Age)
            {
                pass.Allocate(new Ff7BattlePrimaryIce3Cloud(position with { Y = ribbon.Height }, ribbon, ribbon.Segments, ribbon.Yaw) { Owner = callback.Owner });
            }
        }
    }

    private static Ff7BattlePrimaryIce3Cloud? AdvanceIce3Cloud(Ff7BattlePrimaryIce3Cloud cloud, PrimaryPass pass)
    {
        int age = cloud.Age;
        Ff7BattleIce3Ribbon ribbon = cloud.Ribbon;
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateXyz(new(0, cloud.Yaw, 0));
        Ff7BattleSearchScopeBasis step = Ff7BattleEffectMatrix.RotateXyz(new(0, ribbon.Step, 0));
        int fade = age >= ribbon.Fade ? (4096 / ribbon.FadeDuration) * (age - ribbon.Fade) : age < 6 ? 4096 - age * 682 : 0;
        pass.Emit(new Ff7BattlePrimaryIce3CloudDraw(cloud.Position, basis, step, cloud.Segments, ribbon.Radius, ribbon.HalfHeight, ribbon.Thickness, ribbon.Gradient, fade));
        short yaw = cloud.Segments >= ribbon.Limit ? (short)(cloud.Yaw + ribbon.Spin) : cloud.Yaw;
        int segments = Math.Clamp(cloud.Segments + ribbon.Growth, 2, (int)ribbon.Limit);
        return age == ribbon.Last ? null : cloud with { Age = age + 1, Yaw = yaw, Segments = segments };
    }

    private static Ff7BattlePrimaryIce3Controller? AdvanceIce3Controller(Ff7BattlePrimaryIce3Controller controller, PrimaryPass pass)
    {
        int age = controller.Age;
        Ff7BattleIce3Pattern tables = controller.Area ? Ice3Tables(pass.Context!).Area : Ice3Tables(pass.Context!).Normal;
        if (controller.Wave < tables.Waves.Length && age == tables.Waves[controller.Wave].Age)
        {
            Ff7BattleIce3Wave wave = tables.Waves[controller.Wave];
            bool fading = controller.Wave < 3;
            int scale = Math.Min(controller.Radius, 1000) * 4096 / 1250;
            foreach (BattleRotationWords direction in tables.Directions)
            {
                int distance = 4000 + pass.Context!.NextCrt() % 2000;
                int approach = wave.Approach + (distance & 3);
                BattleRotationWords rotation = new((short)(direction.X + wave.Pitch), (short)(direction.Y + wave.Yaw), 0);
                pass.Allocate(new Ff7BattlePrimaryIce3Spire(controller.Position, rotation, scale, distance, distance / approach, fading ? approach + 6 : 24 - age, fading, controller.Area) { Owner = controller.Owner });
            }
            controller = controller with { Wave = controller.Wave + 1 };
        }
        if (!controller.Multiple)
        {
            ShadeIce3(pass, age);
        }
        if (age == 24)
        {
            pass.Allocate(new Ff7BattlePrimaryIce3Flash { Owner = controller.Owner });
        }
        if (age == 26)
        {
            if (!controller.Area)
            {
                pass.Allocate(new Ff7BattlePrimaryIce3Crystal(controller.Targets, controller.Position, controller.Radius * 4096 / 1000, controller.Multiple, controller.Seeds) { Owner = controller.Owner });
            }
            return null;
        }
        return controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryIce3Crystal? AdvanceIce3Crystal(Ff7BattlePrimaryIce3Crystal crystal, PrimaryPass pass)
    {
        int age = crystal.Age;
        if (age < (crystal.Multiple ? 2 : 11))
        {
            short scale = (short)crystal.Scale;
            Ff7BattleSearchScopeBasis basis = new(new(scale, 0, 0), new(0, scale, 0), new(0, 0, scale));
            short fade = (short)Math.Max(0, 4096 - age * (crystal.Multiple ? 2048 : 512));
            pass.Emit(new Ff7BattlePrimaryIce3ModelDraw(crystal.Position, basis, 1, Ff7BattleStageFade.Alpha(fade)));
        }
        else
        {
            pass.Emit(new Ff7BattlePrimaryIce3ShardsDraw(crystal.Position, crystal.Scale, crystal.Multiple, age - (crystal.Multiple ? 2 : 5), crystal.Seeds));
        }
        pass.StageTransparency = (short)Math.Clamp(2048 - (age - 23) * 204, 0, 2048);
        if (age == (crystal.Multiple ? 8 : 15))
        {
            pass.ContactMask(crystal.Targets);
        }
        if (age == (crystal.Multiple ? 34 : 33))
        {
            pass.StageTransparency = 0;
            return null;
        }
        return crystal with { Age = age + 1 };
    }
}
