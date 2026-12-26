namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryPhoenix(Ff7BattleSummonSpace Space) : Ff7BattlePrimaryCallback
{
    public Ff7BattlePhoenixParticle[] Particles { get; init; } = [];
    public Ff7BattlePhoenixRibbon[] Ribbons { get; init; } = [];
    public int Sectors { get; init; }
}

public readonly record struct Ff7BattlePhoenixParticle(Ff7BattleParticlePoint Point, Ff7BattleParticlePoint Step, int Scale, int Age, bool Burst = false)
{
    internal static readonly Ff7BattleSearchScopeBasis FlameAxis = Ff7BattleEffectMatrix.RotateYxz(new(-128, 0, 0));

    public Ff7BattleParticlePoint FlamePosition()
    {
        int y = (Point.Y * FlameAxis.Up.Y + Point.Z * FlameAxis.Forward.Y) / 4096 - 3000;
        int z = (Point.Y * FlameAxis.Up.Z + Point.Z * FlameAxis.Forward.Z) / 4096;
        return new(Point.X, (short)y, (short)z);
    }

    public int Size => Burst && Age < 5 ? Scale * (Age * 4096 / 5) >> 12 : Scale;

    public int Intensity => Burst ? 128 + (-128 * (Math.Max(0, Age - 25) * 4096 / 5) >> 12) : 128 - Math.Max(0, Age - 10) * 128 / 5;
}

public readonly record struct Ff7BattlePhoenixRibbon(Ff7BattleParticlePoint Point, int Rotation, int Speed, int Width, int Age)
{
    public int HalfWidth(bool ray) => Age < 5 ? Width * Age / 5 : Width - Width * Math.Max(0, Age - (ray ? 6 : 40)) / 5;

    public Ff7BattleSearchScopeBasis Basis(bool ray)
    {
        if (ray)
        {
            return Ff7BattleEffectMatrix.RotateYxz(new(0, 0, (short)(Rotation + Age * Speed)));
        }
        return Ff7BattleEffectMatrix.RotateYxz(new((short)(-Speed * Math.Max(0, Age - 34)), (short)Rotation, 0));
    }
}

public sealed record Ff7BattlePrimaryPhoenixGroundDraw(Ff7BattleSummonSpace Space, int Age) : Ff7BattlePrimaryDraw
{
    public int RingHeight(int ring)
    {
        int phase = Age - 30;
        int distance = phase * 2 - ring;
        return distance is >= 0 and < 20 && (distance & 7) == 0 ? -150 + 150 * phase / 24 : 0;
    }
}

public sealed record Ff7BattlePrimaryPhoenixRibbonDraw(Ff7BattleSummonSpace Space, bool Rays, Ff7BattlePhoenixRibbon[] Ribbons) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryPhoenixDraw(int Resource, Ff7BattleParticlePoint Position, int Scale, int Fade = 0, Ff7BattleSearchScopeBasis? Basis = null, int DepthOffset = 0, Ff7BattlePhoenixParticle[]? Particles = null, Ff7BattleSummonSpace Space = default) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState SchedulePhoenix(Ff7BattlePrimaryState state, int targetZ, int yaw, int owner = 0)
    {
        return Schedule(state, new Ff7BattlePrimaryPhoenix(new(targetZ, yaw)) { Owner = owner });
    }

    private static Ff7BattlePrimaryPhoenix? ExecutePhoenix(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        var main = (Ff7BattlePrimaryPhoenix)callback;
        int age = main.Age;
        var space = main.Space;
        if (age >= 215)
        {
            return null;
        }
        if (age < 54)
        {
            pass.Emit(new Ff7BattlePrimaryPhoenixGroundDraw(space, age));
        }
        if (age is >= 10 and < 30)
        {
            pass.Emit(new Ff7BattlePrimaryPhoenixDraw(6, space.World(0, -3125 + (age - 10) * 156, 0), 1024));
        }
        if (age is >= 55 and < 120)
        {
            int frame = age - 55;
            int scale = frame < 20 ? frame * 4096 / 20 : 4096 + (frame - 20) * 2048 / 45;
            int fade = Math.Max(0, frame - 20) * 4096 / 45;
            for (int i = 0; i < 2; i++)
            {
                short yaw = (short)(frame * (i == 0 ? 128 : -128));
                var basis = space.World(Ff7BattleEffectMatrix.RotateXyz(new(0, yaw, 0)));
                pass.Emit(new Ff7BattlePrimaryPhoenixDraw(i, space.World(0, 0, 0), scale, fade, basis));
            }
        }
        if (age is >= 75 and < 135)
        {
            int y = -1300 - 1500 * Math.Min(age - 75, 44) / 45;
            pass.Emit(new Ff7BattlePrimaryPhoenixDraw(2, space.World(0, y, 0), 2048 + (age - 75) * 4096 / 60, Math.Max(0, age - 125) * 4096 / 10, DepthOffset: -1000));
        }
        if (age is >= 130 and < 145)
        {
            int phase = age - 130;
            int fade = phase < 5 ? 4096 - phase * 4096 / 5 : Math.Max(0, phase - 10) * 4096 / 5;
            pass.Emit(new Ff7BattlePrimaryPhoenixDraw(3, space.World(0, -3000, 0), 2048 + phase * 768 / 15, fade, DepthOffset: 1000));
        }
        if (age >= 150)
        {
            EmitPhoenixFlames(pass, space, age - 150);
        }
        if (age is >= 11 and <= 37 or >= 75)
        {
            main = AdvancePhoenixParticles(main, pass);
        }
        return main with { Age = age + 1 };
    }

    private static void EmitPhoenixFlames(PrimaryPass pass, Ff7BattleSummonSpace space, int frame)
    {
        int fade = Math.Max(0, frame - 50) * 4096 / 15;
        var angle = Ff7BattlePhoenixParticle.FlameAxis;
        var spin = Ff7BattleEffectMatrix.RotateXyz(new(0, 2048, (short)(frame * 32)));
        var basis = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.Scale(spin, 16384, 16384, 24576), angle);
        var world = space.World(basis);
        const int lower = 15000 - 9216;
        int z = lower + (14000 - lower + frame * 1000) % 9216;
        var position = Ff7BattleEffectMatrix.Transform(new(0, -3000, (short)z), angle);
        var delta = Ff7BattleEffectMatrix.Transform(new(0, 0, 1536), basis);
        for (int i = 0; i < 4; i++)
        {
            pass.Emit(new Ff7BattlePrimaryPhoenixDraw(4, space.World(position.X, position.Y, position.Z), 4096, fade, world));
            position = Ff7BattleEffectMatrix.Add(position, delta);
        }
        var end = Ff7BattleEffectMatrix.Transform(new(0, -3000, -7000), angle);
        pass.Emit(new Ff7BattlePrimaryPhoenixDraw(5, space.World(end.X, end.Y, end.Z), 4096, fade, world));
    }
}
