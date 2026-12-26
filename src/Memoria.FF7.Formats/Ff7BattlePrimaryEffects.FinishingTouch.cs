using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleVortexRing(Ff7BattleParticlePoint Center, int Radius, BattleRotationWords Rotation);
public sealed record Ff7BattleVortexField(ImmutableArray<Ff7BattleVortexRing> Rings, BattleRotationWords Phase, BattleRotationWords Rotation);
public readonly record struct Ff7BattleVortexRock(Ff7BattleParticlePoint Position, short Speed, short Pitch, short Roll, short Scale, int Age);
public readonly record struct Ff7BattleVortexDust(short X, short Z, short StepX, short StepZ, short Scale, byte Frame);
public readonly record struct Ff7BattleVortexTarget(int Slot, short Height, BattleRotationWords? Rotation, bool ShadowSuppressed);
public sealed record Ff7BattlePrimaryFinishingTouchController(int Source, ushort Targets, ushort Survivors, Ff7BattleBraverPoint Center, Ff7BattleBraverPoint Origin) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFinishingTouchWind(Ff7BattleParticlePoint Center, short StepX, short StepZ, int Groups = 0, ImmutableArray<Ff7BattleVortexRock>? Rocks = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFinishingTouchLift(ImmutableArray<Ff7BattleVortexTarget> Targets, Ff7BattleParticlePoint Root, BattleRotationWords Facing, int Delay, short Velocity, short Spin, ushort Survivors, short Height, short Turn = 0, short Drop = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFinishingTouchDust(Ff7BattleParticlePoint? Landing = null, int Radius = 0, ImmutableArray<Ff7BattleVortexDust>? Particles = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFinishingTouchModelDraw(int Resource, Ff7BattleBraverPoint Position, int Scale, short Roll) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryFinishingTouchWindDraw(Ff7BattleParticlePoint Center, ImmutableArray<Ff7BattleVortexRing> Rings, int Age, int Light) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryFinishingTouchRocksDraw(ImmutableArray<Ff7BattleVortexRock> Rocks) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryFinishingTouchDustDraw(ImmutableArray<Ff7BattleVortexDust> Particles) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private sealed partial class PrimaryPass
    {
        public Ff7BattleParticlePoint VortexCenter;
        public int VortexRadius;
        public int VortexGroups;
    }

    public static Ff7BattlePrimaryState ScheduleFinishingTouch(Ff7BattlePrimaryState state, int source, ushort targets, ushort survivors, Vector3 center, Ff7BattlePrimaryContext context)
    {
        ValidateTargets(targets);
        if ((survivors & ~targets) != 0)
        {
            throw new InvalidDataException("Finishing Touch can drop only targets caught in the vortex.");
        }
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(context.JointPoint!(source, 0));
        return Schedule(state, new Ff7BattlePrimaryFinishingTouchController(source, targets, survivors, Ff7BattleBraverPoint.At(center), origin));
    }

    private static Ff7BattlePrimaryCallback? ExecuteFinishingTouch(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        return callback switch
        {
            Ff7BattlePrimaryFinishingTouchController controller => AdvanceFinishingTouch(controller, pass),
            Ff7BattlePrimaryFinishingTouchWind wind => AdvanceFinishingWind(wind, pass),
            Ff7BattlePrimaryFinishingTouchLift lift => AdvanceFinishingLift(lift, pass),
            Ff7BattlePrimaryFinishingTouchDust dust => AdvanceFinishingDust(dust, pass),
            _ => throw new InvalidDataException("Unknown Finishing Touch callback.")
        };
    }

    private static Ff7BattlePrimaryCallback? AdvanceFinishingTouch(Ff7BattlePrimaryFinishingTouchController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int source = controller.Source;
        Ff7BattlePrimaryContext context = pass.Context!;
        if (age == 25)
        {
            pass.PositionedSounds.Add(new(304, source, 64));
        }
        if (age is >= 25 and <= 37)
        {
            int frame = age - 25;
            BattleRotationWords facing = context.ActorRotation(source);
            Ff7BattleBraverPoint joint = Ff7BattleBraverPoint.At(context.JointPoint!(source, 0));
            Ff7BattleBraverPoint point = new((short)(joint.X - (SilkSine(facing.Y) * 555 >> 12)), joint.Y, (short)(joint.Z - (SilkCosine(facing.Y) * 555 >> 12)));
            int scale = Math.Min(6, frame + 1) * (4915 / 5) - Math.Max(0, frame - 6) * (4915 / 6);
            pass.Emit(new Ff7BattlePrimaryFinishingTouchModelDraw(3, point, scale, (short)(frame * 300)));
            if (frame is >= 6 and <= 9)
            {
                ReadOnlySpan<int> glint = [3584, 8704, 4096, 1280];
                pass.Emit(new Ff7BattlePrimaryFinishingTouchModelDraw(2, joint, glint[frame - 6] * 7372 >> 12, 0));
            }
        }
        if (age == 38)
        {
            Ff7BattleBraverPoint from = controller.Origin;
            short x = (short)((controller.Center.X - from.X) / 10 * 2);
            short z = (short)((controller.Center.Z - from.Z) / 10 * 2);
            pass.Allocate(new Ff7BattlePrimaryFinishingTouchWind(new(from.X, from.Y, from.Z), x, z) { Owner = controller.Owner });
            pass.Allocate(new Ff7BattlePrimaryFinishingTouchDust { Owner = controller.Owner });
        }
        if (age == 54)
        {
            pass.PositionedSounds.Add(new(386, source, 64));
        }
        if (age == 61)
        {
            pass.VortexGroups = LaunchFinishingTargets(controller, pass);
        }
        if (age == 96)
        {
            // Damage has already been resolved. Keep the falling targets' follow-up rows pending.
            pass.ImpactTargets |= controller.Targets;
            for (int mask = controller.Targets; mask != 0; mask &= mask - 1)
            {
                pass.TargetReactions.Add(new(BitOperations.TrailingZeroCount(mask), true) { AttackId = 0x85 });
            }
        }
        bool empty = controller.Survivors == 0;
        if (age == (empty ? 102 : 111))
        {
            pass.PositionedSounds.Add(new(0, -1, 64, Point: controller.Center));
        }
        if (age == 116)
        {
            pass.ContactMask(controller.Survivors);
        }
        if (age == (empty ? 102 : 126))
        {
            pass.ReleaseSound(386, 15);
            return null;
        }
        return controller with { Age = age + 1 };
    }

    private static int LaunchFinishingTargets(Ff7BattlePrimaryFinishingTouchController controller, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        int groups = 0;
        int remaining = controller.Targets;
        while (remaining != 0)
        {
            int leader = BitOperations.TrailingZeroCount(remaining);
            Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(context.ActorRoot!(leader));
            ImmutableArray<Ff7BattleVortexTarget>.Builder targets = ImmutableArray.CreateBuilder<Ff7BattleVortexTarget>();
            ushort survivors = 0;
            for (int mask = remaining; mask != 0; mask &= mask - 1)
            {
                int slot = BitOperations.TrailingZeroCount(mask);
                Vector3 root = context.ActorRoot(slot);
                if ((short)root.X != origin.X || (short)root.Z != origin.Z)
                {
                    continue;
                }
                Ff7BattleActorModelModifiers model = pass.ReadActorModel(slot);
                targets.Add(new(slot, (short)root.Y, model.WorldRotation, model.ShadowSuppressed));
                survivors |= (ushort)(controller.Survivors & (1 << slot));
                remaining &= ~(1 << slot);
            }
            short velocity = (short)(-40 - context.NextCrt() % 30);
            short spin = (short)((28 + context.NextCrt() % 34) * ((velocity & 1) == 0 ? 1 : -1));
            int delay = 1 + context.NextCrt() % 7;
            BattleRotationWords rotation = targets[0].Rotation ?? context.ActorRotation(leader);
            pass.Allocate(new Ff7BattlePrimaryFinishingTouchLift(targets.ToImmutable(), new(origin.X, origin.Y, origin.Z), rotation, delay, velocity, spin, survivors, origin.Y) { Owner = controller.Owner });
            groups++;
        }
        return groups;
    }

    private static Ff7BattlePrimaryCallback? AdvanceFinishingLift(Ff7BattlePrimaryFinishingTouchLift lift, PrimaryPass pass)
    {
        int tick = lift.Age + 61;
        if (tick is >= 96 and <= 101)
        {
            return lift with { Age = lift.Age + 1 };
        }
        if (tick >= 102 && lift.Survivors == 0)
        {
            return null;
        }
        int frame = lift.Age - lift.Delay - (tick >= 102 ? 6 : 0);
        short velocity = lift.Velocity;
        short height = lift.Height;
        short turn = lift.Turn;
        short spin = lift.Spin;
        short drop = lift.Drop;
        BattleRotationWords facing = lift.Facing;
        if (frame is >= 0 and < 35 && height > -10000)
        {
            height += velocity;
            velocity += (short)(velocity / 6);
            facing = facing with { Y = (short)(facing.Y + turn) };
            turn += spin;
            spin += (short)(spin >> 4);
        }
        if (frame is >= 35 and < 45)
        {
            if (frame == 35)
            {
                velocity = height;
                drop = (short)(height / 10);
            }
            velocity -= drop;
            height = (short)(velocity + pass.Context!.JointPoint!(lift.Targets[0].Slot, 10).Y);
            facing = facing with { Y = (short)(facing.Y + turn), Z = 2048 };
            turn += spin;
            spin -= (short)(spin >> 3);
        }
        bool landing = frame == 45;
        if (frame >= -1)
        {
            foreach (Ff7BattleVortexTarget target in lift.Targets)
            {
                if (frame >= 35 && (lift.Survivors & (1 << target.Slot)) == 0)
                {
                    continue;
                }
                Ff7BattleActorModelModifiers model = pass.ReadActorModel(target.Slot);
                model = model with { WorldRotation = landing ? target.Rotation : facing, ShadowSuppressed = !landing || target.ShadowSuppressed };
                pass.WriteActorModel(new(target.Slot, model, WorldY: landing ? target.Height : height));
            }
        }
        if (landing)
        {
            int slot = lift.Targets[0].Slot;
            pass.PositionedSounds.Add(new(166, slot, 64));
            pass.Allocate(new Ff7BattlePrimaryFinishingTouchDust(lift.Root, pass.Context!.UnscaledRadius(slot) / 3 * 2) { Owner = lift.Owner });
            return null;
        }
        return lift with { Age = lift.Age + 1, Height = height, Velocity = velocity, Facing = facing, Spin = spin, Turn = turn, Drop = drop };
    }
}
