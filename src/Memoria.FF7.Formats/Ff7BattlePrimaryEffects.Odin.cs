using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleOdinBlade(Ff7BattleBraverPoint Origin, Ff7BattleSearchScopeBasis Basis);
public sealed record Ff7BattlePrimaryOdinController(Ff7BattleSummonSpace Space, ushort Targets, ushort Hits, Ff7BattleOdinBlade? LastBlade = null, int Target = -1, bool Suppressed = false, Ff7BattleBraverPoint? Eye = null, Ff7BattleBraverPoint? Focus = null) : Ff7BattlePrimaryCallback
{
    [JsonIgnore]
    public ushort PausedMask => Age is >= 224 and <= 229 or >= 239 and <= 244 or >= 254 and <= 259 ? Targets : (ushort)0;
}
public sealed record Ff7BattlePrimaryOdinParticle(int Resource, Ff7BattleBraverPoint Position, int Scale, int Step = 0, Ff7BattleOdinBlade? Blade = null, Ff7BattleOdinBlade? Previous = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryOdinDraw(int Resource, int Frame, Ff7BattleBraverPoint Position, int Scale = 4096, int Weight = 128, int Target = -1, int Yaw = 0, Ff7BattleOdinBlade? Blade = null, Ff7BattleOdinBlade? Previous = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleOdin(Ff7BattlePrimaryState state, int targetZ, int yaw, ushort targets, ushort hits, int owner = 0)
    {
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryOdinController(new(targetZ, yaw), targets, hits) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteOdin(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryOdinParticle particle)
        {
            if (particle.Resource == 4)
            {
                pass.Emit(new Ff7BattlePrimaryOdinDraw(4, age, particle.Position, particle.Scale));
                return age == 7 ? null : particle with { Age = age + 1 };
            }
            int time = age + particle.Step;
            if (time >= 15)
            {
                return null;
            }
            if (age < 9)
            {
                pass.Emit(new Ff7BattlePrimaryOdinDraw(6, age, particle.Position, Weight: age * 4096 / 9, Blade: particle.Blade));
            }
            if (particle.Previous is not null)
            {
                pass.Emit(new Ff7BattlePrimaryOdinDraw(7, age, particle.Position, Weight: particle.Step, Blade: particle.Blade, Previous: particle.Previous));
            }
            return particle with { Age = age + 1 };
        }

        Ff7BattlePrimaryOdinController controller = (Ff7BattlePrimaryOdinController)callback;
        Ff7BattlePrimaryContext context = pass.Context!;
        int delay = BitOperations.PopCount(controller.Targets) * 15;
        if (age == 275 + delay)
        {
            return null;
        }
        switch (age)
        {
            case 0:
                pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
                pass.FadeTo(4096, 10);
                break;
            case 9:
                pass.HideScene = true;
                break;
            case 170:
                pass.HideScene = false;
                pass.FadeTo(0, 35);
                break;
            case 223 or 238 or 253:
                pass.StageRed = pass.StageGreen = pass.StageBlue = 128;
                pass.StageTransparency = 4096;
                break;
            case 229 or 244 or 259:
                pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
                pass.StageTransparency = 2048;
                break;
        }
        if (age == 259 + delay)
        {
            pass.StageTransparency = 0;
        }

        Ff7BattleSummonSpace space = controller.Space;
        if (age is >= 10 and < 170)
        {
            Ff7BattleBraverPoint sky = space.World(age < 145 ? new Ff7BattleBraverPoint(0, 0, -5000) : new Ff7BattleBraverPoint(0, -4900, -7700));
            int weight = Math.Min(128, (age - 10) * 4096 / 10 >> 5);
            pass.Emit(new Ff7BattlePrimaryOdinDraw(1, age - 10, sky, 8192, weight));
            pass.Emit(new Ff7BattlePrimaryOdinDraw(2, 0, sky, 8192));
        }
        if (age is >= 85 and < 145)
        {
            pass.Emit(new Ff7BattlePrimaryOdinDraw(0, age - 85, space.World(new Ff7BattleBraverPoint(0, 0, -2000)), 512, Yaw: space.Yaw));
            int fog = Math.Clamp(age - 120, 0, 10) * 4096 / 10 >> 6;
            pass.Emit(new Ff7BattlePrimaryOdinDraw(3, age - 85, space.World(new Ff7BattleBraverPoint(0, -70, -904)), Weight: fog));
        }
        if (age is >= 169 and < 184)
        {
            ReadOnlySpan<int> feet = [22, 26, 30, 34, 42, 47];
            for (int i = 0; i < 3; i++)
            {
                int bone = feet[context.NextCrt() % 6];
                Vector3 point = context.SummonPoint!(bone, Vector3.Zero);
                short Offset(float value) => (short)((int)value + context.NextCrt() % 400 - 200);
                Ff7BattleBraverPoint smoke = new(Offset(point.X), Offset(point.Y), Offset(point.Z));
                pass.Allocate(new Ff7BattlePrimaryOdinParticle(4, smoke, 4096 + (context.NextCrt() & 4095)) { Owner = controller.Owner });
            }
        }
        if (age is >= 85 and <= 259 || age > 259 + delay && age <= 273 + delay)
        {
            Ff7BattleOdinBlade blade = OdinBlade(context);
            int phase = Math.Clamp(age - 144, 0, 115) + Math.Max(0, age - 260 - delay);
            int fade = 1024 + (Ff7BattleSearchScopeEffect.Sine(phase % 5 * 4096 / 5) * 1024 >> 12);
            pass.Emit(new Ff7BattlePrimaryOdinDraw(5, age, blade.Origin, Weight: fade, Blade: blade));
            if (age is >= 214 and < 253 && (age - 214) % 15 < 9)
            {
                int step = (age - 214) % 15;
                pass.Allocate(new Ff7BattlePrimaryOdinParticle(6, blade.Origin, 4096, step, blade, step == 0 ? null : controller.LastBlade) { Owner = controller.Owner });
                controller = controller with { LastBlade = step == 8 ? null : blade };
            }
        }
        if (age >= 259 && age < 259 + delay)
        {
            controller = AdvanceOdinTarget(controller, pass, context, age - 259);
        }
        return controller with { Age = age + 1 };
    }

    private static Ff7BattleOdinBlade OdinBlade(Ff7BattlePrimaryContext context)
    {
        Func<int, Vector3, Vector3> joint = context.SummonPoint ?? throw new InvalidOperationException("FFVII Odin requires the animated sword joint.");
        Vector3 point = joint(18, Vector3.Zero);
        Ff7BattleBraverPoint Axis(Vector3 direction) => Ff7BattleBraverPoint.At(joint(18, direction * 4096) - point);
        return new(Ff7BattleBraverPoint.At(point), new(Axis(Vector3.UnitX), Axis(Vector3.UnitY), Axis(Vector3.UnitZ)));
    }

    private static Ff7BattlePrimaryOdinController AdvanceOdinTarget(Ff7BattlePrimaryOdinController controller, PrimaryPass pass, Ff7BattlePrimaryContext context, int elapsed)
    {
        int age = elapsed % 15;
        if (age == 0)
        {
            int target = BitOperations.TrailingZeroCount((uint)controller.Targets & (uint.MaxValue << (controller.Target + 1)));
            Ff7BattleBraverPoint focus = Ff7BattleBraverPoint.At(context.JointPoint!(target, 0));
            BattleRotationWords rotation = new((short)((context.NextCrt() & 1023) - 512), 1024, (short)-(context.NextCrt() & 2047));
            int radius = context.BaseCollisionRadius?.Invoke(target) ?? context.CollisionRadius(target);
            Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new((short)(radius * 20), 0, 0), Ff7BattleEffectMatrix.RotateYxz(rotation));
            controller = controller with { Target = target, Focus = focus, Eye = Ff7BattleEffectMatrix.Add(focus, offset) };
        }
        int slot = controller.Target;
        if ((controller.Hits & (1 << slot)) != 0)
        {
            if (age == 0)
            {
                Ff7BattleActorModelModifiers actor = pass.ReadActorModel(slot);
                controller = controller with { Suppressed = actor.ShadowSuppressed };
                pass.WriteActorModel(new(slot, actor with { ShadowSuppressed = true }));
                pass.PositionedSounds.Add(new(419, -1, 64));
            }
            if (age == 3)
            {
                Ff7BattleActorModelModifiers actor = pass.ReadActorModel(slot);
                pass.WriteActorModel(new(slot, actor with { ShadowSuppressed = controller.Suppressed, Visible = false, ScaleOverride = false }));
                pass.Allocate(new Ff7BattlePrimaryGoblinPunchFlash(3) { Owner = controller.Owner });
            }
            if (age is >= 3 and <= 11)
            {
                pass.Emit(new Ff7BattlePrimaryOdinDraw(8, age - 3, controller.Focus!, Target: slot));
            }
        }
        return controller;
    }
}
