using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static partial class StrategicAutoPlayParty
{
    private static (int Row, int Spell)? PrepareStatusDefenseCaster(ref NativeCharacterVitals party, byte[] activeRows, int magicAbility,
        Func<NativeCharacterVitals, int, int?, BattleNativePlayerStatRules> readRules, Func<int, bool> canEquip)
    {
        if (magicAbility == 0)
        {
            return null;
        }
        NativeCharacterVitals saved = party;
        const int statusDefenseSlot = 15;
        const int petrifyMask = 1 << (int)NativeStatusId.Petrify;
        const int disabledCaster = (1 << (int)NativeStatusId.Ko) | (1 << (int)NativeStatusId.Petrify) | (1 << (int)NativeStatusId.Silence) | (1 << (int)NativeStatusId.Zombie);
        (int Spell, int Score) BestSpell(int row)
        {
            var records = readRules(saved, row, null).MagicRecords;
            return saved.GetMagicInventory(row)
                .Where(stock => saved.SupportsStockedSpell(stock.SpellId) && stock.Count > 0 && MagicJunctionPolicy.CanAccess(saved, row, stock.SpellId))
                .Select(stock => (Spell: (int)stock.SpellId, Score: (records[stock.SpellId][40] & petrifyMask) != 0 ? records[stock.SpellId][37] * stock.Count / 100 : 0))
                .Where(option => option.Score > 0)
                .OrderByDescending(option => option.Score)
                .FirstOrDefault();
        }

        var candidates = activeRows.Where(row => canEquip(row) && saved.Records[row] is { HitPoints.IsPositive: true } actor && (actor.Status & disabledCaster) == 0 &&
                saved.JunctionLearnedAbilities(row).Contains(magicAbility))
            .Select(row => (Row: (int)row, Magic: BestSpell(row)))
            .Where(option => option.Magic.Spell > 0)
            .OrderByDescending(option => saved.JunctionMagicSlotAvailable(option.Row, statusDefenseSlot))
            .ThenByDescending(option => saved.Records[option.Row].HitPoints.Minimum * 2 >= saved.GetMagicMaximumHitPoints(option.Row))
            .ThenByDescending(option => option.Magic.Score)
            .ThenByDescending(option => saved.Records[option.Row].HitPoints.Minimum)
            .ToArray();
        if (candidates.Length == 0)
        {
            return null;
        }
        var defender = candidates[0];
        if (saved.JunctionMagicSlotAvailable(defender.Row, statusDefenseSlot))
        {
            return (defender.Row, defender.Magic.Spell);
        }
        for (int gf = 0; gf < saved.GuardianForces.Length; gf++)
        {
            NativeGuardianForceVital guardian = saved.GuardianForces[gf];
            if ((guardian.Flags & 1) == 0 || !guardian.HasLearnedAbility(13) && !guardian.HasLearnedAbility(16) && !guardian.HasLearnedAbility(17))
            {
                continue;
            }
            int owner = Array.FindIndex(saved.Records, record => (record.Junction.GuardianForces & (1 << gf)) != 0);
            if (owner >= 0 && (activeRows.Contains((byte)owner) || !canEquip(owner)))
            {
                continue;
            }
            party = owner < 0 ? saved.ToggleGuardianForceJunction(defender.Row, gf) : saved.ReassignGuardianForceJunction(defender.Row, gf, owner);
            return (defender.Row, defender.Magic.Spell);
        }
        return null;
    }
}
