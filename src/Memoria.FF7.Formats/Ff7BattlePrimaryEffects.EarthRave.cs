using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryEarthRaveController(int Source, ImmutableArray<byte> Rows, ImmutableArray<short> Damage, Ff7BattleParticlePoint Root = default, Ff7BattleParticlePoint Position = default, Ff7BattleParticlePoint Aim = default, Ff7BattleParticlePoint Step = default, short Yaw = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEarthRaveBurst(int Row, int Damage, Ff7BattleParticlePoint Position, ImmutableArray<Ff7BattleEarthRaveParticle> Particles) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEarthRaveShard(Ff7BattleHomingVector Position, Ff7BattleHomingVector Direction, int Speed, int ScaleX, int ScaleY) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEarthRaveModel(int Resource, Ff7BattleParticlePoint Position, int Velocity, BattleRotationWords Rotation, BattleRotationWords Spin, int Scale, int Shrink = 0) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleEarthRaveParticle(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity, int Gravity, int Scale, int Frame = 0);
public sealed record Ff7BattlePrimaryEarthRaveDraw(int Resource, Ff7BattleParticlePoint Position, int Scale = 4096, int Frame = 0, byte Weight = 255, BattleRotationWords Rotation = default, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw
{
    public ImmutableArray<Ff7BattleEarthRaveParticle> Particles { get; init; } = [];
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleEarthRave(Ff7BattlePrimaryState state, int source, ImmutableArray<byte> rows, ImmutableArray<short> damage)
    {
        if (rows.IsDefaultOrEmpty || rows.Length != 5 || damage.IsDefaultOrEmpty || damage.Length != rows.Length)
        {
            throw new InvalidDataException("FFVII Earth Rave requires five attack rows and their popup values.");
        }
        return ScheduleWithRelease(state, new Ff7BattlePrimaryEarthRaveController(source, rows, damage));
    }

    private static Ff7BattlePrimaryCallback? ExecuteEarthRave(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        return callback switch
        {
            Ff7BattlePrimaryEarthRaveController controller => AdvanceEarthRave(controller, pass),
            Ff7BattlePrimaryEarthRaveBurst burst => AdvanceEarthRaveBurst(burst, pass),
            Ff7BattlePrimaryEarthRaveShard shard => AdvanceEarthRaveShard(shard, pass),
            Ff7BattlePrimaryEarthRaveModel model => AdvanceEarthRaveModel(model, pass),
            _ => throw new InvalidDataException("FFVII Earth Rave has an unknown callback.")
        };
    }

    private static Ff7BattlePrimaryCallback? AdvanceEarthRave(Ff7BattlePrimaryEarthRaveController controller, PrimaryPass pass)
    {
        ReadOnlySpan<byte> approaches = [0, 40, 58, 74, 93];
        ReadOnlySpan<byte> hits = [36, 50, 66, 89, 109];
        ReadOnlySpan<byte> soundTimes = [31, 36, 50, 66, 80, 89, 105, 109];
        ReadOnlySpan<ushort> sounds = [344, 109, 109, 141, 399, 152, 399, 152];
        Ff7BattlePrimaryContext context = pass.Context!;
        int age = controller.Age;
        int source = controller.Source;
        Ff7BattleParticlePoint root = controller.Root;
        Ff7BattleParticlePoint point = controller.Position;
        Ff7BattleParticlePoint aim = controller.Aim;
        Ff7BattleParticlePoint step = controller.Step;
        short yaw = controller.Yaw;
        int red = Math.Min(16, Math.Min(age, 135 - age)) * 3;
        if (red > 0)
        {
            pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw((byte)red, 0, 0));
        }
        int row = approaches.IndexOf((byte)age);
        if (row >= 0)
        {
            int target = controller.Rows[row];
            Vector3 joint = context.JointPoint!(target, 0);
            int distance = context.CollisionRadius(source) + context.CollisionRadius(target);
            int angle;
            if (row == 0)
            {
                Vector3 start = context.ActorRoot!(source);
                Vector3 end = context.ActorRoot(target);
                point = root = new((short)start.X, (short)start.Y, (short)start.Z);
                angle = Ff7BattleEffectMatrix.ProjectileYaw(Ff7BattleBraverPoint.At(start), Ff7BattleBraverPoint.At(end));
                int facing = 2048 - angle;
                aim = new((short)(joint.X - (SilkSine(facing) * distance >> 12)), root.Y, (short)(joint.Z + (SilkCosine(facing) * distance >> 12)));
            }
            else
            {
                angle = context.ActorHomeYaw!(target);
                point = new((short)(joint.X + (SilkSine(angle) * distance >> 12)), root.Y, (short)(joint.Z - (SilkCosine(angle) * distance >> 12)));
            }
            yaw = (short)(angle + 2048);
        }
        if (age == 15)
        {
            Ff7BattleHomingVector direction = Ff7BattleHomingVector.Direction(aim.X - point.X, 0, aim.Z - point.Z, out _);
            step = new((short)(direction.X * 50 >> 12), 0, (short)(direction.Z * 50 >> 12));
        }
        if (age == 21 || age == 114)
        {
            Ff7BattleParticlePoint end = age == 21 ? aim : root;
            Ff7BattleBraverPoint delta = Ff7BattleEffectMatrix.ProjectileStep(new(point.X, point.Y, point.Z), new(end.X, end.Y, end.Z), age == 21 ? 3 : 8);
            step = new(delta.X, delta.Y, delta.Z);
        }
        if (age is >= 15 and < 24 or >= 114 and < 122)
        {
            point = new((short)(point.X + step.X), point.Y, (short)(point.Z + step.Z));
        }
        if (age >= 122)
        {
            point = root;
        }
        int hit = hits.IndexOf((byte)age);
        int sound = soundTimes.IndexOf((byte)age);
        if (hit >= 0 || sound >= 0)
        {
            Ff7BattleBraverPoint anchor = Ff7BattleBraverPoint.At(context.JointPoint!(source, 10));
            if (hit >= 0)
            {
                pass.TargetReactions.Add(new(controller.Rows[hit], false) { Row = (byte)hit });
                pass.Allocate(new Ff7BattlePrimaryEarthRaveBurst(hit, controller.Damage[hit], new(anchor.X, anchor.Y, anchor.Z), []) { Owner = controller.Owner });
            }
            if (sound >= 0)
            {
                pass.PositionedSounds.Add(new(sounds[sound], -1, 64, Point: anchor));
            }
        }
        if (age is 24 or 40 or 58 or 64 or 74 or 93 or 108 or 114 or 122)
        {
            LaunchFootDust(pass, source);
        }
        WriteLimitPlacement(pass, source, point, yaw);
        return age == 135 ? null : controller with { Age = age + 1, Root = root, Position = point, Aim = aim, Step = step, Yaw = yaw };
    }

    private static Ff7BattlePrimaryCallback? AdvanceEarthRaveBurst(Ff7BattlePrimaryEarthRaveBurst burst, PrimaryPass pass)
    {
        int age = burst.Age;
        int row = burst.Row;
        Ff7BattleParticlePoint point = burst.Position;
        Func<int> random = pass.Context!.NextCrt;
        if (age == 0 && row >= 3 && burst.Damage >= 0)
        {
            int scale = (1300 + (row - 2) * 200) * 4096 / 1000;
            BattleRotationWords yaw = new(0, (short)(random() % 4096), 0);
            BattleRotationWords angular = new(0, (short)(240 + random() % 220), 0);
            pass.Allocate(new Ff7BattlePrimaryEarthRaveModel(10, point with { Y = 0 }, 0, yaw, angular, scale, scale / 7) { Owner = burst.Owner });
            for (int i = 0; i < row + 8; i++)
            {
                short x = (short)(point.X + random() % 1800 - 900);
                short y = (short)(-70 - (row - 2) * 30 - random() % 780);
                short z = (short)(point.Z + random() % 1800 - 900);
                int velocity = -16 - (row - 2) * 10 - random() % 98;
                short angle = (short)(random() % 4096);
                BattleRotationWords spin = new((short)(96 + random() % 72), 0, (short)(74 + random() % 128));
                int size = (200 + row * 16) * 4096 / 600;
                int radius = size * (1280 + random() % 2560) >> 12;
                int resource = 2 + random() % 4;
                pass.Allocate(new Ff7BattlePrimaryEarthRaveModel(resource, new(x, y, z), velocity, new(angle, 0, angle), spin, radius) { Owner = burst.Owner });
            }
        }
        if (age == 1 && row >= 2 && burst.Damage >= 0)
        {
            for (int i = 0; i < 12; i++)
            {
                int speed = 68 + random() % 280;
                Ff7BattleHomingVector direction = Ff7BattleHomingVector.Direction(random() % 4096 - 2048, random() % 4096 - 2048, random() % 4096 - 2048, out _);
                int size = 9600 * (2560 + random() % 1536) >> 12;
                pass.Allocate(new Ff7BattlePrimaryEarthRaveShard(new(point.X, point.Y, point.Z), direction, speed, size, size) { Owner = burst.Owner });
            }
        }
        if (!burst.Particles.IsEmpty)
        {
            pass.Emit(new Ff7BattlePrimaryEarthRaveDraw(1, point) { Particles = burst.Particles });
        }
        if (age == 20)
        {
            return null;
        }
        if (age > 1 && burst.Particles.IsEmpty)
        {
            return burst with { Age = age + 1 };
        }
        ImmutableArray<Ff7BattleEarthRaveParticle>.Builder next = ImmutableArray.CreateBuilder<Ff7BattleEarthRaveParticle>(burst.Particles.Length + (age < 2 ? 12 : 0));
        foreach (Ff7BattleEarthRaveParticle particle in burst.Particles)
        {
            Ff7BattleParticlePoint p = particle.Position;
            Ff7BattleParticlePoint v = particle.Velocity;
            Ff7BattleParticlePoint moved = new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z));
            if (moved.Y <= 0 && particle.Frame < 15)
            {
                next.Add(new(moved, v with { Y = (short)(v.Y + particle.Gravity) }, particle.Gravity + (particle.Gravity >> 4), particle.Scale - 64, particle.Frame + 1));
            }
        }
        if (age < 2)
        {
            bool large = row > 0 && burst.Damage > 0;
            for (int i = 0; i < 12; i++)
            {
                Ff7BattleParticlePoint start = new(Offset(point.X), Offset(point.Y), Offset(point.Z));
                int angle = random() % 4096;
                int radius = large ? 140 + random() % 190 : 70 + random() % 90;
                short y = (short)(large ? -120 - random() % 270 : -60 - random() % 140);
                Ff7BattleParticlePoint velocity = new((short)-(SilkSine(angle) * radius >> 12), y, (short)(SilkCosine(angle) * radius >> 12));
                int gravity = large ? 16 + random() % 20 : 8 + random() % 10;
                int size = large ? 1536 + random() % 2304 - age * 512 : 1024 + random() % 1792 - age * 384;
                next.Add(new(start, velocity, gravity, 6144 * size >> 12));
            }
        }
        return burst with { Age = age + 1, Particles = next.DrainToImmutable() };

        short Offset(short value) => (short)(value + random() % 200 - 100);
    }

    private static Ff7BattlePrimaryCallback? AdvanceEarthRaveShard(Ff7BattlePrimaryEarthRaveShard shard, PrimaryPass pass)
    {
        Ff7BattleHomingVector vertical = new(0, -4096, 0);
        int angle = vertical.AngleTo(shard.Direction, out Ff7BattleHomingVector axis);
        Ff7BattleHomingVector right = Ff7BattleHomingVector.Axis(axis, angle, out Ff7BattleHomingVector up, out Ff7BattleHomingVector forward);
        Ff7BattleSearchScopeBasis basis = new(Scaled(right, shard.ScaleX), Scaled(up, shard.ScaleY), Scaled(forward, shard.ScaleX));
        Ff7BattleHomingVector p = shard.Position;
        pass.Emit(new Ff7BattlePrimaryEarthRaveDraw(0, new((short)p.X, (short)p.Y, (short)p.Z), Frame: shard.Age, Basis: basis));
        return shard.Age == 15 ? null : shard with
        {
            Age = shard.Age + 1,
            Position = p.Move(shard.Direction, shard.Speed),
            Speed = shard.Speed - (shard.Speed >> 4),
            ScaleY = shard.ScaleY + (shard.ScaleY >> 4)
        };

        static Ff7BattleBraverPoint Scaled(Ff7BattleHomingVector vector, int scale) => new((short)(vector.X * scale / 4096), (short)(vector.Y * scale / 4096), (short)(vector.Z * scale / 4096));
    }

    private static Ff7BattlePrimaryCallback? AdvanceEarthRaveModel(Ff7BattlePrimaryEarthRaveModel model, PrimaryPass pass)
    {
        int age = model.Age;
        bool cone = model.Resource == 10;
        int fade = cone ? 0 : Math.Max(0, age - 10);
        int resource = !cone && age >= 10 ? model.Resource + 4 : model.Resource;
        pass.Emit(new Ff7BattlePrimaryEarthRaveDraw(resource, model.Position, model.Scale, age, ExpandEffectBrightness(128 - fade * 21), model.Rotation));
        if (age == (cone ? 8 : 16) || model.Scale < model.Shrink)
        {
            return null;
        }
        BattleRotationWords rotation = new((short)(model.Rotation.X + model.Spin.X), (short)(model.Rotation.Y + model.Spin.Y), (short)(model.Rotation.Z + model.Spin.Z));
        return model with
        {
            Age = age + 1,
            Position = model.Position with { Y = (short)(model.Position.Y + model.Velocity) },
            Velocity = model.Velocity + model.Velocity / 7,
            Rotation = rotation,
            Spin = model.Spin with { Y = (short)(model.Spin.Y - (model.Spin.Y >> 5)) },
            Scale = model.Scale - model.Shrink,
            Shrink = model.Shrink - (model.Shrink >> 4)
        };
    }
}
