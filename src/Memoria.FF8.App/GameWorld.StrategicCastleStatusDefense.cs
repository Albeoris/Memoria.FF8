using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    internal bool TryPrepareStrategicFinalMagic()
    {
        if (session.State.CharacterVitals is not { MagicSystem: { SharedMagicStock: false, Reservations.Length: 0 } } vitals || HasPendingBattle)
        {
            return false;
        }
        byte[] active = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        int[] reserves = Enumerable.Range(0, vitals.Records.Length)
            .Where(row => !active.Contains((byte)row) && vitals.IsMenuCharacterAvailable(row, session.State.WorldControls)).ToArray();
        const int hitPoints = 0;
        const int magicPower = 3;
        foreach (byte row in active)
        {
            foreach (int slot in new[] { hitPoints, magicPower })
            {
                if (vitals.JunctionMagicSlotAvailable(row, slot))
                {
                    continue;
                }
                foreach (int reserve in reserves)
                {
                    int guardian = vitals.Records[reserve].Junction.GuardianForceAssignments.FirstOrDefault(id =>
                        (vitals.GuardianForces[id].Flags & 1) != 0 && vitals.GuardianForces[id].HasLearnedAbility(slot + 1), -1);
                    if (guardian >= 0 && Apply(new(PlayerActionKind.ReassignGuardianForce, row, Text: FormattableString.Invariant($"{guardian}"), Quantity: reserve)).Accepted)
                    {
                        return true;
                    }
                }
            }
        }
        foreach (byte row in active)
        {
            BattleNativePlayerStatRules rules = BattleResources.ReadPlayerNativeStatRules(vitals, row);
            foreach (int slot in new[] { hitPoints, magicPower, 4, 2, 5 })
            {
                if (!vitals.JunctionMagicSlotAvailable(row, slot))
                {
                    continue;
                }
                int current = vitals.Records[row].Junction.MagicJunctions[slot];
                int currentBonus = rules.MagicRecords[current][23 + slot] * vitals.GetMagicCount(row, current);
                NativeMagicStock? strongest = vitals.GetMagicInventory(row)
                    .Where(stock => stock.Count > 0 && stock.SpellId != StrategicAutoPlayParty.ScanSpell && !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[row], stock.SpellId))
                    .OrderByDescending(stock => rules.MagicRecords[stock.SpellId][23 + slot] * stock.Count).FirstOrDefault();
                if (strongest is not null && rules.MagicRecords[strongest.SpellId][23 + slot] * strongest.Count > currentBonus &&
                    Apply(new(PlayerActionKind.ReassignJunctionMagic, row, Text: FormattableString.Invariant($"{strongest.SpellId}"), Quantity: slot)).Accepted)
                {
                    return true;
                }
            }
        }
        return false;
    }

    internal bool TryPrepareStrategicSphinxAttack()
    {
        if (session.State.CharacterVitals is not { MagicSystem: { SharedMagicStock: false, Reservations.Length: 0 } } vitals ||
            !vitals.GetBattlePartyRows(EffectiveBattleAllyCount).Order().SequenceEqual((byte[])[0, 1, 2]) ||
            !vitals.GuardianForces[3].HasLearnedAbility(16) || !vitals.GuardianForces[6].HasLearnedAbility(13))
        {
            return false;
        }

        const int squall = 0;
        const int zell = 1;
        const int irvine = 2;
        const int reflect = 31;
        const int petrify = 42;
        const int zombie = 48;
        byte[] active = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        int[] reserves = Enumerable.Range(0, vitals.Records.Length)
            .Where(row => !active.Contains((byte)row) && vitals.IsMenuCharacterAvailable(row, session.State.WorldControls)).ToArray();
        if (TryMoveSpell(irvine, zell, petrify) || TryMoveSpell(irvine, zell, reflect) || TryMoveSpell(irvine, squall, zombie))
        {
            return true;
        }
        if (vitals.GetMagicCount(zell, petrify) != 100 || vitals.GetMagicCount(zell, reflect) != 100 || vitals.GetMagicCount(squall, zombie) == 0)
        {
            return false;
        }
        if (TryMoveGuardian(6, squall) || TryMoveGuardian(3, zell) || TryMoveGuardian(0, irvine))
        {
            return true;
        }
        if (TryJunction(zell, 15, petrify) || TryJunction(zell, 16, reflect) || TryJunction(squall, 15, zombie))
        {
            return true;
        }
        return active.Any(row => vitals.JunctionMagicSlotAvailable(row, 2) && TryJunction(row, 2, BestStrengthSpell(row)));

        bool TryMoveSpell(int source, int target, int spell)
        {
            int amount = Math.Min(100 - vitals.GetMagicCount(target, spell), vitals.GetMagicCount(source, spell));
            if (amount <= 0)
            {
                return false;
            }
            int capacity = vitals.GetMagicCapacity(target, spell);
            return capacity == 2 ? TryMakeRoomForStrategicMagic(vitals, target, active, reserves) :
                capacity == 0 && Apply(new(PlayerActionKind.TransferMagic, amount, Text: FormattableString.Invariant($"{source}:{spell}:{target}"))).Accepted;
        }

        bool TryMoveGuardian(int guardian, int target)
        {
            int owner = Array.FindIndex(vitals.Records, record => (record.Junction.GuardianForces & 1 << guardian) != 0);
            return owner >= 0 && owner != target &&
                Apply(new(PlayerActionKind.ReassignGuardianForce, target, Text: FormattableString.Invariant($"{guardian}"), Quantity: owner)).Accepted;
        }

        int BestStrengthSpell(int row)
        {
            BattleNativePlayerStatRules rules = BattleResources.ReadPlayerNativeStatRules(vitals, row);
            int current = vitals.Records[row].Junction.MagicJunctions[2];
            return vitals.GetMagicInventory(row)
                .Where(stock => stock.Count > 0 && stock.SpellId != StrategicAutoPlayParty.ScanSpell && stock.SpellId != reflect && stock.SpellId != petrify && stock.SpellId != zombie &&
                    (stock.SpellId == current || !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[row], stock.SpellId)))
                .OrderByDescending(stock => rules.MagicRecords[stock.SpellId][25] * stock.Count)
                .Select(stock => (int)stock.SpellId).FirstOrDefault(current);
        }

        bool TryJunction(int row, int slot, int spell) =>
            spell > 0 && vitals.JunctionMagicSlotAvailable(row, slot) && vitals.Records[row].Junction.MagicJunctions[slot] != spell &&
            Apply(new(PlayerActionKind.ReassignJunctionMagic, row, Text: FormattableString.Invariant($"{spell}"), Quantity: slot)).Accepted;
    }

    internal bool TryPrepareStrategicCastleStatusDefense()
    {
        if (session.State.CharacterVitals is not { MagicSystem: { SharedMagicStock: false, Reservations.Length: 0 } } vitals ||
            session.State.Economy is not { } economy)
        {
            return false;
        }

        const int reflect = 31;
        const int petrify = 42;
        const int zombie = 48;
        const int supportMagicRefinement = 103;
        const int reflectIngredient = 153;
        const int firstStatusDefense = 15;
        const int secondStatusDefense = 16;
        byte[] active = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        int[] reserves = Enumerable.Range(0, vitals.Records.Length)
            .Where(row => !active.Contains((byte)row) && vitals.IsMenuCharacterAvailable(row, session.State.WorldControls)).ToArray();
        int defender = active.Where(row => vitals.JunctionMagicSlotAvailable(row, secondStatusDefense))
            .OrderByDescending(row => vitals.GetMagicCount(row, petrify)).Select(row => (int)row).FirstOrDefault(-1);
        if (defender < 0)
        {
            return false;
        }

        int breakStock = vitals.GetMagicCount(defender, petrify);
        int reflectStock = vitals.GetMagicCount(defender, reflect);
        if (vitals.GetMagicCapacity(defender, reflect) == 2 && TryMakeRoomForStrategicMagic(vitals, defender, active, reserves))
        {
            return true;
        }
        if (TryConsolidateSpell(petrify, breakStock))
        {
            return true;
        }
        if (reflectStock < 100 && economy.Items.Any(item => item.ItemId == reflectIngredient && item.Count > 0))
        {
            NativeRefinementDefinitions definitions = assets.ReadNativeRefinementDefinitions();
            int recipe = definitions.FindRecipeIndex(supportMagicRefinement, reflectIngredient);
            if (recipe >= 0 && definitions.Recipe(supportMagicRefinement, recipe) is { Output: reflect, IngredientCount: 1, OutputCount: 20 })
            {
                int batches = definitions.MaximumBatches(vitals, economy, session.State.CardInventory, supportMagicRefinement, recipe, defender);
                if (batches > 0 && Apply(new(PlayerActionKind.RefineItems, supportMagicRefinement, Text: FormattableString.Invariant($"{recipe}:{defender}"), Quantity: batches)).Accepted)
                {
                    return true;
                }
            }
        }
        if (TryConsolidateSpell(reflect, reflectStock) || TryJunction(defender, firstStatusDefense, petrify) || TryJunction(defender, secondStatusDefense, reflect))
        {
            return true;
        }
        return active.Any(row => row != defender && vitals.JunctionMagicSlotAvailable(row, firstStatusDefense) &&
            TryJunction(row, firstStatusDefense, zombie));

        bool TryConsolidateSpell(int spell, int current)
        {
            if (current >= 100 || vitals.GetMagicCapacity(defender, spell) != 0)
            {
                return false;
            }
            int donor = reserves.FirstOrDefault(row => vitals.GetMagicCount(row, spell) > 0, -1);
            return donor >= 0 && Apply(new(PlayerActionKind.TransferMagic, Math.Min(100 - current, vitals.GetMagicCount(donor, spell)),
                Text: FormattableString.Invariant($"{donor}:{spell}:{defender}"))).Accepted;
        }

        bool TryJunction(int row, int slot, int spell)
        {
            if (vitals.Records[row].Junction.MagicJunctions[slot] == spell || vitals.GetMagicCount(row, spell) == 0)
            {
                return false;
            }
            return Apply(new(PlayerActionKind.ReassignJunctionMagic, row, Text: FormattableString.Invariant($"{spell}"), Quantity: slot)).Accepted;
        }
    }
}
