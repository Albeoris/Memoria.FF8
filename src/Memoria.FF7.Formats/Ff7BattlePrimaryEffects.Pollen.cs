using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattlePollenParticle(short Radius, short Angle, short Age);
public sealed record Ff7BattlePollenField(int Intensity, ImmutableArray<Ff7BattlePollenParticle> Particles);
public sealed record Ff7BattlePrimaryPollenController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySandstormController(ushort Targets, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPollenLayer(int Resource, Ff7BattleBraverPoint Position, int Yaw = 0, int Length = 0, Ff7BattleBraverPoint? Step = null, Ff7BattlePollenField? Sandstorm = null, byte Variant = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPollenDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, byte Weight, Ff7BattleSearchScopeBasis? Basis = null, Ff7BattleBraverPoint? Step = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<Ff7BattlePollenParticle> Particles = default, bool Sandstorm = false, byte Variant = 0) : Ff7BattlePrimaryDraw
{
    public Vector3 ParticlePosition(Ff7BattlePollenParticle particle)
    {
        int Radial(int angle) => Ff7BattleSearchScopeEffect.Sine(angle) * particle.Radius * particle.Age / 20 * (256 + Frame * 8) >> 20;
        int x = Radial(particle.Angle + 1024);
        int y = Radial(particle.Angle);
        Ff7BattleBraverPoint right = Basis!.Right;
        return new((short)(Position.X + Step!.X * particle.Age + right.X * x / 4096), (short)(Position.Y + y), (short)(Position.Z + Step.Z * particle.Age + right.Z * x / 4096));
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleSandstorm(Ff7BattlePrimaryState state, ushort targets, Vector3 origin, Vector3 center, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimarySandstormController(targets, Ff7BattleBraverPoint.At(origin), Ff7BattleBraverPoint.At(center)) { Owner = owner });
    }

    public static Ff7BattlePrimaryState SchedulePollen(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null) { Pollen = new(0, []) };
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.Pollen, targets, 4, Source: source) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializePollenTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Pollen requires the source and target joints.");
        Ff7BattleBraverPoint start = Ff7BattleBraverPoint.At(joint(group.Source, 8));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryPollenController(target, start, end) { Owner = group.Owner });
        pass.Pollen = pass.Pollen! with { Particles = [] };
    }

    private static void StartPollenCloud(PrimaryPass pass, int owner, Ff7BattleBraverPoint start, Ff7BattleBraverPoint end, bool sandstorm)
    {
        int dx = end.X - start.X;
        int dz = end.Z - start.Z;
        int yaw = (int)((double)(float)Math.Atan2(dx, dz) * (180 / Math.PI) * 11.377778f);
        int distance = (short)(int)Math.Sqrt((short)dx * (short)dx + (short)dz * (short)dz);
        Ff7BattlePollenField? initial = sandstorm ? new(0, []) : null;
        pass.Allocate(new Ff7BattlePrimaryPollenLayer(3, start, yaw, Step: new((short)(dx / 20), 0, (short)(dz / 20)), Sandstorm: initial) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryPollenLayer(0, start, yaw - 1024, (short)(distance * 5376 / 2800), Sandstorm: initial) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecutePollen(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimarySandstormController storm)
        {
            if (age == 0)
            {
                StartPollenCloud(pass, storm.Owner, storm.Origin, storm.Destination, sandstorm: true);
            }
            if (age == 35)
            {
                pass.ContactMask(storm.Targets);
            }
            if (age is >= 32 and <= 38)
            {
                Ff7BattlePrimaryContext context = pass.Context!;
                Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Sandstorm requires the target joints.");
                for (int target = 0; target < 10; target++)
                {
                    if ((storm.Targets & (1 << target)) == 0)
                    {
                        continue;
                    }
                    for (int i = 0; i < 2; i++)
                    {
                        Ff7BattleBraverPoint position = ScatterPoint(Ff7BattleBraverPoint.At(joint(target, 0)), 500, context.NextCrt);
                        pass.Allocate(new Ff7BattlePrimaryPollenLayer(1, position, Variant: (byte)(1 + (context.NextCrt() & 3))) { Owner = storm.Owner });
                    }
                }
            }
            return age == 49 ? null : storm with { Age = age + 1 };
        }
        if (callback is Ff7BattlePrimaryPollenController controller)
        {
            Ff7BattleBraverPoint start = controller.Origin;
            Ff7BattleBraverPoint end = controller.Destination;
            if (age == 0)
            {
                StartPollenCloud(pass, controller.Owner, start, end, sandstorm: false);
                pass.Allocate(new Ff7BattlePrimaryPollenLayer(2, new(0, -100, 2000)) { Owner = controller.Owner });
            }
            if (age == 40)
            {
                pass.Contact(controller.Target);
            }
            if (age is >= 33 and <= 43)
            {
                Func<int> random = pass.Context!.NextCrt;
                short Scatter(short value) => (short)(value + random() % 1400 - 700);
                for (int i = 0; i < 2; i++)
                {
                    pass.Allocate(new Ff7BattlePrimaryPollenLayer(1, new(Scatter(end.X), Scatter(end.Y), Scatter(end.Z))) { Owner = controller.Owner });
                }
            }
            if (age == 49)
            {
                ReleasePollenField(pass);
                return null;
            }
            return controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryPollenLayer layer = (Ff7BattlePrimaryPollenLayer)callback;
        switch (layer.Resource)
        {
            case 0:
                Ff7BattlePollenField field = layer.Sandstorm ?? pass.Pollen!;
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new((short)(-age * 128), (short)layer.Yaw, 1024));
                int width = (256 + age * 8) * 6656 >> 8;
                basis = Ff7BattleEffectMatrix.Scale(basis, width, layer.Length, width);
                pass.Emit(new Ff7BattlePrimaryPollenDraw(0, layer.Position, age, ExpandEffectBrightness(field.Intensity * 16), basis, Sandstorm: layer.Sandstorm is not null));
                if (layer.Sandstorm is not null)
                {
                    int next = field.Intensity + (age < 8 ? 1 : age > 45 ? -1 : 0);
                    return age == 52 ? null : layer with { Age = age + 1, Sandstorm = field with { Intensity = next } };
                }
                pass.Pollen = field with { Intensity = field.Intensity + (age < 8 ? 1 : age > 37 ? -1 : 0) };
                return age == 44 ? null : layer with { Age = age + 1 };
            case 1:
                pass.Emit(new Ff7BattlePrimaryPollenDraw(1, layer.Position, age, 255, Sandstorm: layer.Variant != 0, Variant: layer.Variant));
                return age == (layer.Variant != 0 ? 7 : 15) ? null : layer with { Age = age + 1 };
            case 2:
                int level = Math.Min(8, Math.Min(age, 46 - age));
                pass.Emit(new Ff7BattlePrimaryPollenDraw(2, layer.Position, 0, ExpandEffectBrightness(level * 12)));
                return age == 44 ? null : layer with { Age = age + 1, Position = new((short)(layer.Position.X + 6), (short)(layer.Position.Y + 6), layer.Position.Z) };
            case 3:
                return AdvancePollenField(layer, pass);
            default:
                throw new InvalidDataException("Unknown FFVII Pollen layer.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvancePollenField(Ff7BattlePrimaryPollenLayer layer, PrimaryPass pass)
    {
        Ff7BattlePollenField field = layer.Sandstorm ?? pass.Pollen!;
        if (!field.Particles.IsEmpty)
        {
            Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)layer.Yaw, 0));
            pass.Emit(new Ff7BattlePrimaryPollenDraw(3, layer.Position, layer.Age, 255, rotation, layer.Step, field.Particles, Sandstorm: layer.Sandstorm is not null));
        }

        // Every target visits the same 200 slots. New rows age once before their first draw.
        int cutoff = layer.Sandstorm is null ? 25 : 40;
        int remaining = layer.Age >= 1 && layer.Age < cutoff ? 8 : 0;
        ImmutableArray<Ff7BattlePollenParticle>.Builder next = ImmutableArray.CreateBuilder<Ff7BattlePollenParticle>(Math.Min(200, field.Particles.Length + remaining));
        bool active = false;
        int occupied = 0;
        for (int i = 0; i < field.Particles.Length || remaining > 0 && i < 200; i++)
        {
            Ff7BattlePollenParticle point = i < field.Particles.Length ? field.Particles[i] : default;
            if (point.Age == 0 && remaining > 0)
            {
                Func<int> random = pass.Context!.NextCrt;
                point = new((short)(random() % 512), (short)(random() & 4095), 0);
                remaining--;
            }
            else if (point.Age == 0)
            {
                next.Add(default);
                continue;
            }
            active = true;
            if (point.Age == 24)
            {
                next.Add(default);
                continue;
            }
            next.Add(point with { Angle = (short)(point.Angle - 128), Age = (short)(point.Age + 1) });
            occupied = next.Count;
        }
        next.Count = occupied;
        Ff7BattlePollenField updated = field with { Particles = next.DrainToImmutable() };
        if (layer.Sandstorm is not null)
        {
            return layer.Age >= cutoff && !active ? null : layer with { Age = layer.Age + 1, Sandstorm = updated };
        }
        pass.Pollen = updated;
        if (layer.Age >= cutoff && !active)
        {
            ReleasePollenField(pass);
            return null;
        }
        return layer with { Age = layer.Age + 1 };
    }

    private static void ReleasePollenField(PrimaryPass pass)
    {
        // The last empty emitter pass can follow the controller in the same slot scan.
        for (int i = 0; i < pass.Slots.Length; i++)
        {
            if (i != pass.Cursor && pass.Slots[i] is Ff7BattlePrimaryPollenController or Ff7BattlePrimaryPollenLayer { Resource: 3, Sandstorm: null })
            {
                return;
            }
        }
        pass.Pollen = null;
    }
}
