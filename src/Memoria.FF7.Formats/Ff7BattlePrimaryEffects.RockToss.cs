using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleRockTossField(ImmutableArray<Ff7BattleFragmentMotion> Fragments, short Pitch = 0);
public sealed record Ff7BattlePrimaryRockTossController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRockTossLayer(int Resource, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Step) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRockTossDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, Ff7BattleSearchScopeBasis? Basis = null, Ff7BattleSearchScopeBasis? Spin = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<Ff7BattleFragmentMotion> Fragments = default) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleRockToss(Ff7BattlePrimaryState state, int source, ushort targets, Func<int> random, int owner = 0)
    {
        ValidateTargets(targets);
        ImmutableArray<Ff7BattleFragmentMotion>.Builder fragments = ImmutableArray.CreateBuilder<Ff7BattleFragmentMotion>(20);
        for (int i = 0; i < 20; i++)
        {
            Ff7BattleBraverPoint step = RockTossDirection(random, 600);
            fragments.Add(new(default, new(step.X, step.Y, step.Z)));
        }
        PrimaryPass pass = new(state, null) { RockToss = new(fragments.MoveToImmutable()) };
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.RockToss, targets, 4, Source: source) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattleBraverPoint RockTossDirection(Func<int> random, short radius)
    {
        Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateYxz(new((short)random(), (short)random(), 0));
        return Ff7BattleEffectMatrix.Transform(new(0, 0, radius), rotation);
    }

    private static void InitializeRockTossTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Rock Toss requires the actor joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 15));
        Ff7BattleBraverPoint destination = Ff7BattleBraverPoint.At(joint(target, 10));
        pass.Allocate(new Ff7BattlePrimaryRockTossController(target, origin, destination) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteRockToss(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryRockTossController controller)
        {
            Ff7BattleBraverPoint start = controller.Origin;
            Ff7BattleBraverPoint end = controller.Destination;
            if (age == 0)
            {
                Ff7BattleBraverPoint step = new((short)((end.X - start.X) / 20), (short)((end.Y - start.Y) / 20), (short)((end.Z - start.Z) / 20));
                pass.Allocate(new Ff7BattlePrimaryRockTossLayer(0, start, step) { Owner = controller.Owner });
                pass.Allocate(new Ff7BattlePrimaryRockTossLayer(4, start, new(0, -80, 0)) { Owner = controller.Owner });
            }
            if (age == 20)
            {
                for (int i = 0; i < 10; i++)
                {
                    pass.Allocate(new Ff7BattlePrimaryRockTossLayer(4, end, RockTossDirection(pass.Context!.NextCrt, 400)) { Owner = controller.Owner });
                }
                pass.Contact(controller.Target);
                pass.PositionedSounds.Add(new(20, controller.Target, 0));
            }
            if (age == 29)
            {
                for (int i = 0; i < pass.Slots.Length; i++)
                {
                    if (i != pass.Cursor && pass.Slots[i] is Ff7BattlePrimaryRockTossController)
                    {
                        return null;
                    }
                }
                pass.RockToss = null;
                return null;
            }
            return controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryRockTossLayer layer = (Ff7BattlePrimaryRockTossLayer)callback;
        Ff7BattleBraverPoint p = layer.Position;
        if (layer.Resource == 4)
        {
            pass.Emit(new Ff7BattlePrimaryRockTossDraw(4, p, age));
            Ff7BattleBraverPoint v = layer.Step;
            Ff7BattleBraverPoint step = new((short)(v.X * 3 / 4), (short)(v.Y * 3 / 4), (short)(v.Z * 3 / 4));
            return age == 7 ? null : layer with { Age = age + 1, Step = step, Position = Ff7BattleEffectMatrix.Add(p, step) };
        }

        Ff7BattleRockTossField field = pass.RockToss!;
        short pitch = age < 20 ? (short)(-128 * age) : field.Pitch;
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(pitch, 0, 0));
        basis = Ff7BattleEffectMatrix.Scale(basis, 2560, 2560, 2560);
        if (age < 20)
        {
            int height = Ff7BattleSearchScopeEffect.Sine(102 * age) * 2000 >> 12;
            pass.Emit(new Ff7BattlePrimaryRockTossDraw(0, p with { Y = (short)(p.Y - height) }, age, basis));
            pass.RockToss = field with { Pitch = pitch };
            return layer with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(p, layer.Step) };
        }

        Ff7BattleSearchScopeBasis spin = Ff7BattleEffectMatrix.RotateYxz(new((short)((age - 20) * 256), 0, 0));
        pass.Emit(new Ff7BattlePrimaryRockTossDraw(1, p, age - 20, basis, spin, field.Fragments));
        pass.RockToss = field with { Fragments = AdvanceFragmentMotion(field.Fragments, bounce: false) };
        return age == 27 ? null : layer with { Age = age + 1 };
    }
}
