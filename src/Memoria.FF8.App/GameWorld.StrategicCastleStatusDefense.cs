using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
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
