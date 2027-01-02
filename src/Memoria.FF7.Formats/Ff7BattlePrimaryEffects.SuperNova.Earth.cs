using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleSuperNovaEarthPart
{
    Sun,
    Eruption,
    Star,
    Rock
}

public sealed record Ff7BattlePrimarySuperNovaEarth(Ff7BattleSuperNovaEarthPart Part, Ff7BattleParticlePoint Position = default, Ff7BattleParticlePoint Velocity = default, int Scale = 0, int Resource = 0) : Ff7BattlePrimaryCallback;

public sealed record Ff7BattlePrimarySuperNovaEarthDraw(int Resource, Ff7BattleParticlePoint Position, int Frame, int Scale, bool Translucent = false, byte Weight = 255) : Ff7BattlePrimaryDraw
{
    public Matrix4x4 Transform()
    {
        BattleRotationWords rotation = Resource == 38
            ? new((short)(Frame * 32), (short)(Frame * (Translucent ? -32 : 16)), 0)
            : new((short)(Frame * -256), (short)(Frame * 100), (short)(Frame * 20));
        Matrix4x4 matrix = Ff7BattleEffectMatrix.ScaledYxzMatrix(rotation, Scale);
        matrix.Translation = new(Position.X, Position.Y, Position.Z);
        return matrix;
    }
}

internal static partial class Ff7BattleEffectMatrix
{
    public static (short Sine, short Cosine) SuperNovaYaw(short angle)
    {
        (float sine, float cosine) = Trig(angle);
        return (Word(sine), Word(cosine));
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    private static void StartSuperNovaEarth(PrimaryPass pass, int owner)
    {
        pass.Allocate(new Ff7BattlePrimarySuperNovaEarth(Ff7BattleSuperNovaEarthPart.Sun) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimarySuperNovaEarth(Ff7BattleSuperNovaEarthPart.Eruption) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteSuperNovaEarth(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimarySuperNovaEarth layer = (Ff7BattlePrimarySuperNovaEarth)callback;
        int age = layer.Age;
        Ff7BattleParticlePoint position = layer.Position;
        Ff7BattleParticlePoint velocity = layer.Velocity;
        switch (layer.Part)
        {
            case Ff7BattleSuperNovaEarthPart.Sun:
                Ff7BattleParticlePoint center = new(0, -4000, -8000);
                int scale = 8192 + 64 * age;
                pass.Emit(new Ff7BattlePrimarySuperNovaEarthDraw(38, center, age, scale));
                pass.Emit(new Ff7BattlePrimarySuperNovaEarthDraw(38, center, age, scale, Translucent: true));
                int radius = scale / 2 + 500;
                for (int i = 0; i < 3; i++)
                {
                    (short sine, short cosine) = Ff7BattleEffectMatrix.SuperNovaYaw((short)((pass.Context!.NextCrt() & 2047) - 1024));
                    Ff7BattleParticlePoint origin = new((short)(sine * radius / 4096), 0, (short)(center.Z + cosine * radius / 4096));
                    Ff7BattleParticlePoint step = new((short)(sine * 200 / 4096), 0, (short)(cosine * 200 / 4096));
                    pass.Allocate(new Ff7BattlePrimarySuperNovaEarth(Ff7BattleSuperNovaEarthPart.Star, origin, step) { Owner = layer.Owner });
                }
                return age == 239 ? null : layer with { Age = age + 1 };
            case Ff7BattleSuperNovaEarthPart.Eruption:
                if (age >= 140)
                {
                    pass.SuperNovaRockDrag = true;
                }
                if ((age & 1) == 0)
                {
                    SpawnSuperNovaRock(pass, layer.Owner, age >= 140);
                }
                return age == 219 ? null : layer with { Age = age + 1 };
            case Ff7BattleSuperNovaEarthPart.Star:
                pass.Emit(new Ff7BattlePrimarySuperNovaEarthDraw(37, position, 0, 4096));
                break;
            case Ff7BattleSuperNovaEarthPart.Rock:
                byte weight = age < 12 ? (byte)255 : ExpandEffectBrightness(Ff7BattleSearchScopeEffect.Sine((20 - age) << 7) * 128 >> 12);
                pass.Emit(new Ff7BattlePrimarySuperNovaEarthDraw(layer.Resource, position, age, layer.Scale, age >= 12, weight));
                int drag = pass.SuperNovaRockDrag ? 3840 : 3584;
                velocity = new(0, (short)(velocity.Y * drag >> 12), (short)(velocity.Z * drag >> 12));
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Super Nova eruption layer.");
        }
        if (age == 19)
        {
            return null;
        }
        position = new((short)(position.X + velocity.X), (short)(position.Y + velocity.Y), (short)(position.Z + velocity.Z));
        if (layer.Part == Ff7BattleSuperNovaEarthPart.Star)
        {
            velocity = velocity with { Y = (short)(velocity.Y - 50) };
        }
        return layer with { Age = age + 1, Position = position, Velocity = velocity };
    }

    private static void SpawnSuperNovaRock(PrimaryPass pass, int owner, bool forward)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        Ff7BattleParticlePoint position;
        Ff7BattleParticlePoint velocity;
        int scale;
        if (forward)
        {
            position = new((short)(context.NextCrt() % 10000 - 5000), (short)(context.NextCrt() % 500 - 500), (short)(context.NextCrt() % 2000 - 2000));
            velocity = new(0, (short)(-50 - context.NextCrt() % 200), (short)(780 - context.NextCrt() % 400));
            scale = 1024 + context.NextCrt() % 11264;
        }
        else
        {
            short z = (short)(context.NextCrt() % 4000 - 1000);
            position = new((short)(context.NextCrt() % 6000 - 3000), 0, z);
            velocity = new(0, (short)(-500 - context.NextCrt() % 1500), 0);
            scale = 2048 + context.NextCrt() % 14336;
        }
        int resource = 31 + context.NextCrt() % 3;
        pass.Allocate(new Ff7BattlePrimarySuperNovaEarth(Ff7BattleSuperNovaEarthPart.Rock, position, velocity, scale, resource) { Owner = owner });
    }
}
