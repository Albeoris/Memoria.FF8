using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryAutumnLeavesController(ushort Targets, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint End) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAutumnLeavesLeaf(Ff7BattleParticlePoint Center, Ff7BattleParticlePoint Step, int Model, short Radius, short Angle, short Spin) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAutumnLeavesDraw(int Model, int X, short Y, int Z, short Spin, byte Alpha) : Ff7BattlePrimaryDraw
{
    [JsonIgnore]
    public Matrix4x4 Rotation => Ff7BattleEffectMatrix.RotateYx(Spin, (short)(Spin * 2));
}

internal static partial class Ff7BattleEffectMatrix
{
    public static Matrix4x4 RotateYx(short pitch, short yaw)
    {
        (float sx, float cx) = Trig(pitch);
        (float sy, float cy) = Trig(yaw);
        return new(
            Word(cy) / 4096f, 0, Word(-sy) / 4096f, 0,
            Word(sx * sy) / 4096f, Word(cx) / 4096f, Word(sx * cy) / 4096f, 0,
            Word(sy * cx) / 4096f, Word(-sx) / 4096f, Word(cy * cx) / 4096f, 0,
            0, 0, 0, 1);
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleAutumnLeaves(Ff7BattlePrimaryState state, ushort targets, Vector3 source, Vector3 center, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryAutumnLeavesController(targets, Ff7BattleBraverPoint.At(source), Ff7BattleBraverPoint.At(center)) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteAutumnLeaves(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryAutumnLeavesController controller:
                if (age == 0)
                {
                    SpawnAutumnLeaves(controller, pass);
                }
                if (age == 40)
                {
                    for (int target = 0; target < 10; target++)
                    {
                        if ((controller.Targets & 1 << target) != 0)
                        {
                            pass.Contact(target);
                            pass.Hitmarks.Add(new(target, 0x27, 0x1800));
                        }
                    }
                }
                return age == 49 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryAutumnLeavesLeaf leaf:
                int level = Math.Min(8, Math.Min(age + 1, 50 - age));
                int x = leaf.Center.X + (Ff7BattleSearchScopeEffect.Sine(leaf.Angle) * leaf.Radius >> 12);
                int z = leaf.Center.Z + (WaveCosine(leaf.Angle) * leaf.Radius >> 12);
                pass.Emit(new Ff7BattlePrimaryAutumnLeavesDraw(leaf.Model + (level == 8 ? 0 : 3), x, leaf.Center.Y, z, leaf.Spin, ExpandEffectBrightness(level << 4)));
                return age == 44 ? null : AdvanceAutumnLeaf(leaf, pass);
            default:
                throw new InvalidDataException("Unknown FFVII Autumn Leaves callback.");
        }
    }

    private static void SpawnAutumnLeaves(Ff7BattlePrimaryAutumnLeavesController controller, PrimaryPass pass)
    {
        Ff7BattleBraverPoint source = controller.Origin;
        Ff7BattleParticlePoint step = new((short)((controller.End.X - source.X) / 15), 0, (short)((controller.End.Z - source.Z) / 15));
        Func<int> random = pass.Context!.NextCrt;
        for (int index = 0; index < 60; index++)
        {
            short angle = (short)(random() & 4095);
            int model = random() % 3;
            short spin = (short)(random() & 4095);
            int limit = 3000 - (Ff7BattleSearchScopeEffect.Sine(index * 25 + 500) * 2500 >> 12);
            short radius = (short)(random() % limit);
            Ff7BattleParticlePoint center = new(source.X, (short)(-index * 40), source.Z);
            pass.Allocate(new Ff7BattlePrimaryAutumnLeavesLeaf(center, step, model, radius, angle, spin) { Owner = controller.Owner });
        }
    }

    private static Ff7BattlePrimaryAutumnLeavesLeaf AdvanceAutumnLeaf(Ff7BattlePrimaryAutumnLeavesLeaf leaf, PrimaryPass pass)
    {
        Ff7BattleParticlePoint center = leaf.Center;
        Ff7BattleParticlePoint step = leaf.Step;
        short radius = leaf.Radius;
        if (leaf.Age is >= 25 and < 35)
        {
            center = center with { Y = (short)(center.Y + (-1600 - center.Y) / 8) };
            radius -= (short)(radius / 6);
        }
        if (leaf.Age == 35)
        {
            Func<int> random = pass.Context!.NextCrt;
            BattleRotationWords rotation = new((short)(random() & 4095), (short)(random() & 4095), 0);
            Ff7BattleBraverPoint velocity = Ff7BattleEffectMatrix.Transform(new(0, 0, 400), Ff7BattleEffectMatrix.RotateXyz(rotation));
            step = new(velocity.X, velocity.Y, velocity.Z);
        }
        if (leaf.Age >= 35)
        {
            radius += 200;
        }
        if (leaf.Age is >= 10 and < 25 or >= 35)
        {
            center = new((short)(center.X + step.X), (short)(center.Y + step.Y), (short)(center.Z + step.Z));
        }
        return leaf with { Age = leaf.Age + 1, Center = center, Step = step, Radius = radius, Angle = (short)(leaf.Angle + 256), Spin = (short)(leaf.Spin + 128) };
    }
}
