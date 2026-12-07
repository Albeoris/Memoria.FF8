namespace Memoria.FF8.Runtime;

public sealed record NativeBattleEntryEnemy(ushort SavedStatuses, byte? Information254);
public sealed record NativeBattleEntryInput(byte FormationFlags, byte EncounterAbilityFlags);

public static class NativeBattleEntryRules
{
    // 4868C0 reads the source formation byte before choosing results mode 5 or field return mode 100.
    internal static bool ShowsVictoryResults(byte? formationFlags) => formationFlags is byte flags && (flags & 0x10) == 0;

    public static ushort MergeFlags(ushort requestedFlags, byte formationFlags)
    {
        int flags = (formationFlags & 0xE0) != 0 ? requestedFlags & 0xFF1F : requestedFlags;
        return (ushort)(flags | formationFlags & 0xEF);
    }

    /// <summary>Original48AFD0 advantageBYTE1D28E08 after level/stat allocation and before47DAC0 entry graphics.</summary>
    public static byte Resolve(uint battleFlags, byte fieldEncounterAbilities, IReadOnlyList<NativeBattleEntryEnemy>? enemySlots, ref NativeBattleRandomState random)
    {
        if (ForcedAdvantage(battleFlags) is byte forced)
        {
            return forced;
        }
        if (enemySlots is null || enemySlots.Count != NativeBattleSlots.EnemyCount || enemySlots.Any(slot => slot is null))
        {
            throw new NotSupportedException("Native advantage requires all four physical enemy saved-status/DAT254 owners.");
        }
        NativeCrtRandomState? crt = null;
        return ResolveNatural(fieldEncounterAbilities, enemySlots, ref random, ref crt, useCrt: false);
    }

    public static byte ResolveExpanded(uint battleFlags, byte fieldEncounterAbilities, IReadOnlyList<NativeBattleEntryEnemy>? activeEnemies, ref NativeBattleRandomState random)
    {
        NativeCrtRandomState? crt = null;
        return ResolveExpanded(battleFlags, fieldEncounterAbilities, activeEnemies, ref random, ref crt, useCrt: false);
    }

    internal static byte ResolveExpanded(uint battleFlags, byte fieldEncounterAbilities, IReadOnlyList<NativeBattleEntryEnemy>? activeEnemies, ref NativeBattleRandomState random, ref NativeCrtRandomState? crt, bool useCrt)
    {
        if (ForcedAdvantage(battleFlags) is byte forced)
        {
            return forced;
        }
        if (activeEnemies is null || activeEnemies.Count > ExpandedBattleFormation.MaximumEnemies || activeEnemies.Any(enemy => enemy is null))
        {
            throw new NotSupportedException("Expanded advantage requires one original saved-status/DAT254 owner for each active enemy.");
        }
        return ResolveNatural(fieldEncounterAbilities, activeEnemies, ref random, ref crt, useCrt);
    }

    private static byte? ForcedAdvantage(uint battleFlags)
    {
        if ((battleFlags & 0x800000) != 0)
        {
            return 0;
        }
        if ((battleFlags & 0x200000) != 0)
        {
            return 1;
        }
        if ((battleFlags & 0x400000) != 0)
        {
            return 2;
        }
        return null;
    }

    private static byte ResolveNatural(byte fieldEncounterAbilities, IReadOnlyList<NativeBattleEntryEnemy> enemySlots, ref NativeBattleRandomState random, ref NativeCrtRandomState? crt, bool useCrt)
    {
        NativeBattleEntryEnemy[] eligible = enemySlots.Where(slot => (slot.SavedStatuses & 1) == 0).ToArray();
        if (eligible.Any(slot => slot.Information254 is null))
        {
            throw new NotSupportedException("Native advantage reached an enemy without its original informationBYTE254.");
        }
        int offset = eligible.All(slot => (slot.Information254!.Value & 1) != 0) ? 20 : 0;
        if (eligible.All(slot => (slot.Information254!.Value & 2) != 0))
        {
            offset -= 20;
        }
        byte roll = NativeBattleRandomState.DrawBattleByte(ref random, ref crt, useCrt);
        int chance = roll + offset;
        if ((fieldEncounterAbilities & 1) != 0)
        {
            chance -= 20;
        }
        int category = chance < 20 ? 0 : chance >= 236 ? 2 : 1;
        if ((fieldEncounterAbilities & 1) != 0 && category == 2)
        {
            category = 1;
        }
        if (category == 0 && eligible.Any(slot => (slot.Information254!.Value & 4) != 0))
        {
            category = 1;
        }
        if (category == 1)
        {
            return 0;
        }
        //48B2A0 ->48F0C0(128,255), including equality and its unconditional second BYTE draw.
        byte sideRoll = NativeBattleRandomState.DrawBattleByte(ref random, ref crt, useCrt);
        return (byte)((category == 0 ? 4 : 2) - (sideRoll <= 128 ? 1 : 0));
    }
}
