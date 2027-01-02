using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleHadesField(ImmutableArray<Ff7BattleParticlePoint> Points, ImmutableArray<Ff7BattleParticlePoint> Velocities, ImmutableArray<uint> Shades, ImmutableArray<uint> Ring, uint Trail, uint ShaftTop, uint ShaftBottom, uint RayBase, uint RayEnd);
public sealed record Ff7BattlePrimaryHades(Ff7BattleSummonSpace Space, ushort Targets) : Ff7BattlePrimaryCallback;
public enum Ff7BattleHadesPart
{
    Dim,
    Fires,
    Flame,
    Trails,
    Ground,
    Circle,
    Stones,
    Pillar,
    Lamps,
    Rope,
    Lamp,
    Rays,
    Column,
    Vapor,
    Cauldron,
    Eruption,
    Burst,
    Steam,
    Fog,
    Rings
}

public sealed record Ff7BattlePrimaryHadesLayer(int Parent, Ff7BattleHadesPart Part, int Index = 0, int Phase = 0, int Angle = 0, bool FlipA = false, bool FlipB = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHadesTarget(Ff7BattleParticlePoint Position, int Radius, int Yaw = 0, int Spin = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHadesTrail(Ff7BattleSummonSpace Space, int Yaw, int Radius, int Drop, int Width, int Duration, int Bank = -1, int CenterYaw = 0) : Ff7BattlePrimaryCallback;

public readonly record struct Ff7BattleHadesParticle(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity, short Scale, short Step, short Gravity, short Red, short Blue, short Cycle, byte Life, byte Limit, bool Reverse);
public sealed record Ff7BattlePrimaryHadesSmoke(Ff7BattleSummonSpace Space, Ff7BattleHadesPart Part, Ff7BattleHadesParticle[] Particles, int Index = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHadesDraw(int Resource, Ff7BattleParticlePoint Position, int Frame, Ff7BattleSearchScopeBasis? Basis = null, int Weight = 0, int Scale = 4096, bool Flip = false) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryHadesSmokeDraw(Ff7BattleSummonSpace Space, Ff7BattleHadesPart Part, Ff7BattleHadesParticle[] Particles) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryHadesTrailDraw(Ff7BattleSummonSpace Space, int Yaw, int Radius, int Drop, int Width, int Frame, int CenterYaw) : Ff7BattlePrimaryDraw
{
    public int Segments => Width < 0 ? Math.Min(3, Frame - 1) : Width == 0 ? Math.Min(Frame, 80 - Frame) : 12;

    public Ff7BattleParticlePoint Point(int segment, int side)
    {
        int angle = Width switch
        {
            0 => Yaw + Math.Max(0, Frame - Segments + segment - 1) * 80,
            < 0 => (side + 1) * 128,
            _ => CenterYaw
        };
        int x = -(Radius * Ff7BattleSearchScopeEffect.Sine(angle) >> 12);
        int z = -(Radius * Ff7BattleSearchScopeEffect.Sine(angle + 1024) >> 12);
        int y = Width == 0 ? side * Drop : Width < 0 ? Math.Max(0, segment - 1) * Drop : segment * Drop;
        if (Width > 0)
        {
            int offset = (side == 0 ? -1 : 1) * (Width >> 1);
            x += offset * Ff7BattleSearchScopeEffect.Sine(Yaw + 1024) >> 12;
            z -= offset * Ff7BattleSearchScopeEffect.Sine(Yaw) >> 12;
        }
        return Space.World(x, y, z);
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleHades(Ff7BattlePrimaryState state, int targetZ, int yaw, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryHades(new(targetZ, yaw), targets) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteHades(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        return callback switch
        {
            Ff7BattlePrimaryHades main => AdvanceHades(main, pass),
            Ff7BattlePrimaryHadesLayer layer => AdvanceHadesLayer(layer, pass),
            Ff7BattlePrimaryHadesTarget target => AdvanceHadesTarget(target, pass),
            Ff7BattlePrimaryHadesTrail trail => AdvanceHadesTrail(trail, pass),
            Ff7BattlePrimaryHadesSmoke smoke => AdvanceHadesSmoke(smoke, pass),
            _ => throw new InvalidDataException("Unknown FFVII Hades callback.")
        };
    }

    private static Ff7BattlePrimaryHades? AdvanceHades(Ff7BattlePrimaryHades main, PrimaryPass pass)
    {
        void Start(Ff7BattleHadesPart part)
        {
            pass.Allocate(new Ff7BattlePrimaryHadesLayer(pass.Cursor, part) { Owner = main.Owner });
        }
        switch (main.Age)
        {
            case 0:
                pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
                Start(Ff7BattleHadesPart.Dim);
                break;
            case 5:
                Start(Ff7BattleHadesPart.Fires);
                Start(Ff7BattleHadesPart.Trails);
                break;
            case 55:
                Start(Ff7BattleHadesPart.Ground);
                break;
            case 115:
                Start(Ff7BattleHadesPart.Stones);
                break;
            case 175:
                Start(Ff7BattleHadesPart.Lamps);
                break;
            case 205:
                Start(Ff7BattleHadesPart.Rays);
                Start(Ff7BattleHadesPart.Column);
                Start(Ff7BattleHadesPart.Vapor);
                break;
            case 345:
                Start(Ff7BattleHadesPart.Eruption);
                Start(Ff7BattleHadesPart.Steam);
                break;
            case 375:
                Start(Ff7BattleHadesPart.Fog);
                Start(Ff7BattleHadesPart.Rings);
                break;
            case >= 443:
                pass.StageTransparency = (short)(3072 - 384 * (main.Age - 443));
                if (main.Age == 450)
                {
                    return null;
                }
                break;
        }
        return main with { Age = main.Age + 1 };
    }

    private static Ff7BattlePrimaryHadesLayer? AdvanceHadesLayer(Ff7BattlePrimaryHadesLayer layer, PrimaryPass pass)
    {
        var main = (Ff7BattlePrimaryHades)pass.Slots[layer.Parent]!;
        int tick = main.Age - 1;
        int age = layer.Age;
        var space = main.Space;
        Func<int> random = pass.Context!.NextCrt;
        void Start(Ff7BattleHadesPart part, int index = 0)
        {
            var next = new Ff7BattlePrimaryHadesLayer(layer.Parent, part, index) { Owner = layer.Owner };
            if (part is Ff7BattleHadesPart.Flame or Ff7BattleHadesPart.Lamp)
            {
                bool flip = (random() & 1) != 0;
                next = next with { FlipA = flip, FlipB = !flip, Phase = random() & 7, Angle = (random() & 3) << 10 };
            }
            pass.Allocate(next);
        }
        void Smoke(int capacity, int index = 0)
        {
            pass.Allocate(new Ff7BattlePrimaryHadesSmoke(space, layer.Part, new Ff7BattleHadesParticle[capacity], index) { Owner = layer.Owner });
        }
        switch (layer.Part)
        {
            case Ff7BattleHadesPart.Dim:
                pass.StageTransparency = (short)(age * 384);
                if (age == 7)
                {
                    return null;
                }
                break;
            case Ff7BattleHadesPart.Fires:
                if (age is 2 or 8 or 13 or 17)
                {
                    Start(Ff7BattleHadesPart.Flame, age == 2 ? 0 : age == 8 ? 1 : age == 13 ? 2 : 3);
                    if (age == 17)
                    {
                        return null;
                    }
                }
                break;
            case Ff7BattleHadesPart.Flame:
            case Ff7BattleHadesPart.Lamp:
                layer = EmitHadesFlame(layer, space, tick, pass);
                break;
            case Ff7BattleHadesPart.Trails:
                if (age == 20)
                {
                    pass.Allocate(new Ff7BattlePrimaryHadesTrail(space, 1024, 3000, -1000, 0, 61) { Owner = layer.Owner });
                    pass.Allocate(new Ff7BattlePrimaryHadesTrail(space, 3072, 3000, -1000, 0, 61) { Owner = layer.Owner });
                    return null;
                }
                break;
            case Ff7BattleHadesPart.Ground:
                if (age == 6)
                {
                    Start(Ff7BattleHadesPart.Circle);
                    Smoke(300);
                    return null;
                }
                break;
            case Ff7BattleHadesPart.Circle:
                int scale = Math.Clamp(age - 22, 0, 32) * 157;
                int clip = age <= 2 ? 0 : age <= 14 ? (age - 2) * 120 : 1550;
                var circle = Ff7BattleEffectMatrix.Scale(HadesCircle(age), 8192, scale, 8192);
                pass.Emit(new Ff7BattlePrimaryHadesDraw(0, space.World(0, 0, 0), age, space.World(circle), clip));
                break;
            case Ff7BattleHadesPart.Stones:
                if (age is 2 or 10 or 16 or 20)
                {
                    int index = age == 2 ? 0 : age == 10 ? 1 : age == 16 ? 2 : 3;
                    Start(Ff7BattleHadesPart.Pillar, index);
                    Smoke(96, index);
                    if (age == 20)
                    {
                        return null;
                    }
                }
                break;
            case Ff7BattleHadesPart.Pillar:
                EmitHadesPillar(pass, space, age, layer.Index);
                break;
            case Ff7BattleHadesPart.Lamps:
                if (age == 2)
                {
                    Start(Ff7BattleHadesPart.Rope);
                    for (int i = 0; i < 4; i++)
                    {
                        Start(Ff7BattleHadesPart.Lamp, i);
                    }
                    return null;
                }
                break;
            case Ff7BattleHadesPart.Rope:
                var lamp = HadesLamp(space, age, out var pivot);
                int weight = age < 12 ? 4096 - 341 * age : 0;
                pass.Emit(new Ff7BattlePrimaryHadesDraw(age < 12 ? 9 : 8, pivot, age, lamp, weight));
                pass.Emit(new Ff7BattlePrimaryHadesDraw(11, pivot, age, lamp, weight));
                break;
            case Ff7BattleHadesPart.Rays:
                if (age >= 2)
                {
                    int active = 0;
                    foreach (var slot in pass.Slots)
                    {
                        if (slot is Ff7BattlePrimaryHadesTrail { Width: > 0 })
                        {
                            active++;
                        }
                    }
                    int count = Math.Min(1 + (age - 1) / 3, 5);
                    for (int i = 0; i < count && active < 31; i++, active++)
                    {
                        int yaw = (random() & 2047) + active * 300;
                        int width = (random() % 370 + age + 130) / 2;
                        int radius = random() % 1250 + 1550;
                        int drop = -(random() % 250 + 250);
                        // The native ribbon bank uses the live count as its index. An older ray can still reference a reused bank.
                        for (int j = pass.Cursor + 1; j < pass.Slots.Length; j++)
                        {
                            if (pass.Slots[j] is Ff7BattlePrimaryHadesTrail ray && ray.Bank == active)
                            {
                                pass.Slots[j] = ray with { Radius = 0 };
                            }
                        }
                        pass.Allocate(new Ff7BattlePrimaryHadesTrail(space, yaw, radius, drop, width, 4 + (random() & 3), active, yaw) { Owner = layer.Owner });
                    }
                    if (age == 18)
                    {
                        return null;
                    }
                }
                break;
            case Ff7BattleHadesPart.Column:
                if (age == 8)
                {
                    pass.Allocate(new Ff7BattlePrimaryHadesTrail(space, 0, 3000, -3400, -1, 30) { Owner = layer.Owner });
                    return null;
                }
                break;
            case Ff7BattleHadesPart.Vapor:
                if (age == 26)
                {
                    Start(Ff7BattleHadesPart.Cauldron);
                    return null;
                }
                break;
            case Ff7BattleHadesPart.Cauldron:
                Smoke(200);
                return null;
            case Ff7BattleHadesPart.Eruption:
                if (age % 6 == 2)
                {
                    Start(Ff7BattleHadesPart.Burst);
                }
                break;
            case Ff7BattleHadesPart.Burst:
                if (tick >= 377)
                {
                    return null;
                }
                int rise = 1024 + HadesTravel(1024, age);
                var burst = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(default), 3584, rise * 3584 >> 12, 3584);
                pass.Emit(new Ff7BattlePrimaryHadesDraw(7, space.World(0, -1665, 0), age, space.World(burst), 128 - Math.Max(age - 8, 0) * 21));
                if (age == 14)
                {
                    return null;
                }
                break;
            case Ff7BattleHadesPart.Steam:
            case Ff7BattleHadesPart.Fog:
                if (age == 2)
                {
                    Smoke(layer.Part == Ff7BattleHadesPart.Steam ? 300 : 430);
                    return null;
                }
                break;
            case Ff7BattleHadesPart.Rings:
                if (age >= 2 && (age & 1) == 0)
                {
                    int remaining = main.Targets;
                    for (int i = 2; i < age; i += 2)
                    {
                        remaining &= remaining - 1;
                    }
                    int slot = BitOperations.TrailingZeroCount((uint)remaining);
                    Vector3 joint = pass.Context.JointPoint!(slot, 0);
                    pass.Allocate(new Ff7BattlePrimaryHadesTarget(new((short)joint.X, (short)joint.Y, (short)joint.Z), Math.Min(1900, pass.Context.UnscaledRadius(slot) + 256)) { Owner = layer.Owner });
                    if ((remaining & (remaining - 1)) == 0)
                    {
                        return null;
                    }
                }
                return layer with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Hades layer.");
        }
        return tick == 377 ? null : layer with { Age = age + 1 };
    }

    private static int HadesTravel(int velocity, int steps)
    {
        int position = 0;
        for (int i = 0; i < steps; i++)
        {
            position += velocity;
            velocity -= velocity >> 3;
        }
        return position;
    }

    private static Ff7BattleSearchScopeBasis HadesCircle(int age)
    {
        return Ff7BattleEffectMatrix.RotateXyz(new(0, (short)(100 + HadesTravel(76, Math.Clamp(age - 22, 0, 32))), 0));
    }

    private static Ff7BattleSearchScopeBasis HadesLamp(Ff7BattleSummonSpace space, int age, out Ff7BattleParticlePoint pivot)
    {
        short swing = (short)(200 * WaveCosine(age * 64) >> 12);
        var tilt = Ff7BattleEffectMatrix.RotateYxz(new(swing, 300, 0));
        var origin = Ff7BattleEffectMatrix.Transform(new(0, 2100, 0), tilt);
        pivot = space.World(origin.X, origin.Y - 6600, origin.Z);
        var basis = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateXyz(new(0, 612, 0)), tilt);
        return space.World(Ff7BattleEffectMatrix.Scale(basis, 5718, 5718, 5718));
    }

    private static Ff7BattlePrimaryHadesLayer EmitHadesFlame(Ff7BattlePrimaryHadesLayer layer, Ff7BattleSummonSpace space, int tick, PrimaryPass pass)
    {
        int age = layer.Age;
        int index = layer.Index;
        int frame = (age + layer.Phase) & 7;
        int second = (frame + 4) & 7;
        bool lamp = layer.Part == Ff7BattleHadesPart.Lamp;
        int weight = !lamp && age >= 191 ? (byte)(80 - 10 * (age - 191)) : Math.Min(80, 10 * age);
        Ff7BattleParticlePoint position;
        if (lamp)
        {
            var basis = HadesLamp(space, age, out var pivot);
            short x = index == 2 ? (short)880 : index == 3 ? (short)-880 : (short)0;
            short z = index == 0 ? (short)-880 : index == 1 ? (short)880 : (short)0;
            var point = Ff7BattleEffectMatrix.Transform(new(x, 10, z), basis);
            position = new((short)(point.X + pivot.X), (short)(point.Y + pivot.Y), (short)(point.Z + pivot.Z));
        }
        else
        {
            int ageOnCircle = tick - 61;
            var turn = Ff7BattleEffectMatrix.RotateXyz(new(0, (short)((index + 1) * 1024), 0));
            var local = Ff7BattleEffectMatrix.Transform(new(0, -200, -2600), turn);
            Vector3 point = space.World(Vector3.Transform(local.Position, HadesCircle(ageOnCircle).Matrix));
            position = new((short)point.X, (short)(point.Y - 12 * Math.Clamp(ageOnCircle - 22, 0, 31)), (short)point.Z);
        }
        int scale = lamp ? 6400 : 7200;
        pass.Emit(new Ff7BattlePrimaryHadesDraw(4, position, frame, Weight: weight, Scale: scale, Flip: layer.FlipA));
        pass.Emit(new Ff7BattlePrimaryHadesDraw(4, position, second, Weight: weight, Scale: scale, Flip: layer.FlipB));
        int wave = Math.Min(4096, 768 + Math.Abs(Ff7BattleSearchScopeEffect.Sine(layer.Angle)));
        int brightness = lamp ? Math.Min(4096, weight * 64) : weight * 32;
        pass.Emit(new Ff7BattlePrimaryHadesDraw(10, position, age, Weight: Math.Clamp(4096 - ((brightness * wave) >> 12), 0, 4096), Scale: lamp ? 7372 : 8192));
        return layer with
        {
            FlipA = second == 4 ? (pass.Context!.NextCrt() & 1) != 0 : layer.FlipA,
            FlipB = second == 0 ? (pass.Context!.NextCrt() & 1) != 0 : layer.FlipB,
            Angle = (layer.Angle + 1024) & 4095
        };
    }

    private static Ff7BattleParticlePoint HadesPillarOrigin(int index)
    {
        return index switch
        {
            0 => new(2800, 4000, 2800),
            1 => new(-2800, 3700, -2800),
            2 => new(2800, 3700, -2800),
            3 => new(-2800, 3800, 2800),
            _ => throw new InvalidDataException("Invalid FFVII Hades pillar.")
        };
    }

    private static void EmitHadesPillar(PrimaryPass pass, Ff7BattleSummonSpace space, int age, int index)
    {
        Ff7BattleParticlePoint origin = HadesPillarOrigin(index);
        ReadOnlySpan<short> angles = [2600, 512, 3600, 1600];
        var basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(new(0, angles[index], 0)), 6656, origin.Y * 4096 / 2805, 6656);
        int height = Math.Max(0, origin.Y + HadesTravel(-origin.Y / 7, Math.Min(16, age)));
        int clip = Math.Min(0, -2805 + HadesTravel(400, Math.Min(age, 16)));
        pass.Emit(new Ff7BattlePrimaryHadesDraw(2, space.World(origin.X, height, origin.Z), age, space.World(basis), clip));
    }

    private static Ff7BattlePrimaryHadesTrail? AdvanceHadesTrail(Ff7BattlePrimaryHadesTrail trail, PrimaryPass pass)
    {
        int age = trail.Age;
        if (trail.Bank >= 0 && age == 0)
        {
            for (int j = 0; j < pass.Slots.Length; j++)
            {
                if (pass.Slots[j] is Ff7BattlePrimaryHadesTrail ray && ray.Bank == trail.Bank && j != pass.Cursor)
                {
                    pass.Slots[j] = ray with { Radius = trail.Radius, Drop = trail.Drop, CenterYaw = trail.Yaw };
                }
            }
        }
        if (trail.Width > 0 && trail.Radius != 0 || trail.Width == 0 && age > 0 || trail.Width < 0 && age > 1)
        {
            int growth = 1 + 2 * Math.Min(age, trail.Duration / 2) - age;
            int width = trail.Width > 0 ? trail.Width * growth : trail.Width;
            pass.Emit(new Ff7BattlePrimaryHadesTrailDraw(trail.Space, trail.Yaw, trail.Radius, trail.Drop, width, age, trail.CenterYaw));
        }
        return age + 1 == trail.Duration ? null : trail with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryHadesTarget? AdvanceHadesTarget(Ff7BattlePrimaryHadesTarget target, PrimaryPass pass)
    {
        int age = target.Age;
        if (target.Spin == 0)
        {
            if (age % 11 == 0)
            {
                Func<int> random = pass.Context!.NextCrt;
                var position = target.Position with { Y = (short)(target.Position.Y + random() % target.Radius - (target.Radius >> 1)) };
                pass.Allocate(new Ff7BattlePrimaryHadesTarget(position, target.Radius, random() & 4095, 40 + random() % 100) { Owner = target.Owner });
            }
            return age == 44 ? null : target with { Age = age + 1 };
        }
        int scale = 3604 + age * (target.Radius / 20);
        var rotation = Ff7BattleEffectMatrix.RotateXyz(new(0, (short)(target.Yaw + age * target.Spin), 0));
        pass.Emit(new Ff7BattlePrimaryHadesDraw(12, target.Position, age, Ff7BattleEffectMatrix.Scale(rotation, scale, scale, scale)));
        return age == 28 ? null : target with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryHadesSmoke? AdvanceHadesSmoke(Ff7BattlePrimaryHadesSmoke smoke, PrimaryPass pass)
    {
        int age = smoke.Age;
        var part = smoke.Part;
        var current = smoke.Particles;
        var next = new Ff7BattleHadesParticle[current.Length];
        var visible = current;
        bool fog = part == Ff7BattleHadesPart.Fog;
        if (fog)
        {
            visible = new Ff7BattleHadesParticle[current.Length];
        }
        bool active = false;
        for (int i = 0; i < current.Length; i++)
        {
            ref readonly var particle = ref current[i];
            if (particle.Life == 0)
            {
                continue;
            }
            active = true;
            if (fog)
            {
                var field = pass.Context!.HadesField?.Invoke() ?? throw new InvalidOperationException("FFVII Hades requires the fog vector field.");
                next[i] = AdvanceHadesFog(particle, field, out visible[i]);
                continue;
            }
            short scale = (short)(particle.Scale + particle.Step);
            if (particle.Life >= particle.Limit || scale < 0)
            {
                continue;
            }
            var p = particle.Position;
            var v = particle.Velocity;
            int drag = part == Ff7BattleHadesPart.Cauldron ? 4 : part == Ff7BattleHadesPart.Steam ? 6 : 3;
            short gravity = particle.Gravity;
            if (part == Ff7BattleHadesPart.Cauldron && particle.Life <= 5)
            {
                gravity++;
            }
            if (part == Ff7BattleHadesPart.Steam)
            {
                gravity -= (short)(gravity >> 4);
            }
            next[i] = AdvanceHadesColor(particle) with
            {
                Life = (byte)(particle.Life + 1),
                Position = new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z)),
                Velocity = new((short)(v.X - (v.X >> drag)), (short)(v.Y + particle.Gravity), (short)(v.Z - (v.Z >> drag))),
                Gravity = gravity,
                Scale = scale
            };
        }
        if (active)
        {
            pass.Emit(new Ff7BattlePrimaryHadesSmokeDraw(smoke.Space, part, visible));
        }
        Func<int> random = pass.Context!.NextCrt;
        (int count, int last) = part switch
        {
            Ff7BattleHadesPart.Ground => (age < 54 ? Math.Min(25, age + 5) : 0, 72),
            Ff7BattleHadesPart.Stones => (age < 20 ? Math.Min(6, age + 3) : 0, 36),
            Ff7BattleHadesPart.Cauldron => (6 + random() % 6, 146),
            Ff7BattleHadesPart.Steam => (age < 29 ? Math.Max(10, (59 - age) / 6 + random() % 6) : 0, 29),
            Ff7BattleHadesPart.Fog => (age < 40 ? (80 - age) / 6 + random() % 6 : 0, 68),
            _ => throw new InvalidDataException("Unknown FFVII Hades particle controller.")
        };
        int cursor = 0;
        for (int i = 0; i < count; i++)
        {
            while (cursor < next.Length && next[cursor].Life != 0)
            {
                cursor++;
            }
            if (cursor >= next.Length)
            {
                break;
            }
            next[cursor] = SpawnHadesParticle(smoke, random);
        }
        return age == last ? null : smoke with { Age = age + 1, Particles = next };
    }

    private static Ff7BattleHadesParticle SpawnHadesParticle(Ff7BattlePrimaryHadesSmoke smoke, Func<int> random)
    {
        int age = smoke.Age;
        if (smoke.Part == Ff7BattleHadesPart.Fog)
        {
            byte life = (byte)(random() & 7);
            byte limit = (byte)(life + 16 + random() % 14);
            Ff7BattleParticlePoint origin = new((short)(random() % 8000 - 4000), (short)(random() % 2100 - 940), (short)(-400 - random() % 1500));
            short cycle = (short)(128 / (6 + random() % 6));
            short step = (short)(22 + random() % 40);
            short scale = (short)(6160 * (2048 + random() % 3584) >> 12);
            return new(origin, default, scale, step, 0, 128, 0, cycle, life, limit, false);
        }
        int angle = random() & 4095;
        int cos = WaveCosine(angle);
        int sin = Ff7BattleSearchScopeEffect.Sine(angle);
        Ff7BattleParticlePoint Point(int distance, int y, int x = 0, int z = 0)
        {
            return new((short)(x + ((cos * distance) >> 12)), (short)y, (short)(z - ((sin * distance) >> 12)));
        }
        switch (smoke.Part)
        {
            case Ff7BattleHadesPart.Ground:
            case Ff7BattleHadesPart.Stones:
                bool circle = smoke.Part == Ff7BattleHadesPart.Ground;
                var origin = circle ? default : HadesPillarOrigin(smoke.Index);
                int distance = circle ? Math.Min(14, age + 1) * 250 / 3 * 2 - 100 + random() % 240 : 180 + random() % 90;
                var pos = Point(distance, circle ? -110 - random() % 40 : -70 - random() % 30, origin.X, origin.Z);
                int speed = circle ? 190 : 110;
                var drift = Point(Math.Max(0, speed - age * 8) + speed + random() % (speed / 2), 0);
                int factor = circle ? 1536 + random() % 3328 : 1408 + random() % 2944;
                return new(pos, drift, (short)(6400 * factor >> 12), (short)(circle ? 16 : -8), 0, 0, 0, 0, 1, 16, false);
            case Ff7BattleHadesPart.Cauldron:
                var vapor = Point(180 + random() % 90, -28 - random() % 30);
                short shrink = (short)(-8 - (random() & 15));
                var velocity = Point(55 + random() % 26, -24 - random() % 12);
                short gravity = (short)(4 + random() % 6);
                short shade = (short)(random() & 15);
                return new(vapor, velocity, (short)(3640 * (2112 + random() % 1664) >> 12), shrink, gravity, shade, 0, 0, 1, 16, false);
            case Ff7BattleHadesPart.Steam:
                var steam = Point(60 + random() % 400, -35 - random() % 110);
                short growth = (short)(32 + (random() & 15));
                var rise = Point(115 + random() % 80, -400 - random() % 150);
                short fall = (short)(28 + random() % 14);
                short cycle = (short)(128 / (6 + random() % 6));
                return new(steam, rise, (short)(6160 * (2048 + random() % 2816) >> 12), growth, fall, 128, 0, cycle, 1, 24, false);
            default:
                throw new InvalidDataException("Invalid FFVII Hades particle.");
        }
    }

    private static Ff7BattleHadesParticle AdvanceHadesColor(Ff7BattleHadesParticle particle)
    {
        if (particle.Cycle == 0)
        {
            return particle;
        }
        int delta = particle.Reverse ? -particle.Cycle : particle.Cycle;
        int red = particle.Red + delta;
        int blue = particle.Blue - delta;
        return particle with { Red = (short)Math.Max(0, red), Blue = (short)Math.Max(0, blue), Reverse = particle.Reverse ^ (red < 0 || blue < 0) };
    }

    private static Ff7BattleHadesParticle AdvanceHadesFog(Ff7BattleHadesParticle particle, Ff7BattleHadesField field, out Ff7BattleHadesParticle visible)
    {
        var p = particle.Position;
        int nearest = 0;
        int previous = 0;
        int distance = int.MaxValue;
        for (int i = 0; i < field.Points.Length; i++)
        {
            var target = field.Points[i];
            int next = Math.Abs(p.X - target.X) + Math.Abs(p.Y - target.Y) + Math.Abs(p.Z - target.Z);
            if (next < distance)
            {
                distance = next;
                previous = nearest;
                nearest = i;
            }
        }
        var a = field.Velocities[nearest];
        var b = field.Velocities[previous];
        int step = particle.Step;
        short Move(short value, short main, short prior) => (short)(value + main / step + (prior >> 1) / step);
        visible = particle with
        {
            Scale = (short)(particle.Scale + (particle.Scale >> 5)),
            Position = new(Move(p.X, a.X, b.X), Move(p.Y, a.Y, b.Y), Move(p.Z, a.Z, b.Z))
        };
        int life = particle.Life + 1;
        int limit = particle.Limit;
        if (life >= limit)
        {
            if ((life & 15) == 15)
            {
                return default;
            }
            limit += 15 - (life & 15);
        }
        return AdvanceHadesColor(visible) with { Life = (byte)life, Limit = (byte)limit, Step = (short)Math.Max(5, step - 1) };
    }
}
