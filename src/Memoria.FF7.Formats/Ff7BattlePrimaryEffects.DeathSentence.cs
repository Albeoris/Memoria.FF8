using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryDeathSentenceInitializer(int Target, ushort Eligible) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDeathSentenceController(int Target, Ff7BattleBraverPoint Origin, short Yaw) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRoulette(Ff7BattlePrimaryDeathSentenceController Result, ushort Eligible, int Ordinal, int Step = 0, int Delay = 1, int Locked = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDeathSentenceDraw(Ff7BattleBraverPoint Position, short Yaw, int ScriptAge, int FadeOut = -1, int PointerSlot = -1) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleDeathSentence(Ff7BattlePrimaryState state, ushort targets, bool roulette, ushort eligible = 0, int owner = 0)
    {
        ValidateTargets(targets);
        int target = BitOperations.TrailingZeroCount(targets);
        if (roulette)
        {
            ValidateTargets(eligible);
            if ((eligible & 1 << target) == 0)
            {
                throw new InvalidDataException("FFVII Roulette cannot stop on a target outside its living selection.");
            }
        }
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryDeathSentenceInitializer(target, roulette ? eligible : (ushort)0) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteDeathSentence(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryDeathSentenceInitializer initializer:
                Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Death Sentence requires target geometry.");
                Vector3 point = context.JointPoint?.Invoke(initializer.Target, 10) ?? throw new InvalidOperationException("FFVII Death Sentence requires joint selector ten.");
                Ff7BattlePrimaryDeathSentenceController result = new(initializer.Target, Ff7BattleBraverPoint.At(point), context.ActorRotation(initializer.Target).Y) { Owner = initializer.Owner };
                if (initializer.Eligible == 0)
                {
                    pass.Allocate(result);
                }
                else
                {
                    int ordinal = context.NextCrt() % BitOperations.PopCount(initializer.Eligible);
                    pass.Allocate(new Ff7BattlePrimaryRoulette(result, initializer.Eligible, ordinal) { Owner = initializer.Owner });
                }
                return null;
            case Ff7BattlePrimaryRoulette roulette:
                return AdvanceRoulette(roulette, pass);
            case Ff7BattlePrimaryDeathSentenceController controller:
                if (age == 17)
                {
                    pass.PositionedSounds.Add(new(420, -1, 64, Point: controller.Origin));
                }
                if (age is >= 2 and <= 32 or >= 34 and <= 48)
                {
                    pass.Emit(new Ff7BattlePrimaryDeathSentenceDraw(controller.Origin, controller.Yaw, age - 2, age >= 34 ? age - 34 : -1));
                }
                if (age == 36)
                {
                    pass.Contact(controller.Target);
                }
                return age == 50 ? null : controller with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Death Sentence callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceRoulette(Ff7BattlePrimaryRoulette roulette, PrimaryPass pass)
    {
        int ordinal = roulette.Ordinal;
        int step = roulette.Step;
        int delay = roulette.Delay;
        int locked = roulette.Locked;
        bool moved = locked == 0 && --delay == 0;
        if (moved)
        {
            ordinal = (ordinal + 1) % BitOperations.PopCount(roulette.Eligible);
            step++;
            delay = step switch
            {
                < 40 => 1,
                < 42 => 2,
                < 44 => 3,
                < 46 => 4,
                _ => 6
            };
        }
        int bits = roulette.Eligible;
        for (int i = 0; i < ordinal; i++)
        {
            bits &= bits - 1;
        }
        int slot = BitOperations.TrailingZeroCount(bits);
        Vector3 joint = pass.Context?.JointPoint?.Invoke(slot, 0) ?? throw new InvalidOperationException("FFVII Roulette requires the live joint of each candidate.");
        Ff7BattleBraverPoint position = Ff7BattleBraverPoint.At(joint);
        if (moved)
        {
            if (step >= 48 && slot == roulette.Result.Target)
            {
                locked = 1;
            }
            pass.PositionedSounds.Add(new(483, -1, 64, Point: position));
        }
        pass.Emit(new Ff7BattlePrimaryDeathSentenceDraw(position, 0, 0, PointerSlot: slot));
        if (locked == 10)
        {
            pass.Allocate(roulette.Result);
        }
        if (locked == 45)
        {
            return null;
        }
        return roulette with { Age = roulette.Age + 1, Ordinal = ordinal, Step = step, Delay = delay, Locked = locked == 0 ? 0 : locked + 1 };
    }
}
