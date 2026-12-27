using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverAngelWingRules(AngelWingPolicy? Tactics, AngelWingWeaponPolicy? Weapons)
{
    internal static (ushort Saved, uint Battle) Immunity(AngelWingPolicy? tactics)
    {
        return ((ushort)(0x30 | (tactics?.BlockedSavedStatusMask ?? 0)), 0x4000 | (tactics?.BlockedBattleStatusMask ?? 0));
    }

    public void Validate()
    {
        if (Tactics is not null && Weapons is not null)
        {
            throw new InvalidDataException("A mixed battle can use only one Angel Wing policy.");
        }
        Tactics?.Validate();
        Weapons?.Validate();
    }

    internal static byte? SelectSpell(NativeCharacterVitals vitals, CrossoverFf8BattleKit kit, AngelWingWeaponPolicy? weapons, Func<ushort, BattleNativeAction?> readSpell, Func<byte> random)
    {
        if (weapons != null)
        {
            return weapons.SelectSpell(kit.Weapon, () => random());
        }
        int row = kit.RecordRow;
        (NativeMagicStock[] inventory, bool logical) = NativeBattleAngelWingRules.ReadStock(vitals.Records[row].MagicInventory, vitals, row);
        bool Eligible(byte spell) => NativeBattleAngelWingRules.IsStockSpellEligible(spell, vitals, row, id => readSpell((ushort)id)?.TargetFlags ?? 0);
        return NativeBattleAngelWingRules.SelectStockSpell(inventory, logical, Eligible, () => random());
    }
}
