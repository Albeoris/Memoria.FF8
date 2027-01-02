using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleTifaCompanion(int Slot, BattleRotationWords? SavedRotation, bool SavedShadow);
public sealed record Ff7BattlePrimaryTifaThrow(int Source, int Target, byte Technique, ImmutableArray<Ff7BattleTifaCompanion> Group, Ff7BattleBraverPoint Root, BattleRotationWords Rotation, Ff7BattleBraverPoint? Anchor = null, Ff7BattleHomingVector Joint = default, Ff7BattleHomingVector Axis = default, int Step = 0, short Minimum = 0, short Maximum = 0, short SourceHeight = 0, Ff7BattleBraverPoint? Current = null) : Ff7BattlePrimaryCallback;

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryTifaController? AdvanceTifaMeteodrive(Ff7BattlePrimaryTifaController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int target = controller.Target;
        if (age == 0)
        {
            controller = StartTifaThrow(controller, pass);
        }
        else if (age == 34)
        {
            LaunchFootDust(pass, controller.Source);
            LaunchTifaDust(pass, controller.Source, 23);
        }
        else if (age is 36 or 42 or 43)
        {
            Ff7BattleBraverPoint anchor = TifaThrowAt(pass, controller.ThrowSlot).Anchor!;
            if (age == 36)
            {
                pass.PositionedSounds.Add(new(231, -1, 64, Point: anchor));
            }
            else
            {
                int radius = pass.Context!.UnscaledRadius(target) + 320;
                if (age == 42)
                {
                    int step = (radius << 12) / 900 / 4;
                    pass.Allocate(new Ff7BattlePrimaryTifaModel(7, anchor with { Y = 0 }, step, step) { Owner = controller.Owner });
                    pass.PositionedSounds.Add(new(20, -1, 64, Point: anchor));
                }
                Func<int> random = pass.Context!.NextCrt;
                for (int i = 0; i < 6; i++)
                {
                    short x = (short)(anchor.X + random() % (radius * 2) - radius);
                    short y = (short)(-random() % radius);
                    short z = (short)(anchor.Z + random() % (radius * 2) - radius);
                    int scale = Math.Max(320, radius / 2) * 16 * (2048 + random() % 2560) >> 12;
                    pass.Allocate(new Ff7BattlePrimaryTifaSprite(1, new(x, y, z), scale, 0) { Owner = controller.Owner });
                }
                if (age == 43)
                {
                    pass.Contact(target);
                }
            }
        }
        return age == 47 ? null : controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryTifaThrow TifaThrowAt(PrimaryPass pass, int slot)
    {
        return pass.Slots[slot] as Ff7BattlePrimaryTifaThrow ?? throw new InvalidDataException("A Tifa throw lost its actor motion.");
    }

    private static void LaunchTifaDust(PrimaryPass pass, int source, int bone)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        Ff7BattleBraverPoint first = Ff7BattleBraverPoint.At(context.BonePosition!(source, bone));
        Func<int> random = context.NextCrt;
        Ff7BattleBraverPoint second = new((short)(first.X + random() % 100 - 50), (short)(first.Y + random() % 30), (short)(first.Z + random() % 100 - 50));
        pass.SecondaryCallbacks.Add(new Ff7BattleGunDustCallback(first, 4096, 4096));
        pass.SecondaryCallbacks.Add(new Ff7BattleGunDustCallback(second, 4096, 4096));
    }

    private static Ff7BattlePrimaryTifaController StartTifaThrow(Ff7BattlePrimaryTifaController controller, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        int target = controller.Target;
        var placement = context.ActorRoot ?? throw new InvalidOperationException("FFVII Tifa throws require actor placement.");
        if (context.BonePosition is null)
        {
            throw new InvalidOperationException("FFVII Tifa throws require cached joints.");
        }
        var root = Ff7BattleBraverPoint.At(placement(target));
        var model = pass.ReadActorModel(target);
        var rotation = model.WorldRotation ?? context.ActorRotation(target);
        var group = ImmutableArray.CreateBuilder<Ff7BattleTifaCompanion>();
        group.Add(new(target, model.WorldRotation, model.ShadowSuppressed));
        int mask = context.ModelMask ?? throw new InvalidOperationException("FFVII Tifa throws require the active models.");
        for (int i = 0; i < 10; i++)
        {
            if (i == target || (mask & 1 << i) == 0)
            {
                continue;
            }
            Vector3 current = placement(i);
            if ((short)current.X == root.X && (short)current.Z == root.Z)
            {
                var other = pass.ReadActorModel(i);
                group.Add(new(i, other.WorldRotation, other.ShadowSuppressed));
            }
        }
        if (controller.Technique == 3)
        {
            short yaw = context.ActorHomeYaw?.Invoke(target) ?? throw new InvalidOperationException("FFVII Meteodrive requires the target home orientation.");
            rotation = rotation with { Y = yaw };
        }
        var motion = new Ff7BattlePrimaryTifaThrow(controller.Source, target, controller.Technique, group.DrainToImmutable(), root, rotation) { Owner = controller.Owner };
        return controller with { ThrowSlot = pass.Allocate(motion) };
    }

    private static void WriteTifaGroup(PrimaryPass pass, Ff7BattlePrimaryTifaThrow motion, Ff7BattleBraverPoint root, bool restore = false)
    {
        foreach (var member in motion.Group)
        {
            var model = pass.ReadActorModel(member.Slot);
            var modified = model with
            {
                WorldRotation = restore ? member.SavedRotation : motion.Rotation,
                ShadowSuppressed = !restore || member.SavedShadow
            };
            pass.WriteActorModel(new(member.Slot, modified, WorldX: root.X, WorldY: root.Y, WorldZ: root.Z));
        }
    }

    private static Ff7BattlePrimaryTifaThrow? AdvanceTifaThrow(Ff7BattlePrimaryTifaThrow motion, PrimaryPass pass)
    {
        if (motion.Technique == 6)
        {
            return AdvanceTifaFinalThrow(motion, pass);
        }
        if (motion.Technique == 5)
        {
            return AdvanceTifaMeteorThrow(motion, pass);
        }
        int age = motion.Age;
        Ff7BattlePrimaryContext context = pass.Context!;
        if (age == 0 || age == 47)
        {
            WriteTifaGroup(pass, motion, motion.Root, restore: age == 47);
            return age == 47 ? null : motion with { Age = 1 };
        }
        int source = motion.Source;
        var hand = Ff7BattleBraverPoint.At(context.ActorPoint(source, 32, new(0, 0, -100)));
        var grip = Ff7BattleBraverPoint.At(context.BonePosition!(source, 28));
        Ff7BattleBraverPoint anchor = new((short)(hand.X + (grip.X - hand.X) / 4), (short)(hand.Y + (grip.Y - hand.Y) / 4), (short)(hand.Z + (grip.Z - hand.Z) / 4));
        if (age == 1)
        {
            var target = Ff7BattleBraverPoint.At(context.JointPoint!(motion.Target, 10));
            pass.TifaLandingHeight = (short)target.Y;
            Ff7BattleHomingVector offset = new(target.X - motion.Root.X, target.Y - motion.Root.Y, target.Z - motion.Root.Z);
            int z = offset.Z == 0 ? -1 : offset.Z;
            var direction = Ff7BattleHomingVector.Direction(0, offset.Y, z, out _);
            int angle = direction.AngleTo(new(0, 4096, 0), out var axis);
            var caster = Ff7BattleBraverPoint.At(context.ActorRoot!(source));
            if (caster.Y * offset.Y + (caster.Z - motion.Root.Z) * z <= 0)
            {
                angle = 4096 - angle;
                axis = new(-axis.X, -axis.Y, -axis.Z);
            }
            motion = motion with { Step = angle / 14, Axis = axis, Joint = offset };
        }
        if (age < 15)
        {
            motion = motion with { Rotation = motion.Rotation with { X = (short)(motion.Rotation.X + motion.Step) } };
        }
        var pivot = motion.Joint.Turn(motion.Axis, motion.Rotation.X);
        var position = new Ff7BattleBraverPoint((short)(anchor.X - pivot.X), (short)(anchor.Y - pivot.Y), (short)(anchor.Z - pivot.Z));
        WriteTifaGroup(pass, motion, position);
        return motion with { Age = age + 1, Anchor = anchor };
    }
}
