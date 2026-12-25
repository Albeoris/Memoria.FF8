using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleFullCureParticle(short X, short Y, short Z, short Speed, short Scale, short Orbit = 0, BattleRotationWords Rotation = default, int Age = 0);
public sealed record Ff7BattlePrimaryFullCurePool(IReadOnlyList<Ff7BattleFullCureParticle> Particles) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFullCureController(int Target, Ff7BattleBraverPoint? Position = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFullCureEmitter(Ff7BattleBraverPoint Position, bool Rings, bool Falling = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFullCureMesh(Ff7BattleBraverPoint Position, bool Ring) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFullCureModelDraw(Ff7BattleBraverPoint Position, bool Ring, int Scale, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryFullCureLightDraw(short X, short Y, short Z, short Scale, byte Weight) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private sealed partial class PrimaryPass
    {
        public List<Ff7BattleFullCureParticle>? FullCureParticles;
    }

    public static Ff7BattlePrimaryState ScheduleFullCure(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        if (!BitOperations.IsPow2(targets))
        {
            throw new InvalidDataException("FFVII Full Cure requires one target.");
        }
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryFullCurePool([]) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryFullCureController(BitOperations.TrailingZeroCount(targets)) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteFullCure(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryFullCurePool pool:
                return AdvanceFullCurePool(pool, pass);
            case Ff7BattlePrimaryFullCureController controller:
                return AdvanceFullCureController(controller, pass);
            case Ff7BattlePrimaryFullCureEmitter emitter:
                if (emitter.Rings)
                {
                    if (age % 5 == 0)
                    {
                        pass.Allocate(new Ff7BattlePrimaryFullCureMesh(emitter.Position, true) { Owner = emitter.Owner });
                    }
                    return age == 29 ? null : emitter with { Age = age + 1 };
                }
                for (int i = 0; i < 3; i++)
                {
                    EmitFullCureParticle(emitter, pass);
                }
                return age == 19 ? null : emitter with { Age = age + 1 };
            case Ff7BattlePrimaryFullCureMesh mesh:
                if (age >= (mesh.Ring ? 15 : 50))
                {
                    return null;
                }
                int scale;
                int fade;
                if (mesh.Ring)
                {
                    fade = age * 4096 / 15;
                    scale = 128 + (fade * 1920 >> 12);
                }
                else
                {
                    scale = 4096 - Math.Max(0, age - 10) * 4096 / 40;
                    fade = age < 10 ? 4096 - age * 4096 / 10 : Math.Max(0, age - 30) * 4096 / 20;
                }
                pass.Emit(new Ff7BattlePrimaryFullCureModelDraw(mesh.Position, mesh.Ring, scale, Ff7BattleStageFade.Alpha((short)fade)));
                return mesh with { Age = age + 1 };
            default:
                throw new InvalidDataException("FFVII Full Cure has an unknown callback.");
        }
    }

    private static Ff7BattlePrimaryFullCureController? AdvanceFullCureController(Ff7BattlePrimaryFullCureController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        if (age == 0)
        {
            Vector3 joint = pass.Context!.JointPoint?.Invoke(controller.Target, 0) ?? throw new InvalidOperationException("FFVII Full Cure requires the target joint.");
            controller = controller with { Position = Ff7BattleBraverPoint.At(joint with { Y = 0 }) };
            pass.StageRed = 0;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
            pass.FadeTo(2048, 5);
        }
        Ff7BattleBraverPoint center = controller.Position ?? throw new InvalidDataException("FFVII Full Cure lost the target center.");
        switch (age)
        {
            case 5:
            case 10:
            case 15:
                pass.Allocate(new Ff7BattlePrimaryFullCureEmitter(center, age == 5, age == 15) { Owner = controller.Owner });
                break;
            case 25:
                pass.Allocate(new Ff7BattlePrimaryFullCureMesh(center, false) { Owner = controller.Owner });
                break;
            case 35:
                pass.Contact(controller.Target);
                break;
            case 75:
                pass.FadeTo(0, 5);
                return null;
        }
        return controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryFullCurePool? AdvanceFullCurePool(Ff7BattlePrimaryFullCurePool pool, PrimaryPass pass)
    {
        if (pool.Particles.Count > 200)
        {
            throw new InvalidDataException("FFVII Full Cure exceeds the particle pool.");
        }
        // The pool runs before both emitters. They reuse its vacated indices on this pass.
        List<Ff7BattleFullCureParticle> particles = pass.FullCureParticles = new(pool.Particles.Count + 6);
        bool active = false;
        foreach (Ff7BattleFullCureParticle particle in pool.Particles)
        {
            if (particle.Scale == 0)
            {
                particles.Add(default);
                continue;
            }
            int age = particle.Age;
            bool falling = particle.Orbit != 0;
            if (age >= (falling ? 35 : 15))
            {
                particles.Add(default);
                continue;
            }
            active = true;
            short x = particle.X;
            short y = particle.Y;
            short z = particle.Z;
            short speed = particle.Speed;
            BattleRotationWords rotation = particle.Rotation;
            if (falling)
            {
                (short dx, short dy, short dz) = Ff7BattleEffectMatrix.RotateYxzRight(rotation);
                x += (short)(dx * particle.Orbit / 4096);
                y += (short)(dy * particle.Orbit / 4096);
                z += (short)(dz * particle.Orbit / 4096);
                rotation = new((short)(rotation.X + 18), (short)(rotation.Y + 69), (short)(rotation.Z + 120));
            }
            else
            {
                speed = (short)(speed * 3968 >> 12);
            }
            int fade = Math.Max(0, age - (falling ? 30 : 10)) * 4096 / 5;
            int brightness = falling && age < 5 ? (age * 4096 / 5) >> 5 : 128 + (-128 * fade >> 12);
            pass.Emit(new Ff7BattlePrimaryFullCureLightDraw(x, y, z, particle.Scale, ExpandEffectBrightness(brightness)));
            particles.Add(particle with { Age = age + 1, Y = (short)(particle.Y + particle.Speed), Speed = speed, Rotation = rotation });
        }
        while (particles.Count > 0 && particles[^1].Scale == 0)
        {
            particles.RemoveAt(particles.Count - 1);
        }
        if (!active)
        {
            for (int i = 0; i < pass.Slots.Length; i++)
            {
                if (i != pass.Cursor && pass.Slots[i] is not null)
                {
                    return pool with { Particles = particles };
                }
            }
            return null;
        }
        return pool with { Particles = particles };
    }

    private static void EmitFullCureParticle(Ff7BattlePrimaryFullCureEmitter emitter, PrimaryPass pass)
    {
        List<Ff7BattleFullCureParticle> particles = pass.FullCureParticles ?? throw new InvalidDataException("FFVII Full Cure lost its particle pool.");
        int slot = 0;
        while (slot < particles.Count && particles[slot].Scale != 0)
        {
            slot++;
        }
        if (slot >= 200)
        {
            throw new InvalidOperationException("FFVII Full Cure exhausted the particle pool.");
        }
        Func<int> random = pass.Context!.NextCrt;
        bool falling = emitter.Falling;
        int radius = falling ? random() % 2500 + 500 : random() % 1000;
        int angle = random() & 4095;
        short x = (short)(emitter.Position.X + (radius * Ff7BattleSearchScopeEffect.Sine(angle) >> 12));
        short z = (short)(emitter.Position.Z + (radius * Ff7BattleSearchScopeEffect.Sine(angle + 1024) >> 12));
        Ff7BattleFullCureParticle particle;
        if (falling)
        {
            BattleRotationWords rotation = new((short)(random() & 4095), (short)(random() & 4095), (short)(random() & 4095));
            short scale = (short)(1024 + random() % 1024);
            short orbit = (short)(10 + random() % 190);
            short speed = (short)(35 + random() % 50);
            particle = new(x, -3000, z, speed, scale, orbit, rotation);
        }
        else
        {
            particle = new(x, 0, z, (short)(-200 - random() % 200), (short)(1024 + random() % 1024));
        }
        if (slot == particles.Count)
        {
            particles.Add(particle);
        }
        else
        {
            particles[slot] = particle;
        }
    }
}
