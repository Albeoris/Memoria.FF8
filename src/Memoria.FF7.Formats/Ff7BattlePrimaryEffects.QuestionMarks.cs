using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryQuestionMarksInitializer(int Target) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryQuestionMarksController(int Target, Ff7BattleBraverPoint Anchor) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryQuestionMarksEmitter(Ff7BattleBraverPoint Anchor) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryQuestionMarksSpark(short X, short Z, short StepX, short StepZ) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryQuestionMarksModelDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryQuestionMarksSparkDraw(short X, short Z, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis QuestionMarksBasis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(new(0, 0xABE, 0)), 3510, 3510, 3510);

    public static Ff7BattlePrimaryState ScheduleQuestionMarks(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryQuestionMarksInitializer(BitOperations.TrailingZeroCount(targets)) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteQuestionMarks(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryQuestionMarksInitializer initializer:
                Vector3 joint = pass.Context?.JointPoint?.Invoke(initializer.Target, 0) ?? throw new InvalidOperationException("FFVII ???? requires the selected actor joints.");
                Ff7BattleBraverPoint anchor = Ff7BattleBraverPoint.At(joint with { Y = 0 });
                pass.Allocate(new Ff7BattlePrimaryQuestionMarksController(initializer.Target, anchor) { Owner = initializer.Owner });
                pass.Allocate(new Ff7BattlePrimaryQuestionMarksEmitter(anchor) { Owner = initializer.Owner });
                return null;
            case Ff7BattlePrimaryQuestionMarksController controller:
                short height = (short)(-3500 + Math.Min(age, 6) * 583);
                pass.Emit(new Ff7BattlePrimaryQuestionMarksModelDraw(controller.Anchor with { Y = height }, QuestionMarksBasis));
                if (age == 6)
                {
                    pass.PositionedSounds.Add(new(166, -1, 64, Point: controller.Anchor));
                }
                if (age == 18)
                {
                    pass.Contact(controller.Target);
                }
                return age == 24 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryQuestionMarksEmitter emitter:
                if (age is >= 6 and <= 9)
                {
                    Func<int> next = pass.Context?.NextCrt ?? throw new InvalidOperationException("FFVII ???? requires the presentation random stream.");
                    for (int i = 0; i < 20; i++)
                    {
                        (short dx, _, short dz) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(next() % 1800 - 900, 0, next() % 1800 - 900), out _);
                        int radius = 600 + next() % 400;
                        int speed = 100 + (next() & 31);
                        short x = (short)(emitter.Anchor.X + (dx * radius >> 12));
                        short z = (short)(emitter.Anchor.Z + (dz * radius >> 12));
                        pass.Allocate(new Ff7BattlePrimaryQuestionMarksSpark(x, z, (short)(dx * speed >> 12), (short)(dz * speed >> 12)) { Owner = emitter.Owner });
                    }
                }
                return age == 24 ? null : emitter with { Age = age + 1 };
            case Ff7BattlePrimaryQuestionMarksSpark spark:
                pass.Emit(new Ff7BattlePrimaryQuestionMarksSparkDraw(spark.X, spark.Z, age));
                return age == 11 ? null : spark with { Age = age + 1, X = (short)(spark.X + spark.StepX), Z = (short)(spark.Z + spark.StepZ) };
            default:
                throw new InvalidDataException("Unknown FFVII ???? callback.");
        }
    }
}
