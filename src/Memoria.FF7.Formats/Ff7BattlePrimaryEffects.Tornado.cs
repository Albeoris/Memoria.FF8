using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleTornadoPart
{
    Particle,
    Ribbon,
    Upper,
    Lower
}

public readonly record struct Ff7BattleTornadoPoint(short X, short Y, short Z);
public readonly record struct Ff7BattleTornadoStream(short Radius, short Height, short Angle, byte Age, Ff7BattleTornadoPoint A = default, Ff7BattleTornadoPoint B = default, Ff7BattleTornadoPoint C = default, Ff7BattleTornadoPoint D = default, Ff7BattleTornadoPoint E = default, Ff7BattleTornadoPoint F = default, Ff7BattleTornadoPoint G = default, Ff7BattleTornadoPoint H = default)
{
    public Ff7BattleTornadoPoint this[int index] => index switch
    {
        0 => A,
        1 => B,
        2 => C,
        3 => D,
        4 => E,
        5 => F,
        6 => G,
        7 => H,
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    internal Ff7BattleTornadoStream Advance(Ff7BattleBraverPoint center)
    {
        int radius = Radius;
        int height = Height;
        short angle = Angle;
        Ff7BattleTornadoPoint Move()
        {
            angle = (short)(angle + 0x25000 / radius);
            height -= 15000 / (radius - 300);
            radius = Math.Max(400, radius - 100 - ((height >> 3) > -110 ? height >> 4 : -110));
            (short x, _, short z) = Ff7BattleEffectMatrix.RotateYxzRight(new(0, angle, 0));
            return new((short)(center.X + radius * x / 4096), (short)height, (short)(center.Z + radius * z / 4096));
        }

        // Three native substeps push three new points into the eight sample window.
        Ff7BattleTornadoPoint first = Move();
        Ff7BattleTornadoPoint second = Move();
        Ff7BattleTornadoPoint third = Move();
        return new((short)radius, (short)height, angle, (byte)(Age + 1), D, E, F, G, H, first, second, third);
    }
}

public sealed record Ff7BattlePrimaryTornadoController(int Target, Ff7BattleBraverPoint Center, int ParticleSlot = -1, int RibbonSlot = -1, bool Wave = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTornadoLayer(Ff7BattleTornadoPart Part, Ff7BattleBraverPoint Center, ImmutableArray<Ff7BattleTornadoStream> Streams, Ff7BattleTornadoStream Seed = default, bool Wave = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTornadoDraw(Ff7BattleTornadoPart Part, Ff7BattleBraverPoint Center, ImmutableArray<Ff7BattleTornadoStream> Streams, int Fade, Ff7BattleSearchScopeBasis? Basis = null, byte Weight = 0, bool Wave = false) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleTornado(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Tornado, targets, 90) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleTornadeWave(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Tornado, targets, 90, Variant: 1) { Owner = owner });
    }

    private static void InitializeTornadoTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Vector3 joint = context.JointPoint?.Invoke(target, 0) ?? throw new InvalidOperationException("FFVII Tornado requires the selected actor joint.");
        Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(joint with { Y = 0 });
        pass.Allocate(new Ff7BattlePrimaryTornadoController(target, center, Wave: group.Variant != 0) { Owner = group.Owner });
        pass.PositionedSounds.Add(new(78, -1, 64, Point: center));
    }

    private static Ff7BattlePrimaryCallback? ExecuteTornado(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryTornadoController controller)
        {
            return AdvanceTornadoController(controller, pass);
        }

        Ff7BattlePrimaryTornadoLayer layer = (Ff7BattlePrimaryTornadoLayer)callback;
        int age = layer.Age;
        if (layer.Part == Ff7BattleTornadoPart.Upper)
        {
            if (age == 45)
            {
                return null;
            }
            int expansion = Math.Max(0, age - 15);
            int height = 5376 + expansion * 4096 / 30;
            int width = age < 15 ? age * 5376 / 15 : height;
            byte weight = ExpandEffectBrightness(age < 15 ? age * 128 / 15 : 128 - expansion * 128 / 30);
            ref short yaw = ref (layer.Wave ? ref pass.TornadeWaveYaw : ref pass.TornadoYaw);
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(new(0, yaw, 0)), width, height, width);
            pass.Emit(new Ff7BattlePrimaryTornadoDraw(layer.Part, layer.Center, [], 4096, basis, weight, layer.Wave));
            pass.Emit(new Ff7BattlePrimaryTornadoDraw(Ff7BattleTornadoPart.Lower, layer.Center, [], 4096, basis, weight, layer.Wave));
            yaw = (short)(yaw + 128);
            return layer with { Age = age + 1 };
        }

        bool spawn = layer.Seed.Radius > 0;
        ImmutableArray<Ff7BattleTornadoStream>.Builder streams = ImmutableArray.CreateBuilder<Ff7BattleTornadoStream>(layer.Streams.Length + (spawn ? 1 : 0));
        foreach (Ff7BattleTornadoStream stream in layer.Streams)
        {
            streams.Add(stream.Advance(layer.Center));
        }
        if (spawn)
        {
            streams.Add(layer.Seed.Advance(layer.Center));
        }
        ImmutableArray<Ff7BattleTornadoStream> next = streams.MoveToImmutable();
        if (age >= 2)
        {
            // The dispatcher executes both marked slots once more on the retirement pass.
            int fade = 4096 - Math.Clamp(age - 30, 0, 14) * 4096 / 15;
            pass.Emit(new Ff7BattlePrimaryTornadoDraw(layer.Part, layer.Center, next, fade, Wave: layer.Wave));
        }
        return age == 45 ? null : layer with { Age = age + 1, Streams = next, Seed = default };
    }

    private static Ff7BattlePrimaryCallback? AdvanceTornadoController(Ff7BattlePrimaryTornadoController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        if (age == 0)
        {
            pass.FadeTo(1024, 4);
            pass.StageRed = 0;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
        }
        if (age == 4)
        {
            int Allocate(Ff7BattleTornadoPart part) => pass.Allocate(new Ff7BattlePrimaryTornadoLayer(part, controller.Center, [], Wave: controller.Wave) { Owner = controller.Owner });
            controller = controller with { ParticleSlot = Allocate(Ff7BattleTornadoPart.Particle), RibbonSlot = Allocate(Ff7BattleTornadoPart.Ribbon) };
            Allocate(Ff7BattleTornadoPart.Upper);
        }
        if (age is >= 4 and < 34)
        {
            if ((age - 4) % 5 == 0)
            {
                Spawn(controller.RibbonSlot);
            }
            Spawn(controller.ParticleSlot);
        }
        if (age == 34)
        {
            pass.Contact(controller.Target);
        }
        return age == 49 ? null : controller with { Age = age + 1 };

        void Spawn(int slot)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            if ((uint)slot >= pass.Slots.Length || pass.Slots[slot] is not Ff7BattlePrimaryTornadoLayer layer || layer.Owner != controller.Owner)
            {
                throw new InvalidDataException("FFVII Tornado lost a stream callback.");
            }
            short radius = (short)(context.NextCrt() % 1000 + 5000);
            short angle = (short)(context.NextCrt() & 4095);
            pass.Slots[slot] = layer with { Seed = new(radius, 0, angle, 0) };
        }
    }
}
