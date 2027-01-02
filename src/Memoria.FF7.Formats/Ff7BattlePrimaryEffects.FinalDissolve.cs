using System.Collections.Immutable;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleFinalDissolveBody(ImmutableArray<Ff7BattleEffectJoint> Joints, ImmutableArray<byte> Motion)
{
    public const int FaceCount = 2428;

    public Ff7BattleDissolveMotion Sample(int index, int depth, int time)
    {
        int delay = (depth + Motion[index * 2] + 3700) * 450 / 3700;
        int elapsed = time - delay;
        if (elapsed < 0)
        {
            return default;
        }
        if (elapsed >= 60)
        {
            return new(Hidden: true);
        }
        int first = Math.Max(0, -delay);
        int steps = Math.Max(0, Math.Min(40, elapsed + 1) - first);
        int velocity = -Motion[index * 2 + 1];
        int shift = 0;
        for (int step = 0; step < steps; step++)
        {
            velocity = (velocity * 3840 >> 12) - 5;
            shift += velocity;
        }
        shift -= Math.Max(0, elapsed + 1 - Math.Max(40, first)) * 500;
        return new(false, steps, shift, Math.Min(39, elapsed) * 4096 / 40);
    }
}

public readonly record struct Ff7BattleDissolveMotion(bool Hidden, int Steps = 0, int Shift = 0, int White = 0)
{
    public int Shrink(int distance)
    {
        for (int i = 0; i < Steps; i++)
        {
            distance = distance * 3840 >> 12;
        }
        return distance;
    }
}

public sealed record Ff7BattlePrimaryFinalDissolveController(Ff7BattleBraverPoint Origin, int Flash = -1, int NextFlash = 0, short Angle = 0, Ff7BattleFinalDissolveBody? Body = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFinalDissolveParticle(bool Line, Ff7BattleBraverPoint Position, int Scale, int Birth, short Angle = 0, short Offset = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFinalDissolveModelDraw(bool Line, Ff7BattleBraverPoint Position, int Scale, short Angle, short Offset, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryFinalDissolveFragmentsDraw(Ff7BattleFinalDissolveBody Body, int Time) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattleFinalDissolveWhite : Ff7BattleSecondaryCallback;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleFinalDissolve(Ff7BattlePrimaryState state, Ff7BattlePrimaryContext context, int owner = 0)
    {
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(context.JointPoint?.Invoke(4, 0) ?? throw new InvalidOperationException("FFVII final dissolve requires the actor anchor."));
        PrimaryPass pass = new(state, context);
        pass.Allocate(new Ff7BattlePrimaryFinalDissolveController(origin) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteFinalDissolve(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        if (callback is Ff7BattlePrimaryFinalDissolveParticle particle)
        {
            return AdvanceFinalDissolveParticle(particle, pass);
        }
        var controller = (Ff7BattlePrimaryFinalDissolveController)callback;
        int age = controller.Age;
        int owner = controller.Owner;
        if (age == 749)
        {
            return null;
        }
        if (age == 0)
        {
            pass.StageRed = 0;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
            pass.FadeTo(1024, 10);
            for (int slot = 0; slot < 3; slot++)
            {
                if (((context.ModelMask ?? 1) & (1 << slot)) != 0)
                {
                    pass.WriteActorModel(new(slot, pass.ReadActorModel(slot) with { Visible = false }));
                }
            }
            pass.PositionedSounds.Add(new(730, -1, 64, PlayCached: true));
            pass.PositionedSounds.Add(new(731, -1, 64, PlayCached: true));
        }
        Ff7BattleFinalDissolveBody? body = controller.Body;
        if (age < 200)
        {
            Ff7BattleActorModelModifiers actor = pass.ReadActorModel(4);
            ushort transparency = (ushort)((Ff7BattleSearchScopeEffect.Sine(3072 + age * 12288 / 200) + 4096) >> 2);
            if (age == 199)
            {
                ImmutableArray<Ff7BattleEffectJoint> joints = CaptureEffectPose(context, 4);
                var motion = ImmutableArray.CreateBuilder<byte>(Ff7BattleFinalDissolveBody.FaceCount * 2);
                for (int i = 0; i < Ff7BattleFinalDissolveBody.FaceCount; i++)
                {
                    motion.Add((byte)(context.NextCrt() % 200));
                    motion.Add((byte)(context.NextCrt() % 5));
                }
                body = new(joints, motion.MoveToImmutable());
            }
            pass.WriteActorModel(new(4, actor with { Red = 255, Green = 255, Blue = 255, Transparency = transparency, Visible = age != 199 && actor.Visible }));
        }
        int flash = controller.Flash;
        int nextFlash = controller.NextFlash;
        IReadOnlyList<short> flashes = context.FinalDissolveFlashes?.Invoke() ?? throw new InvalidOperationException("FFVII final dissolve requires the screen pulse table.");
        if (nextFlash < flashes.Count && age == flashes[nextFlash])
        {
            nextFlash++;
            flash = 0;
        }
        if (flash >= 0)
        {
            int value = flash == 0 ? 32768 : 65535 - (flash - 1) * (65535 / 6);
            pass.Emit(new Ff7BattlePrimaryMindblowPulseDraw((byte)(value >> 8)));
            flash = flash == 7 ? -1 : flash + 1;
        }
        short angle = controller.Angle;
        if (age is >= 60 and < 200)
        {
            int elapsed = age - 60;
            if ((elapsed * 160 & 255) + 160 >= 256)
            {
                angle = (short)(angle + 1024 + (context.NextCrt() & 2047));
                int scale = 1024 + (context.NextCrt() & 1023);
                short offset = (short)(-100 - context.NextCrt() % 200);
                pass.Allocate(new Ff7BattlePrimaryFinalDissolveParticle(true, controller.Origin, scale, age, angle, offset) { Owner = owner });
            }
            if ((elapsed & 1) != 0)
            {
                Ff7BattleBraverPoint origin = controller.Origin;
                short x = (short)(origin.X + context.NextCrt() % 1600 - 800);
                short y = (short)(origin.Y + context.NextCrt() % 1600 - 800);
                short z = (short)(origin.Z + context.NextCrt() % 1600 - 800);
                pass.Allocate(new Ff7BattlePrimaryFinalDissolveParticle(false, new(x, y, z), context.NextCrt() & 2047, age) { Owner = owner });
            }
        }
        if (age is >= 200 and < 710)
        {
            pass.Emit(new Ff7BattlePrimaryFinalDissolveFragmentsDraw(body ?? throw new InvalidDataException("FFVII final dissolve lost the detached body."), age - 200));
            if (age == 650)
            {
                pass.SecondaryCallbacks.Add(new Ff7BattleFinalDissolveWhite());
            }
            if (age == 709)
            {
                body = null;
            }
        }
        if (age == 710)
        {
            pass.ClearCameraActiveAction = true;
            pass.ReleaseSound(730, 15);
            pass.ReleaseSound(731, 15);
        }
        return controller with { Age = age + 1, Flash = flash, NextFlash = nextFlash, Angle = angle, Body = body };
    }

    private static Ff7BattlePrimaryFinalDissolveParticle? AdvanceFinalDissolveParticle(Ff7BattlePrimaryFinalDissolveParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        if (age == (particle.Line ? 45 : 4))
        {
            return null;
        }
        int scale = particle.Scale;
        Ff7BattleBraverPoint position = particle.Position;
        byte weight = 255;
        if (particle.Line)
        {
            // The body advances the shared origin before the surviving rays read it.
            int drift = Math.Max(0, particle.Birth + age - 199) * 30;
            position = position with { Z = (short)(position.Z - drift) };
            int phase = age < 20 ? age * 4096 / 20 : 4096 - Math.Max(0, age - 25) * 4096 / 20;
            weight = (byte)Math.Min(255, phase >> 4);
        }
        else
        {
            int phase = Ff7BattleSearchScopeEffect.Sine((age <= 2 ? age : 4 - age) * 512);
            scale = scale * phase >> 12;
        }
        pass.Emit(new Ff7BattlePrimaryFinalDissolveModelDraw(particle.Line, position, scale, particle.Angle, particle.Offset, weight));
        return particle with { Age = age + 1 };
    }
}
