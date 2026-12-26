using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattlePeacockDrop(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Step, int Frame, int Radius, short Angle, int Age);
public sealed record Ff7BattlePrimaryPeacockField(ImmutableArray<Ff7BattlePeacockDrop> Drops) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPeacockController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination, int Field) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPeacockLayer(int Resource, Ff7BattleParticlePoint Position, short Yaw = 0, int Speed = 0, int Field = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPeacockDraw(int Resource, Ff7BattleParticlePoint Position, int Frame, int Scale, byte Weight = 255) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState SchedulePeacock(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        Ff7BattlePrimaryTargetGroup group = new(Ff7BattlePrimaryFamily.Peacock, targets, 4, Source: source) { Owner = owner };
        int index = pass.Allocate(group);
        int field = pass.Allocate(new Ff7BattlePrimaryPeacockField([]) { Owner = owner });
        pass.Slots[index] = group with { Variant = (byte)field };
        pass.Allocate(new Ff7BattlePrimaryPeacockLayer(-1, default) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializePeacockTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Peacock requires posed joints.");
        Ff7BattleBraverPoint from = Ff7BattleBraverPoint.At(joint(group.Source, 9));
        Ff7BattleBraverPoint to = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryPeacockController(target, from, to, group.Variant) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecutePeacock(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryPeacockField field)
        {
            return AdvancePeacockField(field, pass);
        }
        if (callback is Ff7BattlePrimaryPeacockController controller)
        {
            Ff7BattleBraverPoint to = controller.Destination;
            if (age == 0)
            {
                Ff7BattleBraverPoint from = controller.Origin;
                short yaw = Ff7BattleEffectMatrix.ProjectileYaw(from, to);
                pass.Allocate(new Ff7BattlePrimaryPeacockLayer(-2, new(from.X, from.Y, from.Z), yaw, WaterSpraySpeed(from, to), controller.Field) { Owner = controller.Owner });
            }
            if (age == 48)
            {
                pass.Allocate(new Ff7BattlePrimaryPeacockLayer(0, new(to.X, to.Y, to.Z)) { Owner = controller.Owner });
                pass.PositionedSounds.Add(new(411, controller.Target, 0));
            }
            if (age == 70)
            {
                pass.Contact(controller.Target);
            }
            return age == 79 ? null : controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryPeacockLayer layer = (Ff7BattlePrimaryPeacockLayer)callback;
        Ff7BattleParticlePoint p = layer.Position;
        switch (layer.Resource)
        {
            case -2:
                if ((age & 1) == 0)
                {
                    if (pass.Slots[layer.Field] is not Ff7BattlePrimaryPeacockField active)
                    {
                        throw new InvalidDataException("FFVII Peacock lost its shared spray field.");
                    }
                    int radius = 320 + (Ff7BattleSearchScopeEffect.Sine(age * 64) * 320 >> 12);
                    short angle = (short)(context.NextCrt() & 4095);
                    Ff7BattleParticlePoint step = WaterSprayStep(age, layer.Yaw, layer.Speed);
                    Ff7BattlePeacockDrop drop = new(p, step, age >> 1, radius, angle, 0);
                    pass.Slots[layer.Field] = active with { Drops = active.Drops.Add(drop) };
                }
                return age == 31 ? null : layer with { Age = age + 1 };
            case -1:
                byte tint = (byte)(3 * Math.Min(16, Math.Min(age, 101 - age)));
                pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw(tint, 0, tint));
                return age == 99 ? null : layer with { Age = age + 1 };
            case 0:
                pass.Emit(new Ff7BattlePrimaryPeacockDraw(0, p, 0, 2048 + 300 * age, Ff7BattleStageFade.Alpha((short)(age * 128))));
                if (age < 20)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        int angle = context.NextCrt() & 4095;
                        short x = (short)(p.X + (Ff7BattleSearchScopeEffect.Sine(angle) * 600 >> 12));
                        short y = (short)(p.Y + age * 50 + context.NextCrt() % 800 - 1000);
                        short z = (short)(p.Z + (WaveCosine(angle) * 600 >> 12));
                        pass.Allocate(new Ff7BattlePrimaryPeacockLayer(3, new(x, y, z)) { Owner = layer.Owner });
                    }
                }
                return age == 29 ? null : layer with { Age = age + 1 };
            case 3:
                pass.Emit(new Ff7BattlePrimaryPeacockDraw(3, p, age, 12288));
                return age == 7 ? null : layer with { Age = age + 1, Position = p with { Y = (short)(p.Y + 20) } };
            default:
                throw new InvalidDataException("Unknown FFVII Peacock callback.");
        }
    }

    private static Ff7BattlePrimaryPeacockField? AdvancePeacockField(Ff7BattlePrimaryPeacockField field, PrimaryPass pass)
    {
        if (field.Drops.IsEmpty)
        {
            return field.Age == 100 ? null : field with { Age = field.Age + 1 };
        }
        ImmutableArray<Ff7BattlePeacockDrop>.Builder next = ImmutableArray.CreateBuilder<Ff7BattlePeacockDrop>(field.Drops.Length);
        foreach (Ff7BattlePeacockDrop drop in field.Drops)
        {
            Ff7BattleParticlePoint point = drop.Position;
            pass.Emit(new Ff7BattlePrimaryPeacockDraw(1, point, drop.Frame, 8192));
            short x = (short)(point.X + (WaveCosine(drop.Angle) * drop.Radius >> 12));
            short y = (short)(point.Y + (Ff7BattleSearchScopeEffect.Sine(drop.Angle) * drop.Radius >> 12));
            // The producer uses the 16-frame stream's period. The consumer clamps the eight-frame spark.
            pass.Emit(new Ff7BattlePrimaryPeacockDraw(2, new(x, y, point.Z), Math.Min(drop.Age % 16, 7), 4096 + drop.Radius * 10));
            if (drop.Age < 31)
            {
                next.Add(drop with { Position = WaterSprayAdvance(point, drop.Step), Angle = (short)(drop.Angle + 256), Age = drop.Age + 1 });
            }
        }
        return field with { Age = field.Age + 1, Drops = next.DrainToImmutable() };
    }
}
