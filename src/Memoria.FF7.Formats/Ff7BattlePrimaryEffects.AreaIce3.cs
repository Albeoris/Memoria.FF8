using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryIce3Area(ushort Targets, Ff7BattleBraverPoint Position, ImmutableArray<ushort> SphereSeeds, int GroundSlot = -1) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIce3Burst(Ff7BattleBraverPoint Position, bool Ground, ImmutableArray<ushort> Seeds) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIce3Lens(Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIce3Ring(Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIce3Emitter(Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIce3Smoke(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, Ff7BattleSearchScopeBasis Basis) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIce3BurstDraw(Ff7BattleBraverPoint Position, bool Ground, int Scale, int FractureAge, ImmutableArray<ushort> Seeds) : Ff7BattlePrimaryDraw
{
    public Matrix4x4 Fragment(int index, Vector3 center)
    {
        int angle = Seeds[index * 3];
        int pitch = (angle & 7) * ((angle & 0x800) == 0 ? 16 : -16);
        int roll = (angle >> 3 & 7) * ((angle & 0x204080) == 0 ? 16 : -16);
        (short x, short y, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(center - new Vector3(0, Ground ? 300 : 900, 0), out int squared);
        int speed = (squared >> 12) + Seeds[index * 3 + 1] % 160 + 132;
        int gravity = Seeds[index * 3 + 2] % 100 + 72;
        int vertical = y * speed >> 12;
        int height = 0;
        for (int step = 0; step < FractureAge; step++)
        {
            height += vertical;
            vertical += gravity;
            gravity += gravity >> 4;
        }
        Vector3 offset = new((x * speed >> 12) * FractureAge, height, (z * speed >> 12) * FractureAge);
        int age = FractureAge + 1;
        Matrix4x4 result = Ff7BattleEffectMatrix.RotateXzMatrix((short)(pitch * age), (short)(roll * age));
        result.Translation = center + offset;
        return result;
    }
}
public sealed record Ff7BattlePrimaryIce3LensDraw(Ff7BattleBraverPoint Position, int Frame, int Scale, byte Brightness) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryIce3SmokeDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, int Frame) : Ff7BattlePrimaryDraw;

internal static partial class Ff7BattleEffectMatrix
{
    public static Matrix4x4 RotateXzMatrix(short pitch, short roll)
    {
        (float sx, float cx) = Trig(pitch);
        (float sz, float cz) = Trig(roll);
        return new(
            Word(cz) / 4096f, Word(cx * sz) / 4096f, Word(sx * sz) / 4096f, 0,
            Word(-sz) / 4096f, Word(cx * cz) / 4096f, Word(sx * cz) / 4096f, 0,
            0, Word(-sx) / 4096f, Word(cx) / 4096f, 0,
            0, 0, 0, 1);
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryCallback? ExecuteAreaIce3(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryIce3Area area:
                return AdvanceIce3Area(area, pass);
            case Ff7BattlePrimaryIce3Burst burst:
                int fractureAge = age - (burst.Ground ? 36 : 2);
                int y = burst.Ground ? 0 : burst.Position.Y - Math.Max(0, 2 - age) * 3000;
                int scale = burst.Ground ? Math.Min(18, age) * (2304 * 4096 / 550 / 18) : 2304 * 4096 / 1100;
                pass.Emit(new Ff7BattlePrimaryIce3BurstDraw(burst.Position with { Y = (short)y }, burst.Ground, scale, fractureAge, fractureAge >= 0 ? burst.Seeds : []));
                return fractureAge == 14 ? null : burst with { Age = age + 1 };
            case Ff7BattlePrimaryIce3Lens lens:
                DrawIce3FlareLine(lens, pass);
                return age == 18 ? null : lens with { Age = age + 1 };
            case Ff7BattlePrimaryIce3Ring ring:
                short size = (short)(age * (2304 * 4096 / 1200 / 3));
                Ff7BattleSearchScopeBasis basis = new(new(size, 0, 0), new(0, 0, (short)-size), new(0, size, 0));
                pass.Emit(new Ff7BattlePrimaryIce3ModelDraw(ring.Position, basis, 7, Ff7BattleStageFade.Alpha((short)(Math.Max(0, age - 4) * 512))));
                return age == 12 ? null : ring with { Age = age + 1 };
            case Ff7BattlePrimaryIce3Emitter emitter:
                if (age is >= 1 and <= 9)
                {
                    for (int i = 0; i < 8; i++)
                    {
                        EmitIce3Smoke(emitter, pass);
                    }
                }
                return age == 16 ? null : emitter with { Age = age + 1 };
            case Ff7BattlePrimaryIce3Smoke smoke:
                pass.Emit(new Ff7BattlePrimaryIce3SmokeDraw(smoke.Position, smoke.Basis, age));
                return age == 7 ? null : smoke with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(smoke.Position, smoke.Velocity) };
            default:
                throw new InvalidDataException("FFVII area Ice3 has an unknown callback.");
        }
    }

    private static Ff7BattlePrimaryIce3Area? AdvanceIce3Area(Ff7BattlePrimaryIce3Area area, PrimaryPass pass)
    {
        int age = area.Age;
        Ff7BattlePrimaryContext context = pass.Context!;
        switch (age)
        {
            case < 4:
                EmitIce3Ribbons(area, area.Position, Ice3Tables(context).Area, pass);
                break;
            case 18:
                int ground = pass.Allocate(new Ff7BattlePrimaryIce3Burst(area.Position with { Y = 0 }, true, []) { Owner = area.Owner });
                area = area with { GroundSlot = ground };
                pass.PositionedSounds.Add(new(479, -1, 64, Point: Ice3Center(context, area.Targets)));
                break;
            case 20:
                pass.Allocate(new Ff7BattlePrimaryIce3Controller(area.Targets, area.Position, 2304, true, [], Area: true) { Owner = area.Owner });
                break;
            case 28:
                pass.Allocate(new Ff7BattlePrimaryIce3Lens(area.Position) { Owner = area.Owner });
                if ((uint)area.GroundSlot >= pass.Slots.Length || pass.Slots[area.GroundSlot] is not Ff7BattlePrimaryIce3Burst { Ground: true } shell || shell.Owner != area.Owner)
                {
                    throw new InvalidDataException("FFVII area Ice3 lost its growing ground mesh.");
                }
                Ff7BattleIce3Tables tables = Ice3Tables(context);
                area = area with { SphereSeeds = Ice3BurstSeeds(context, tables.SphereCount) };
                pass.Slots[area.GroundSlot] = shell with { Seeds = Ice3BurstSeeds(context, tables.GroundCount) };
                break;
            case 52:
                pass.Allocate(new Ff7BattlePrimaryIce3Burst(area.Position with { Y = (short)(area.Position.Y - 350) }, false, area.SphereSeeds) { Owner = area.Owner });
                area = area with { SphereSeeds = [] };
                break;
            case 53:
                pass.Allocate(new Ff7BattlePrimaryIce3Emitter(area.Position) { Owner = area.Owner });
                break;
            case 54:
                pass.Allocate(new Ff7BattlePrimaryIce3Ring(area.Position with { Y = 0 }) { Owner = area.Owner });
                break;
            case 62:
                pass.ContactMask(area.Targets);
                break;
            case 70:
                pass.StageTransparency = 0;
                return null;
        }
        ShadeIce3(pass, age);
        if (age >= 60)
        {
            pass.StageTransparency = (short)(2048 - (age - 60) * 204);
        }
        return area with { Age = age + 1 };
    }

    private static ImmutableArray<ushort> Ice3BurstSeeds(Ff7BattlePrimaryContext context, int faces)
    {
        ImmutableArray<ushort>.Builder random = ImmutableArray.CreateBuilder<ushort>(faces * 3);
        for (int i = 0; i < faces * 3; i++)
        {
            random.Add((ushort)context.NextCrt());
        }
        return random.MoveToImmutable();
    }

    private static void DrawIce3FlareLine(Ff7BattlePrimaryIce3Lens lens, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        SceneCameraPlacement camera = context.ScriptCamera?.Invoke() ?? throw new InvalidOperationException("FFVII Ice3 requires the script camera position.");
        int age = lens.Age;
        Ff7BattleBraverPoint point = lens.Position;
        (short x, _, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents((camera.Position - point.Position) with { Y = 0 }, out int squared);
        int distance = ((int)Math.Sqrt(squared) / 3) * 2;
        Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateXyz(new(0, (short)(-20 - 4 * age), 0));
        Ff7BattleBraverPoint radial = Ff7BattleEffectMatrix.Transform(new(x, 0, z), rotation);
        Vector3 offset = new(radial.X * distance >> 12, 224 - 18 * age, radial.Z * distance >> 12);
        (short dx, short dy, short dz) = Ff7BattleSearchScopeEffect.NormalizeComponents(offset, out squared);
        int length = (int)Math.Sqrt(squared);
        byte brightness = ExpandEffectBrightness(age < 6 ? age * 21 : 128 - Math.Max(0, age - 10) * 16);
        foreach (Ff7BattleIce3Flare sample in Ice3Tables(context).Flares)
        {
            int along = length * sample.Distance >> 12;
            Ff7BattleBraverPoint position = new((short)(point.X + (along * dx >> 12)), (short)(point.Y + (along * dy >> 12)), (short)(point.Z + (along * dz >> 12)));
            pass.Emit(new Ff7BattlePrimaryIce3LensDraw(position, sample.Frame, sample.Scale, brightness));
        }
    }

    private static void EmitIce3Smoke(Ff7BattlePrimaryIce3Emitter emitter, PrimaryPass pass)
    {
        Func<int> random = pass.Context!.NextCrt;
        (short x, short y, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(random() % 4096 - 2048, -(random() % 2048), random() % 4096 - 2048), out _);
        int radius = 1152 + random() % 576;
        Ff7BattleBraverPoint point = new((short)(emitter.Position.X + (x * radius >> 12)), (short)(y * radius >> 12), (short)(emitter.Position.Z + (z * radius >> 12)));
        int scale = 0x2BC0 * (2560 + random() % 0x1100) >> 12;
        int speed = 130 + random() % 210;
        Ff7BattleBraverPoint velocity = new((short)(x * speed >> 12), (short)(y * speed >> 12), (short)(z * speed >> 12));
        Ff7BattleSearchScopeBasis basis = Ice3SmokeBasis(x, y, z, scale);
        pass.Allocate(new Ff7BattlePrimaryIce3Smoke(point, velocity, basis) { Owner = emitter.Owner });
    }

    private static Ff7BattleSearchScopeBasis Ice3SmokeBasis(int x, int y, int z, int scale)
    {
        int magnitude = (int)Math.Sqrt(((x * x + z * z) >> 12) * 4096);
        int angle = (int)(Math.Atan2(magnitude, -y) * 2048 / Math.PI);
        (short ax, _, short az) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(-z, 0, x), out _);
        int sine = Ff7BattleSearchScopeEffect.Sine(angle);
        int cosine = Ff7BattleSearchScopeEffect.Sine(angle + 1024);
        int xx = ax * ax >> 12;
        int zz = az * az >> 12;
        short xz = (short)(((ax * az >> 12) * (4096 - cosine)) >> 12);
        short sx = (short)(ax * sine >> 12);
        short sz = (short)(az * sine >> 12);
        Ff7BattleSearchScopeBasis rotation = new(
            new((short)(xx + ((4096 - xx) * cosine >> 12)), sz, xz),
            new((short)-sz, (short)cosine, sx),
            new(xz, (short)-sx, (short)(zz + ((4096 - zz) * cosine >> 12))));
        return Ff7BattleEffectMatrix.Scale(rotation, scale, scale, scale);
    }
}
