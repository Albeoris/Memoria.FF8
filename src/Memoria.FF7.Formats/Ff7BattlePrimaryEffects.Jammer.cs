using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryJammerController(ushort Targets, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Step, Ff7BattleSearchScopeBasis Aim, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool BigSound = false, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] Ff7BattleBraverPoint? LockedTarget = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryJammerModel(int Start, Ff7BattleBraverPoint? Light, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool BigSound = false, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Extinguish = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryJammerParticle(int Start, int Resource, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Velocity, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool BigSound = false, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Extinguish = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryJammerModelDraw(bool Rainbow, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool BigSound = false, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Extinguish = false) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryJammerSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, short Roll, byte Brightness, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool BigSound = false, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Extinguish = false) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleBraverPoint JammerRainbowPosition = new(0, -400, 8000);
    private static readonly Ff7BattleSearchScopeBasis JammerLightPlane = Ff7BattleEffectMatrix.RotateXyz(new(-1024, 0, 0));

    public static Ff7BattlePrimaryState ScheduleJammer(Ff7BattlePrimaryState state, ushort targets, Vector3 start, Vector3 end, int owner = 0, bool bigSound = false)
    {
        ValidateTargets(targets);
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(start);
        Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(end);
        Ff7BattleBraverPoint step = Ff7BattleEffectMatrix.ProjectileStep(origin, center, 15);
        short yaw = Ff7BattleEffectMatrix.ProjectileYaw(origin, center);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryJammerController(targets, origin, step, Ff7BattleEffectMatrix.RotateXyz(new(0, yaw, 0)), bigSound) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    public static Ff7BattlePrimaryState ScheduleMagicExtinguish(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.MagicExtinguish, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeMagicExtinguishTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        var joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Magic Extinguish requires the selected actor joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 9));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        short yaw = Ff7BattleEffectMatrix.ProjectileYaw(origin, end);
        pass.Allocate(new Ff7BattlePrimaryJammerController((ushort)(1 << target), origin, Ff7BattleEffectMatrix.ProjectileStep(origin, end, 15), Ff7BattleEffectMatrix.RotateXyz(new(0, yaw, 0)), LockedTarget: end) { Owner = group.Owner });
        pass.PositionedSounds.Add(new(286, group.Source, 0));
    }

    private static Ff7BattlePrimaryCallback? ExecuteJammer(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryJammerController controller:
                AdvanceJammer(controller, pass);
                return controller.Age == (controller.LockedTarget is null ? 69 : 49) ? null : controller with { Age = controller.Age + 1 };
            case Ff7BattlePrimaryJammerModel model:
                return AdvanceJammerModel(model, pass);
            case Ff7BattlePrimaryJammerParticle particle:
                int frame = pass.Tick - particle.Start;
                Ff7BattleBraverPoint origin = particle.Origin;
                Ff7BattleBraverPoint velocity = particle.Velocity;
                Ff7BattleBraverPoint point = new((short)(origin.X + frame * velocity.X), (short)(origin.Y + frame * velocity.Y), (short)(origin.Z + frame * velocity.Z));
                bool wave = particle.Resource < 9;
                int duration = wave ? 20 : particle.Resource < 12 ? 6 : 16;
                byte brightness = wave ? ExpandEffectBrightness(Math.Min(8, 20 - frame) << 4) : (byte)255;
                pass.Emit(new Ff7BattlePrimaryJammerSpriteDraw(particle.Resource, point, wave ? 0 : frame, wave ? (short)(frame << 8) : (short)0, brightness, particle.BigSound, particle.Extinguish));
                return frame + 1 == duration ? null : particle;
            default:
                throw new InvalidDataException("Unknown FFVII Materia-jammer callback.");
        }
    }

    private static void AdvanceJammer(Ff7BattlePrimaryJammerController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int owner = controller.Owner;
        Ff7BattlePrimaryContext context = pass.Context!;
        Func<int> random = context.NextCrt;
        bool extinguish = controller.LockedTarget is not null;
        if (age < 20)
        {
            for (int i = 0; i < (extinguish ? 1 : 2); i++)
            {
                Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(RandomRingPoint(random, extinguish ? 60 : 100), controller.Aim);
                Ff7BattleBraverPoint velocity = Ff7BattleEffectMatrix.Add(controller.Step, offset);
                pass.Allocate(new Ff7BattlePrimaryJammerParticle(pass.Tick, 2 + random() % 7, controller.Origin, velocity, controller.BigSound, extinguish) { Owner = owner });
            }
        }
        if (controller.LockedTarget is { } end)
        {
            int target = BitOperations.TrailingZeroCount(controller.Targets);
            if (age == 24)
            {
                pass.Allocate(new Ff7BattlePrimaryJammerModel(pass.Tick, end, Extinguish: true) { Owner = owner });
                pass.PositionedSounds.Add(new(393, target, 0));
            }
            if (age is >= 25 and < 36)
            {
                EmitJammerSparks(controller, pass, target, 3);
            }
            if (age == 30)
            {
                pass.Contact(target);
            }
            return;
        }
        if (age == 30)
        {
            pass.Allocate(new Ff7BattlePrimaryJammerModel(pass.Tick, null, controller.BigSound) { Owner = owner });
            pass.FadeTo(4096, 10);
            pass.StageRed = 0;
            pass.StageGreen = controller.BigSound ? (byte)0 : (byte)32;
            pass.StageBlue = controller.BigSound ? (byte)32 : (byte)0;
            if (controller.BigSound)
            {
                pass.PositionedSounds.Add(new(246, -1, 64));
            }
        }
        if (age is 54 or >= 57 and <= 63)
        {
            var joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Materia-jammer requires the selected actor joints.");
            for (int mask = controller.Targets; mask != 0; mask &= mask - 1)
            {
                int target = BitOperations.TrailingZeroCount(mask);
                if (age == 54)
                {
                    pass.Allocate(new Ff7BattlePrimaryJammerModel(pass.Tick, Ff7BattleBraverPoint.At(joint(target, 0)), controller.BigSound) { Owner = owner });
                    continue;
                }
                EmitJammerSparks(controller, pass, target, controller.BigSound ? 6 : 10);
            }
        }
        switch (age)
        {
            case 54:
                pass.PositionedSounds.Add(new(393, -1, 64));
                break;
            case 60:
                pass.ContactMask(controller.Targets);
                break;
            case 69:
                pass.FadeTo(0, 10);
                break;
        }
    }

    private static void EmitJammerSparks(Ff7BattlePrimaryJammerController controller, PrimaryPass pass, int target, int variants)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        var joint = context.JointPoint ?? throw new InvalidOperationException("FFVII jam effects require actor joints.");
        Func<int> random = context.NextCrt;
        Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(joint(target, 0));
        for (int i = 0; i < 2; i++)
        {
            Ff7BattleBraverPoint point = ScatterPoint(center, 600, random);
            int resource = 9 + random() % variants;
            // The initializer stores a random size, but the draw uses a constant scale.
            random();
            Ff7BattleBraverPoint direction = RandomRingPoint(random, 60);
            Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateXyz(new(0, (short)(random() & 4095), 0));
            pass.Allocate(new Ff7BattlePrimaryJammerParticle(pass.Tick, resource, point, Ff7BattleEffectMatrix.Transform(direction, rotation), controller.BigSound, controller.LockedTarget is not null) { Owner = controller.Owner });
        }
    }

    private static Ff7BattleBraverPoint RandomRingPoint(Func<int> random, int radius)
    {
        int angle = random() & 4095;
        return new((short)(WaveCosine(angle) * radius >> 12), (short)(Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12), 0);
    }

    private static Ff7BattlePrimaryCallback? AdvanceJammerModel(Ff7BattlePrimaryJammerModel model, PrimaryPass pass)
    {
        int age = pass.Tick - model.Start;
        if (model.Light is { } light)
        {
            int scale = 2048 + age * 600;
            pass.Emit(new Ff7BattlePrimaryJammerModelDraw(false, light, Ff7BattleEffectMatrix.Scale(JammerLightPlane, scale, scale, scale), Ff7BattleStageFade.Alpha((short)(age << 8)), model.BigSound, model.Extinguish));
            return age == 14 ? null : model;
        }
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateXyz(new(1056, (short)(age * 32), 0));
        ref short intensity = ref (model.BigSound ? ref pass.BigSoundIntensity : ref pass.JammerIntensity);
        byte weight = Ff7BattleStageFade.Alpha((short)(4096 - (intensity << (model.BigSound ? 8 : 9))));
        pass.Emit(new Ff7BattlePrimaryJammerModelDraw(true, JammerRainbowPosition, Ff7BattleEffectMatrix.Scale(basis, 6144, 8192 + age * 300, 6144), weight, model.BigSound));
        if (age < 8)
        {
            intensity++;
        }
        else if (age > 22)
        {
            intensity--;
        }
        return age == 29 ? null : model;
    }
}
