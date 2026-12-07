using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private static void InitializeNativePartyEntryGauges(List<BattleCombatantDefinition> combatants, ref NativeBattleRandomState random, ref NativeCrtRandomState? crtRandom, bool useCrt, BattleInitialAtbRule? rule)
    {
        //48B7E0/48B5F0 run all party allocations before48BA10 allocates enemies in physical order.
        for (int slot = 0; slot < combatants.Count; slot++)
        {
            BattleCombatantDefinition actor = combatants[slot];
            int gauge = 0;
            if (((actor.NativeStatus0 | actor.NativeRetainedStatusBits) & 5) == 0)
            {
                uint passive = actor.NativePlayerStatRules?.NativeStatusPassiveFlags ?? throw new NotSupportedException("Native initial party ATB requires the actual equipped passive flags.");
                if ((passive & 0x10000) != 0)
                {
                    gauge = BattleSession.AtbMaximum;
                }
                else
                {
                    byte roll = NativeBattleRandomState.DrawBattleByte(ref random, ref crtRandom, useCrt);
                    gauge = BattleInitialAtb.Calculate(actor.Speed, roll, rule?.AppliesTo(slot, actor.EquipmentIds) == true ? rule : null);
                }
            }
            combatants[slot] = actor with { InitialAtb = gauge };
        }
    }
}
