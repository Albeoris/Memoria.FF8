using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private static readonly IReadOnlySet<int> PrisonLoadoutSpells = new HashSet<int> { 13, 19, 21, 22, 23, 26, 29, 32, 35 };

    internal bool TryPrepareStrategicPrisonLoadout()
    {
        const int squall = 0;
        const int rinoa = 4;
        const int aura = 32;
        const int ultima = 19;
        const int leviathan = 7;

        if (HasPendingBattle || !Events.CanOpenFieldMenu || session.InputConfiguration?.CommandSeals != NativeCommandSeal.None ||
            session.State.CharacterVitals is not { MagicSystem: { SharedMagicStock: false, Reservations.Length: 0 } } vitals ||
            session.State.Economy is not { } economy)
        {
            return false;
        }
        byte[] active = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        if (!active.Order().SequenceEqual(new byte[] { squall, 1, rinoa }))
        {
            return false;
        }

        // NG-083: The earned Bahamut card and GF abilities fund an ordinary pre-guardian loadout.
        NativeRefinementDefinitions definitions = assets.ReadNativeRefinementDefinitions();
        int[] reserves = Enumerable.Range(0, vitals.Records.Length).Where(row => IsFinalReserve(vitals, row, active)).ToArray();
        if (vitals.GetMagicCount(rinoa, aura) < 100 &&
            (Refine(103, 161, aura, rinoa, magicOutput: true) || Refine(115, 96, 161, rinoa, magicOutput: false)))
        {
            return true;
        }
        if (vitals.GetMagicCount(rinoa, aura) == 100 && SetJunction(rinoa, 2, aura))
        {
            return true;
        }
        if ((vitals.Records[squall].Junction.GuardianForces & 1 << leviathan) != 0 &&
            vitals.GuardianForces[12].HasLearnedAbility(19) && vitals.GuardianForces[leviathan].HasLearnedAbility(19) &&
            Apply(new(PlayerActionKind.ReassignGuardianForce, rinoa, Text: FormattableString.Invariant($"{leviathan}"), Quantity: squall)).Accepted)
        {
            return true;
        }

        var magic = BattleResources.ReadPlayerNativeStatRules(vitals, rinoa).MagicRecords;
        int strength = vitals.GetMagicInventory(rinoa)
            .Where(stock => stock.Count > 0 && (vitals.Records[rinoa].Junction.MagicJunctions[1] == stock.SpellId ||
                !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[rinoa], stock.SpellId)))
            .MaxBy(stock => magic[stock.SpellId][24] * stock.Count)?.SpellId ?? 0;
        if (SetJunction(rinoa, 1, strength) || TryEquipStrategicPrisonPassive(vitals, rinoa, 55, 0) || TryEquipStrategicPrisonPassive(vitals, squall, 44, 40))
        {
            return true;
        }
        if (Refine(104, 68, ultima, squall, magicOutput: true))
        {
            return true;
        }
        if (vitals.GetMagicCount(squall, ultima) > 1)
        {
            foreach (int row in active.Where(row => row != squall && vitals.GetMagicCount(row, ultima) == 0))
            {
                if (MakeRoom(row, ultima) || vitals.GetMagicCapacity(row, ultima) == 0 &&
                    Apply(new(PlayerActionKind.TransferMagic, 1, Text: FormattableString.Invariant($"{squall}:{ultima}:{row}"))).Accepted)
                {
                    return true;
                }
            }
        }
        return false;

        bool MakeRoom(int row, int spell) => vitals.GetMagicCapacity(row, spell) == 2 &&
            TryMakeRoomForStrategicMagic(vitals, row, active, reserves, PrisonLoadoutSpells, allowSplit: true);

        bool Refine(int ability, int ingredient, int output, int row, bool magicOutput)
        {
            if (magicOutput && !economy.Items.Any(item => item.ItemId == ingredient && item.Count > 0))
            {
                return false;
            }
            int recipe = definitions.FindRecipeIndex(ability, ingredient);
            if (recipe < 0 || definitions.Recipe(ability, recipe)?.Output != output)
            {
                return false;
            }
            if (magicOutput && MakeRoom(row, output))
            {
                return true;
            }
            int batches = definitions.MaximumBatches(vitals, economy, session.State.CardInventory, ability, recipe, row);
            return batches > 0 && Apply(new(PlayerActionKind.RefineItems, ability, Text: FormattableString.Invariant($"{recipe}:{row}"), Quantity: batches)).Accepted;
        }

        bool SetJunction(int row, int slot, int spell) =>
            spell > 0 && vitals.JunctionMagicSlotAvailable(row, slot) && vitals.Records[row].Junction.MagicJunctions[slot] != spell &&
            Apply(new(PlayerActionKind.ReassignJunctionMagic, row, Text: FormattableString.Invariant($"{spell}"), Quantity: slot)).Accepted;

    }

    internal bool TryEquipStrategicPrisonMug(bool equip)
    {
        const int zell = 1;
        return session.State.CharacterVitals is { } vitals && (equip
            ? TryEquipStrategicPrisonPassive(vitals, zell, 58, 55)
            : TryEquipStrategicPrisonPassive(vitals, zell, 55, 58));
    }

    internal bool HasStrategicPrisonSupportAutoPotion() => session.State.CharacterVitals is { } vitals &&
        Enumerable.Range(0, vitals.JunctionAbilitySlots(4)).Any(slot => (byte)(vitals.Records[4].Junction.Abilities >> (slot * 8)) == PrisonAutoPotion);

    internal bool TryEquipStrategicPrisonSupportAutoPotion() => session.State.CharacterVitals is { } vitals &&
        (TryEquipStrategicPrisonPassive(vitals, 4, PrisonAutoPotion, 49) || TryEquipStrategicPrisonPassive(vitals, 4, PrisonAutoPotion, 0));

    internal bool TryPrepareStrategicCactuarWaterJunction()
    {
        const int zell = 1;
        const int water = 10;
        const int elementAttack = 9;
        return session.State.CharacterVitals is { } vitals && vitals.GetMagicCount(zell, water) >= 80 &&
            vitals.JunctionMagicSlotAvailable(zell, elementAttack) && vitals.Records[zell].Junction.MagicJunctions[elementAttack] == 0 &&
            !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[zell], water) &&
            Apply(new(PlayerActionKind.ReassignJunctionMagic, zell, Text: FormattableString.Invariant($"{water}"), Quantity: elementAttack)).Accepted;
    }

    internal bool TryTransferStrategicPrisonBattleMagic(bool afterTraining = false)
    {
        const int squall = 0;
        const int rinoa = 4;
        const int demi = 13;
        const int cure = 21;
        const int curaga = 23;
        if (HasPendingBattle || !Events.CanOpenFieldMenu || session.InputConfiguration?.CommandSeals.HasFlag(NativeCommandSeal.Magic) == true ||
            session.State.CharacterVitals is not { MagicSystem: { SharedMagicStock: false, Reservations.Length: 0 } } vitals)
        {
            return false;
        }

        byte[] active = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        if (!active.Order().SequenceEqual((byte[])[squall, 1, rinoa]))
        {
            return false;
        }
        int[] reserves = Enumerable.Range(0, vitals.Records.Length).Where(row => IsFinalReserve(vitals, row, active)).ToArray();
        (int Row, int Spell)[] preparations = afterTraining ? [(rinoa, curaga), (rinoa, demi), (squall, curaga), (rinoa, cure)] : [(rinoa, demi), (rinoa, cure), (squall, curaga)];
        foreach ((int row, int spell) in preparations)
        {
            if (vitals.GetMagicCount(row, spell) != 0)
            {
                continue;
            }
            int donor = reserves.Where(candidate => vitals.GetMagicCount(candidate, spell) > 0 &&
                !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[candidate], spell)).OrderBy(candidate => afterTraining ? vitals.GetMagicCount(candidate, spell) : -vitals.GetMagicCount(candidate, spell))
                .FirstOrDefault(-1);
            if (donor < 0)
            {
                continue;
            }
            int capacity = vitals.GetMagicCapacity(row, spell);
            if (capacity == 2 && TryMakeRoomForStrategicMagic(vitals, row, active, reserves, afterTraining ? PrisonLoadoutSpells : null, allowSplit: true))
            {
                return true;
            }
            if (capacity == 0 && Apply(new(PlayerActionKind.TransferMagic, 1, Text: FormattableString.Invariant($"{donor}:{spell}:{row}"))).Accepted &&
                session.State.CharacterVitals?.GetMagicCount(row, spell) > 0)
            {
                return true;
            }
        }
        return false;
    }

    internal bool TryPrepareStrategicPrisonRecoveryLoadout()
    {
        const int squall = 0;
        const int rinoa = 4;
        const int leviathan = 7;
        const int bahamut = 12;
        if (!Events.CanOpenFieldMenu || session.InputConfiguration?.CommandSeals != NativeCommandSeal.None ||
            session.State.CharacterVitals is not { } vitals || !HasStrategicPrisonMedicineIngredients(session.State.Economy))
        {
            return false;
        }
        // NG-083: The native flat mitigation protects the more exposed ally, and Squall's
        // learned Auto-Potion uses the earned consumables under the ordinary per-actor cap.
        if (Transfer(bahamut, squall, rinoa) || Transfer(leviathan, rinoa, squall) ||
            TryEquipStrategicPrisonPassive(vitals, rinoa, 70, 55) || TryEquipStrategicPrisonPassive(vitals, rinoa, 70, 0) ||
            TryEquipStrategicPrisonPassive(vitals, squall, 43, 0) || TryEquipStrategicPrisonMug(false))
        {
            return true;
        }

        const int draw = 22;
        uint commands = vitals.Records[rinoa].Junction.Commands;
        int available = Enumerable.Range(0, 3).FirstOrDefault(slot => (byte)(commands >> (8 * slot)) == 0, -1);
        return available >= 0 && !Enumerable.Range(0, 3).Any(slot => (byte)(commands >> (8 * slot)) == draw) &&
            vitals.JunctionLearnedAbilities(rinoa).Contains(draw) &&
            Apply(new(PlayerActionKind.SetJunctionCommand, rinoa, Text: FormattableString.Invariant($"{draw}"), Quantity: available)).Accepted;

        bool Transfer(int guardian, int from, int to) => (vitals.Records[from].Junction.GuardianForces & 1 << guardian) != 0 &&
            Apply(new(PlayerActionKind.ReassignGuardianForce, to, Text: FormattableString.Invariant($"{guardian}"), Quantity: from)).Accepted;
    }

    private bool TryEquipStrategicPrisonPassive(NativeCharacterVitals vitals, int row, int ability, int replace)
    {
        if (!vitals.JunctionLearnedAbilities(row).Contains(ability))
        {
            return false;
        }
        uint equipped = vitals.Records[row].Junction.Abilities;
        int[] slots = Enumerable.Range(0, vitals.JunctionAbilitySlots(row)).ToArray();
        if (slots.Any(slot => (byte)(equipped >> (slot * 8)) == ability))
        {
            return false;
        }
        int destination = slots.FirstOrDefault(slot => (byte)(equipped >> (slot * 8)) == replace, -1);
        return destination >= 0 && Apply(new(PlayerActionKind.SetJunctionAbility, row, Text: FormattableString.Invariant($"{ability}"), Quantity: destination)).Accepted;
    }
}
