using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleFragmentMotion(Ff7BattleParticlePoint Offset, Ff7BattleParticlePoint Velocity);
public sealed record Ff7BattleBadMouthField(ImmutableArray<Ff7BattleFragmentMotion> Parts, bool Shattered = false);
public sealed record Ff7BattlePrimaryBadMouthController(int Target, int PrimaryTarget, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBadMouthLayer(int Resource, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Step = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBadMouthDraw(int Resource, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, int Age, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<Ff7BattleFragmentMotion> Parts = default) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBadMouth(Ff7BattlePrimaryState state, int source, ushort targets, int primaryTarget, Func<int> random, int owner = 0)
    {
        ValidateTargets(targets);
        if (primaryTarget is < 0 or > 9 || (targets & (1 << primaryTarget)) == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(primaryTarget));
        }
        ImmutableArray<Ff7BattleFragmentMotion>.Builder parts = ImmutableArray.CreateBuilder<Ff7BattleFragmentMotion>(128);
        for (int i = 0; i < 128; i++)
        {
            Ff7BattleBraverPoint lift = new(0, (short)(-200 + 2 * (random() % 50)), 0);
            BattleRotationWords rotation = new((short)(random() % 800 - 400), 0, (short)(random() % 800 - 400));
            Ff7BattleBraverPoint velocity = Ff7BattleEffectMatrix.Transform(lift, Ff7BattleEffectMatrix.RotateXyz(rotation));
            parts.Add(new(default, new(velocity.X, velocity.Y, velocity.Z)));
        }
        PrimaryPass pass = new(state, null) { BadMouth = new(parts.MoveToImmutable()) };
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.BadMouth, targets, 4, Source: source, Variant: (byte)primaryTarget) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeBadMouthTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Bad Mouth requires source and target joints.");
        Ff7BattleBraverPoint start = Ff7BattleBraverPoint.At(joint(group.Source, 8));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryBadMouthController(target, group.Variant, start, end) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteBadMouth(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryBadMouthController controller)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            Ff7BattleBraverPoint start = controller.Origin;
            Ff7BattleBraverPoint end = controller.Destination;
            if (age < 15 && age % 3 == 0)
            {
                Ff7BattleBraverPoint step = new((short)((end.X - start.X) / 20), (short)((end.Y - start.Y) / 20), (short)((end.Z - start.Z) / 20));
                pass.Allocate(new Ff7BattlePrimaryBadMouthLayer(age / 3, start, step) { Owner = controller.Owner });
                pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.BadMouth, ScatterPoint(start, 200, context.NextCrt), 6) { Velocity = new(0, -20, 0) });
            }
            if (age is >= 41 and <= 47)
            {
                Func<int, int, int> selector = context.JointSelector ?? throw new InvalidOperationException("FFVII Bad Mouth requires the primary target's joint selector.");
                for (int i = 0; i < 2; i++)
                {
                    Vector3 center = context.ActorPoint(controller.Target, selector(controller.PrimaryTarget, 0), Vector3.Zero);
                    pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.BadMouth, ScatterPoint(Ff7BattleBraverPoint.At(center), 500, context.NextCrt), 7));
                }
            }
            if (age == 50)
            {
                pass.Allocate(new Ff7BattlePrimaryBadMouthLayer(5, end) { Owner = controller.Owner });
                pass.Contact(controller.Target);
            }
            if (age == 79)
            {
                for (int i = 0; i < pass.Slots.Length; i++)
                {
                    if (i != pass.Cursor && pass.Slots[i] is Ff7BattlePrimaryBadMouthController)
                    {
                        return null;
                    }
                }
                pass.BadMouth = null;
                return null;
            }
            return controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryBadMouthLayer layer = (Ff7BattlePrimaryBadMouthLayer)callback;
        Ff7BattleBadMouthField field = pass.BadMouth!;
        Ff7BattleBraverPoint p = layer.Position;
        if (layer.Resource == 5)
        {
            short scale = (short)(1600 * age);
            Ff7BattleSearchScopeBasis basis = new(new(scale, 0, 0), new(0, scale, 0), new(0, 0, scale));
            pass.Emit(new Ff7BattlePrimaryBadMouthDraw(5, p, basis, age));
            return age == 19 ? null : layer with { Age = age + 1 };
        }
        if (layer.Resource == 8)
        {
            Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateYxz(new((short)(age * 512), 0, 0));
            pass.Emit(new Ff7BattlePrimaryBadMouthDraw(8, p, rotation, age, field.Parts));
            pass.BadMouth = field with { Parts = AdvanceFragmentMotion(field.Parts, bounce: true) };
            return age == 19 ? null : layer with { Age = age + 1 };
        }

        int travel = Math.Min(20, age);
        int angle = age * 256;
        int radius = age == 0 ? 0 : (Ff7BattleSearchScopeEffect.Sine((travel - 1) * 60) * 1000 >> 12) - 30 * Math.Clamp(age - 20, 0, 21);
        int x = Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12;
        int z = WaveCosine(angle) * radius >> 12;
        int size = 1024 + travel * 192;
        Ff7BattleBraverPoint point = new((short)(p.X + x), p.Y, (short)(p.Z + z));
        Ff7BattleSearchScopeBasis tilt = Ff7BattleEffectMatrix.RotateYxz(new((short)(travel * 190), (short)angle, 0));
        pass.Emit(new Ff7BattlePrimaryBadMouthDraw(layer.Resource, point, Ff7BattleEffectMatrix.Scale(tilt, size, size, size), age));
        if (age == 40 && layer.Resource == 4)
        {
            pass.Allocate(new Ff7BattlePrimaryBadMouthLayer(8, p with { Y = (short)(p.Y + 200) }) { Owner = layer.Owner });
            pass.BadMouth = field with { Shattered = true };
            return null;
        }
        if (field.Shattered)
        {
            return null;
        }
        return layer with { Age = age + 1, Position = age < 20 ? Ff7BattleEffectMatrix.Add(p, layer.Step!) : p };
    }

    private static ImmutableArray<Ff7BattleFragmentMotion> AdvanceFragmentMotion(ImmutableArray<Ff7BattleFragmentMotion> parts, bool bounce)
    {
        ImmutableArray<Ff7BattleFragmentMotion>.Builder next = ImmutableArray.CreateBuilder<Ff7BattleFragmentMotion>(parts.Length);
        foreach (Ff7BattleFragmentMotion part in parts)
        {
            Ff7BattleParticlePoint p = part.Offset;
            Ff7BattleParticlePoint v = part.Velocity;
            int y = p.Y + v.Y;
            if (bounce)
            {
                int speed = v.Y + 20;
                v = v with { Y = (short)(y > 0 ? -speed : speed) };
                y = Math.Min(y, 0);
            }
            next.Add(new(new((short)(p.X + v.X), (short)y, (short)(p.Z + v.Z)), v));
        }
        return next.MoveToImmutable();
    }
}
