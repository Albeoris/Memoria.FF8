using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private const int PrisonMedicineLearner = 6;
    private const int PrisonMedicineRefinement = 105;
    private const int PrisonHighMedicineRefinement = 114;
    private const int PrisonAutoPotion = 74;

    internal bool CanPrepareStrategicPrisonMedicine() => session.State.CharacterVitals is { } vitals &&
        vitals.GetBattlePartyRows(EffectiveBattleAllyCount).Contains((byte)0) &&
        vitals.JunctionLearnedAbilities(0).Contains(PrisonAutoPotion) &&
        (HasPrisonAutoPotion(vitals) || PrisonAutoPotionSlot(vitals) >= 0) &&
        vitals.GuardianForces[PrisonMedicineLearner].HitPoints > 0 &&
        vitals.GetBattlePartyRows(EffectiveBattleAllyCount).Any(row => (vitals.Records[row].Junction.GuardianForces & 1 << PrisonMedicineLearner) != 0) &&
        vitals.GuardianForceAbilities(PrisonMedicineLearner).Any(ability => ability.Ability == PrisonMedicineRefinement) &&
        assets.ReadNativeRefinementDefinitions().LearnedAbilities(vitals).Contains(PrisonHighMedicineRefinement) &&
        HasStrategicPrisonMedicineIngredients(session.State.Economy);

    internal static bool HasStrategicPrisonMedicineIngredients(NativeEconomy? economy)
    {
        int Stock(int id) => economy?.Items.FirstOrDefault(stock => stock.ItemId == id)?.Count ?? 0;
        return Stock(3) + 3 * Stock(4) + 9 * Stock(5) + 6 * Stock(70) + 2 * Stock(113) >= 13;
    }

    internal bool HasStrategicPrisonMedicine() => session.State.CharacterVitals is { } vitals && HasPrisonAutoPotion(vitals) &&
        PrisonMedicineStock(3) > 0 && PrisonMedicineStock(4) > 0 && PrisonMedicineStock(5) > 0;

    internal bool TryPrepareStrategicPrisonMedicine()
    {
        if (HasPendingBattle || session.InputConfiguration?.CommandSeals != NativeCommandSeal.None || !CanPrepareStrategicPrisonMedicine() ||
            session.State.CharacterVitals is not { } vitals || session.State.Economy is not { } economy ||
            (session.State.Scene == SceneKind.WorldMap ? WorldScene is not { CurrentDialogue: null, State.DrawPoint: null } : !Events.CanOpenFieldMenu))
        {
            return false;
        }
        NativeGuardianForceVital learner = vitals.GuardianForces[PrisonMedicineLearner];
        if (!learner.HasLearnedAbility(PrisonMedicineRefinement))
        {
            return learner.Learning != PrisonMedicineRefinement &&
                Apply(new(PlayerActionKind.SelectGuardianForceLearning, PrisonMedicineLearner, Text: FormattableString.Invariant($"{PrisonMedicineRefinement}"))).Accepted;
        }
        if (PrisonMedicineStock(5) == 0)
        {
            return Refine(PrisonHighMedicineRefinement, 4, 5, 1) ||
                Refine(PrisonHighMedicineRefinement, 3, 4, 3 - PrisonMedicineStock(4)) || Replenish(3);
        }
        if (PrisonMedicineStock(4) == 0)
        {
            return Refine(PrisonHighMedicineRefinement, 3, 4, 1) || Replenish(3);
        }
        if (PrisonMedicineStock(3) == 0)
        {
            return Replenish(1);
        }
        if (HasPrisonAutoPotion(vitals))
        {
            return false;
        }
        int slot = PrisonAutoPotionSlot(vitals);
        return slot >= 0 && Apply(new(PlayerActionKind.SetJunctionAbility, 0, Text: FormattableString.Invariant($"{PrisonAutoPotion}"), Quantity: slot)).Accepted;

        bool Replenish(int count) =>
            Refine(PrisonMedicineRefinement, 70, 3, (Math.Max(0, count - PrisonMedicineStock(3)) + 5) / 6) ||
            Refine(PrisonMedicineRefinement, 113, 3, (Math.Max(0, count - PrisonMedicineStock(3)) + 1) / 2);

        bool Refine(int ability, int ingredient, int output, int maximum)
        {
            var definitions = assets.ReadNativeRefinementDefinitions();
            int recipe = definitions.FindRecipeIndex(ability, ingredient);
            if (maximum <= 0 || recipe < 0 || definitions.Recipe(ability, recipe)?.Output != output)
            {
                return false;
            }
            int batches = Math.Min(maximum, definitions.MaximumBatches(vitals, economy, session.State.CardInventory, ability, recipe, 0, requireLearnedGuardianLevel: GameplayPolicy.MenuRules.RequireLearnedGuardianRefinementLevel));
            return batches > 0 && Apply(new(PlayerActionKind.RefineItems, ability, Text: FormattableString.Invariant($"{recipe}:0"), Quantity: batches)).Accepted;
        }
    }

    private int PrisonMedicineStock(int item) => session.State.Economy?.Items.FirstOrDefault(stock => stock.ItemId == item)?.Count ?? 0;

    private static int PrisonAutoPotionSlot(NativeCharacterVitals vitals) =>
        Enumerable.Range(0, vitals.JunctionAbilitySlots(0)).OrderBy(index => (byte)(vitals.Records[0].Junction.Abilities >> (8 * index)))
            .FirstOrDefault(index => (byte)(vitals.Records[0].Junction.Abilities >> (8 * index)) is 0 or 42, -1);

    private static bool HasPrisonAutoPotion(NativeCharacterVitals vitals) =>
        Enumerable.Range(0, vitals.JunctionAbilitySlots(0)).Any(index => (byte)(vitals.Records[0].Junction.Abilities >> (index * 8)) == PrisonAutoPotion);
}
