using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleGungnirPoint(int X, int Y, int Z)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public Vector3 Position => new(X, Y, Z);

    public static implicit operator Ff7BattleGungnirPoint(Ff7BattleBraverPoint point) => new(point.X, point.Y, point.Z);
}
public sealed record Ff7BattleGungnirPose(Ff7BattleGungnirPoint Origin, Ff7BattleSearchScopeBasis Basis);
public readonly record struct Ff7BattleGungnirStream(short Yaw, short Roll, short Speed, short Remaining);
public readonly record struct Ff7BattleGungnirDrop(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity, short Slot, byte Age, byte Type);
public sealed record Ff7BattlePrimaryGungnirController(int TargetX, Ff7BattleSummonSpace Space, int Bones, int TargetY) : Ff7BattlePrimaryCallback
{
    public int CloudYaw { get; init; }
    public int RayYaw { get; init; }
    public int RainSlot { get; init; }
    public ImmutableArray<Ff7BattleGungnirStream> Streams { get; init; } = [];
    public ImmutableArray<Ff7BattleGungnirDrop> Clouds { get; init; } = [];
    public ImmutableArray<Ff7BattleGungnirDrop> Rain { get; init; } = [];
    public Ff7BattleGungnirPoint? Launch { get; init; }
    public Ff7BattleGungnirPose? Last { get; init; }

    internal Ff7BattleBraverPoint World(int x, int y, int z) => new((short)(TargetX + Space.Sign * x), (short)y, (short)(Space.TargetZ + Space.Sign * z));
}
public sealed record Ff7BattlePrimaryGungnirParticle(int Resource, Ff7BattleBraverPoint Position, int Yaw, int Scale, int Start, int Width = 0, Ff7BattleParticlePoint Velocity = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGungnirDraw(int Resource, int Frame, Ff7BattleGungnirPoint Position, int Scale = 4096, int Transparency = 0, Ff7BattleSearchScopeBasis? Basis = null, Ff7BattleGungnirPose? Last = null, ImmutableArray<Ff7BattleGungnirDrop>? Particles = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleGungnir(Ff7BattlePrimaryState state, int targetX, int targetZ, int yaw, int bones, int targetY = 0, int owner = 0)
    {
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryGungnirController(targetX, new(targetZ, yaw), bones, targetY) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteGungnir(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryGungnirParticle particle)
        {
            return AdvanceGungnirParticle(particle, pass);
        }
        Ff7BattlePrimaryGungnirController controller = (Ff7BattlePrimaryGungnirController)callback;
        Ff7BattlePrimaryContext context = pass.Context!;
        int t = controller.Age;
        if (t == 395)
        {
            return null;
        }
        if (t == 20)
        {
            pass.StageRed = pass.StageGreen = 16;
            pass.StageBlue = 0;
            pass.FadeTo(4080, 110);
        }
        if (t is >= 315 and <= 380)
        {
            int fade = t switch
            {
                < 330 => 4080 + (-8176 * ((t - 315) * 4096 / 15) >> 12),
                < 340 => -4096,
                _ => -4096 + (t - 340) * 4096 / 40
            };
            pass.StageRed = pass.StageGreen = (byte)(fade > 0 ? 16 : 255);
            pass.StageBlue = (byte)(fade > 0 ? 0 : 255);
            pass.StageTransparency = (short)Math.Abs(fade);
        }
        if (t is >= 5 and < 190)
        {
            int phase = t < 20 ? (t - 5) * 4096 / 15 : t < 130 ? 4096 : 4096 - (t - 130) * 4096 / 60;
            pass.Emit(new Ff7BattlePrimaryGungnirDraw(8, t, controller.World(0, -2000, -3000), 3072 * phase >> 12, Basis: controller.Space.World(Ff7BattleEffectMatrix.RotateYxz(default))));
        }
        if (t is >= 5 and < 250)
        {
            controller = AdvanceGungnirWeather(controller, pass, context);
        }
        if (t is >= 100 and < 315 or >= 360)
        {
            controller = AdvanceGungnirLance(controller, pass, context);
        }
        if (t is >= 280 and < 315)
        {
            int spin = Math.Max(0, t - 299);
            int fade = Math.Max(0, 3072 + (-3072 * (Math.Max(0, t - 300) * 4096 / 5) >> 12));
            int morph = Ff7BattleWhirlsandSurface.Ease(Math.Max(0, t - 300) * 4096 / 15, 4);
            pass.Emit(new Ff7BattlePrimaryGungnirDraw(0, morph, controller.World(0, -20000, 0), Transparency: fade, Basis: controller.Space.World(Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(spin * 8), 0)))));
            pass.Emit(new Ff7BattlePrimaryGungnirDraw(1, morph, controller.World(Math.Min(0, (t - 299) * 5), -19850, 0), Transparency: fade, Basis: controller.Space.World(Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(spin * -8), 0)))));
            pass.Emit(new Ff7BattlePrimaryGungnirDraw(15, t, controller.World(0, 0, 0)));
        }
        if (t is >= 300 and < 340)
        {
            int yaw = controller.RayYaw + 1024 + (context.NextCrt() & 2047);
            bool falling = t >= 315;
            int roll = falling ? 640 + (context.NextCrt() & 127) : 896;
            int width = 100 + context.NextCrt() % 200;
            pass.Allocate(new Ff7BattlePrimaryGungnirParticle(falling ? 14 : 13, falling ? controller.World(0, -9000, 3400) : controller.World(0, -22000, 0), yaw + controller.Space.Yaw, falling ? 16384 : 4096, t, width, new(0, 0, (short)roll)) { Owner = controller.Owner });
            controller = controller with { RayYaw = yaw };
        }
        if (t == 355)
        {
            ReadOnlySpan<(int X, int Y, int Z, int Scale)> winds = [(-200, 0, 3200, 768), (200, -200, 3400, 1024), (-250, -400, 3500, 1280), (50, -600, 3600, 1024)];
            foreach (var wind in winds)
            {
                pass.Allocate(new Ff7BattlePrimaryGungnirParticle(2, controller.World(wind.X, wind.Y, wind.Z), controller.Space.Yaw + (context.NextCrt() & 4095), wind.Scale, t) { Owner = controller.Owner });
            }
        }
        if (t is >= 365 and < 380)
        {
            int age = t - 365;
            int scale = Ff7BattleSearchScopeEffect.Sine(age * 4096 / 15 / 4) * 12288 >> 12;
            pass.Emit(new Ff7BattlePrimaryGungnirDraw(4, age, controller.World(0, 0, 3400), scale, Math.Max(0, age - 5) * 4096 / 10, controller.Space.World(Ff7BattleEffectMatrix.RotateYxz(default))));
            if (age < 10)
            {
                pass.Emit(new Ff7BattlePrimaryGungnirDraw(3, age, controller.World(0, controller.TargetY, 3400), Math.Min(age, 5) * 16384 / 5, Math.Max(0, age - 5) * 4096 / 5));
            }
            if (age == 0)
            {
                for (int i = 0; i < 20; i++)
                {
                    int angle = i * 4096 / 20 + context.NextCrt() % 204;
                    int speed = 200 + context.NextCrt() % 200;
                    Ff7BattleParticlePoint velocity = new((short)(controller.Space.Sign * (Ff7BattleSearchScopeEffect.Sine(angle) * speed >> 12)), 0, (short)(controller.Space.Sign * (Ff7BattleSearchScopeEffect.Sine(angle + 1024) * speed >> 12)));
                    pass.Allocate(new Ff7BattlePrimaryGungnirParticle(7, controller.World(0, 0, 3400), 0, 16384, t, Velocity: velocity) { Owner = controller.Owner });
                }
            }
        }
        return controller with { Age = t + 1 };
    }

    private static Ff7BattlePrimaryGungnirController AdvanceGungnirWeather(Ff7BattlePrimaryGungnirController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = controller.Age - 5;
        int rate = age < 110 ? 128 : age < 125 ? 128 + (3712 * ((age - 110) * 4096 / 15) >> 12) : 3840;
        int count = (rate + ((rate * age) & 255)) >> 8;
        int cursor = controller.RainSlot;
        Span<Ff7BattleGungnirDrop> rain = stackalloc Ff7BattleGungnirDrop[360];
        int active = 0;
        foreach (var drop in controller.Rain)
        {
            Ff7BattleParticlePoint p = drop.Position;
            if (p.Y + 1000 <= 0)
            {
                rain[active++] = drop with { Position = new(p.X, (short)(p.Y + 500), (short)(p.Z - 50)) };
            }
        }
        for (int i = 0; i < count; i++)
        {
            Ff7BattleParticlePoint start = new((short)(context.NextCrt() % 9000 - 4500), (short)(context.NextCrt() % 500 - 5000), (short)(context.NextCrt() % 5000));
            rain[active++] = new(start, default, (short)cursor, 0, 0);
            cursor = (cursor + 1) % 360;
        }
        ImmutableArray<Ff7BattleGungnirDrop> drops = ImmutableArray.Create(rain[..active]);
        if (active > 0)
        {
            pass.Emit(new Ff7BattlePrimaryGungnirDraw(10, controller.Space.Sign, controller.World(0, 0, 0), Particles: drops));
        }
        ReadOnlySpan<int> flashes = [20, 43, 80, 83, 105, 150, 196];
        foreach (int flash in flashes)
        {
            if (age == flash || age == flash + 1)
            {
                byte white = age == flash ? (byte)255 : (byte)127;
                pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw(white, white, white));
            }
        }
        controller = controller with { RainSlot = cursor, Rain = drops };
        if (controller.Age is >= 20 and <= 150)
        {
            controller = AdvanceGungnirClouds(controller, pass, context);
        }
        return controller;
    }

    private static Ff7BattlePrimaryGungnirController AdvanceGungnirClouds(Ff7BattlePrimaryGungnirController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int t = controller.Age;
        int yaw = controller.CloudYaw;
        Span<Ff7BattleGungnirDrop> cloud = stackalloc Ff7BattleGungnirDrop[500];
        Span<Ff7BattleGungnirStream> streams = stackalloc Ff7BattleGungnirStream[15];
        streams.Clear();
        controller.Streams.AsSpan().CopyTo(streams);
        cloud.Clear();
        int high = 0;
        foreach (var drop in controller.Clouds)
        {
            if (drop.Age == byte.MaxValue)
            {
                cloud[drop.Slot] = drop with { Age = 0 };
                high = Math.Max(high, drop.Slot + 1);
                continue;
            }
            int age = drop.Age + 1;
            if (drop.Type == 1 ? age >= 45 || t >= 115 : age >= 16)
            {
                continue;
            }
            Ff7BattleParticlePoint p = drop.Position;
            Ff7BattleParticlePoint v = drop.Velocity;
            Ff7BattleParticlePoint next = new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z));
            v = drop.Type switch
            {
                1 => new((short)(v.X * 4080 >> 12), (short)(v.Y * 4080 >> 12), (short)(v.Z * 4160 >> 12)),
                3 => new((short)(v.X * 3840 >> 12), (short)(v.Y * 4224 >> 12), (short)(v.Z * 3840 >> 12)),
                _ => v
            };
            cloud[drop.Slot] = new(next, v, drop.Slot, (byte)age, drop.Type);
            high = Math.Max(high, drop.Slot + 1);
        }

        // The bone emitter is allocated after the cloud pass. Its rows begin drawing on the next pass.
        int nextSlot = 0;
        int emit = t < 100 || t is >= 130 and < 135 ? 5 : t < 130 ? 3 : 0;
        for (int i = 0; i < emit; i++)
        {
            while (cloud[nextSlot].Type != 0)
            {
                nextSlot++;
            }
            Ff7BattleParticlePoint p;
            Ff7BattleParticlePoint v;
            byte type;
            if (t < 100)
            {
                type = 1;
                p = new((short)(context.NextCrt() % 200 - 100), (short)(context.NextCrt() % 200 - 2100), (short)(context.NextCrt() % 200 - 3100));
                ref Ff7BattleGungnirStream stream = ref streams[(t - 20) % 3 * 5 + i];
                if (stream.Remaining == 0)
                {
                    yaw += 1024 + (context.NextCrt() & 2047);
                    stream = new((short)yaw, (short)(384 + (context.NextCrt() & 127)), (short)(100 + context.NextCrt() % 50), (short)(3 + (context.NextCrt() & 1)));
                }
                else
                {
                    stream = stream with { Remaining = (short)(stream.Remaining - 1) };
                }
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(stream.Yaw, 1024, stream.Roll));
                Ff7BattleBraverPoint direction = Ff7BattleEffectMatrix.Transform(new(0, stream.Speed, 0), basis);
                v = new(direction.X, direction.Y, direction.Z);
                stream = stream with { Yaw = (short)(stream.Yaw + 256) };
            }
            else if (t < 130)
            {
                type = 2;
                int joint = controller.Bones == 0 ? 0 : context.NextCrt() % controller.Bones;
                Vector3 point = context.SummonPoint!(joint, Vector3.Zero);
                p = new((short)(((int)point.X - controller.TargetX) * controller.Space.Sign + context.NextCrt() % 400 - 1200),
                    (short)((int)point.Y + context.NextCrt() % 400 - 200),
                    (short)(((int)point.Z - controller.Space.TargetZ) * controller.Space.Sign + context.NextCrt() % 400 + 300));
                v = new(0, -20, -40);
            }
            else
            {
                type = 3;
                short pitch = (short)(256 + (context.NextCrt() & 255));
                short angle = (short)((context.NextCrt() & 1023) - 512);
                int distance = 300 + context.NextCrt() % 200;
                p = new((short)(distance * Ff7BattleSearchScopeEffect.Sine(angle) >> 12), 0, (short)(distance * Ff7BattleSearchScopeEffect.Sine(angle + 1024) >> 12));
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(pitch, angle, 0));
                Ff7BattleBraverPoint direction = Ff7BattleEffectMatrix.Transform(new(0, 0, (short)(200 + context.NextCrt() % 100)), basis);
                v = new(direction.X, direction.Y, direction.Z);
            }
            cloud[nextSlot] = new(p, v, (short)nextSlot, type == 2 ? byte.MaxValue : (byte)0, type);
            high = Math.Max(high, nextSlot + 1);
        }
        int used = 0;
        for (int i = 0; i < high; i++)
        {
            if (cloud[i].Type != 0)
            {
                cloud[used++] = cloud[i];
            }
        }
        ImmutableArray<Ff7BattleGungnirDrop> clouds = ImmutableArray.Create(cloud[..used]);
        if (used > 0)
        {
            int weight = t < 100 ? 32 : Math.Max(0, 32 + (-32 * ((t - 100) * 4096 / 15) >> 12));
            pass.Emit(new Ff7BattlePrimaryGungnirDraw(6, controller.Space.Sign, controller.World(0, 0, 0), Transparency: weight, Particles: clouds));
        }
        return controller with { CloudYaw = yaw, Streams = t < 99 ? ImmutableArray.Create(streams) : [], Clouds = clouds };
    }

    private static Ff7BattlePrimaryGungnirController AdvanceGungnirLance(Ff7BattlePrimaryGungnirController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int t = controller.Age;
        Ff7BattleGungnirPoint origin;
        Ff7BattleSearchScopeBasis basis;
        if (t <= 262)
        {
            Func<int, Vector3, Vector3> joint = context.SummonPoint!;
            Vector3 point = joint(8, Vector3.Zero);
            Ff7BattleBraverPoint Axis(Vector3 direction) => Ff7BattleBraverPoint.At(joint(8, direction * 4096) - point);
            origin = Ff7BattleBraverPoint.At(point);
            basis = new(Axis(Vector3.UnitX), Axis(Vector3.UnitY), Axis(Vector3.UnitZ));
            if (t == 262)
            {
                controller = controller with { Launch = origin };
            }
        }
        else
        {
            origin = controller.World(0, 0, 0);
            basis = Ff7BattleEffectMatrix.RotateYxz(default);
        }
        if (t is >= 262 and < 315)
        {
            bool ascending = t < 280;
            short pitch = ascending ? (short)1995 : (short)1344;
            int distance = ascending ? 30000 : 7000;
            int dy = Ff7BattleSearchScopeEffect.Sine(pitch + 1024) * distance >> 12;
            int dz = Ff7BattleSearchScopeEffect.Sine(pitch) * distance >> 12;
            int progress = ascending ? (t - 262) * 4096 / 18 : (t - 280) * 4096 / 35;
            int travel = GungnirEase(progress, ascending ? -896 : 511);
            int zoom = GungnirEase(progress, ascending ? -640 : 1279);
            int scale = ascending ? 4096 + 2 * zoom : 61440 + (-60928 * zoom >> 12);
            if (ascending)
            {
                Ff7BattleGungnirPoint start = controller.Launch!.Value;
                origin = new(start.X, (short)(start.Y + (dy * travel >> 12)), (short)(start.Z + controller.Space.Sign * (dz * travel >> 12)));
            }
            else
            {
                origin = controller.World(0, -20000 - dy + (dy * 35 / 20 * travel >> 12), -dz + (dz * 35 / 20 * travel >> 12));
            }
            basis = Ff7BattleEffectMatrix.Scale(controller.Space.World(Ff7BattleEffectMatrix.RotateYxz(new(pitch, 0, 0))), scale, scale, scale);
            if (!ascending)
            {
                int shift = 2681 - (scale * 2681 >> 12);
                origin = new((int)(origin.X + basis.Up.X * (shift / 4096f)), (int)(origin.Y + basis.Up.Y * (shift / 4096f)), (int)(origin.Z + basis.Up.Z * (shift / 4096f)));
            }
        }
        if (t >= 360)
        {
            basis = controller.Space.World(Ff7BattleEffectMatrix.RotateYxz(default));
            origin = controller.World(0, -17700 + 3000 * Math.Min(t - 359, 5), 3400);
        }
        pass.Emit(new Ff7BattlePrimaryGungnirDraw(9, t, origin, Basis: basis));
        pass.Emit(new Ff7BattlePrimaryGungnirDraw(11, t, origin, Basis: basis));
        if (controller.Last is not null && t is not (>= 262 and <= 280 or 360))
        {
            pass.Emit(new Ff7BattlePrimaryGungnirDraw(12, t, origin, Basis: basis, Last: controller.Last));
        }
        return controller with { Last = new(origin, basis) };

        static int GungnirEase(int progress, int easing)
        {
            int value = Ff7BattleWhirlsandSurface.Ease(easing < 0 ? 4096 - progress : progress, Math.Abs(easing >> 8));
            int fraction = easing & 255;
            return ((easing < 0 ? 4096 - value : value) * fraction + progress * (256 - fraction)) >> 8;
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceGungnirParticle(Ff7BattlePrimaryGungnirParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        Ff7BattleBraverPoint point = particle.Position;
        if (particle.Resource == 2)
        {
            int scale = (4096 + age * 2048 / 10) * particle.Scale >> 12;
            int fade = age < 5 ? 4096 - age * 4096 / 5 : (age - 5) * 4096 / 5;
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(particle.Yaw + 128 * age), 0));
            pass.Emit(new Ff7BattlePrimaryGungnirDraw(2, age, point with { Y = (short)(point.Y - 50 * age) }, scale, fade, basis));
            return age == 9 ? null : particle with { Age = age + 1 };
        }
        if (particle.Resource == 7)
        {
            pass.Emit(new Ff7BattlePrimaryGungnirDraw(7, age, point, particle.Scale));
            Ff7BattleParticlePoint v = particle.Velocity;
            Ff7BattleBraverPoint next = new((short)(point.X + v.X), (short)(point.Y + v.Y), (short)(point.Z + v.Z));
            Ff7BattleParticlePoint delta = new((short)(v.X * 3584 >> 12), (short)(v.Y - 15), (short)(v.Z * 3584 >> 12));
            return age == 7 ? null : particle with { Age = age + 1, Position = next, Velocity = delta };
        }
        int stage = particle.Start + age;
        int roll = particle.Resource == 13 ? 1024 + (-256 * Ff7BattleWhirlsandSurface.Ease((stage - 300) * 4096 / 15, 4) >> 12) : particle.Velocity.Z;
        int intensity = age < 5 ? 255 * (age * 4096 / 5) >> 12 : 255 + (-255 * ((age - 5) * 4096 / 5) >> 12);
        Ff7BattleSearchScopeBasis frame = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)particle.Yaw, (short)roll));
        pass.Emit(new Ff7BattlePrimaryGungnirDraw(particle.Resource, particle.Width, point, particle.Scale, intensity, frame));
        return age == 9 || stage == (particle.Resource == 13 ? 314 : 339) ? null : particle with { Age = age + 1 };
    }
}
