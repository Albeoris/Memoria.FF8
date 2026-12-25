using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattlePandoraTile(byte Rotation, short Dx, short Dy, short Dz);
public sealed record Ff7BattlePandoraGrid(int Focal, ImmutableArray<Ff7BattlePandoraTile> Tiles, ImmutableArray<BattleRotationWords> Spin)
{
    public const int Columns = 40;
    public const int Rows = 21;

    public Matrix4x4 Rotation(int index, int frame)
    {
        BattleRotationWords spin = Spin[index];
        return Ff7BattleEffectMatrix.RotateXyz(new((short)(spin.X * frame), (short)(spin.Y * frame), (short)(spin.Z * frame))).Matrix;
    }

    public Vector3 Center(int index, int frame)
    {
        Ff7BattlePandoraTile tile = Tiles[index];
        int x = index % Columns * 8 - 156 + tile.Dx * frame;
        int y = index / Columns * 8 - 116 + tile.Dy * frame + 5 * frame * (frame - 1) / 2;
        int z = Focal * 4;
        int speed = tile.Dz;
        for (int step = 0; step < frame; step++)
        {
            z += speed;
            speed -= speed >> 4;
        }
        return new(x * 4, y * 4, z);
    }
}

public readonly record struct Ff7BattlePandoraStar(short X, short Y, short Z, short Age, short Dx, short Dy, short Dz, short Length, byte Red, byte Green, byte Blue)
{
    public bool Visible(int focal)
    {
        if (Age < 10 || Z <= 0)
        {
            return false;
        }
        float x = (320 * Z + X * (focal * 2f)) / Z;
        float y = (240 * Z + Y * (focal * 2f)) / Z;
        return x is >= -80 and <= 720 && y is >= -80 and <= 400;
    }
}

public sealed record Ff7BattlePrimaryPandoraController(ushort Targets, Ff7BattlePandoraGrid? Grid = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPandoraStars(ImmutableArray<Ff7BattlePandoraStar> Stars) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPandoraModel(int Model, bool Outer = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPandoraShatter(Ff7BattlePandoraGrid Grid) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPandoraModelDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryPandoraLinesDraw(int Focal, ImmutableArray<Ff7BattlePandoraStar> Stars) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryPandoraShatterDraw(Ff7BattlePandoraGrid Grid, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState SchedulePandora(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryPandoraController(targets) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecutePandora(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryPandoraController controller:
                return AdvancePandoraController(controller, pass);
            case Ff7BattlePrimaryPandoraStars stars:
                return AdvancePandoraStars(stars, pass);
            case Ff7BattlePrimaryPandoraModel model:
                return AdvancePandoraModel(model, pass);
            case Ff7BattlePrimaryPandoraShatter shatter:
                pass.Emit(new Ff7BattlePrimaryPandoraShatterDraw(shatter.Grid, shatter.Age));
                return shatter.Age == 30 ? null : shatter with { Age = shatter.Age + 1 };
            default:
                throw new InvalidDataException("FFVII Pandora's Box has an unknown callback.");
        }
    }

    private static int PandoraFocal(PrimaryPass pass)
    {
        SceneCameraPlacement camera = pass.Context?.CurrentCamera?.Invoke() ?? throw new InvalidOperationException("FFVII Pandora's Box requires the rendered camera.");
        return camera.FocalLength ?? 512;
    }

    private static Ff7BattlePandoraGrid CreatePandoraGrid(PrimaryPass pass)
    {
        Func<int> random = pass.Context!.NextCrt;
        ImmutableArray<Ff7BattlePandoraTile>.Builder tiles = ImmutableArray.CreateBuilder<Ff7BattlePandoraTile>(Ff7BattlePandoraGrid.Rows * Ff7BattlePandoraGrid.Columns);
        for (int row = 0; row < Ff7BattlePandoraGrid.Rows; row++)
        {
            for (int column = 0; column < Ff7BattlePandoraGrid.Columns; column++)
            {
                byte rotation = (byte)(random() % 15);
                int value = random();
                short dx = (short)(column * 2 - 40 - ((column - 20) >> 1));
                short dy = (short)(row * 2 - 48 - (value & 3));
                short dz = (short)((row - 32) * 2 * (value % 5));
                tiles.Add(new(rotation, dx, dy, dz));
            }
        }
        ImmutableArray<BattleRotationWords>.Builder spin = ImmutableArray.CreateBuilder<BattleRotationWords>(15);
        for (int i = 0; i < 15; i++)
        {
            int range = 72 + 48 * i;
            short Step() => (short)(random() % (range * 2) - range);
            spin.Add(new(Step(), Step(), Step()));
        }
        return new(PandoraFocal(pass), tiles.MoveToImmutable(), spin.MoveToImmutable());
    }

    private static Ff7BattlePrimaryPandoraController? AdvancePandoraController(Ff7BattlePrimaryPandoraController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int owner = controller.Owner;
        switch (age)
        {
            case 0:
                controller = controller with { Grid = CreatePandoraGrid(pass) };
                pass.Allocate(new Ff7BattlePrimaryPandoraStars([]) { Owner = owner });
                pass.Allocate(new Ff7BattlePrimaryPandoraModel(4) { Owner = owner });
                break;
            case 23:
                pass.HideScene = true;
                break;
            case 24:
                pass.Allocate(new Ff7BattlePrimaryPandoraModel(5, true) { Owner = owner });
                pass.Allocate(new Ff7BattlePrimaryPandoraModel(5) { Owner = owner });
                break;
            case 34:
            case 35:
            case 37:
                pass.Allocate(new Ff7BattlePrimaryPandoraModel(age == 34 ? 1 : age == 35 ? 2 : 3) { Owner = owner });
                break;
            case 90:
                pass.Allocate(new Ff7BattlePrimaryPandoraModel(0) { Owner = owner });
                break;
            case 225:
                pass.HideScene = false;
                pass.Allocate(new Ff7BattlePrimaryPandoraShatter(controller.Grid ?? throw new InvalidDataException("FFVII Pandora's Box lost its tile grid.")) { Owner = owner });
                break;
            case 250:
                pass.ContactMask(controller.Targets);
                break;
            case 255:
                pass.ReleaseSound(295, 15);
                pass.ReleaseSound(296, 15);
                return null;
        }
        return controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryPandoraModel? AdvancePandoraModel(Ff7BattlePrimaryPandoraModel model, PrimaryPass pass)
    {
        int age = model.Age;
        Ff7BattleBraverPoint position;
        Ff7BattleSearchScopeBasis basis;
        int scale;
        int last;
        switch (model.Model)
        {
            case 0:
                position = new((short)Math.Min(0, -200 + age * 2), (short)(-40 - age * 3), (short)(512 + age * 80));
                basis = Ff7BattleEffectMatrix.RotateYxz(new(1024, (short)(-1024 + Math.Min(age, 60) * 17), 0));
                scale = 2912;
                last = 135;
                break;
            case 1:
                position = new((short)(-1300 + age * 63), (short)(100 - age * 11), (short)(2000 - age * 34));
                basis = Ff7BattleEffectMatrix.RotateXyz(new((short)(age * 32), (short)(age * 24), 0));
                scale = 512;
                last = 65;
                break;
            case 2:
                position = new((short)(-1300 + age * 52), (short)(-100 + age * 3), (short)(2200 - age * 64));
                basis = Ff7BattleEffectMatrix.RotateXyz(new((short)(age * 20), (short)(age * 38), 0));
                scale = 500;
                last = 65;
                break;
            case 3:
                position = new((short)(1300 - age * 39), (short)(80 - age * 4), (short)(1800 - age * 22));
                basis = Ff7BattleEffectMatrix.RotateXyz(new((short)(age * 28), (short)(age * 36), 0));
                scale = 409;
                last = 65;
                break;
            case 4:
                position = new(-170, -130, 512);
                basis = WaveIdentity;
                scale = Math.Min(20, Math.Min(age, 51 - age)) * 163;
                last = 50;
                break;
            case 5:
                position = model.Outer ? new(0, -1140, 19400) : new(0, -1120, 19100);
                basis = Ff7BattleEffectMatrix.RotateXyz(model.Outer ? new(0, (short)(age * 6), (short)(256 + age * 4)) : new(0, (short)(age * 4), (short)(age * 3)));
                scale = model.Outer ? 3686 : 3481;
                last = 201;
                break;
            default:
                throw new InvalidDataException("FFVII Pandora's Box has an unknown model.");
        }
        pass.Emit(new Ff7BattlePrimaryPandoraModelDraw(model.Model, position, Ff7BattleEffectMatrix.Scale(basis, scale, scale, scale), model.Model == 5 ? (byte)96 : (byte)255));
        return age == last ? null : model with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryPandoraStars? AdvancePandoraStars(Ff7BattlePrimaryPandoraStars field, PrimaryPass pass)
    {
        int age = field.Age;
        if (age < 30)
        {
            return field with { Age = age + 1 };
        }
        int focal = PandoraFocal(pass);
        int count = age switch
        {
            < 100 => 7,
            < 140 => 10,
            < 160 => 14,
            <= 215 => 18,
            _ => 0
        };
        int capacity = Math.Min(300, field.Stars.Length + count);
        if (field.Stars.Length > capacity)
        {
            throw new InvalidDataException("FFVII Pandora's Box exceeds its streak capacity.");
        }
        ImmutableArray<Ff7BattlePandoraStar>.Builder next = ImmutableArray.CreateBuilder<Ff7BattlePandoraStar>(capacity);
        bool draw = false;
        foreach (Ff7BattlePandoraStar star in field.Stars)
        {
            if (star.Age == 0 || star.Age >= 10 && !star.Visible(focal))
            {
                next.Add(default);
                continue;
            }
            bool moving = star.Age >= 10;
            draw |= moving;
            short zSpeed = moving ? (short)(star.Dz + (star.Dz >> 2) - (age >> 1)) : star.Dz;
            short length = moving ? (short)(star.Length + (age >> 1) + (star.Length >> 5)) : star.Length;
            next.Add(star with
            {
                X = (short)(star.X + star.Dx),
                Y = (short)(star.Y + star.Dy),
                Z = (short)(star.Z + star.Dz),
                Age = moving ? star.Age : (short)(star.Age + 1),
                Dz = zSpeed,
                Length = length
            });
        }
        if (draw)
        {
            pass.Emit(new Ff7BattlePrimaryPandoraLinesDraw(focal, field.Stars));
        }
        if (age == 225)
        {
            return null;
        }
        Func<int> random = pass.Context!.NextCrt;
        short initial = (short)(age * (age < 100 ? 1 : age < 140 ? 4 : age < 160 ? 8 : 17));
        for (int slot = 0; slot < capacity && count > 0; slot++)
        {
            if (slot < next.Count && next[slot].Age != 0)
            {
                continue;
            }
            (short x, short y, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(random() % 5460 - 2730, random() % 5460 - 2730, -(random() & 4095)), out _);
            int speed = age + (age >> 1) + random() % 170 + 100;
            Ff7BattlePandoraStar star = new(0, -1100, 20000, 1, (short)(x * speed >> 12), (short)(y * speed >> 12), (short)(z * speed >> 12), initial, (byte)((x & 63) + 72), (byte)((y & 63) + 74), (byte)((z & 63) + 68));
            if (slot == next.Count)
            {
                next.Add(star);
            }
            else
            {
                next[slot] = star;
            }
            count--;
        }
        next.Count = capacity;
        return field with { Age = age + 1, Stars = next.MoveToImmutable() };
    }
}
