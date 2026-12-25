using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryDeathMagicInitializer(int Source, ushort Targets, ushort HitMask) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDeathMagicEmitter(Ff7BattleBraverPoint Origin, short Yaw, ushort Targets, ushort HitMask, bool Group, Ff7DeathMagicSmoke[] Smoke, int Next = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDeathMagicController(Ff7BattleBraverPoint Origin, short Yaw, ushort Targets, ushort HitMask, bool Group) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7DeathMagicSmoke(short X, short Y, short Z, short Scale);
public sealed record Ff7BattlePrimaryDeathMagicParticle(Ff7BattleBraverPoint Origin, int Index, bool Inward, short Yaw = 0, short Spin = 0, short Scale = 0, short Radius = 0, short Fall = 0, short Growth = 0, Ff7DeathMagicSmoke[]? Tail = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDeathMagicDraw(Ff7BattleBraverPoint Position, int Frame, short Scale = 0, byte Brightness = 0, short Yaw = 0, bool Group = false, int FadeOut = -1) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleDeathMagic(Ff7BattlePrimaryState state, int source, ushort targets, ushort hitMask, int owner = 0)
    {
        ValidateTargets(targets);
        if (source is < 0 or > 9 or 3)
        {
            throw new ArgumentOutOfRangeException(nameof(source));
        }
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryDeathMagicInitializer(source, targets, hitMask) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private sealed partial class PrimaryPass
    {
        public Ff7DeathMagicSmoke[]? DeathSmoke;
        public bool DeathSmokeRetiring;
    }

    private static Ff7BattlePrimaryCallback? ExecuteDeathMagic(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryDeathMagicInitializer initializer:
                InitializeDeathMagic(initializer, pass);
                return null;
            case Ff7BattlePrimaryDeathMagicEmitter emitter:
                return EmitDeathMagic(emitter, pass);
            case Ff7BattlePrimaryDeathMagicController controller:
                if (age is 1 or 24)
                {
                    pass.PositionedSounds.Add(new((ushort)(age == 1 ? 420 : 419), -1, 64, Channel: 2, Point: controller.Origin));
                }
                if (age is >= 2 and <= 55)
                {
                    pass.Emit(new Ff7BattlePrimaryDeathMagicDraw(controller.Origin, age - 2, Yaw: controller.Yaw, Group: controller.Group));
                }
                if (age == 40)
                {
                    pass.ContactMask(controller.Targets);
                    if (controller.Group || (controller.Targets & controller.HitMask) != 0)
                    {
                        pass.PositionedSounds.Add(new(424, -1, 64, Channel: 2, Point: controller.Origin));
                    }
                }
                return age == 65 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryDeathMagicParticle particle:
                return particle.Index < 0 ? AdvanceFallingSmoke(particle, pass) : AdvanceRadialSmoke(particle, pass);
            default:
                throw new InvalidDataException("Unknown FFVII Death callback.");
        }
    }

    private static void InitializeDeathMagic(Ff7BattlePrimaryDeathMagicInitializer initializer, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Death requires original actor geometry.");
        bool group = BitOperations.PopCount(initializer.Targets) > 1;
        int slot = group ? initializer.Source : BitOperations.TrailingZeroCount(initializer.Targets);
        Vector3 joint = context.JointPoint?.Invoke(slot, 10) ?? throw new InvalidOperationException("FFVII Death requires joint selector ten.");
        Ff7BattleBraverPoint anchor = Ff7BattleBraverPoint.At(joint);
        int radius = Math.Min(1900, context.UnscaledRadius(slot) + (group ? 448 : 224));
        short yaw;
        if (group)
        {
            Vector3 center = context.TargetMaskCenter?.Invoke(initializer.Targets) ?? throw new InvalidOperationException("FFVII Death requires the selected actor roots.");
            (short x, _, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(center.X - anchor.X, 0, center.Z - anchor.Z), out _);
            int sine = (int)Math.Sqrt((x * x >> 12) * 4096);
            int angle = (int)((double)(float)Math.Atan2(sine, -z) * (180 / Math.PI) * 11.377778f);
            yaw = (short)(x > 0 ? -angle : angle);
        }
        else
        {
            yaw = context.ActorRotation(slot).Y;
        }
        (short cosine, _, short negativeSine) = Ff7BattleEffectMatrix.RotateYxzRight(new(0, yaw, 0));
        Ff7BattleBraverPoint origin = new((short)(anchor.X + negativeSine * radius / 4096), (short)Math.Min(0, anchor.Y + 300), (short)(anchor.Z - cosine * radius / 4096));
        short facing = group ? yaw : (short)((yaw + 2048) & 4095);
        pass.Allocate(new Ff7BattlePrimaryDeathMagicEmitter(origin, facing, initializer.Targets, initializer.HitMask, group, new Ff7DeathMagicSmoke[144]) { Owner = initializer.Owner });
        pass.PositionedSounds.Add(new(421, -1, 64, Point: origin));
    }

    private static Ff7BattlePrimaryCallback? EmitDeathMagic(Ff7BattlePrimaryDeathMagicEmitter emitter, PrimaryPass pass)
    {
        Ff7BattleBraverPoint origin = emitter.Origin;
        int age = emitter.Age;
        if (age == 30)
        {
            pass.Allocate(new Ff7BattlePrimaryDeathMagicController(origin, emitter.Yaw, emitter.Targets, emitter.HitMask, emitter.Group) { Owner = emitter.Owner });
        }
        if (age is >= 87 and <= 101)
        {
            pass.Emit(new Ff7BattlePrimaryDeathMagicDraw(origin, age - 32, Yaw: emitter.Yaw, Group: emitter.Group, FadeOut: age - 87));
        }
        pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
        pass.StageTransparency = (short)(age < 10 ? age * 204 : age < 95 ? 2048 : (103 - age) * 256);
        Func<int> random = pass.Context!.NextCrt;
        int next = emitter.Next;
        // Every radial callback updates four consecutive entries. The first rising bursts overlap.
        Ff7DeathMagicSmoke[] smoke = pass.DeathSmoke = (Ff7DeathMagicSmoke[])emitter.Smoke.Clone();
        if (age is >= 1 and <= 16)
        {
            Burst(true, 4, 1800, 2048, 4096);
        }
        if (age is >= 6 and <= 26)
        {
            Ff7BattleBraverPoint start = origin with { Y = (short)(origin.Y - 2550) };
            for (int i = 0; i < 5; i++)
            {
                short scale = (short)((1792 + random() % 2048) * 4778 >> 12);
                pass.Allocate(new Ff7BattlePrimaryDeathMagicParticle(start, -1, false, (short)((next + i) << 6), (short)(32 + random() % 28), scale, (short)(28 + random() % 30), (short)(220 + random() % 60), (short)(20 + random() % 15)) { Owner = emitter.Owner });
            }
        }
        if (age is >= 21 and <= 95)
        {
            Burst(false, Math.Min(age - 20, 5), 1100, 1792, 3072);
        }
        if (age == 103)
        {
            pass.DeathSmokeRetiring = true;
            return null;
        }
        return emitter with { Age = age + 1, Next = next, Smoke = smoke };

        void Burst(bool inward, int count, int width, int minimum, int range)
        {
            pass.Allocate(new Ff7BattlePrimaryDeathMagicParticle(origin, next, inward) { Owner = emitter.Owner });
            for (int i = 0; i < count; i++)
            {
                short scale = (short)((minimum + random() % range) * 4778 >> 12);
                smoke[next] = new((short)(origin.X + random() % width - width / 2), (short)(origin.Y - (inward ? 2650 : 0)), (short)(origin.Z + random() % width - width / 2), scale);
                next = (next + 1) % smoke.Length;
            }
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceRadialSmoke(Ff7BattlePrimaryDeathMagicParticle particle, PrimaryPass pass)
    {
        Ff7DeathMagicSmoke[] smoke = pass.DeathSmoke ?? (Ff7DeathMagicSmoke[])particle.Tail!.Clone();
        int index = particle.Index;
        for (int i = 0; i < 4; i++)
        {
            ref Ff7DeathMagicSmoke current = ref smoke[(index + i) % smoke.Length];
            Vector3 offset = new Vector3(current.X, current.Y, current.Z) - particle.Origin.Position;
            (short x, short y, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(particle.Inward ? -offset : offset, out int squared);
            int step = (int)Math.Sqrt(squared) >> (particle.Inward ? 6 : 5);
            current = new((short)(current.X + (x * step >> 12)), (short)(current.Y + (y * step >> 12)), (short)(current.Z + (z * step >> 12)), current.Scale);
            pass.Emit(new Ff7BattlePrimaryDeathMagicDraw(new(current.X, current.Y, current.Z), particle.Age, current.Scale, 96));
        }
        if (particle.Age == 11)
        {
            return null;
        }
        if (pass.DeathSmokeRetiring)
        {
            // Only independent four-entry tails survive the stage controller.
            Ff7DeathMagicSmoke[] tail = new Ff7DeathMagicSmoke[4];
            for (int i = 0; i < tail.Length; i++)
            {
                tail[i] = smoke[(index + i) % smoke.Length];
            }
            return particle with { Age = particle.Age + 1, Index = 0, Tail = tail };
        }
        return particle with { Age = particle.Age + 1, Tail = particle.Tail is null ? null : smoke };
    }

    private static Ff7BattlePrimaryCallback? AdvanceFallingSmoke(Ff7BattlePrimaryDeathMagicParticle particle, PrimaryPass pass)
    {
        (short cosine, _, short negativeSine) = Ff7BattleEffectMatrix.RotateYxzRight(new(0, particle.Yaw, 0));
        Ff7BattleBraverPoint origin = particle.Origin;
        Ff7BattleBraverPoint position = new((short)(origin.X + cosine * particle.Radius / 4096), origin.Y, (short)(origin.Z + negativeSine * particle.Radius / 4096));
        pass.Emit(new Ff7BattlePrimaryDeathMagicDraw(position, particle.Age, particle.Scale, (byte)(96 - particle.Age * 8)));
        return particle.Age == 11 ? null : particle with
        {
            Age = particle.Age + 1,
            Origin = origin with { Y = (short)(origin.Y + particle.Fall) },
            Yaw = (short)(particle.Yaw - particle.Spin),
            Scale = (short)(particle.Scale + (particle.Scale >> 8)),
            Radius = (short)(particle.Radius + particle.Growth)
        };
    }
}
