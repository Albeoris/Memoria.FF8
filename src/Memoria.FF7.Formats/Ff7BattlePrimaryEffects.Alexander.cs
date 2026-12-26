namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryAlexander(Ff7BattleSummonSpace Space) : Ff7BattlePrimaryCallback
{
    public Ff7BattleAlexanderSmoke[] Smoke { get; init; } = [];
    public Ff7BattleAlexanderRock[] Rocks { get; init; } = [];
    public Ff7BattleAlexanderJet[] Jets { get; init; } = [];
    public Ff7BattleParticlePoint[] Beams { get; init; } = [];
    public Ff7BattleParticlePoint[] Cracks { get; init; } = [];
    public Ff7BattleAlexanderRay[] Rays { get; init; } = [];
}

public enum Ff7BattleAlexanderSmokeType
{
    Spiral,
    Descent,
    Burst,
    Jet
}

public readonly record struct Ff7BattleAlexanderJet(short Angle, short Speed, short Remaining);
public readonly record struct Ff7BattleAlexanderSmoke(Ff7BattleAlexanderSmokeType Type, Ff7BattleParticlePoint Point, Ff7BattleParticlePoint Step, int Scale, int Age, int Angle = 0);
public readonly record struct Ff7BattleAlexanderRay(Ff7BattleParticlePoint Position, BattleRotationWords Rotation, int Scale, int Start);
public readonly record struct Ff7BattleAlexanderRock(int Index, int Age, Ff7BattleParticlePoint Point, Ff7BattleParticlePoint Step, int Scale, int Rotation = 0, bool Burst = false)
{
    public int Fade => Burst ? Math.Max(0, Age - 8) * 4096 / 6 : Math.Max(0, Age - 10) * 4096 / 5;

    public System.Numerics.Matrix4x4 Matrix(Ff7BattleSummonSpace space)
    {
        int x = (Rotation & 255) + Age * (Burst ? 4 : 8);
        int y = ((Rotation >> 8) & 255) + Age * (Burst ? 8 : 16);
        int z = ((Rotation >> 16) & 255) + Age * (Burst ? 21 : 32);
        var basis = Ff7BattleEffectMatrix.RotateXyz(new((short)(x << 4), (short)(y << 4), (short)(z << 4)));
        var transform = Ff7BattleEffectMatrix.Scale(space.World(basis), Scale, Scale, Scale).Matrix;
        var point = space.World(Point);
        transform.Translation = new(point.X, point.Y, point.Z);
        return transform;
    }
}

public sealed record Ff7BattlePrimaryAlexanderGroundDraw(Ff7BattleSummonSpace Space, int Age, Ff7BattleAlexanderRock[] Rocks) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryAlexanderDraw(int Resource, Ff7BattleParticlePoint Position, int Scale, int Fade = 0, int VerticalScale = 0, Ff7BattleSearchScopeBasis? Basis = null, Ff7BattleAlexanderSmoke[]? Smoke = null, Ff7BattleSummonSpace Space = default) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryAlexanderBeamDraw(Ff7BattleSummonSpace Space, int Age, Ff7BattleParticlePoint[] Beams, Ff7BattleParticlePoint[] Cracks) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleAlexander(Ff7BattlePrimaryState state, int targetZ, int yaw, int owner = 0)
    {
        return Schedule(state, new Ff7BattlePrimaryAlexander(new(targetZ, yaw)) { Owner = owner });
    }

    public static (int Y, int Z) AlexanderShake(int age)
    {
        int frame = age - 5;
        int direction = (frame & 1) == 0 ? -1 : 1;
        if ((uint)frame < 40)
        {
            return (direction * 50, 0);
        }
        if (frame is >= 40 and < 70)
        {
            return (0, direction * 50);
        }
        if (frame is >= 70 and < 80)
        {
            return (direction * ((4096 - (frame - 70) * 4096 / 10) * 50 >> 12), 0);
        }
        if (age is >= 179 and < 189)
        {
            return (direction * ((4096 - (age - 179) * 4096 / 10) * 40 >> 12), 0);
        }
        return default;
    }

    private static Ff7BattlePrimaryAlexander? ExecuteAlexander(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        var main = (Ff7BattlePrimaryAlexander)callback;
        int age = main.Age;
        var context = pass.Context!;
        if (age == 105)
        {
            pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
            pass.FadeTo(1024, 50);
        }
        if (age == 289)
        {
            pass.FadeTo(0, 1);
        }
        if (age is >= 272 and < 299)
        {
            int intensity = Math.Min(65535, (age - 271) * (65536 / 10)) - Math.Max(0, age - 290) * (65535 / 8);
            pass.Emit(new Ff7BattlePrimaryMindblowPulseDraw((byte)(intensity >> 8)));
        }
        if (age is >= 5 and <= 205)
        {
            main = AdvanceAlexanderSmoke(main, pass, context.NextCrt);
        }
        if (age is >= 75 and <= 139 or >= 250 and <= 264)
        {
            main = main with { Rocks = AdvanceAlexanderRocks(main, context) };
        }
        if (age < 250 || main.Rocks.Length > 0)
        {
            pass.Emit(new Ff7BattlePrimaryAlexanderGroundDraw(main.Space, age, main.Rocks));
        }
        if (age is >= 215 and <= 291)
        {
            main = AdvanceAlexanderBeams(main, pass, context.NextCrt);
        }
        return age >= 298 ? null : main with { Age = age + 1 };
    }
}
