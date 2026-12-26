using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimarySledFangController(int Source, int Target, bool Blood, Ff7BattleParticlePoint Point = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySledFangTrail(int Source, bool Blood, bool Outer, int Angle, Ff7BattleParticlePoint[] Points) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySledFangLayer(int Source, int Resource, Ff7BattleFangSprite[] Sprites) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySledFangDraw(int Resource, int Frame, short Yaw, Ff7BattleFangSprite[]? Sprites = null, Ff7BattleParticlePoint[]? Points = null, int Angle = 0, bool Blood = false, bool Outer = false) : Ff7BattlePrimaryDraw;

public readonly record struct Ff7BattleFangSprite(Ff7BattleParticlePoint Point, Ff7BattleParticlePoint Velocity, int Scale);

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleSledFang(Ff7BattlePrimaryState state, int source, ushort targets, bool blood, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleWithRelease(state, new Ff7BattlePrimarySledFangController(source, BitOperations.TrailingZeroCount(targets), blood) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteSledFang(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        if (callback is Ff7BattlePrimarySledFangController controller)
        {
            return AdvanceSledFang(controller, pass, context);
        }
        if (callback is Ff7BattlePrimarySledFangTrail trail)
        {
            return AdvanceFangTrail(trail, pass, context);
        }

        Ff7BattlePrimarySledFangLayer layer = (Ff7BattlePrimarySledFangLayer)callback;
        int age = layer.Age;
        bool smoke = layer.Resource == 0;
        pass.Emit(new Ff7BattlePrimarySledFangDraw(layer.Resource, smoke ? age : age / 4, context.ActorRotation(layer.Source).Y, layer.Sprites));
        if (age == (smoke ? 7 : 11))
        {
            return null;
        }
        Ff7BattleFangSprite[] next = new Ff7BattleFangSprite[layer.Sprites.Length];
        for (int i = 0; i < next.Length; i++)
        {
            Ff7BattleFangSprite sprite = layer.Sprites[i];
            Ff7BattleParticlePoint p = sprite.Point;
            Ff7BattleParticlePoint v = sprite.Velocity;
            next[i] = new(new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z)), new(Slow(v.X), Slow(v.Y), Slow(v.Z)), sprite.Scale);
        }
        return layer with { Age = age + 1, Sprites = next };

        static short Slow(int value) => (short)(value - (value >> 4));
    }

    private static Ff7BattlePrimarySledFangController? AdvanceSledFang(Ff7BattlePrimarySledFangController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = controller.Age;
        int source = controller.Source;
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Sled Fang requires actor joints.");
        Ff7BattleParticlePoint point = controller.Point;
        if (age == 0)
        {
            Vector3 position = joint(controller.Target, 0);
            point = new((short)position.X, (short)position.Y, (short)position.Z);
        }
        if (age == 12 || age == 21 && controller.Blood)
        {
            bool outer = age == 21;
            for (int i = 0; i < 3; i++)
            {
                int angle = i * 1360 + (outer ? 1000 : 0);
                pass.Allocate(new Ff7BattlePrimarySledFangTrail(source, controller.Blood, outer, angle, [FangPosition(joint(source, 10))]) { Owner = controller.Owner });
            }
            if (!outer)
            {
                pass.PositionedSounds.Add(new(390, -1, 64));
            }
        }
        if (age == 27)
        {
            point = point with { Y = (short)joint(source, 0).Y };
            pass.PositionedSounds.Add(new(419, -1, 64, Point: new(point.X, point.Y, point.Z)));
        }
        if (age >= 27 && age <= (controller.Blood ? 31 : 29))
        {
            short yaw = context.ActorRotation(source).Y;
            if (controller.Blood && age > 27)
            {
                SpawnFangSprites(0, 4);
            }
            if (age <= 29)
            {
                SpawnFangSprites(1, controller.Blood ? 11 : 8);
            }

            void SpawnFangSprites(int resource, int count)
            {
                Ff7BattleFangSprite[] sprites = new Ff7BattleFangSprite[count];
                for (int i = 0; i < count; i++)
                {
                    sprites[i] = CreateFangSprite(point, yaw, resource == 0, context.NextCrt);
                }
                pass.Allocate(new Ff7BattlePrimarySledFangLayer(source, resource, sprites) { Owner = controller.Owner });
            }
        }
        return age == (controller.Blood ? 41 : 33) ? null : controller with { Age = age + 1, Point = point };
    }

    private static Ff7BattleParticlePoint FangPosition(Vector3 point) => new((short)point.X, -380, (short)point.Z);

    private static Ff7BattlePrimarySledFangTrail? AdvanceFangTrail(Ff7BattlePrimarySledFangTrail trail, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = trail.Age;
        int fade = trail.Outer ? 7 : 16;
        int step = age < (trail.Outer ? 2 : 10) ? 2 : 4;
        int length = Math.Min(trail.Outer ? 16 : 23, 23 - Math.Max(0, age - fade) * 2);
        Ff7BattleParticlePoint[] points = new Ff7BattleParticlePoint[Math.Min(length, trail.Points.Length + step)];
        Ff7BattleParticlePoint last = trail.Points[0];
        Ff7BattleParticlePoint current = FangPosition(context.JointPoint!(trail.Source, 10));
        Ff7BattleParticlePoint middle = Half(current, last);
        points[0] = current;
        points[step / 2] = middle;
        if (step == 4)
        {
            points[1] = Half(current, middle);
            points[3] = Half(middle, last);
        }
        Array.Copy(trail.Points, 0, points, step, points.Length - step);
        pass.Emit(new Ff7BattlePrimarySledFangDraw(2, age, context.ActorRotation(trail.Source).Y, Points: points, Angle: trail.Angle, Blood: trail.Blood, Outer: trail.Outer));
        return age == (trail.Outer ? 16 : 24) ? null : trail with { Age = age + 1, Points = points };

        static Ff7BattleParticlePoint Half(Ff7BattleParticlePoint a, Ff7BattleParticlePoint b) => new((short)((a.X + b.X) >> 1), -380, (short)((a.Z + b.Z) >> 1));
    }

    private static Ff7BattleFangSprite CreateFangSprite(Ff7BattleParticlePoint p, short yaw, bool smoke, Func<int> random)
    {
        Vector3 direction = new((random() & 4095) - 2048, smoke ? 0 : (random() & 4095) - 2048, smoke ? random() & 2047 : -2048 - (random() & 2047));
        (short x, short y, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(direction, out _);
        (short cos, _, short negativeSin) = Ff7BattleEffectMatrix.RotateYxzRight(new(0, yaw, 0));
        int dx = (x * cos - z * negativeSin) / 4096;
        int dz = (x * negativeSin + z * cos) / 4096;
        int distance = smoke ? 768 + random() % 1536 : random() % 260;
        int speed = smoke ? 100 + random() % 160 : 290 + random() % 120;
        Ff7BattleParticlePoint position = new((short)(p.X + (dx * distance >> 12)), smoke ? (short)-80 : (short)(p.Y + (y * distance >> 12)), (short)(p.Z + (dz * distance >> 12)));
        Ff7BattleParticlePoint velocity = smoke
            ? new((short)(negativeSin * speed >> 12), 0, (short)(-cos * speed >> 12))
            : new((short)(dx * speed >> 12), (short)(y * speed >> 12), (short)(dz * speed >> 12));
        int scale = (smoke ? 9011 : 3549) * ((smoke ? 2560 : 3072) + random() % 3072) >> 12;
        return new(position, velocity, scale);
    }

    public static (Ff7BattleParticlePoint Left, Ff7BattleParticlePoint Right) SledFangEdge(Ff7BattlePrimarySledFangDraw draw, int index)
    {
        ReadOnlySpan<short> profile = draw.Outer
            ? [0, 0, 64, 50, 96, 150, 128, 270, 148, 340, 168, 400, 180, 450, 198, 490, 208, 520, 216, 540, 224, 565, 228, 580, 240, 605, 255, 625, 270, 645, 285, 665]
            : [0, 0, 128, 100, 148, 180, 168, 240, 180, 290, 198, 330, 208, 370, 216, 400, 224, 410, 224, 420, 224, 425, 224, 420, 220, 415, 210, 410, 200, 405, 190, 400, 175, 395, 155, 390, 135, 385, 110, 380, 80, 375, 65, 370, 50, 365];
        Ff7BattleParticlePoint anchor = draw.Points![index];
        int depth = draw.Outer ? -800 : -600;
        if (index == 0)
        {
            (short cx, _, short nz) = Ff7BattleEffectMatrix.RotateYxzRight(new(0, draw.Yaw, 0));
            Ff7BattleParticlePoint tip = new((short)(anchor.X + (-nz * depth >> 12)), anchor.Y, (short)(anchor.Z + (cx * depth >> 12)));
            return (tip, tip);
        }

        int angle = draw.Angle + draw.Frame * (draw.Outer ? -144 : -48) + index * (draw.Outer ? 82 : 64);
        int width = profile[2 * index];
        int height = -(draw.Outer ? 300 : 120) - profile[2 * index + 1];
        return (Edge(angle + width), Edge(angle - width));

        Ff7BattleParticlePoint Edge(int roll)
        {
            Matrix4x4 rotation = Ff7BattleEffectMatrix.ScaledYxzMatrix(new(0, draw.Yaw, (short)roll), 4096);
            Vector3 offset = Vector3.TransformNormal(new(0, height, depth), rotation);
            return new((short)(anchor.X + (int)offset.X), (short)(anchor.Y + (int)offset.Y), (short)(anchor.Z + (int)offset.Z));
        }
    }
}
