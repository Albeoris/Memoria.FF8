using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record BattleEnemyVariantAdmission([property: JsonRequired] BattleEnemyVariantRules Rules, [property: JsonRequired] BattleEnemyVariantRandom InitialRandom, [property: JsonRequired] string PaletteSourceSha256)
{
    public void Validate(int? encounter)
    {
        if (Rules is null || InitialRandom is null || PaletteSourceSha256 is not { Length: 64 } || !PaletteSourceSha256.All(Uri.IsHexDigit) || encounter is not int id)
        {
            throw new InvalidDataException("Enemy variants require an admitted formation, rules and independent random owner.");
        }
        Rules.Validate();
        if (Rules.ExcludedFormations.Contains(id))
        {
            throw new InvalidDataException("The selected enemy variant rule excludes this formation.");
        }
        InitialRandom.Validate();
    }
}

public sealed record BattleEnemyVariantState([property: JsonRequired] BattleEnemyVariantRandom Random, [property: JsonRequired] ImmutableSortedDictionary<int, bool> Selections);

public sealed partial class BattleSession
{
    private BattleEnemyVariantState? enemyVariantState;

    public BattleEnemyVariantState? EnemyVariants => enemyVariantState;

    public bool IsEnemyVariant(int modelId) => enemyVariantState?.Selections.GetValueOrDefault(modelId) == true;

    private BattleEnemyVariantRewards? ReadEnemyVariantRewards(BattleCombatant actor)
    {
        return !actor.IsPlayer && IsEnemyVariant(actor.ModelId) ? definition.EnemyVariantAdmission!.Rules.Rewards : null;
    }

    private void InitializeEnemyVariants()
    {
        if (definition.EnemyVariantAdmission is { } admission)
        {
            enemyVariantState = new(admission.InitialRandom, ImmutableSortedDictionary<int, bool>.Empty);
            foreach (BattleCombatant enemy in enemies.Where(actor => actor.IsActive).OrderBy(actor => actor.Slot!.Value.Position))
            {
                SelectEnemyVariant(enemy.ModelId);
            }
        }
    }

    private void SelectEnemyVariant(int model)
    {
        if (enemyVariantState is not { } state || state.Selections.ContainsKey(model) ||
            definition.EnemyVariantAdmission?.Rules is not { } rules || !rules.EligibleModels.Contains(model))
        {
            return;
        }
        BattleCombatant[] party = allies.Where(actor => actor.Slot.HasValue && actor.IsActive).ToArray();
        double chance = rules.Chance(party.Length == 0 ? 0 : party.Average(actor => actor.Luck));
        BattleEnemyVariantRandom random = state.Random;
        bool selected = rules.ForceEligible;
        if (!selected && chance > 0)
        {
            random = random.DrawPercent(out double sample);
            selected = chance > sample;
        }
        enemyVariantState = new(random, state.Selections.Add(model, selected));
    }

    private void RestoreEnemyVariants(BattleEnemyVariantState? state)
    {
        if (definition.EnemyVariantAdmission is null && state is null)
        {
            return;
        }
        if (definition.EnemyVariantAdmission is not { } admission || state?.Selections is null || state.Random is null ||
            state.Selections.Keys.Any(model => !admission.Rules.EligibleModels.Contains(model)) ||
            enemies.Any(enemy => enemy.IsActive && admission.Rules.EligibleModels.Contains(enemy.ModelId) && !state.Selections.ContainsKey(enemy.ModelId)))
        {
            throw new InvalidDataException("A saved enemy variant selection must belong to its admitted battle and retain each active species result.");
        }
        state.Random.Validate();
        enemyVariantState = state;
    }
}
