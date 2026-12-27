namespace Memoria.FF8.Runtime;

public static class NativeBattleAngelWingRules
{
    public static int? DamageMultiplier(BattleNativeAction? action, NativeBattleDamageStages? stages, bool stockAngelWingMultiplies = true)
    {
        if (stages?.AngelWingDamageMultiplier is int configured)
        {
            return configured;
        }
        return action?.Command == 2 && stockAngelWingMultiplies ? 5 : null;
    }

    public static bool CanAddTacticStatuses(BattleNativeAction action)
    {
        return action.UsesMagicDamageFormula;
    }

    public static bool SupportsTacticSpell(BattleNativeAction? action)
    {
        return action is { Command: 2, KernelSection: 1, TargetFlags: byte flags } && (flags & 0x30) != 0x30 &&
            (ExpandedBattleActionRules.SupportsPlayerAction(BattleAbility.Magic, action) || action.AttackType is 3 or 32 && ExpandedBattleActionRules.SupportsContacts(action));
    }

    public static (NativeMagicStock[] Inventory, bool Logical) ReadStock(NativeMagicStock[] physical, NativeCharacterVitals? owner, int? row)
    {
        bool logical = owner is not null && (owner.MagicSystem.SharedMagicStock || row == 0 && owner.MagicSystem.RecordZeroExtension.Length != 0);
        if (!logical)
        {
            return (physical, false);
        }

        IEnumerable<NativeMagicStock> stock = row is int record ? owner!.GetMagicInventory(record) : physical;
        return (stock.Where(entry => entry.SpellId != 0 && entry.Count > 0).ToArray(), true);
    }

    public static bool IsStockSpellEligible(byte spell, NativeCharacterVitals? owner, int? row, Func<int, byte> readTargetFlags)
    {
        return spell != 0 && (readTargetFlags(spell) & 0x40) != 0 && (owner is null || row is not int record || MagicJunctionPolicy.CanAccess(owner, record, spell));
    }

    public static byte? SelectStockSpell(NativeMagicStock[] inventory, bool logical, Func<byte, bool> isEligible, Func<int> nextRandomByte)
    {
        // 483D60 scans the physical slots from RNG & 31. Logical stock uses the bounded logical bank.
        if (!inventory.Any(stock => isEligible(stock.SpellId)))
        {
            return null;
        }

        int roll = nextRandomByte();
        int slot = logical ? roll % inventory.Length : roll & 31;
        while (!isEligible(inventory[slot].SpellId))
        {
            slot = (slot + 1) % inventory.Length;
        }
        return inventory[slot].SpellId;
    }
}
