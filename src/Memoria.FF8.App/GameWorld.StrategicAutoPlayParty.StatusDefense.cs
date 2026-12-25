using Memoria.FF8.Assets;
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
        party = EquipStatusDefenseGuardian(saved, activeRows, defender.Row, canEquip);
        return ReferenceEquals(saved, party) ? null : (defender.Row, defender.Magic.Spell);
    }

    private static NativeCharacterVitals EquipStatusDefenseGuardian(NativeCharacterVitals saved, byte[] activeRows, int row, Func<int, bool> canEquip)
    {
        for (int gf = 0; gf < saved.GuardianForces.Length; gf++)
        {
            NativeGuardianForceVital guardian = saved.GuardianForces[gf];
            if (!saved.CanAssignGuardian(row, gf) || !guardian.HasLearnedAbility(13) && !guardian.HasLearnedAbility(16) && !guardian.HasLearnedAbility(17))
            {
                continue;
            }
            int owner = Array.FindIndex(saved.Records, record => (record.Junction.GuardianForces & (1 << gf)) != 0);
            if (owner >= 0 && (activeRows.Contains((byte)owner) || !canEquip(owner)))
            {
                continue;
            }
            return owner < 0 ? saved.ToggleGuardianForceJunction(row, gf) : saved.ReassignGuardianForceJunction(row, gf, owner);
        }
        return saved;
    }

    private readonly record struct PetrifyJunction(int Spell, int Donor, int Transfer, int Protection);

    private static NativeCharacterVitals PrepareSmallPartyDefense(NativeCharacterVitals incoming, NativeCharacterVitals party, byte[] activeRows,
        Func<NativeCharacterVitals, int, int?, BattleNativePlayerStatRules> readRules, Func<int, bool> canEquip, byte[] kernel, ushort preferredStatusAttack)
    {
        const int petrify = (int)NativeStatusId.Petrify;
        const int incapacitated = (1 << (int)NativeStatusId.Ko) | (1 << petrify);
        const int magicPower = 3;
        int strongest = 100;
        foreach (byte row in activeRows)
        {
            if (party.Records[row].HitPoints.IsPositive && (party.Records[row].Status & incapacitated) == 0)
            {
                strongest = Math.Max(strongest, readRules(party, row, null).ProjectStatusResistances(party.GetMagicInventory(row))[petrify]);
            }
        }
        if (strongest == 200)
        {
            return party;
        }
        bool exposed = strongest == 100;

        int[] reserves = party.MagicSystem.SharedMagicStock || party.MagicSystem.Reservations.Length != 0
            ? []
            : Enumerable.Range(0, party.Records.Length).Where(row => !activeRows.Contains((byte)row) && canEquip(row)).ToArray();
        NativeCharacterVitals best = party;
        foreach (byte row in activeRows)
        {
            if (!canEquip(row) || !party.Records[row].HitPoints.IsPositive || (party.Records[row].Status & incapacitated) != 0)
            {
                continue;
            }
            var records = readRules(party, row, null).MagicRecords;
            byte[] junctions = party.Records[row].Junction.MagicJunctions;
            byte magicSpell = junctions[magicPower];
            bool Protects(int spell) => spell != 0 && (records[spell][40] & 1 << petrify) != 0;
            // Auto can spend the strongest protection on Mag-J after gaining a GF. Prefer survival if that
            // spell alone beats the entire party's best defense, then refill Mag-J from the remaining stock.
            bool reclaimMagic = Protects(magicSpell) && 100 + records[magicSpell][37] * party.Definitions.ProjectJunctionQuantity(party.GetMagicCount(row, magicSpell)) / 100 > strongest;
            if (!reclaimMagic && (!exposed || party.JunctionMagicSlotAvailable(row, 15) && incoming.Records[row].Junction.MagicJunctions.AsSpan(15, 4).ContainsAnyExcept((byte)0)))
            {
                continue;
            }
            NativeMagicStock[] stock = party.GetMagicInventory(row).Where(item => item.SpellId != ScanSpell && item.Count > 0 && MagicJunctionPolicy.CanAccess(party, row, item.SpellId) &&
                Protects(item.SpellId) && (reclaimMagic && item.SpellId == magicSpell || !junctions.AsSpan(0, 10).Contains(item.SpellId))).ToArray();
            if (stock.Length == 0)
            {
                continue;
            }
            NativeCharacterVitals candidate = party;
            if (!party.JunctionMagicSlotAvailable(row, 15))
            {
                candidate = EquipStatusDefenseGuardian(party, activeRows, row, canEquip);
                if (ReferenceEquals(candidate, party))
                {
                    continue;
                }
            }

            PetrifyJunction Plan(NativeMagicStock spell)
            {
                int limit = party.Definitions.JunctionFullStockAt ?? 100;
                int donor = spell.Count >= limit ? -1 : reserves.Where(owner => !NativeCharacterVitals.IsMagicJunctioned(candidate.Records[owner], spell.SpellId) && candidate.GetMagicCount(owner, spell.SpellId) > 1)
                    .OrderByDescending(owner => candidate.GetMagicCount(owner, spell.SpellId)).FirstOrDefault(-1);
                int transfer = donor < 0 ? 0 : Math.Min(limit - spell.Count, candidate.GetMagicCount(donor, spell.SpellId) - 1);
                int Protection(int quantity) => records[spell.SpellId][37] * party.Definitions.ProjectJunctionQuantity(quantity) / 100;
                int value = Protection(spell.Count + transfer);
                return new(spell.SpellId, donor, value > Protection(spell.Count) ? transfer : 0, value);
            }

            int slots = Enumerable.Range(15, 4).Count(slot => candidate.JunctionMagicSlotAvailable(row, slot));
            PetrifyJunction[] selected = stock.Select(Plan).Where(plan => plan.Protection > 0).OrderByDescending(plan => plan.Protection).ThenBy(plan => plan.Transfer).Take(slots).ToArray();
            int protection = Math.Min(200, 100 + selected.Sum(plan => plan.Protection));
            if (protection <= strongest)
            {
                continue;
            }
            for (int index = 0; index < selected.Length; index++)
            {
                PetrifyJunction plan = selected[index];
                if (plan.Transfer > 0)
                {
                    candidate = candidate.TransferMagic(plan.Donor, plan.Spell, row, plan.Transfer, out _);
                }
                candidate = MagicJunctionPolicy.Assign(candidate, row, 15 + index, plan.Spell);
            }
            if (reclaimMagic && candidate.Records[row].Junction.MagicJunctions[magicPower] == 0)
            {
                candidate = NativeTutorialCatalog.AutoJunctionAttack(candidate, row, kernel, ScanSpell, preferredStatusAttack, preserveStatusDefense: true);
            }
            strongest = protection;
            best = candidate;
        }
        return best;
    }
}
