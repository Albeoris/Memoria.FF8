using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed partial record Ff7BattlePrimaryKnightsController
{
    public Ff7BattleKnightsStar[] Stars { get; init; } = [];
    public int StarRemainder { get; init; }
}

public readonly record struct Ff7BattleKnightsStar(short Radius, short Angle, byte Age)
{
    public (int X, int Y, int Scale) Placement(bool outward)
    {
        int phase = Ff7BattlePrimaryEffects.SummonEase(Age * 4096 / 10, outward ? -1248 : 1248);
        int multiplier = outward ? phase : 4096 - phase;
        int radius = Radius * multiplier >> 12;
        int x = -(radius * Ff7BattleSearchScopeEffect.Sine(Angle) >> 12);
        int y = radius * Ff7BattleSearchScopeEffect.Sine(Angle + 1024) >> 12;
        return (x, y, multiplier >> 4);
    }
}

public sealed record Ff7BattlePrimaryKnightsSkyDraw(int Age, int Cast, Ff7BattleKnightsStar[] Stars) : Ff7BattlePrimaryDraw
{
    public static Matrix4x4 Spin(int x, int y, int z, int sx, int sy, int sz)
    {
        var basis = Ff7BattleEffectMatrix.RotateYxz(new((short)x, (short)y, (short)z));
        return Ff7BattleEffectMatrix.Scale(basis, sx, sy, sz).Matrix;
    }

    public static Matrix4x4 StarRotation(short angle, int length)
    {
        (short x, short y, _) = Ff7BattleEffectMatrix.RotateYxzRight(new(0, 0, angle));
        return new(x * 32 / 4096 / 4096f, y * 32 / 4096 / 4096f, 0, 0, -y * length / 4096 / 4096f, x * length / 4096 / 4096f, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);
    }

    public int PulseSize()
    {
        int frame = Age - 536;
        if (frame < 0)
        {
            return 64;
        }
        int progress = frame * 4096 / 359;
        int sine = Ff7BattleSearchScopeEffect.Sine((frame % 15) * 4096 / 15);
        int pulse = 2048 + ((sine + 4096) / 2 * 6144 >> 12);
        return (64 + (progress >> 8)) * (4096 + ((pulse - 4096) * progress >> 12)) >> 12;
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryKnightsController TickKnightStage(Ff7BattlePrimaryKnightsController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        if (age is >= 15 and < 83)
        {
            controller = TickKnightsFloor(controller, pass);
        }
        if (controller.Stars.Length != 0 || age is >= 306 and < 429 or >= 661 and < 865)
        {
            bool outward = age >= 661;
            int phase = age - (outward ? 661 : 306);
            int rise = outward ? 57 : 30;
            int hold = outward ? 132 : 56;
            int fall = outward ? 15 : 37;
            int peak = outward ? 768 : 1024;
            int rate = 0;
            if (phase < rise)
            {
                rate = peak * (phase * 4096 / rise) >> 12;
            }
            else if (phase < rise + hold)
            {
                rate = peak;
            }
            else if (phase < rise + hold + fall)
            {
                rate = peak + (-peak * ((phase - rise - hold) * 4096 / fall) >> 12);
            }
            // Both emitters retain their low byte between complete casts.
            int remainder = phase == 0 ? pass.KnightsStagesCompleted * (outward ? 218 : 233) & 255 : controller.StarRemainder;
            remainder += rate;
            Span<Ff7BattleKnightsStar> stars = stackalloc Ff7BattleKnightsStar[40];
            int count = 0;
            foreach (var star in controller.Stars)
            {
                if (star.Age < 9)
                {
                    stars[count++] = star with { Age = (byte)(star.Age + 1) };
                }
            }
            var random = pass.Context!.NextCrt;
            while (remainder >= 256)
            {
                stars[count++] = new((short)(300 + random() % 200), (short)(random() & 4095), 0);
                remainder -= 256;
            }
            controller = controller with { Stars = stars[..count].ToArray(), StarRemainder = remainder };
        }
        if (age is >= 85 and < 895)
        {
            pass.Emit(new Ff7BattlePrimaryKnightsSkyDraw(age, pass.KnightsStagesCompleted, controller.Stars));
        }
        if (age == 895)
        {
            pass.KnightsStagesCompleted++;
        }
        return controller;
    }
}
