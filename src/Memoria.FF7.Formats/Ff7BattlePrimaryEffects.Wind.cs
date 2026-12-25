using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleCloudCenter(short X, short Z);
public readonly record struct Ff7BattleCloudPath(Ff7BattleCloudCenter Center, Ff7BattleCloudCenter Step, Ff7BattleCloudCenter Side, int Speed, short Phase, int PhaseStep);
public readonly record struct Ff7BattleCloudSprite(short X, short Y, short Z, short Scale);
public readonly record struct Ff7BattleSpriteCloud(Ff7BattleCloudSprite A, Ff7BattleCloudSprite B, Ff7BattleCloudSprite C, Ff7BattleCloudSprite D);

public sealed record Ff7BattlePrimaryWindInitializer(ushort Targets, bool Moving) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWindController(ushort Targets, Ff7BattleCloudCenter Center, Ff7BattleCloudPath? Path, int Cursor = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWindCloud(Ff7BattleSpriteCloud Sprites, bool Shrapnel = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWindSpiral(Ff7BattleCloudSprite Origin, short Angle, int Turn, int Radius, int Rise, int Spread) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWindCloudDraw(Ff7BattleSpriteCloud Sprites, int Frame, bool Shrapnel = false) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryWindSpiralDraw(Ff7BattleCloudSprite Sprite, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private sealed partial class PrimaryPass
    {
        public Ff7BattleCloudCenter? WindCenter;
        public Ff7BattleCloudCenter? ShrapnelCenter;
    }

    public static Ff7BattlePrimaryState ScheduleWind(Ff7BattlePrimaryState state, ushort targets, bool moving, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryWindInitializer(targets, moving) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteWind(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryWindInitializer initializer:
                Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII wind requires the original random stream.");
                Vector3 root = context.TargetMaskCenter?.Invoke(initializer.Targets) ?? throw new InvalidOperationException("FFVII wind requires the selected actor roots.");
                Ff7BattleCloudCenter center = new((short)root.X, (short)root.Z);
                Ff7BattleCloudPath? path = initializer.Moving ? CreateWindPath(center, context.NextCrt) : null;
                pass.Allocate(new Ff7BattlePrimaryWindController(initializer.Targets, path?.Center ?? center, path) { Owner = initializer.Owner });
                return null;
            case Ff7BattlePrimaryWindController controller:
                return AdvanceWindController(controller, pass);
            case Ff7BattlePrimaryWindSpiral spiral:
                return AdvanceWindSpiral(spiral, pass);
            case Ff7BattlePrimaryWindCloud cloud:
                Ff7BattleCloudCenter destination = (cloud.Shrapnel ? pass.ShrapnelCenter : pass.WindCenter) ?? throw new InvalidDataException("A sprite cloud lost its controller.");
                Ff7BattleSpriteCloud points = cloud.Sprites;
                Ff7BattleSpriteCloud moved = new(PullCloudSprite(points.A, destination), PullCloudSprite(points.B, destination), PullCloudSprite(points.C, destination), PullCloudSprite(points.D, destination));
                pass.Emit(new Ff7BattlePrimaryWindCloudDraw(moved, cloud.Age, cloud.Shrapnel));
                return cloud.Age == (cloud.Shrapnel ? 7 : 11) ? null : cloud with { Sprites = moved, Age = cloud.Age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII wind callback.");
        }
    }

    private static Ff7BattleCloudPath CreateWindPath(Ff7BattleCloudCenter center, Func<int> random)
    {
        short phase = (short)(random() & 4095);
        int phaseStep = random() % 96 + 72;
        int x = (random() % 4032 - 2016) * 3;
        int z = (random() % 4032 - 2016) * 3;
        Ff7BattleCloudCenter start = new((short)(center.X + x), (short)(center.Z + z));
        Vector3 offset = new((short)(center.X - x) - start.X, 0, (short)(center.Z - z) - start.Z);
        (short dx, _, short dz) = Ff7BattleSearchScopeEffect.NormalizeComponents(offset, out int squared);
        int speed = (int)Math.Sqrt(squared) / 60;
        return new(start, new((short)(speed * dx >> 12), (short)(speed * dz >> 12)), new((short)-dz, dx), speed, phase, phaseStep);
    }

    private static Ff7BattlePrimaryCallback? AdvanceWindController(Ff7BattlePrimaryWindController controller, PrimaryPass pass)
    {
        Func<int> random = pass.Context!.NextCrt;
        int age = controller.Age;
        int cursor = controller.Cursor;
        Ff7BattleCloudCenter center = controller.Center;
        Ff7BattleCloudPath? path = controller.Path;
        bool moving = path.HasValue;
        int scale = moving ? 9479 : 7840;
        if (age is >= 2 and < 45)
        {
            int radius = moving ? 3456 : 2304;
            Ff7BattleSpriteCloud cloud = new(CreateSprite(), CreateSprite(), CreateSprite(), CreateSprite());
            pass.Allocate(new Ff7BattlePrimaryWindCloud(cloud) { Owner = controller.Owner });
            // Great Gale writes a fifth entry to the native ring. Only the first four are submitted.
            if (moving)
            {
                CreateSprite();
            }
            cursor += moving ? 5 : 4;

            Ff7BattleCloudSprite CreateSprite()
            {
                int size = scale * ((random() & 4095) + 2048) >> 12;
                short x = (short)(center.X + random() % (2 * radius) - radius);
                short z = (short)(center.Z + random() % (2 * radius) - radius);
                return new(x, 0, z, (short)size);
            }
        }
        if (age is >= 5 and < 50)
        {
            for (int index = 0; index < 3; index++)
            {
                short size = (short)(scale * (random() % 2560 + 3072) >> 12);
                int turn = random() % 28 + 32;
                int radius = moving ? random() % 110 + 32 : random() % 180 + 48;
                int rise = moving ? -(random() % 220 + 400) : -(random() % 260 + 500);
                int spread = moving ? random() % 80 + 100 : random() % 100 + 120;
                pass.Allocate(new Ff7BattlePrimaryWindSpiral(new(center.X, 0, center.Z, size), (short)((cursor + index) << 6), turn, radius, rise, spread) { Owner = controller.Owner });
            }
        }
        if (age < 8)
        {
            pass.StageRed = 0;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
        }
        pass.StageTransparency = (short)(age >= 60 ? 0 : age < 8 ? age << 8 : 2048 - Math.Max(0, age - 48) * 170);
        if (age == 55)
        {
            pass.ContactMask(controller.Targets);
        }
        if (path is { } travel)
        {
            path = AdvanceCloudPath(travel, out center);
        }
        pass.WindCenter = center;
        return age >= 60 ? null : controller with { Center = center, Path = path, Cursor = cursor, Age = age + 1 };
    }

    private static Ff7BattleCloudPath AdvanceCloudPath(Ff7BattleCloudPath travel, out Ff7BattleCloudCenter center)
    {
        Ff7BattleCloudCenter next = new((short)(travel.Center.X + travel.Step.X), (short)(travel.Center.Z + travel.Step.Z));
        int wave = (travel.Speed << 3) * Ff7BattleSearchScopeEffect.Sine(travel.Phase) >> 12;
        center = new((short)(next.X + (travel.Side.X * wave >> 12)), (short)(next.Z + (travel.Side.Z * wave >> 12)));
        return travel with { Center = next, Phase = (short)(travel.Phase + travel.PhaseStep) };
    }

    private static Ff7BattleCloudSprite PullCloudSprite(Ff7BattleCloudSprite sprite, Ff7BattleCloudCenter center)
    {
        (short dx, short dy, short dz) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(center.X - sprite.X, -sprite.Y, center.Z - sprite.Z), out int squared);
        int distance = (int)Math.Sqrt(squared) >> 5;
        return sprite with { X = (short)(sprite.X + (dx * distance >> 12)), Y = (short)(sprite.Y + (dy * distance >> 12)), Z = (short)(sprite.Z + (dz * distance >> 12)) };
    }

    private static Ff7BattlePrimaryCallback? AdvanceWindSpiral(Ff7BattlePrimaryWindSpiral spiral, PrimaryPass pass)
    {
        (short dx, _, short dz) = Ff7BattleEffectMatrix.RotateYxzRight(new(0, spiral.Angle, 0));
        Ff7BattleCloudSprite origin = spiral.Origin;
        Ff7BattleCloudSprite sprite = origin with { X = (short)(origin.X + (dx * spiral.Radius / 4096)), Z = (short)(origin.Z + (dz * spiral.Radius / 4096)) };
        pass.Emit(new Ff7BattlePrimaryWindSpiralDraw(sprite, spiral.Age));
        if (spiral.Age == 11)
        {
            return null;
        }
        return spiral with
        {
            Age = spiral.Age + 1,
            Origin = origin with { Y = (short)(origin.Y + spiral.Rise), Scale = (short)(origin.Scale + (origin.Scale >> 8)) },
            Angle = (short)(spiral.Angle - spiral.Turn),
            Radius = spiral.Radius + spiral.Spread,
            Spread = spiral.Spread + (spiral.Spread >> 4)
        };
    }
}
