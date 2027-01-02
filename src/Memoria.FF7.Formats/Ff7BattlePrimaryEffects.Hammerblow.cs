using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleHammerblowOrigin(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis);
public sealed record Ff7BattlePrimaryHammerblowGroup(int Source, ushort Targets, ushort DeathMask) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHammerblowController(int Source, int Target, bool Lethal) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHammerblowLayer(int Resource, Ff7BattleBraverPoint? Local = null, BattleRotationWords Rotation = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHammerblowActor(int Target, Ff7BattleBraverPoint Root, Ff7BattleBraverPoint Position, Ff7BattleParticlePoint Velocity, Ff7BattleBraverPoint Pivot, BattleRotationWords Rotation, BattleRotationWords? SavedRotation, bool SavedShadow, short Scale, ushort ShadowX, ushort ShadowZ) : Ff7BattlePrimaryCallback;

public static partial class Ff7BattlePrimaryEffects
{
    private sealed partial class PrimaryPass
    {
        public Ff7BattleHammerblowOrigin? HammerblowView;
    }

    public static Ff7BattlePrimaryState ScheduleHammerblow(Ff7BattlePrimaryState state, int source, ushort targets, ushort deathMask)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryHammerblowGroup(source, targets, deathMask));
    }

    private static Ff7BattlePrimaryCallback? ExecuteHammerblow(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryHammerblowGroup group:
                int target = BitOperations.TrailingZeroCount(group.Targets);
                pass.Allocate(new Ff7BattlePrimaryHammerblowController(group.Source, target, (group.DeathMask & (1 << target)) != 0) { Owner = group.Owner });
                ushort remaining = (ushort)(group.Targets & ~(1 << target));
                return remaining == 0 ? null : group with { Targets = remaining };
            case Ff7BattlePrimaryHammerblowController controller:
                // The camera is multiplied by the retained caster frame before the hit updates it.
                pass.HammerblowView = pass.HammerblowOrigin;
                if (age == 15)
                {
                    BeginHammerblow(controller, pass);
                }
                return age == 60 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryHammerblowLayer layer:
                return AdvanceHammerblowLayer(layer, pass);
            case Ff7BattlePrimaryHammerblowActor actor:
                return AdvanceHammerblowActor(actor, pass);
            default:
                throw new InvalidDataException("FFVII Hammerblow has an unknown callback.");
        }
    }

    private static void BeginHammerblow(Ff7BattlePrimaryHammerblowController controller, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Hammerblow requires the actor joints.");
        Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(joint(controller.Source, 0));
        BattleRotationWords facing = context.ActorRotation(controller.Source);
        pass.HammerblowOrigin = new(source with { Y = 0 }, Ff7BattleEffectMatrix.RotateYxz(facing));
        pass.Allocate(new Ff7BattlePrimaryHammerblowLayer(0, new(0, -500, -500)) { Owner = controller.Owner });
        pass.PositionedSounds.Add(new(355, -1, 64, Point: source));
        pass.Allocate(new Ff7BattlePrimaryHammerblowLayer(3) { Owner = controller.Owner });
        pass.Allocate(new Ff7BattlePrimaryHammerblowLayer(4) { Owner = controller.Owner });
        int slot = controller.Target;
        if (!controller.Lethal)
        {
            pass.Contact(slot);
            return;
        }

        Ff7BattleActorModelModifiers model = pass.ReadActorModel(slot);
        BattleRotationWords rotation = model.WorldRotation ?? context.ActorRotation(slot);
        Ff7BattleBraverPoint root = Ff7BattleBraverPoint.At(context.ActorRoot!(slot));
        Ff7BattleBraverPoint anchor = Ff7BattleBraverPoint.At(joint(slot, 0));
        Ff7BattleBraverPoint pivot = new((short)((anchor.X - root.X) * SilkSine(rotation.Y) >> 12), (short)(anchor.Y - root.Y), (short)((anchor.Z - root.Z) * SilkCosine(rotation.Y) >> 12));
        Ff7BattleParticlePoint velocity = new((short)(-500 * SilkSine(facing.Y) >> 12), -500, (short)(-500 * SilkCosine(facing.Y) >> 12));
        var shadow = context.ShadowScale!(slot);
        pass.Allocate(new Ff7BattlePrimaryHammerblowActor(slot, root, root, velocity, pivot, rotation, model.WorldRotation, model.ShadowSuppressed, (short)context.ActorScale!(slot), shadow.X, shadow.Z) { Owner = controller.Owner });
    }

    private static Ff7BattlePrimaryCallback? AdvanceHammerblowLayer(Ff7BattlePrimaryHammerblowLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        if (layer.Resource == 3)
        {
            Func<int> random = pass.Context!.NextCrt;
            for (int i = 0; i < 2; i++)
            {
                short roll = (short)(random() & 4095);
                Ff7BattleBraverPoint local = new((short)(SilkSine(roll) * 100 >> 12), (short)((SilkCosine(roll) * 100 >> 12) - 500), -500);
                BattleRotationWords angles = new((short)(random() % 128 - 576), 0, roll);
                pass.Allocate(new Ff7BattlePrimaryHammerblowLayer(2, local, angles) { Owner = layer.Owner });
            }
            return age == 4 ? null : layer with { Age = age + 1 };
        }
        if (layer.Resource == 4)
        {
            if (age % 3 == 0)
            {
                pass.Allocate(new Ff7BattlePrimaryHammerblowLayer(1, new(0, -500, (short)(-500 - age * 100))) { Owner = layer.Owner });
            }
            return age == 6 ? null : layer with { Age = age + 1 };
        }

        int duration = layer.Resource == 0 ? 15 : 10;
        if (age == duration)
        {
            return null;
        }
        int phase = age * 4096 / duration;
        if (pass.HammerblowView is { } origin)
        {
            Ff7BattleBraverPoint point = Ff7BattleEffectMatrix.Add(origin.Position, Ff7BattleEffectMatrix.Transform(layer.Local!, origin.Basis));
            if (layer.Resource == 2)
            {
                Ff7BattleSearchScopeBasis pitch = Ff7BattleEffectMatrix.RotateXyz(new(layer.Rotation.X, 0, 0));
                Ff7BattleSearchScopeBasis spin = Ff7BattleEffectMatrix.RotateXyz(new(0, 0, layer.Rotation.Z));
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.Compose(pitch, spin), origin.Basis);
                pass.Emit(new Ff7BattlePrimaryBarretDraw(0x8A, 2, point, 8192, Frame: age, Basis: basis));
            }
            else
            {
                int scale = layer.Resource == 0 ? phase >> 3 : SilkSine(SilkSine(phase / 4) / 4) >> 3;
                BattleRotationWords rotation = new(0, 0, layer.Resource == 0 ? (short)(age * 32) : (short)0);
                Ff7BattleSearchScopeBasis local = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(rotation), scale, scale, scale);
                pass.Emit(new Ff7BattlePrimaryBarretDraw(0x8A, layer.Resource, point, scale, GrenadeBombWeight(phase), Basis: Ff7BattleEffectMatrix.Compose(local, origin.Basis)));
            }
        }
        return layer.Resource == 2 && age == 9 ? null : layer with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceHammerblowActor(Ff7BattlePrimaryHammerblowActor actor, PrimaryPass pass)
    {
        int slot = actor.Target;
        int time = actor.Age + 1;
        Ff7BattleActorModelModifiers model = pass.ReadActorModel(slot);
        if (time == 20)
        {
            Ff7BattleActorModelModifiers hidden = model with { WorldRotation = actor.SavedRotation, ShadowSuppressed = actor.SavedShadow, Visible = false };
            pass.WriteActorModel(new(slot, hidden, WorldX: actor.Root.X, WorldY: actor.Root.Y, WorldZ: actor.Root.Z, ActorScale: actor.Scale, Ready: true));
            return null;
        }
        Ff7BattleParticlePoint velocity = actor.Velocity;
        Ff7BattleBraverPoint root = actor.Position;
        Ff7BattleBraverPoint point = new((short)(root.X + velocity.X), (short)(root.Y + velocity.Y), (short)(root.Z + velocity.Z));
        BattleRotationWords rotation = actor.Rotation with { Z = (short)(actor.Rotation.Z + time * 512) };
        Ff7BattleBraverPoint turned = Ff7BattleEffectMatrix.Transform(actor.Pivot, Ff7BattleEffectMatrix.RotateYxz(rotation));
        short scale = (short)(actor.Scale - actor.Scale * time / 20);
        short x = (short)(point.X - turned.X + actor.Pivot.X);
        short y = (short)(point.Y - turned.Y + actor.Pivot.Y);
        short z = (short)(point.Z - turned.Z + actor.Pivot.Z);
        pass.WriteActorModel(new(slot, model with { WorldRotation = rotation, ShadowSuppressed = true }, WorldX: x, WorldY: y, WorldZ: z, ActorScale: scale));
        BattleShadowParameters shadow = new((ushort)(actor.ShadowX * scale >> 12), (ushort)(actor.ShadowZ * scale >> 12), 0);
        pass.Emit(new Ff7BattlePrimaryWhirlsandShadowDraw(point with { Y = 0 }, 0, shadow, 0, 0));
        return actor with { Age = time, Position = point, Velocity = velocity with { Y = (short)(velocity.Y + 30) } };
    }
}
