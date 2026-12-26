using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public static partial class Ff7BattlePrimaryEffects
{
    private static void LaunchOmnislashSmoke(PrimaryPass pass, Ff7BattleParticlePoint origin, int count, int speed, short vertical)
    {
        Func<int> random = pass.Context!.NextCrt;
        ImmutableArray<Ff7BattleOmnislashSprite>.Builder sprites = ImmutableArray.CreateBuilder<Ff7BattleOmnislashSprite>(count);
        for (int i = 0; i < count; i++)
        {
            int angle = random() & 4095;
            Ff7BattleParticlePoint step = new((short)(SilkSine(angle) * speed >> 12), vertical, (short)(SilkCosine(angle) * speed >> 12));
            sprites.Add(new(origin, step, (short)(4096 + random() % 6144)));
        }
        pass.Allocate(new Ff7BattlePrimaryOmnislashSpray(sprites.MoveToImmutable()));
    }

    private static Ff7BattlePrimaryCallback? AdvanceOmnislashSpray(Ff7BattlePrimaryOmnislashSpray spray, PrimaryPass pass)
    {
        bool hit = spray.Hit;
        pass.Emit(new Ff7BattlePrimaryOmnislashSpriteDraw(hit ? 12 : 13, spray.Age, spray.Particles));
        if (spray.Age == 7)
        {
            return null;
        }
        if (hit)
        {
            return spray with { Age = spray.Age + 1 };
        }
        ImmutableArray<Ff7BattleOmnislashSprite>.Builder sprites = ImmutableArray.CreateBuilder<Ff7BattleOmnislashSprite>(spray.Particles.Length);
        foreach (Ff7BattleOmnislashSprite sprite in spray.Particles)
        {
            Ff7BattleParticlePoint v = sprite.Step;
            Ff7BattleParticlePoint p = sprite.Point;
            Ff7BattleParticlePoint point = new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z));
            sprites.Add(new(point, new((short)(v.X * 3 / 4), (short)(v.Y * 3 / 4), (short)(v.Z * 3 / 4)), sprite.Scale));
        }
        return spray with { Age = spray.Age + 1, Particles = sprites.MoveToImmutable() };
    }

    private static ImmutableArray<Ff7BattleOmnislashLine> OmnislashSpokes(Ff7BattleParticlePoint point, int row, BattleRotationWords rotation, Func<int> random)
    {
        int count = row == 14 ? 30 : row < 2 ? 0 : Math.Min(24, 4 + 2 * row);
        if (count == 0)
        {
            return [];
        }
        ImmutableArray<Ff7BattleOmnislashLine>.Builder lines = ImmutableArray.CreateBuilder<Ff7BattleOmnislashLine>(count);
        for (int i = 0; i < count; i++)
        {
            int distance = (row == 14 ? 400 : 200) + random() % 200;
            int angle = row == 14 ? 0 : i * (4096 / count);
            if (row == 14)
            {
                rotation = new((short)(random() & 4095), (short)(random() & 4095), 0);
            }
            int x = SilkSine(angle) * distance >> 12;
            int z = SilkCosine(angle) * distance >> 12;
            Matrix4x4 basis = Ff7BattleEffectMatrix.ScaledYxzMatrix(rotation, 4096);
            Vector3 direction = Vector3.TransformNormal(new(x, 0, z), basis);
            int scale = row == 14 ? 24576 + (random() & 8191) : 8192 + random() % 24576;
            lines.Add(new(point, OmnislashPoint(direction), scale));
        }
        return lines.MoveToImmutable();
    }

    private static Ff7BattlePrimaryCallback? AdvanceOmnislashBurst(Ff7BattlePrimaryOmnislashBurst burst, PrimaryPass pass)
    {
        int age = burst.Age;
        int row = burst.Row;
        bool final = row == 14;
        int duration = final ? 15 : row >= 4 ? 16 : 10;
        if (age < (final ? 7 : Math.Min(5, 3 + row / 4)))
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            int radius = Math.Max(1, context.UnscaledRadius(burst.Target));
            Ff7BattleParticlePoint center = OmnislashPoint(context.JointPoint!(burst.Target, 0));
            short Jitter(short value) => (short)(value + 2 * (context.NextCrt() % radius) - radius);
            Ff7BattleParticlePoint point = new(Jitter(center.X), Jitter(center.Y), Jitter(center.Z));
            Ff7BattleOmnislashSprite hit = new(point, default, (short)(final ? 12288 : 8192 + row * 256));
            pass.Allocate(new Ff7BattlePrimaryOmnislashSpray([hit], Hit: true));
        }
        int growth = burst.Growth;
        if (age < (final ? 15 : 10))
        {
            int size = (final ? 12288 : 6144 + row * 256) * growth / 100;
            for (int i = 0; i < (final ? 4 : 1); i++)
            {
                BattleRotationWords rotation = final ? new(0, 0, (short)(i * 512)) : burst.Rotation;
                pass.Emit(new Ff7BattlePrimaryOmnislashModelDraw(final ? 1 : 0, burst.Point, size, rotation, age * (4096 / (final ? 15 : 10))));
            }
            growth += (100 - growth) / (final ? 6 : 4);
        }
        if (age < 10 && !burst.Lines.IsEmpty)
        {
            pass.Emit(new Ff7BattlePrimaryOmnislashLinesDraw(3, age, burst.Lines));
        }
        if (!final && row >= 4)
        {
            int size = (row == 4 ? 16384 : row == 5 ? 24576 : 32512) * SilkSine(age * 64) >> 12;
            pass.Emit(new Ff7BattlePrimaryOmnislashModelDraw(9, burst.Point with { Y = 0 }, size, new(0, (short)(age * 128), 0), age << 8, 4096));
        }
        if (row >= 5 && age < 8)
        {
            pass.Emit(new Ff7BattlePrimaryOmnislashModelDraw(4, burst.Point, 12288 + Math.Min(age, 2) * 8192, Fade: Math.Max(0, age - 2) * 680));
        }
        return age + 1 == duration ? null : burst with { Age = age + 1, Growth = growth };
    }

    private static Ff7BattlePrimaryCallback? AdvanceOmnislashLayer(Ff7BattlePrimaryOmnislashLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        if (layer.Resource == 8)
        {
            int size = layer.Scale * SilkSine(age * 64) >> 12;
            int fade = 4096 - SilkSine(age * 128);
            pass.Emit(new Ff7BattlePrimaryOmnislashModelDraw(8, layer.Point, size, new(0, (short)(age * 128), 0), fade, 4096));
            LaunchOmnislashSmoke(pass, layer.Point, 1, 600, -100);
            return age == 15 ? null : layer with { Age = age + 1 };
        }
        int pulse = SilkSine(age * 256);
        int width = 32512 * pulse >> 12;
        pass.Emit(new Ff7BattlePrimaryOmnislashModelDraw(layer.Resource, layer.Point, width, layer.Rotation, layer.Resource == 10 ? 4096 - pulse : 0, layer.Resource == 10 ? layer.Scale : 8192, 8192));
        return age == 7 ? null : layer with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceOmnislashStream(Ff7BattlePrimaryOmnislashStream stream, PrimaryPass pass)
    {
        int age = stream.Age;
        if (age < 85)
        {
            pass.Emit(new Ff7BattlePrimaryOmnislashSpriteDraw(14, age, []));
        }
        // The separate line pool runs before its emitter. Fresh streaks first draw on the next pass.
        if (!stream.Lines.IsEmpty)
        {
            pass.Emit(new Ff7BattlePrimaryOmnislashLinesDraw(11, age, stream.Lines));
        }
        int start = 0;
        while (start < stream.Lines.Length && stream.Lines[start].Age == 11)
        {
            start++;
        }
        int spawn = age < 85 ? 8 - (SilkSine(1024 + age * 14) * 8 >> 12) : 0;
        int count = stream.Lines.Length - start + spawn;
        if (count == 0)
        {
            return age >= 85 ? null : stream with { Age = age + 1, Lines = [] };
        }
        if (count > 200)
        {
            throw new InvalidDataException("Omnislash exceeded the original streak pool.");
        }
        ImmutableArray<Ff7BattleOmnislashLine>.Builder lines = ImmutableArray.CreateBuilder<Ff7BattleOmnislashLine>(count);
        for (int i = start; i < stream.Lines.Length; i++)
        {
            Ff7BattleOmnislashLine line = stream.Lines[i];
            lines.Add(line with { Age = (byte)(line.Age + 1) });
        }
        Func<int> random = pass.Context!.NextCrt;
        for (int i = 0; i < spawn; i++)
        {
            short yaw = (short)(random() & 4095);
            int distance = 500 + random() % 500;
            Ff7BattleParticlePoint p = new((short)(SilkCosine(yaw) * distance >> 12), (short)(-1000 + (SilkSine(yaw) * distance >> 12)), 14000);
            lines.Add(new(p, new(0, 80, -1200), 2048 + age * 120, yaw));
        }
        return stream with { Age = age + 1, Lines = lines.MoveToImmutable() };
    }
}
