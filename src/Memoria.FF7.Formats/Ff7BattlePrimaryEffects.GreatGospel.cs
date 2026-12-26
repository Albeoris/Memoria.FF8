using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleGospelSpace(short X, short Z, short Yaw)
{
    [JsonIgnore]
    public Matrix4x4 Matrix
    {
        get
        {
            Matrix4x4 matrix = Ff7BattleEffectMatrix.ScaledYxzMatrix(new(0, Yaw, 0), 4096);
            matrix.Translation = new(X, 0, Z);
            return matrix;
        }
    }

    public Ff7BattleParticlePoint Transform(short x, short y, short z)
    {
        Matrix4x4 matrix = Matrix;
        return new((short)(X + (int)(matrix.M11 * x + matrix.M31 * z)), y, (short)(Z + (int)(matrix.M13 * x + matrix.M33 * z)));
    }
}

public readonly record struct Ff7BattleGospelDrop(short X, short Y, short Z, short Life);
public sealed record Ff7BattlePrimaryGreatGospelController(ushort Targets, Ff7BattleGospelSpace Space, bool Alternate, Ff7BattleGospelDrop[] Rain, Ff7BattleParticlePoint[] Anchors, int BeamAngle = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGreatGospelLayer(int Resource, Ff7BattleGospelSpace Space, Ff7BattleParticlePoint Position, int Frame = 0, int Scale = 4096, int Angle = 0, int Spin = 0, int Rise = 0, int Color = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGreatGospelDraw(int Resource, Ff7BattleGospelSpace Space, Ff7BattleParticlePoint Position, int Frame = 0, int Scale = 4096, int Height = 4096, byte Weight = 255, int Color = 0, BattleRotationWords Rotation = default, Ff7BattleSearchScopeBasis? Sky = null, Ff7BattleGospelDrop[]? Drops = null) : Ff7BattlePrimaryDraw
{
    public Matrix4x4 LocalMatrix()
    {
        Matrix4x4 matrix = Sky?.Matrix ?? Ff7BattleEffectMatrix.ScaledYxzMatrix(Rotation, Height);
        if (Scale != Height)
        {
            Matrix4x4 scaled = Ff7BattleEffectMatrix.ScaledYxzMatrix(Rotation, Scale);
            matrix.M11 = scaled.M11;
            matrix.M12 = scaled.M12;
            matrix.M13 = scaled.M13;
        }
        matrix.Translation = new(Position.X, Position.Y, Position.Z);
        return matrix;
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleGreatGospel(Ff7BattlePrimaryState state, int source, ushort targets, Ff7BattlePrimaryContext context, int owner = 0)
    {
        ValidateTargets(targets);
        Vector3 root = context.ActorRoot?.Invoke(source) ?? throw new InvalidOperationException("FFVII Great Gospel requires the source root.");
        Ff7BattleGospelSpace space = new((short)root.X, (short)root.Z, (short)(context.ActorRotation(source).Y + 2048));
        bool alternate = (context.NextCrt() & 256) == 0;
        return Schedule(state, new Ff7BattlePrimaryGreatGospelController(targets, space, alternate, [], []) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteGreatGospel(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryGreatGospelLayer layer)
        {
            return AdvanceGreatGospelLayer(layer, pass);
        }

        Ff7BattlePrimaryGreatGospelController controller = (Ff7BattlePrimaryGreatGospelController)callback;
        Ff7BattlePrimaryContext context = pass.Context!;
        int age = controller.Age;
        int owner = controller.Owner;
        Ff7BattleGospelSpace space = controller.Space;
        Ff7BattleGospelDrop[] rain = controller.Rain;
        Ff7BattleParticlePoint[] anchors = controller.Anchors;
        int beamAngle = controller.BeamAngle;
        if (age == 0)
        {
            pass.StageRed = 0;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
            pass.FadeTo(2048, 10);
            pass.PositionedSounds.Add(new(578, -1, 64));
        }
        if (age is >= 1 and <= 76)
        {
            rain = AdvanceGospelRain(controller, pass);
        }
        if (age == 40)
        {
            pass.FadeTo(0, 25);
        }
        if (age is >= 65 and < 105)
        {
            int frame = ((age - 65) * 4096 / 40) >> 8;
            pass.Emit(new Ff7BattlePrimaryGreatGospelDraw(2, space, new(0, 0, 1300), Frame: frame, Scale: 1280, Height: 1280));
        }
        if (age == 105)
        {
            pass.Allocate(new Ff7BattlePrimaryGreatGospelLayer(3, space, new(0, -10000, 0)) { Owner = owner });
            for (int i = 0; i < 3; i++)
            {
                int frame = context.NextCrt() % 10;
                int angle = i * 4096 / 3 + context.NextCrt() % 341;
                short radius = (short)(400 + context.NextCrt() % 100);
                short y = (short)(context.NextCrt() % 1500 - 10000);
                int rise = context.NextCrt() % 40 - 20;
                int spin = (context.NextCrt() & 63) - 32;
                pass.Allocate(new Ff7BattlePrimaryGreatGospelLayer(0, space, new(radius, y, 0), frame, 256, angle, spin, rise) { Owner = owner });
            }
            for (int i = 0; i < 5; i++)
            {
                pass.Allocate(new Ff7BattlePrimaryGreatGospelLayer(4, space, new(0, -600, 4096), i, 256 + context.NextCrt() % 768) { Owner = owner });
            }
        }
        if (age is >= 105 and < 125)
        {
            int angle = context.NextCrt() & 4095;
            pass.Allocate(new Ff7BattlePrimaryGreatGospelLayer(1, space, GospelPoint(500, -10000, angle), Angle: angle) { Owner = owner });
        }
        if (age is >= 135 and < 150)
        {
            beamAngle += 1024 + (context.NextCrt() & 2047);
            pass.Allocate(new Ff7BattlePrimaryGreatGospelLayer(1, space, GospelPoint(500, -7500, beamAngle), Angle: beamAngle, Scale: 12288) { Owner = owner });
            if (age == 135)
            {
                Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Great Gospel requires target joints.");
                anchors = new Ff7BattleParticlePoint[BitOperations.PopCount(controller.Targets)];
                int index = 0;
                for (int slot = 0; slot < 10; slot++)
                {
                    if ((controller.Targets & (1 << slot)) != 0)
                    {
                        Vector3 point = joint(slot, 0);
                        anchors[index++] = new((short)point.X, (short)point.Y, (short)point.Z);
                    }
                }
            }
            foreach (Ff7BattleParticlePoint anchor in anchors)
            {
                int color = context.NextCrt() % 3;
                short x = (short)(anchor.X + context.NextCrt() % 1600 - 800);
                short y = (short)(anchor.Y + context.NextCrt() % 1600 - 800);
                short z = (short)(anchor.Z + context.NextCrt() % 1600 - 800);
                int scale = 6144 + (context.NextCrt() & 2047);
                pass.Allocate(new Ff7BattlePrimaryGreatGospelLayer(5, space, new(x, y, z), Scale: scale, Color: color) { Owner = owner });
            }
            if (age == 149)
            {
                pass.ContactMask(controller.Targets);
            }
        }
        if (age == 166)
        {
            pass.ClearCameraActiveAction = true;
            return null;
        }
        return controller with { Age = age + 1, Rain = rain, Anchors = anchors, BeamAngle = beamAngle };
    }

    private static Ff7BattlePrimaryCallback? AdvanceGreatGospelLayer(Ff7BattlePrimaryGreatGospelLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        Ff7BattleParticlePoint point = layer.Position;
        switch (layer.Resource)
        {
            case 0:
                int angle = layer.Angle + age * layer.Spin;
                Ff7BattleParticlePoint orbit = GospelPoint(point.X, (short)(point.Y + age * layer.Rise), angle);
                pass.Emit(new Ff7BattlePrimaryGreatGospelDraw(0, layer.Space, orbit, (layer.Frame + age) % 10, 256, 256, Rotation: new(512, (short)angle, 0)));
                if (age == 29)
                {
                    return null;
                }
                break;
            case 1:
                bool late = layer.Scale == 12288;
                int fadeFrames = late ? 10 : 5;
                if (age >= 5 + fadeFrames)
                {
                    return null;
                }
                int scale = Math.Min(4096, age * 4096 / 5) * layer.Scale >> 12;
                byte weight = Ff7BattleStageFade.Alpha((short)(Math.Max(0, age - 5) * 4096 / fadeFrames));
                pass.Emit(new Ff7BattlePrimaryGreatGospelDraw(1, layer.Space, point, Scale: scale, Height: late ? 8192 : 4096, Weight: weight, Rotation: new((short)(late ? 192 : 512), (short)layer.Angle, 0)));
                break;
            case 3:
                Ff7BattleSearchScopeBasis sky = pass.GreatGospelSky ?? WaveIdentity;
                pass.Emit(new Ff7BattlePrimaryGreatGospelDraw(3, layer.Space, point, Sky: sky));
                if (age == 29)
                {
                    return null;
                }
                pass.GreatGospelSky = AdvanceGospelSky(sky);
                break;
            case 4:
                if (age == 15)
                {
                    return null;
                }
                int progression = Math.Min(age, 10) * 4096 / 10;
                int x = layer.Frame * 200 * progression >> 12;
                int y = layer.Frame * 240 * progression >> 12;
                short fade = (short)(Math.Max(0, age - 10) * 4096 / 5);
                pass.Emit(new Ff7BattlePrimaryGreatGospelDraw(4, layer.Space, new((short)x, (short)(y - 600), 4096), Scale: layer.Scale, Height: layer.Scale, Weight: Ff7BattleStageFade.Alpha(fade)));
                break;
            case 5:
                pass.Emit(new Ff7BattlePrimaryGreatGospelDraw(5, layer.Space, point with { Y = (short)(point.Y - 20 * age) }, age, layer.Scale, Color: layer.Color));
                if (age == 7)
                {
                    return null;
                }
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Great Gospel layer.");
        }
        return layer with { Age = age + 1 };
    }

    private static Ff7BattleSearchScopeBasis AdvanceGospelSky(Ff7BattleSearchScopeBasis sky)
    {
        (float sine, float cosine) = MathF.SinCos(4 * MathF.Tau / 4096);
        short x = (short)(sky.Right.X * cosine - sky.Right.Z * sine);
        short z = (short)(sky.Right.X * sine + sky.Right.Z * cosine);
        return new(new(x, 0, z), sky.Up, new((short)-z, 0, x));
    }

    private static Ff7BattleParticlePoint GospelPoint(int radius, short y, int angle)
    {
        int x = radius * Ff7BattleSearchScopeEffect.Sine(angle) >> 12;
        int z = radius * WaveCosine(angle) >> 12;
        return new((short)x, y, (short)z);
    }

    private static Ff7BattleGospelDrop[] AdvanceGospelRain(Ff7BattlePrimaryGreatGospelController controller, PrimaryPass pass)
    {
        const int capacity = 300;
        Ff7BattleGospelDrop[] slots = new Ff7BattleGospelDrop[capacity];
        controller.Rain.CopyTo(slots, 0);
        Span<Ff7BattleGospelDrop> rain = stackalloc Ff7BattleGospelDrop[capacity];
        Span<Ff7BattleGospelDrop> ripples = stackalloc Ff7BattleGospelDrop[capacity];
        int drops = 0;
        int circles = 0;
        int index = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            Ff7BattleGospelDrop drop = slots[i];
            if (drop.Life < 0)
            {
                short y = (short)(drop.Y + 500);
                short z = (short)(drop.Z - 50);
                if (y > 0)
                {
                    // A lower free slot waits a pass. A higher one draws the new ripple now.
                    Allocate(new(drop.X, 0, z, 1));
                    slots[i] = default;
                    index = Math.Min(index, i);
                }
                else
                {
                    rain[drops++] = drop;
                    slots[i] = drop with { Y = y, Z = z };
                }
            }
            else if (drop.Life > 0)
            {
                ripples[circles++] = drop;
                slots[i] = drop.Life == 6 ? default : drop with { Life = (short)(drop.Life + 1) };
                if (drop.Life == 6)
                {
                    index = Math.Min(index, i);
                }
            }
        }
        if (drops > 0)
        {
            pass.Emit(new Ff7BattlePrimaryGreatGospelDraw(7, controller.Space, default, Drops: rain[..drops].ToArray()));
        }
        if (circles > 0)
        {
            pass.Emit(new Ff7BattlePrimaryGreatGospelDraw(6, controller.Space, default, Drops: ripples[..circles].ToArray()));
        }

        int age = controller.Age;
        if (age < 60)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            int strength = age < 22 ? age * 4096 / 22 : age < 40 ? 4096 : 4096 - (age - 40) * 4096 / 20;
            int count = (strength + (strength * age & 255)) >> 8;
            int shift = age < 40 ? 0 : 1;
            for (int i = 0; i < count; i++)
            {
                short x = (short)((context.NextCrt() % 4000 - 2000) >> shift);
                short y = (short)(context.NextCrt() % 500 - 5000);
                short z = (short)((context.NextCrt() % 4000 - 2000) >> shift);
                Allocate(new(x, y, z, -1));
            }
        }
        return age >= 60 && drops + circles == 0 ? [] : slots;

        void Allocate(Ff7BattleGospelDrop drop)
        {
            while (index < slots.Length && slots[index].Life != 0)
            {
                index++;
            }
            if (index == slots.Length)
            {
                throw new InvalidDataException("FFVII Great Gospel exceeded the original rain pool.");
            }
            slots[index++] = drop;
        }
    }
}
