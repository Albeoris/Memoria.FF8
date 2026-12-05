using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class InstalledBattlePresentation
{
    internal static void PrepareActionResources(BattleSession battle, BattleDefinition definition, GameAssets game)
    {
        game.PrepareBattleEffectBindings(SelectEntryEffects(battle, definition).Where(effect => effect != 0).Select(effect => NativeBattleOriginalEffects.Select(effect, definition.NativeEffectCatalog).Binding.Effect));
    }

    private static IEnumerable<ushort> SelectEntryEffects(BattleSession battle, BattleDefinition definition)
    {
        BattleCombatant[] party = battle.Combatants.Where(actor => actor.IsPlayer && actor.IsActive).ToArray();
        HashSet<int> spells = [];
        if (party.Any(actor => actor.Abilities.Contains(BattleAbility.Draw)))
        {
            yield return BattleSession.NativeDrawStockEffect;
            foreach (BattleCombatant enemy in battle.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive))
            {
                spells.UnionWith(enemy.DrawSpells.Select(spell => spell.Id));
            }
        }
        foreach (BattleActionDefinition action in definition.ActionDefinitions)
        {
            if (action is { Ability: BattleAbility.GuardianForce, Available: true, NativeAction: { } native } &&
                party.Any(actor => battle.CanSelectExpandedGuardianForce(actor.Id, action.Id)))
            {
                yield return native.MagicId;
            }
        }
        foreach (BattleCombatant caster in party.Where(actor => actor.Abilities.Contains(BattleAbility.Magic)))
        {
            spells.UnionWith(caster.MagicStocks.Select(stock => stock.Id));
        }
        foreach (BattleActionDefinition action in definition.ActionDefinitions)
        {
            if (action is { Ability: BattleAbility.Magic, Available: true, NativeAction: { } native } && spells.Contains(action.Id))
            {
                yield return native.MagicId;
            }
        }
    }
}
