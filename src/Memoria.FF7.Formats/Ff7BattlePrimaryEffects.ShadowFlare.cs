using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleShadowFlareTables(ImmutableArray<BattleRotationWords> Directions, ImmutableArray<short> Frames);
public enum Ff7BattleShadowFlarePart
{
    Particle,
    Ground,
    Blast,
    Flash
}

public sealed record Ff7BattlePrimaryShadowFlareController(int Target, ImmutableArray<Ff7BattleLife2Tint> Saved = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShadowFlareEmitter(int Target, Ff7BattleBraverPoint? Position = null, int Radius = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShadowFlareParticle(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Velocity, int Scale, int Offset) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShadowFlareBurst(Ff7BattleBraverPoint Position, int Radius, Ff7BattleShadowFlarePart Part, short Scale = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShadowFlareDraw(Ff7BattleShadowFlarePart Part, Ff7BattleBraverPoint Position, int Frame, int Scale, int Offset, byte Weight) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleShadowFlare(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryShadowFlareController(BitOperations.TrailingZeroCount(targets), []) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteShadowFlare(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryShadowFlareController controller:
                return AdvanceShadowFlareController(controller, pass);
            case Ff7BattlePrimaryShadowFlareEmitter emitter when emitter.Position is null:
                InitializeShadowFlare(emitter, pass);
                return null;
            case Ff7BattlePrimaryShadowFlareEmitter emitter:
                return AdvanceShadowFlareEmitter(emitter, pass);
            case Ff7BattlePrimaryShadowFlareParticle particle:
                return AdvanceShadowFlareParticle(particle, pass);
            case Ff7BattlePrimaryShadowFlareBurst burst:
                return AdvanceShadowFlareBurst(burst, pass);
            default:
                throw new InvalidDataException("FFVII Shadow Flare has an unknown callback.");
        }
    }

    private static Ff7BattlePrimaryShadowFlareController? AdvanceShadowFlareController(Ff7BattlePrimaryShadowFlareController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        if (age == 0)
        {
            ushort models = pass.Context!.ModelMask ?? throw new InvalidOperationException("FFVII Shadow Flare requires the live actor slots.");
            ImmutableArray<Ff7BattleLife2Tint>.Builder saved = ImmutableArray.CreateBuilder<Ff7BattleLife2Tint>(BitOperations.PopCount(models));
            while (models != 0)
            {
                int slot = BitOperations.TrailingZeroCount(models);
                Ff7BattleActorModelModifiers actor = pass.ReadActorModel(slot);
                saved.Add(new(slot, actor.Transparency, actor.Red, actor.Green, actor.Blue));
                models &= (ushort)(models - 1);
            }
            controller = controller with { Saved = saved.MoveToImmutable() };
            pass.StageRed = 0;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
        }
        pass.HideScene = age is >= 9 and <= 85;
        if (pass.HideScene)
        {
            int frame = age - 9;
            int shade = frame < 10 ? frame * 409 : 4096 - Math.Max(frame - 71, 0) * 682;
            pass.Emit(new Ff7BattlePrimaryShadowFlareDraw(Ff7BattleShadowFlarePart.Flash, new(0, 0, 0), 0, 0, 0, (byte)((shade * 255 + 2048) >> 12)));
        }
        pass.StageTransparency = (short)(Math.Min(8, Math.Min(age, 93 - age)) << 9);
        if (age < 8 || age >= 85)
        {
            foreach (Ff7BattleLife2Tint saved in controller.Saved)
            {
                Ff7BattleActorModelModifiers actor = pass.ReadActorModel(saved.Slot);
                Ff7BattleActorModelModifiers updated = age switch
                {
                    0 => actor with { Transparency = 0, Red = 0, Green = 0, Blue = 0 },
                    93 => actor with { Transparency = saved.Transparency, Red = saved.Red, Green = saved.Green, Blue = saved.Blue },
                    _ => actor with { Transparency = (ushort)pass.StageTransparency }
                };
                pass.WriteActorModel(new(saved.Slot, updated));
            }
        }
        if (age == 8)
        {
            pass.Allocate(new Ff7BattlePrimaryShadowFlareEmitter(controller.Target) { Owner = controller.Owner });
        }
        return age == 93 ? null : controller with { Age = age + 1 };
    }

    private static void InitializeShadowFlare(Ff7BattlePrimaryShadowFlareEmitter emitter, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        Vector3 joint = context.JointPoint?.Invoke(emitter.Target, 0) ?? throw new InvalidOperationException("FFVII Shadow Flare requires the target joint.");
        int radius = Math.Min(1900, context.UnscaledRadius(emitter.Target) + 512);
        Ff7BattleBraverPoint position = new((short)joint.X, (short)-radius, (short)joint.Z);
        pass.Allocate(emitter with { Position = position, Radius = radius });
        pass.Allocate(new Ff7BattlePrimaryShadowFlareBurst(position, radius, Ff7BattleShadowFlarePart.Flash) { Owner = emitter.Owner });
        pass.PositionedSounds.Add(new(372, -1, 64, Point: position));
    }

    private static Ff7BattleShadowFlareTables ShadowFlareTables(PrimaryPass pass)
    {
        return pass.Context!.ShadowFlareTables?.Invoke() ?? throw new InvalidOperationException("FFVII Shadow Flare requires direction and frame tables.");
    }

    private static Ff7BattlePrimaryShadowFlareEmitter? AdvanceShadowFlareEmitter(Ff7BattlePrimaryShadowFlareEmitter emitter, PrimaryPass pass)
    {
        int age = emitter.Age;
        Ff7BattleBraverPoint center = emitter.Position!;
        Func<int> random = pass.Context!.NextCrt;
        if (age < 18)
        {
            Ff7BattleBraverPoint offset = ShadowFlareOffset(ShadowFlareTables(pass).Directions[age]);
            Ff7BattleBraverPoint velocity = new((short)(-offset.X / 8), (short)(-offset.Y / 8), (short)(-offset.Z / 8));
            pass.Allocate(new Ff7BattlePrimaryShadowFlareParticle(Ff7BattleEffectMatrix.Add(center, offset), velocity, 0, emitter.Radius >> 2) { Owner = emitter.Owner });
        }
        if (age is >= 25 and <= 36)
        {
            for (int i = 0; i < 2; i++)
            {
                Ff7BattleBraverPoint point = new((short)(center.X + random() % 2600 - 1300), (short)(center.Y + random() % 2600 - 1300), (short)(center.Z + random() % 2600 - 1300));
                pass.Allocate(new Ff7BattlePrimaryShadowFlareParticle(point, null, 6144, 0) { Owner = emitter.Owner });
            }
        }
        if (age is >= 46 and <= 56)
        {
            Ff7BattleShadowFlareTables tables = ShadowFlareTables(pass);
            for (int i = 0; i < 8; i++)
            {
                BattleRotationWords rotation = i < 4 ? tables.Directions[(age - 46) * 4 + i] : new((short)(random() & 4095), (short)(random() & 4095), 0);
                Ff7BattleBraverPoint offset = ShadowFlareOffset(rotation);
                Ff7BattleBraverPoint velocity = new((short)(offset.X / 21), (short)(offset.Y / 21), (short)(offset.Z / 21));
                pass.Allocate(new Ff7BattlePrimaryShadowFlareParticle(center, velocity, random() % 7168 + 1024, 0) { Owner = emitter.Owner });
            }
        }
        if (age is 24 or 45)
        {
            pass.PositionedSounds.Add(new((ushort)(age == 24 ? 373 : 374), -1, 64, Point: center));
        }
        if (age == 65)
        {
            pass.Contact(emitter.Target);
        }
        return age == 77 ? null : emitter with { Age = age + 1 };
    }

    private static Ff7BattleBraverPoint ShadowFlareOffset(BattleRotationWords rotation)
    {
        return Ff7BattleEffectMatrix.Transform(new(5200, 0, 0), Ff7BattleEffectMatrix.RotateXyz(rotation));
    }

    private static Ff7BattlePrimaryShadowFlareParticle? AdvanceShadowFlareParticle(Ff7BattlePrimaryShadowFlareParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        int scale = particle.Scale;
        int frame;
        int duration;
        int shade = 128;
        if (particle.Velocity is null)
        {
            frame = ShadowFlareTables(pass).Frames[age];
            duration = 12;
        }
        else if (scale == 0)
        {
            frame = age;
            scale = 8192 - age * 512;
            duration = 8;
        }
        else
        {
            frame = 7 - (age >> 1);
            shade -= Math.Max(0, age - 8) * 21;
            duration = 15;
        }
        pass.Emit(new Ff7BattlePrimaryShadowFlareDraw(Ff7BattleShadowFlarePart.Particle, particle.Position, frame, scale, particle.Offset, ExpandEffectBrightness(shade)));
        if (age + 1 == duration)
        {
            return null;
        }
        Ff7BattleBraverPoint next = particle.Velocity is { } velocity ? Ff7BattleEffectMatrix.Add(particle.Position, velocity) : particle.Position;
        return particle with { Age = age + 1, Position = next };
    }

    private static Ff7BattlePrimaryShadowFlareBurst? AdvanceShadowFlareBurst(Ff7BattlePrimaryShadowFlareBurst burst, PrimaryPass pass)
    {
        int age = burst.Age;
        if (burst.Part == Ff7BattleShadowFlarePart.Flash)
        {
            if (age != 44)
            {
                return burst with { Age = age + 1 };
            }
            pass.Allocate(burst with { Position = burst.Position with { Y = 0 }, Part = Ff7BattleShadowFlarePart.Ground, Age = 0 });
            pass.Allocate(burst with { Part = Ff7BattleShadowFlarePart.Blast, Age = 0 });
            return null;
        }
        bool ground = burst.Part == Ff7BattleShadowFlarePart.Ground;
        int frame = ground ? 0 : Math.Clamp(age - 5, 0, 15);
        byte weight = ExpandEffectBrightness(128 - Math.Max(0, age - 22) * 16);
        pass.Emit(new Ff7BattlePrimaryShadowFlareDraw(burst.Part, burst.Position, frame, burst.Scale, ground ? 0 : burst.Radius >> 2, weight));
        int step = (burst.Radius << 13) / (ground ? 288 : 384) / 24;
        short scale = (short)(burst.Scale + step);
        return age == 30 ? null : burst with { Age = age + 1, Scale = scale < 0 ? (short)0x7000 : scale };
    }
}
