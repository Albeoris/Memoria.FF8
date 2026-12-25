using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryFire3Initializer(ushort Targets, bool Area) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFire3Controller(ushort Targets, Ff7BattleBraverPoint Position, int Radius, bool Area) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFire3Pulse(Ff7BattleBraverPoint Position, int Radius, bool Area, int FlashDuration = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFire3Emitter(Ff7BattleBraverPoint Position, int Radius, bool Area) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFire3Particle(Ff7BattleBraverPoint Position, short Scale, bool Area) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFire3Mesh(Ff7BattleBraverPoint Position, bool Area, int Layer, int Scale, int Step) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFire3LightDraw(Ff7BattleBraverPoint Position, int Radius, int Scale, bool Area, bool Particle, int Frame, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryFire3MeshDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, bool Area, int Resource, byte Weight, int Fade = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleFire3(Ff7BattlePrimaryState state, ushort targets, bool area, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryFire3Initializer(targets, area) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteFire3(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryFire3Initializer initializer:
                InitializeFire3(initializer, pass);
                return null;
            case Ff7BattlePrimaryFire3Controller controller:
                return AdvanceFire3Controller(controller, pass);
            case Ff7BattlePrimaryFire3Pulse pulse:
                return AdvanceFire3Pulse(pulse, pass);
            case Ff7BattlePrimaryFire3Emitter emitter:
                if (age >= 3 && age <= (emitter.Area ? 34 : 36))
                {
                    EmitFire3Particles(emitter, pass);
                }
                return age == 46 ? null : emitter with { Age = age + 1 };
            case Ff7BattlePrimaryFire3Particle particle:
                int scale = particle.Area ? particle.Scale - age * (particle.Scale / 6) : particle.Scale;
                int radius = particle.Area ? scale >> 3 : scale >> 2;
                byte weight = particle.Area ? Ff7BattleStageFade.Alpha((short)(age * 682)) : (byte)255;
                pass.Emit(new Ff7BattlePrimaryFire3LightDraw(particle.Position, radius, scale, particle.Area, true, age, weight));
                return age == (particle.Area ? 5 : 7) ? null : particle with { Age = age + 1 };
            case Ff7BattlePrimaryFire3Mesh mesh:
                return mesh.Area ? AdvanceAreaFire3Mesh(mesh, pass) : AdvanceSingleFire3Mesh(mesh, pass);
            default:
                throw new InvalidDataException("FFVII Fire3 has an unknown callback.");
        }
    }

    private static void InitializeFire3(Ff7BattlePrimaryFire3Initializer initializer, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        Ff7BattleBraverPoint position;
        int radius;
        if (!initializer.Area && BitOperations.PopCount(initializer.Targets) == 1)
        {
            int target = BitOperations.TrailingZeroCount(initializer.Targets);
            position = Ff7BattleBraverPoint.At(context.JointPoint?.Invoke(target, 0) ?? throw new InvalidOperationException("FFVII Fire3 requires the target joint."));
            radius = Math.Min(1900, context.UnscaledRadius(target) + 256);
        }
        else
        {
            position = Ff7BattleBraverPoint.At(context.TargetMaskCenter?.Invoke(initializer.Targets) ?? throw new InvalidOperationException("FFVII Fire3 requires the target center."));
            position = position with { Y = initializer.Area ? (short)-1792 : (short)-1280 };
            radius = 1536;
        }
        pass.Allocate(new Ff7BattlePrimaryFire3Pulse(position, radius, initializer.Area) { Owner = initializer.Owner });
        pass.Allocate(new Ff7BattlePrimaryFire3Controller(initializer.Targets, position, radius, initializer.Area) { Owner = initializer.Owner });
        pass.Allocate(new Ff7BattlePrimaryFire3Emitter(position, radius, initializer.Area) { Owner = initializer.Owner });
    }

    private static Ff7BattlePrimaryFire3Controller? AdvanceFire3Controller(Ff7BattlePrimaryFire3Controller controller, PrimaryPass pass)
    {
        int age = controller.Age;
        if (age == (controller.Area ? 32 : 8))
        {
            ReadOnlySpan<int> divisors = controller.Area ? [1300, 1450] : [750, 620, 600];
            for (int layer = 0; layer < divisors.Length; layer++)
            {
                int ratio = (controller.Radius << 12) / divisors[layer];
                int initial = controller.Area ? 0 : ratio / 2;
                int step = ratio / (controller.Area ? 2 : 32);
                pass.Allocate(new Ff7BattlePrimaryFire3Mesh(controller.Position, controller.Area, layer, initial, step) { Owner = controller.Owner });
            }
        }
        if (age < 8)
        {
            pass.StageRed = 32;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
        }
        int fadeStart = controller.Area ? 58 : 38;
        pass.StageTransparency = (short)(age < 8 ? age * 448 : Math.Clamp(3584 - (age - fadeStart) * 597, 0, 3584));
        if (age == (controller.Area ? 57 : 29))
        {
            pass.ContactMask(controller.Targets);
        }
        if (age == fadeStart + 8)
        {
            pass.StageRed = 0;
            return null;
        }
        return controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryFire3Pulse? AdvanceFire3Pulse(Ff7BattlePrimaryFire3Pulse pulse, PrimaryPass pass)
    {
        int age = pulse.Age;
        if (pulse.FlashDuration != 0)
        {
            if (age > pulse.FlashDuration)
            {
                return null;
            }
            int level = 65535 - age * (65535 / pulse.FlashDuration);
            pass.Emit(new Ff7BattlePrimaryMindblowPulseDraw((byte)(level >> 8)));
            return pulse with { Age = age + 1 };
        }
        int initial = pulse.Area ? 0x2ABD : 0x5555;
        int scale = initial - (age < 5 ? age : age - 5) * (initial / 8);
        pass.Emit(new Ff7BattlePrimaryFire3LightDraw(pulse.Position, pulse.Area ? scale >> 3 : pulse.Radius >> 1, scale, pulse.Area, false, 0, 255));
        if (age is 2 or 6)
        {
            pass.Allocate(pulse with { Age = 0, FlashDuration = age == 2 ? 2 : 4 });
        }
        return age == 12 ? null : pulse with { Age = age + 1 };
    }

    private static void EmitFire3Particles(Ff7BattlePrimaryFire3Emitter emitter, PrimaryPass pass)
    {
        int extent = emitter.Radius + (emitter.Radius >> 1);
        int multiplier = (emitter.Radius << 12) / (emitter.Area ? 2000 : 650);
        Func<int> random = pass.Context!.NextCrt;
        for (int index = 0; index < 3; index++)
        {
            Ff7BattleBraverPoint point = new(
                (short)(emitter.Position.X + random() % (2 * extent) - extent),
                (short)(emitter.Position.Y + random() % (2 * extent) - extent),
                (short)(emitter.Position.Z + random() % (2 * extent) - extent));
            int size = (emitter.Age - 3) * 128 + random() % 4096 + 2048;
            pass.Allocate(new Ff7BattlePrimaryFire3Particle(point, (short)((size * multiplier) >> 12), emitter.Area) { Owner = emitter.Owner });
        }
    }

    private static Ff7BattlePrimaryFire3Mesh? AdvanceSingleFire3Mesh(Ff7BattlePrimaryFire3Mesh mesh, PrimaryPass pass)
    {
        int age = mesh.Age;
        (int yaw, int fadeStart, int delta, int last) = mesh.Layer switch
        {
            0 => (-age * 20, 20, 14, 29),
            1 => (-1024 - age * 34, 22, 9, 35),
            2 => (-1024 - age * 26, 23, 9, 36),
            _ => throw new InvalidDataException("FFVII Fire3 has an invalid flame layer.")
        };
        Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateXyz(new(0, (short)yaw, 0));
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(rotation, mesh.Scale, mesh.Scale, mesh.Scale);
        int weight = 128 - (age < 13 ? (13 - age) * 9 : Math.Max(0, age - fadeStart) * delta);
        pass.Emit(new Ff7BattlePrimaryFire3MeshDraw(mesh.Position, basis, false, mesh.Layer == 0 ? 2 : 3, ExpandEffectBrightness(weight)));
        int next = (short)(mesh.Scale + mesh.Step);
        return age == last ? null : mesh with { Age = age + 1, Scale = next < 0 ? 0x7000 : next };
    }

    private static Ff7BattlePrimaryFire3Mesh? AdvanceAreaFire3Mesh(Ff7BattlePrimaryFire3Mesh mesh, PrimaryPass pass)
    {
        int age = mesh.Age;
        int step = mesh.Step;
        if (mesh.Layer == 0)
        {
            int fade = Math.Max(0, age - 12) * 341;
            short scale = (short)mesh.Scale;
            Ff7BattleSearchScopeBasis basis = new(new(scale, 0, 0), new(0, scale, 0), new(0, 0, scale));
            pass.Emit(new Ff7BattlePrimaryFire3MeshDraw(mesh.Position, basis, true, 0, 255, fade));
            step -= step >> 3;
        }
        else
        {
            short scale = (short)mesh.Scale;
            Ff7BattleSearchScopeBasis basis = new(new(scale, 0, 0), new(0, 0, (short)-scale), new(0, scale, 0));
            int fade = age < 6 ? 4096 - age * 597 : age < 12 ? 512 : (age - 12) * 298;
            pass.Emit(new Ff7BattlePrimaryFire3MeshDraw(mesh.Position with { Y = 0 }, basis, true, 3, Ff7BattleStageFade.Alpha((short)fade)));
        }
        return age == 24 ? null : mesh with { Age = age + 1, Scale = (short)(mesh.Scale + mesh.Step), Step = step };
    }
}
