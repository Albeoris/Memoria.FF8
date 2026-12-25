using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleActorStepMotion(int Target, short Step, ushort Remaining)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RotateYaw { get; init; }
}

public sealed record Ff7BattleActorMotionState
{
    public Ff7BattleActorDeathState?[] Slots { get; init; } = new Ff7BattleActorDeathState?[Ff7BattleActorMotionEffects.Capacity];
    [JsonPropertyName("VerticalSlots")]
    public Ff7BattleActorStepMotion?[] StepSlots { get; init; } = new Ff7BattleActorStepMotion?[Ff7BattleActorMotionEffects.Capacity];
    public IReadOnlyList<Ff7BattleActorModelWrite> ActorWrites { get; init; } = [];
    public IReadOnlyList<Ff7BattleActorModelSound> ActorSounds { get; init; } = [];
}

public static class Ff7BattleActorMotionEffects
{
    public const int Capacity = 10;

    public static Ff7BattleActorMotionState ScheduleDeath(Ff7BattleActorMotionState state, int target, bool playSound = true, bool scriptedFade = false)
    {
        ValidateSlots(state);
        Ff7BattleActorDeathState?[] slots = (Ff7BattleActorDeathState?[])state.Slots.Clone();
        int free = Enumerable.Range(0, Capacity).FirstOrDefault(index => slots[index] is null && state.StepSlots[index] is null, -1);
        if (free < 0)
        {
            throw new InvalidOperationException("FFVII actor-motion callback pool is full.");
        }
        slots[free] = new(target, 1, playSound) { ScriptedFade = scriptedFade };
        return state with { Slots = slots };
    }

    public static Ff7BattleActorMotionState ScheduleVertical(Ff7BattleActorMotionState state, int target, short distance, byte duration)
    {
        return ScheduleStep(state, target, distance, duration, false);
    }

    public static Ff7BattleActorMotionState ScheduleYaw(Ff7BattleActorMotionState state, int target, short start, short end, byte duration)
    {
        return ScheduleStep(state, target, end - start, duration, true);
    }

    private static Ff7BattleActorMotionState ScheduleStep(Ff7BattleActorMotionState state, int target, int distance, byte duration, bool rotateYaw)
    {
        ValidateSlots(state);
        if (duration == 0)
        {
            throw new InvalidDataException("FFVII actor motion has a zero native divisor.");
        }
        Ff7BattleActorStepMotion?[] slots = state.StepSlots.ToArray();
        int free = Enumerable.Range(0, Capacity).FirstOrDefault(index => state.Slots[index] is null && slots[index] is null, -1);
        if (free < 0)
        {
            throw new InvalidOperationException("FFVII actor-motion callback pool is full.");
        }
        slots[free] = new(target, unchecked((short)(distance / duration)), duration) { RotateYaw = rotateYaw };
        return state with { StepSlots = slots };
    }

    public static Ff7BattleActorMotionState Advance(Ff7BattleActorMotionState state, Func<int, Ff7BattleActorModelModifiers> actor, Ff7BattleActorDeathResources resources, Func<int, short>? actorY = null)
    {
        ValidateSlots(state);
        Ff7BattleActorDeathState?[] slots = (Ff7BattleActorDeathState?[])state.Slots.Clone();
        Ff7BattleActorStepMotion?[] steps = state.StepSlots.ToArray();
        Dictionary<int, short> heights = [];
        Dictionary<int, Ff7BattleActorModelModifiers> models = [];
        List<Ff7BattleActorModelWrite> writes = [];
        List<Ff7BattleActorModelSound> sounds = [];
        for (int index = 0; index < slots.Length; index++)
        {
            if (steps[index] is { } step)
            {
                if (step.Remaining == 0)
                {
                    steps[index] = null;
                    continue;
                }
                if (step.RotateYaw)
                {
                    writes.Add(new(step.Target, YawDelta: step.Step));
                }
                else
                {
                    short height = heights.TryGetValue(step.Target, out short currentY) ? currentY : (actorY ?? throw new InvalidOperationException("FFVII vertical actor motion requires its current actor height."))(step.Target);
                    height = unchecked((short)(height + step.Step));
                    heights[step.Target] = height;
                    writes.Add(new(step.Target, WorldY: height));
                }
                steps[index] = step with { Remaining = (ushort)(step.Remaining - 1) };
                continue;
            }
            if (slots[index] is not { } callback)
            {
                continue;
            }
            Ff7BattleActorModelModifiers current = models.TryGetValue(callback.Target, out Ff7BattleActorModelModifiers? saved) ? saved : actor(callback.Target);
            Ff7BattleActorDeathUpdate update = Ff7BattleActorDeath.Advance(callback, current, resources);
            slots[index] = update.State;
            writes.Add(update.Write);
            models[callback.Target] = update.Write.Modifiers!;
            if (update.Sound is { } sound)
            {
                sounds.Add(sound);
            }
        }
        return new() { Slots = slots, StepSlots = steps, ActorWrites = writes, ActorSounds = sounds };
    }

    private static void ValidateSlots(Ff7BattleActorMotionState state)
    {
        if (state.Slots is not { Length: Capacity } || state.StepSlots is not { Length: Capacity } || Enumerable.Range(0, Capacity).Any(index => state.Slots[index] is not null && state.StepSlots[index] is not null))
        {
            throw new InvalidDataException("FFVII actor-motion callbacks overlap or exceed their native pool.");
        }
    }
}
