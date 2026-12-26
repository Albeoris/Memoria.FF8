using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryIfrit(Ff7BattleSummonSpace Space) : Ff7BattlePrimaryCallback;
public enum Ff7BattleIfritPart
{
    Ground,
    Rise,
    Plume,
    Motion,
    Blast,
    Smoke,
    Charge,
    Flight,
    Ring,
    Eruption,
    Flame,
    Heat
}

public sealed record Ff7BattlePrimaryIfritLayer(Ff7BattleSummonSpace Space, Ff7BattleIfritPart Part, Ff7BattleParticlePoint Position = default, int Scale = 0, int Height = 0, int Yaw = 0, Ff7BattleParticlePoint Velocity = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIfritEmber(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIfritDraw(int Resource, Ff7BattleParticlePoint Position, Ff7BattleSearchScopeBasis? Basis, int Fade = 0, int Frame = 0, int Scale = 4096) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryIfritMeshDraw(bool Ground, Ff7BattleParticlePoint Position, Ff7BattleSearchScopeBasis Basis, int Frame, int Fade) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryIfritEmberDraw(Ff7BattleParticlePoint Position, byte Green) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryIfritCaptureDraw(int Frame) : Ff7BattlePrimaryDraw
{
    public int Red => Frame < 5 ? Frame * 127 / 5 : 127 - (Frame - 5) * 127 / 5;
    public int Shift(int row) => (Ff7BattleSearchScopeEffect.Sine((row + Frame * 8) * 64) + 512) >> 10;
}

public static partial class Ff7BattlePrimaryEffects
{
    // The summon camera occupies one native slot through the entire flight and impact.
    private const int IfritCameraSlots = 1;

    public static Ff7BattlePrimaryState ScheduleIfrit(Ff7BattlePrimaryState state, int targetZ, int yaw, int owner = 0)
    {
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryIfrit(new(targetZ, yaw)) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteIfrit(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        return callback switch
        {
            Ff7BattlePrimaryIfrit main => AdvanceIfrit(main, pass),
            Ff7BattlePrimaryIfritLayer layer => AdvanceIfritLayer(layer, pass),
            Ff7BattlePrimaryIfritEmber ember => AdvanceIfritEmber(ember, pass),
            _ => throw new InvalidDataException("Unknown FFVII Ifrit callback.")
        };
    }

    private static Ff7BattlePrimaryIfrit? AdvanceIfrit(Ff7BattlePrimaryIfrit main, PrimaryPass pass)
    {
        int age = main.Age;
        Ff7BattleSummonSpace space = main.Space;
        Func<int> random = pass.Context!.NextCrt;
        void Start(Ff7BattleIfritPart part)
        {
            pass.TryAllocate(new Ff7BattlePrimaryIfritLayer(space, part) { Owner = main.Owner }, reservedSlots: IfritCameraSlots);
        }
        switch (age)
        {
            case 0:
                pass.StageRed = 128;
                pass.StageGreen = pass.StageBlue = 0;
                pass.FadeTo(1024, 4);
                break;
            case 4:
                Start(Ff7BattleIfritPart.Ground);
                break;
            case 14:
                Start(Ff7BattleIfritPart.Rise);
                Start(Ff7BattleIfritPart.Plume);
                Start(Ff7BattleIfritPart.Motion);
                break;
            case >= 44 and < 49:
                var origin = space.World(0, random() % 1000 - 3500, 0);
                int yaw = random() & 4095;
                pass.TryAllocate(new Ff7BattlePrimaryIfritLayer(space, Ff7BattleIfritPart.Blast, origin, 384 + (random() & 127), Yaw: yaw) { Owner = main.Owner }, reservedSlots: IfritCameraSlots);
                break;
            case >= 115 and < 144:
                Vector3 joint = pass.Context.SummonPoint?.Invoke(5, new(0, 150, 0)) ?? throw new InvalidOperationException("FFVII Ifrit requires its live summon joint.");
                Ff7BattleParticlePoint anchor = new((short)joint.X, (short)joint.Y, (short)joint.Z);
                for (int i = 0; i < 2; i++)
                {
                    short Speed(int value) => (short)(value + random() % 10 - 5);
                    Ff7BattleParticlePoint speed = new(Speed(i == 0 ? -10 : 20), Speed(0), Speed(i == 0 ? -10 : -30));
                    pass.TryAllocate(new Ff7BattlePrimaryIfritLayer(space, Ff7BattleIfritPart.Smoke, anchor, 512 + (random() & 511), Velocity: speed) { Owner = main.Owner }, reservedSlots: IfritCameraSlots);
                }
                break;
            case 144:
                Start(Ff7BattleIfritPart.Charge);
                break;
            case 162:
                Start(Ff7BattleIfritPart.Flight);
                break;
            case 182:
                Start(Ff7BattleIfritPart.Eruption);
                break;
            case 197:
                Start(Ff7BattleIfritPart.Heat);
                break;
            case 212:
                pass.FadeTo(0, 4);
                return null;
        }
        return main with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryIfritLayer? AdvanceIfritLayer(Ff7BattlePrimaryIfritLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        Ff7BattleSummonSpace space = layer.Space;
        Ff7BattleParticlePoint position = layer.Position;
        Ff7BattleParticlePoint velocity = layer.Velocity;
        int scale = layer.Scale;
        int yaw = layer.Yaw;
        int duration;
        Ff7BattleSearchScopeBasis Diagonal(int x, int y, int z) => new(new((short)(x * space.Sign), 0, 0), new(0, (short)y, 0), new(0, 0, (short)(z * space.Sign)));
        switch (layer.Part)
        {
            case Ff7BattleIfritPart.Ground:
                duration = 40;
                if (age < duration)
                {
                    int radius = Math.Min(4096, age * 4096 / 10);
                    var basis = Diagonal(radius, radius, radius);
                    pass.Emit(new Ff7BattlePrimaryIfritMeshDraw(true, space.World(0, 0, 0), basis, age, 0));
                    pass.Emit(new Ff7BattlePrimaryIfritDraw(0, space.World(0, 0, 0), basis));
                }
                break;
            case Ff7BattleIfritPart.Rise:
                duration = 15;
                if (age < duration)
                {
                    int radius = 8192 + Math.Min(10, age) * 2048 / 10;
                    var basis = Diagonal(radius, Math.Min(10, age) * 12288 / 10, radius);
                    pass.Emit(new Ff7BattlePrimaryIfritDraw(1, space.World(0, 0, 0), basis, Math.Max(0, age - 10) * 4096 / 5));
                }
                break;
            case Ff7BattleIfritPart.Plume:
                duration = 80;
                if (age < duration)
                {
                    EmitIfritPlumes(space, age, pass);
                }
                break;
            case Ff7BattleIfritPart.Motion:
                // The clip owner reads the actor position. Keep the movement callback in slot order.
                duration = 168;
                break;
            case Ff7BattleIfritPart.Blast:
                duration = 20;
                if (age < duration)
                {
                    int radius = scale * (4096 + (Ff7BattleSearchScopeEffect.Sine(age * 4096 / 20 / 4) * 3000 >> 12)) >> 12;
                    var basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateYxz(new(0, (short)yaw, 0)), radius, scale, radius);
                    int fade = age < 10 ? 4096 - age * 4096 / 10 : (age - 10) * 4096 / 10;
                    pass.Emit(new Ff7BattlePrimaryIfritDraw(13, position, space.World(basis), fade));
                    yaw += 128;
                }
                break;
            case Ff7BattleIfritPart.Smoke:
                pass.Emit(new Ff7BattlePrimaryIfritDraw(14, position, null, Frame: age, Scale: scale));
                if (age == 15)
                {
                    return null;
                }
                position = new((short)(position.X - space.Sign * velocity.X), (short)(position.Y + velocity.Y), (short)(position.Z - space.Sign * velocity.Z));
                velocity = new((short)(velocity.X * 3840 >> 12), (short)(velocity.Y * 3840 >> 12), (short)((velocity.Z * 3840 >> 12) + 5));
                return layer with { Age = age + 1, Position = position, Velocity = velocity };
            case Ff7BattleIfritPart.Charge:
                duration = 18;
                if (age < duration)
                {
                    int t = Math.Min(15, age + 1);
                    int jump = age + 1 - t;
                    int fade = age >= 15 ? 0 : 4096 - ((age & 1) == 0 ? 2048 : 4096) * age / 15;
                    var point = space.World(0, -2500 - t * 10 + jump * 1000, 1500 - t * 20 + jump * 2000);
                    var basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateYxz(new(256, 2048, (short)yaw)), 1024, 1024, 256 + age * 1792 / 15);
                    pass.Emit(new Ff7BattlePrimaryIfritMeshDraw(false, point, space.World(basis), age, fade));
                    yaw += 16 + (age + 1) * 48 / 18;
                }
                break;
            case Ff7BattleIfritPart.Flight:
                duration = 20;
                if (age < duration)
                {
                    EmitIfritTrail(layer, pass);
                }
                break;
            case Ff7BattleIfritPart.Ring:
                duration = 10;
                if (age < duration)
                {
                    int radius = 768 + (scale - 768) * age / 10;
                    var basis = Diagonal(radius, radius, 768 + (layer.Height - 768) * age / 10);
                    pass.Emit(new Ff7BattlePrimaryIfritDraw(3, position, basis, Math.Max(0, age - 5) * 4096 / 5));
                }
                break;
            case Ff7BattleIfritPart.Eruption:
                Func<int> random = pass.Context!.NextCrt;
                for (int i = 0; i < 3; i++)
                {
                    var origin = space.World(random() % 6000 - 3000, 0, random() % 10000);
                    pass.TryAllocate(new Ff7BattlePrimaryIfritLayer(space, Ff7BattleIfritPart.Flame, origin, 6144 + (random() & 4095), 6144 + (random() & 4095)) { Owner = layer.Owner }, reservedSlots: IfritCameraSlots);
                }
                return age == 5 ? null : layer with { Age = age + 1 };
            case Ff7BattleIfritPart.Flame:
                var flame = new Ff7BattleSearchScopeBasis(new(0, 0, (short)scale), new(0, (short)layer.Height, 0), new(4096, 0, 0));
                pass.Emit(new Ff7BattlePrimaryIfritDraw(4 + age, position, space.World(flame)));
                return age == 8 ? null : layer with { Age = age + 1 };
            case Ff7BattleIfritPart.Heat:
                duration = 10;
                if (age < duration)
                {
                    pass.Emit(new Ff7BattlePrimaryIfritCaptureDraw(age));
                }
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Ifrit layer.");
        }
        return age >= duration ? null : layer with { Age = age + 1, Yaw = yaw };
    }

    private static void EmitIfritPlumes(Ff7BattleSummonSpace space, int age, PrimaryPass pass)
    {
        int growth = Math.Max(0, age - 30);
        int fade = growth * 4096 / 50;
        int stretch = growth * 20480 / 50;
        var origin = space.World(0, -1200 - Math.Min(age, 30) * 2000 / 30, 0);
        var rotation = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age * 64), 0));
        for (int i = 0; i < 2; i++)
        {
            int scale = i == 0 ? 6656 : 7168;
            int width = scale * (4096 + fade) >> 12;
            int height = scale * (4096 + stretch) >> 12;
            int x = i == 0 ? width : height;
            int y = i == 0 ? height : width;
            // Each plume is stretched after rotating, with signed 16-bit matrix components.
            Ff7BattleBraverPoint Axis(Ff7BattleBraverPoint p) => new((short)(p.X * x / 4096), (short)(p.Y * y / 4096), (short)(p.Z * width / 4096));
            var basis = new Ff7BattleSearchScopeBasis(Axis(rotation.Right), Axis(rotation.Up), Axis(rotation.Forward));
            pass.Emit(new Ff7BattlePrimaryIfritDraw(2, origin, space.World(basis), fade));
        }
    }

    private static void EmitIfritTrail(Ff7BattlePrimaryIfritLayer layer, PrimaryPass pass)
    {
        var space = layer.Space;
        Func<int> random = pass.Context!.NextCrt;
        var vertices = pass.Context.IfritFlight?.Invoke() ?? throw new InvalidOperationException("FFVII Ifrit requires its flame vertices.");
        int z = -5000 + layer.Age * 30000 / 20;
        int length = -768 - layer.Age * 1500 / 20;
        var basis = new Ff7BattleSearchScopeBasis(new(-768, 0, 0), new(0, 768, 0), new(0, 0, (short)length));
        pass.Emit(new Ff7BattlePrimaryIfritMeshDraw(false, space.World(0, -1000, z), space.World(basis), layer.Age, 0));
        if ((layer.Age & 1) == 0)
        {
            var origin = space.World(0, -1000, z - 1000);
            pass.TryAllocate(new Ff7BattlePrimaryIfritLayer(space, Ff7BattleIfritPart.Ring, origin, 768 + (random() & 255), 1024 + (random() & 511)) { Owner = layer.Owner }, reservedSlots: IfritCameraSlots);
        }
        // The emitters still choose a vertex and velocity when no callback can be installed.
        for (int i = 0; i < 15; i++)
        {
            var p = vertices[random() % vertices.Count];
            var point = space.World(-768 * p.X / 4096, -1000 + 768 * p.Y / 4096, z + length * p.Z / 4096);
            Ff7BattleParticlePoint speed = new((short)(-768 * (p.X / 2) / 4096 * space.Sign), (short)(768 * (p.Y / 2) / 4096), (short)(length * (random() % 50) / 4096 * space.Sign));
            pass.TryAllocate(new Ff7BattlePrimaryIfritEmber(point, speed) { Owner = layer.Owner }, reservedSlots: IfritCameraSlots);
        }
    }

    private static Ff7BattlePrimaryIfritEmber? AdvanceIfritEmber(Ff7BattlePrimaryIfritEmber ember, PrimaryPass pass)
    {
        var p = ember.Position;
        var camera = pass.Context!.CurrentCamera?.Invoke() ?? throw new InvalidOperationException("FFVII Ifrit requires the current summon camera.");
        var point = BattleCameraBasis.Create(camera).Transform(new(p.X, p.Y, p.Z));
        if (point.Z <= 0)
        {
            return null;
        }
        float scale = (camera.FocalLength ?? 512) / point.Z;
        float x = 160 + camera.ScreenOffset.X + point.X * scale;
        float y = 120 + camera.ScreenOffset.Y - point.Y * scale;
        if (x is < 0 or > 320 || y is < 0 or > 168)
        {
            return null;
        }
        pass.Emit(new Ff7BattlePrimaryIfritEmberDraw(p, (byte)pass.Context.NextCrt()));
        if (ember.Age == 14)
        {
            return null;
        }
        var v = ember.Velocity;
        return ember with
        {
            Age = ember.Age + 1,
            Position = new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z)),
            Velocity = new((short)(v.X * 3584 >> 12), (short)(v.Y * 3584 >> 12), (short)(v.Z * 3584 >> 12))
        };
    }
}
