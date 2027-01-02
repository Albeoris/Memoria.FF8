using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryFreezeController(int Target, Ff7BattleBraverPoint? Origin = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFreezeEmitter(Ff7BattleBraverPoint Origin, int Resource) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFreezeSnow(Ff7BattleBraverPoint Origin, int Start, short X, short Y, short Z, int Scale, short Dx = 0, short Dy = 0, short Dz = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFreezeMesh(Ff7BattleBraverPoint Position, int Resource, int Scale = 0, int Growth = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFreezeMist(short X, short Y, short Z, short Dx, short Dy, short Dz, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFreezeMeshDraw(Ff7BattleBraverPoint Position, int Resource, int Scale, int VerticalScale, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryFreezeSpriteDraw(short X, short Y, short Z, int Resource, int Scale, int Frame, byte Brightness) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleFreeze(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        if (!BitOperations.IsPow2(targets))
        {
            throw new InvalidDataException("FFVII Freeze requires one target.");
        }
        return Schedule(state, new Ff7BattlePrimaryFreezeController(BitOperations.TrailingZeroCount(targets)) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteFreeze(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryFreezeController controller:
                return AdvanceFreezeController(controller, pass);
            case Ff7BattlePrimaryFreezeEmitter emitter:
                return AdvanceFreezeEmitter(emitter, pass);
            case Ff7BattlePrimaryFreezeSnow snow:
                return AdvanceFreezeSnow(snow, pass);
            case Ff7BattlePrimaryFreezeMesh mesh:
                return AdvanceFreezeMesh(mesh, pass);
            case Ff7BattlePrimaryFreezeMist mist:
                pass.Emit(new Ff7BattlePrimaryFreezeSpriteDraw(mist.X, mist.Y, mist.Z, 6, mist.Scale, mist.Age, 255));
                return mist.Age == 11 ? null : mist with { Age = mist.Age + 1, X = (short)(mist.X + mist.Dx), Y = (short)(mist.Y + mist.Dy), Z = (short)(mist.Z + mist.Dz) };
            default:
                throw new InvalidDataException("FFVII Freeze has an unknown callback.");
        }
    }

    private static Ff7BattlePrimaryFreezeController? AdvanceFreezeController(Ff7BattlePrimaryFreezeController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        if (age == 0)
        {
            Vector3 point = pass.Context!.JointPoint?.Invoke(controller.Target, 0) ?? throw new InvalidOperationException("FFVII Freeze requires the target joint.");
            controller = controller with { Origin = Ff7BattleBraverPoint.At(point) };
            pass.FadeTo(1024, 4);
            pass.StageRed = 0;
            pass.StageGreen = 0;
            pass.StageBlue = 128;
        }
        Ff7BattleBraverPoint origin = controller.Origin ?? throw new InvalidDataException("FFVII Freeze lost its origin.");
        int owner = controller.Owner;
        switch (age)
        {
            case 4:
                pass.PositionedSounds.Add(new(452, -1, 64, Point: origin, PlayCached: true));
                pass.PositionedSounds.Add(new(453, -1, 64, Point: origin, PlayCached: true));
                pass.Allocate(new Ff7BattlePrimaryFreezeEmitter(origin, 0) { Owner = owner });
                break;
            case 34:
                Ff7BattleBraverPoint center = origin with { Y = -1400 };
                pass.Allocate(new Ff7BattlePrimaryFreezeMesh(center, 1) { Owner = owner });
                pass.Allocate(new Ff7BattlePrimaryFreezeMesh(center, 8) { Owner = owner });
                break;
            case 39:
                pass.Allocate(new Ff7BattlePrimaryFreezeEmitter(origin, 6) { Owner = owner });
                break;
            case 44:
                pass.Allocate(new Ff7BattlePrimaryFreezeMesh(origin with { Y = 0 }, 3) { Owner = owner });
                break;
            case 54:
                pass.Allocate(new Ff7BattlePrimaryFreezeEmitter(origin, 5) { Owner = owner });
                break;
            case 79:
                pass.Allocate(new Ff7BattlePrimaryFreezeEmitter(origin, 7) { Owner = owner });
                pass.Contact(controller.Target);
                break;
            case 94:
                pass.FadeTo(0, 4);
                pass.ReleaseSound(452, 15);
                pass.ReleaseSound(453, 15);
                return null;
        }
        return controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryFreezeEmitter? AdvanceFreezeEmitter(Ff7BattlePrimaryFreezeEmitter emitter, PrimaryPass pass)
    {
        int age = emitter.Age;
        Func<int> random = pass.Context!.NextCrt;
        Ff7BattleBraverPoint origin = emitter.Origin;
        int duration;
        switch (emitter.Resource)
        {
            case 0:
                duration = 20;
                for (int i = 0; i < 3; i++)
                {
                    int distance = 2000 + random() % 3000;
                    BattleRotationWords rotation = new(0, (short)(random() & 4095), (short)(256 - random() % 2560));
                    (short x, short y, short z) = Ff7BattleEffectMatrix.RotateYxzRight(rotation);
                    short sx = (short)(origin.X + x * distance / 4096);
                    short sy = (short)(origin.Y + y * distance / 4096);
                    short sz = (short)(origin.Z + z * distance / 4096);
                    pass.Allocate(new Ff7BattlePrimaryFreezeSnow(origin, age, sx, sy, sz, 1280 + random() % 3328) { Owner = emitter.Owner });
                }
                break;
            case 5:
                duration = 5;
                if (age == 0)
                {
                    pass.Allocate(new Ff7BattlePrimaryFreezeMesh(origin with { Y = 0 }, 5) { Owner = emitter.Owner });
                }
                break;
            case 6:
                duration = 40;
                for (int i = 0; i < 6; i++)
                {
                    int angle = random() & 4095;
                    int distance = 1000 + random() % 500;
                    int sine = Ff7BattleSearchScopeEffect.Sine(angle);
                    int cosine = Ff7BattleSearchScopeEffect.Sine(angle + 1024);
                    short x = (short)(origin.X + (sine * distance >> 12));
                    short y = i < 3 ? (short)(-500 - random() % 2500) : (short)0;
                    short z = (short)(origin.Z + (cosine * distance >> 12));
                    short dx = i < 3 ? (short)0 : (short)(sine * 130 >> 12);
                    short dy = i < 3 ? (short)50 : (short)0;
                    short dz = i < 3 ? (short)0 : (short)(cosine * 130 >> 12);
                    pass.Allocate(new Ff7BattlePrimaryFreezeMist(x, y, z, dx, dy, dz, 4096 + random() % 0x2800) { Owner = emitter.Owner });
                }
                break;
            case 7:
                duration = 9;
                if (age % 3 == 0)
                {
                    Ff7BattleBraverPoint position = origin with { Y = (short)(-320 - random() % 2180) };
                    pass.Allocate(new Ff7BattlePrimaryFreezeMesh(position, 7, 1024 + random() % 768, 768 + random() % 256) { Owner = emitter.Owner });
                }
                break;
            default:
                throw new InvalidDataException("FFVII Freeze has an unknown emitter.");
        }
        return age + 1 == duration ? null : emitter with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryFreezeSnow? AdvanceFreezeSnow(Ff7BattlePrimaryFreezeSnow snow, PrimaryPass pass)
    {
        int age = snow.Age;
        int frame = snow.Start + age;
        if (frame >= 30)
        {
            return null;
        }
        short x = snow.X;
        short y = snow.Y;
        short z = snow.Z;
        short dx = snow.Dx;
        short dy = snow.Dy;
        short dz = snow.Dz;
        if (frame < 25)
        {
            y += (short)(Ff7BattleSearchScopeEffect.Sine(age * 4096 / 40) * 70 >> 12);
        }
        else
        {
            if (frame == 25)
            {
                dx = (short)((snow.Origin.X - x) / 5);
                dy = (short)((snow.Origin.Y - y) / 5);
                dz = (short)((snow.Origin.Z - z) / 5);
            }
            x += dx;
            y += dy;
            z += dz;
        }
        byte weight = ExpandEffectBrightness(Math.Min(128, age * 128 / 5));
        pass.Emit(new Ff7BattlePrimaryFreezeSpriteDraw(x, y, z, 0, snow.Scale, 0, weight));
        return snow with { Age = age + 1, X = x, Y = y, Z = z, Dx = dx, Dy = dy, Dz = dz };
    }

    private static Ff7BattlePrimaryFreezeMesh? AdvanceFreezeMesh(Ff7BattlePrimaryFreezeMesh mesh, PrimaryPass pass)
    {
        int age = mesh.Age;
        int resource = mesh.Resource;
        int scale;
        int vertical;
        int fade;
        switch (resource)
        {
            case 1 when age < 60:
                resource = age is >= 5 and < 45 ? 1 : 2;
                scale = vertical = 1104;
                fade = age < 5 ? 4096 - age * 4096 / 5 : Math.Max(0, age - 45) * 4096 / 15;
                break;
            case 3 when age < 50:
                resource = age < 35 ? 3 : 4;
                scale = vertical = Math.Min(848, 128 + age * 144);
                fade = Math.Max(0, age - 35) * 4096 / 15;
                break;
            case 5 when age < 15:
                scale = 256 + age * 256;
                vertical = 256 + age * 1792 / 15;
                fade = Math.Max(0, age - 10) * 4096 / 5;
                break;
            case 7 when age < 13:
                scale = mesh.Scale;
                vertical = 0;
                fade = Math.Max(0, age - 3) * 4096 / 10;
                mesh = mesh with { Scale = scale + mesh.Growth, Growth = mesh.Growth * 2384 >> 12 };
                break;
            case 8 when age < 8:
                scale = vertical = Math.Min(5376, 1024 + age * 1088);
                fade = Math.Max(0, age - 4) * 1024;
                break;
            case 1 or 3 or 5 or 7 or 8:
                return null;
            default:
                throw new InvalidDataException("FFVII Freeze has an unknown mesh.");
        }
        pass.Emit(new Ff7BattlePrimaryFreezeMeshDraw(mesh.Position, resource, scale, vertical, Ff7BattleStageFade.Alpha((short)fade)));
        return mesh with { Age = age + 1 };
    }
}
