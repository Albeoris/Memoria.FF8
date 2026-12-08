using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private NativeBattleAiLocalMemory? nativeAiVacantLocals;

    private (BattleCombatant? Actor, uint? RetainedValue) ReadNativeLocalConditionOwner(BattleCombatant caller, int selector, int local)
    {
        if (selector is >= 220 and <= 227 && !caller.AiActorReferences.ContainsKey(selector - 220))
        {
            uint operand = caller.AiVariables[selector - 220];
            if (operand < NativeBattleSlots.Count)
            {
                int slot = (int)operand;
                if (FindSourceOriginalActor(caller, slot) is { } actor)
                {
                    return (actor, null);
                }
                if ((slot < NativeBattleSlots.AllyCount || ReadScopedEnemySource(caller) is null) && nativeAiVacantLocals?.Rows[slot][local] is uint value)
                {
                    return (null, value);
                }
            }
            throw new NotSupportedException($"Native AI operand {operand} has no current actor or retained physical local in its source group.");
        }
        return (FindNativeConditionActor(caller, selector), null);
    }

    private static ImmutableArray<uint?> ReadPhysicalAiLocalRow(BattleCombatant actor)
    {
        return Enumerable.Range(0, NativeBattleAiLocalMemory.WordCount).Select(index =>
            actor.AiActorReferences.TryGetValue(index, out NativeBattleAiActorValue reference) ? (uint?)reference.OriginalOperand : actor.AiVariables[index]).ToImmutableArray();
    }

    private void RetainPhysicalAiLocals(BattleCombatant actor)
    {
        if (actor.NativeActorIndex is int slot && ReadScopedEnemySource(actor) is null)
        {
            nativeAiVacantLocals = (nativeAiVacantLocals ?? NativeBattleAiLocalMemory.Unknown()).Observe(slot, ReadPhysicalAiLocalRow(actor));
        }
    }

    private NativeBattleAiLocalMemory? CapturePhysicalAiLocals()
    {
        NativeBattleAiLocalMemory? result = nativeAiVacantLocals;
        foreach (BattleCombatant actor in combatants)
        {
            if (actor.NativeActorIndex is int slot && !actor.NativeAllocationPendingStatistics && ReadScopedEnemySource(actor) is null)
            {
                result = (result ?? NativeBattleAiLocalMemory.Unknown()).Observe(slot, ReadPhysicalAiLocalRow(actor));
            }
        }
        return result;
    }
}
