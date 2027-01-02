using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleEruptionParticle(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity, short Scale, short Fade);
public sealed record Ff7BattlePrimaryEruptionController(ushort Targets, Ff7BattleBraverPoint Origin) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEruptionField(Ff7BattleBraverPoint Origin, short Phase, ImmutableArray<Ff7BattleEruptionParticle> Particles, byte Selector = 0x76) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEruptionDraw(ImmutableArray<Ff7BattleEruptionParticle> Particles, byte Selector = 0x76) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleEruption(Ff7BattlePrimaryState state, ushort targets, Vector3 origin, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryEruptionController(targets, Ff7BattleBraverPoint.At(origin)) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteEruption(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryEruptionController controller)
        {
            pass.Emit(new Ff7BattlePrimaryGrandSparkFlashDraw((byte)pass.EruptionRed));
            if (age == 0)
            {
                // The first particle in each batch uses the controller's slot address as a signed angle.
                short phase = unchecked((short)(0xB718 + pass.Cursor * 32));
                pass.Allocate(new Ff7BattlePrimaryEruptionField(controller.Origin, phase, []) { Owner = controller.Owner });
            }
            pass.EruptionRed += (short)(age < 16 ? 8 : age > 64 ? -8 : 0);
            pass.CameraFocusYDelta += (short)((age & 1) == 0 ? 64 : -64);
            if (age == 60)
            {
                pass.ContactMask(controller.Targets);
            }
            return age == 79 ? null : controller with { Age = age + 1 };
        }

        return AdvanceEruptionField((Ff7BattlePrimaryEruptionField)callback, pass);
    }

    private static Ff7BattlePrimaryEruptionField? AdvanceEruptionField(Ff7BattlePrimaryEruptionField field, PrimaryPass pass)
    {
        int age = field.Age;
        if (!field.Particles.IsEmpty)
        {
            pass.Emit(new Ff7BattlePrimaryEruptionDraw(field.Particles, field.Selector));
        }
        else if (age >= 60)
        {
            return null;
        }
        int remaining = age < 60 ? (60 - age) / 5 + 1 : 0;
        ImmutableArray<Ff7BattleEruptionParticle>.Builder next = ImmutableArray.CreateBuilder<Ff7BattleEruptionParticle>(Math.Min(300, field.Particles.Length + remaining));
        int occupied = 0;
        bool eruption = field.Selector == 0x76;
        // Eruption starts with radius three, then reuses the previous drop's horizontal velocity.
        int x = eruption ? WaveCosine(field.Phase) * 3 >> 12 : 0;
        int z = eruption ? Ff7BattleSearchScopeEffect.Sine(field.Phase) * 3 >> 12 : 0;
        int scaleBase = field.Selector switch
        {
            0x51 or 0x52 => 2048,
            0x53 => 3072 - 30 * age,
            0x76 => 6144 - 30 * age,
            _ => throw new InvalidDataException("Unknown FFVII eruption particle field.")
        };
        int y = (Ff7BattleSearchScopeEffect.Sine(age * 1024) * 20 >> 12) + 2 * age - 350;
        Func<int> random = pass.Context!.NextCrt;
        for (int i = 0; i < field.Particles.Length || remaining > 0 && i < 300; i++)
        {
            Ff7BattleEruptionParticle particle = i < field.Particles.Length ? field.Particles[i] : default;
            if (particle.Scale == 0 && remaining > 0)
            {
                if (!eruption)
                {
                    int angle = random() & 4095;
                    int distance = random() % 200;
                    x = WaveCosine(angle) * distance >> 12;
                    z = Ff7BattleSearchScopeEffect.Sine(angle) * distance >> 12;
                }
                Ff7BattleParticlePoint position = new((short)(field.Origin.X + x), field.Origin.Y, (short)(field.Origin.Z + z));
                int phase = random() & 4095;
                int radius = random() % (eruption ? 200 : 100);
                x = WaveCosine(phase) * radius >> 12;
                z = Ff7BattleSearchScopeEffect.Sine(phase) * radius >> 12;
                short scale = (short)(scaleBase + (random() & 3) * 512);
                particle = new(position, new((short)x, (short)y, (short)z), scale, 0);
                remaining--;
            }
            if (particle.Scale == 0 || particle.Fade == 15)
            {
                next.Add(default);
                continue;
            }

            Ff7BattleParticlePoint p = particle.Position;
            Ff7BattleParticlePoint step = particle.Velocity;
            Ff7BattleParticlePoint moved = new((short)(p.X + step.X), (short)(p.Y + step.Y), (short)(p.Z + step.Z));
            short speed = (short)(step.Y + 20);
            short fade = particle.Fade;
            if (fade > 0 || step.Y < 0 && speed >= 0)
            {
                fade++;
            }
            next.Add(new(moved, step with { Y = speed }, particle.Scale, fade));
            occupied = next.Count;
        }
        next.Count = occupied;
        return field with { Age = age + 1, Particles = next.DrainToImmutable() };
    }
}
