using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class CrossoverGuestSlots
{
    internal static BattleNativeSlotsRoll Roll(CrossoverFf8BattleKit kit, byte crisis, NativeSlotsPolicy? policy, ref NativeBattleRandomState random)
    {
        BattleNativeLimitDefinition rules = kit.ReadLimitFamily(BattleLimitFamily.Slot) ?? throw new InvalidOperationException("The selected character has no Slot command.");
        BattleNativeSlotsRoll result = NativeBattleSlotsRules.Roll(rules, kit.Level, crisis, random, out NativeBattleRandomState next, policy, kit.Weapon);
        random = next;
        return result;
    }

    internal static BattleNativeSlotsDeal Deal(int slot, CrossoverFf8BattleKit kit, byte crisis, NativeSlotsPolicy? policy, NativeBattleRandomState before, NativeGlobalRandomState global, out NativeBattleRandomState random, out NativeGlobalRandomState nextGlobal)
    {
        ImmutableArray<BattleNativeSlotsRoll>.Builder candidates = ImmutableArray.CreateBuilder<BattleNativeSlotsRoll>(2 * crisis + 1);
        random = before;
        while (candidates.Count < candidates.Capacity)
        {
            candidates.Add(Roll(kit, crisis, policy, ref random));
        }
        nextGlobal = global.Draw(out ushort reveal);
        int revealMask = reveal & ((1 << candidates.Count) - 1);
        return new BattleNativeSlotsDeal(Guid.NewGuid(), $"guest-{slot}", crisis, candidates.MoveToImmutable(), revealMask, null) { CharacterLevel = kit.Level };
    }
}
