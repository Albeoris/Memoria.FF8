using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryKnightsShatter(Ff7BattleSummonSpace Space) : Ff7BattlePrimaryCallback
{
    public Ff7BattleKnightsImpulse[] Impulses { get; init; } = [];
}

public readonly record struct Ff7BattleKnightsImpulse(short Speed, BattleRotationWords Rotation, byte Shrink, BattleRotationWords Spin);

public readonly record struct Ff7BattleKnightsFace(Vector3 A, Vector3 B, Vector3 C, Vector3 Center, Ff7BattleParticlePoint Normal)
{
    public static Ff7BattleKnightsFace Create(Vector3 a, Vector3 b, Vector3 c, Vector3 center)
    {
        Vector3 cross = Vector3.Cross(a - b, b - c);
        int x = (int)cross.X;
        int y = (int)cross.Y;
        int z = (int)cross.Z;
        while (Math.Abs(x) > 16384 || Math.Abs(y) > 16384 || Math.Abs(z) > 16384)
        {
            x >>= 1;
            y >>= 1;
            z >>= 1;
        }
        var normal = Ff7BattleSearchScopeEffect.NormalizeComponents(new(x, y, z), out _);
        return new(a - center, b - center, c - center, center, new(normal.X, normal.Y, normal.Z));
    }
}

public readonly record struct Ff7BattleKnightsShard(Ff7BattleParticlePoint Position, BattleRotationWords Rotation, int Scale, int Intensity)
{
    public Matrix4x4 Matrix(bool released)
    {
        var (x, y, z) = Ff7BattleEffectMatrix.RotateXyzAxes(Rotation);
        int sx = released ? Scale : 4096;
        int sz = released ? 4096 : Scale;
        return new(
            x.X * sx / 4096 / 4096f, x.Y * sx / 4096 / 4096f, x.Z * sx / 4096 / 4096f, 0,
            y.X / 4096f, y.Y / 4096f, y.Z / 4096f, 0,
            z.X * sz / 4096 / 4096f, z.Y * sz / 4096 / 4096f, z.Z * sz / 4096 / 4096f, 0,
            Position.X, Position.Y, Position.Z, 1);
    }
}

public sealed record Ff7BattlePrimaryKnightsShatterDraw(Ff7BattleSummonSpace Space, int Age, Ff7BattleKnightsImpulse[] Impulses) : Ff7BattlePrimaryDraw
{
    public byte Flash => (byte)((4096 - Math.Max(0, Age - 30) * 4096 / 45) >> 5);

    public Ff7BattleKnightsShard Pose(int index, in Ff7BattleKnightsFace face)
    {
        var impulse = Impulses[index];
        int x = (int)face.Center.X;
        int y = (int)face.Center.Y;
        int z = (int)face.Center.Z;
        int delay = (y + 12300) * 25 / 24600;
        int crack = 25 - delay;
        int turns = Math.Clamp(Math.Min(Age, crack) - Math.Max(0, crack - 4) + 1, 0, 5);
        int flight = Math.Max(0, Age - 30 - delay);
        if (flight > 0)
        {
            int dx = face.Normal.X * impulse.Speed >> 12;
            int dy = face.Normal.Y * impulse.Speed >> 12;
            int dz = face.Normal.Z * impulse.Speed >> 12;
            for (int i = 0; i < flight; i++)
            {
                x += dx;
                y += dy;
                z += dz;
                dx = dx * 3840 >> 12;
                dy = (dy * 3840 >> 12) - 10;
                dz = dz * 3840 >> 12;
            }
        }
        BattleRotationWords rotation = new(
            (short)(impulse.Rotation.X * turns + impulse.Spin.X * flight),
            (short)(impulse.Rotation.Y * turns + impulse.Spin.Y * flight),
            (short)(impulse.Rotation.Z * turns + impulse.Spin.Z * flight));
        return new(new((short)x, (short)y, (short)z), rotation, 4096 - impulse.Shrink * turns, Math.Max(0, 255 - flight * 256 / 30));
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryKnightsShatter? ExecuteKnightsShatter(Ff7BattlePrimaryKnightsShatter shatter, PrimaryPass pass)
    {
        const int faceCount = 244;
        int age = shatter.Age;
        var impulses = shatter.Impulses;
        if (age == 0)
        {
            var random = pass.Context!.NextCrt;
            impulses = new Ff7BattleKnightsImpulse[faceCount];
            for (int i = 0; i < impulses.Length; i++)
            {
                short speed = (short)(1000 + random() % 500);
                BattleRotationWords rotation = new((short)((random() & 15) - 8), (short)((random() & 15) - 8), (short)((random() & 15) - 8));
                impulses[i] = new(speed, rotation, (byte)(4 + random() % 20), default);
            }
        }
        if (age == 30)
        {
            var random = pass.Context!.NextCrt;
            impulses = new Ff7BattleKnightsImpulse[faceCount];
            // The spin pass covers the entire 273-slot table, including its unused tail.
            for (int i = 0; i < 273; i++)
            {
                BattleRotationWords spin = new((short)((random() & 511) - 256), (short)((random() & 511) - 256), (short)((random() & 511) - 256));
                if (i < impulses.Length)
                {
                    impulses[i] = shatter.Impulses[i] with { Spin = spin };
                }
            }
        }
        pass.Emit(new Ff7BattlePrimaryKnightsShatterDraw(shatter.Space, age, impulses));
        return age >= 74 ? null : shatter with { Impulses = impulses, Age = age + 1 };
    }
}
