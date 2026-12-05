using System.Diagnostics;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class InstalledBattlePresentation
{
    internal static void PrepareActionResources(BattleSession battle, BattleDefinition definition, GameAssets game)
    {
        const int maximumBindings = 12;
        long start = Stopwatch.GetTimestamp();
        HashSet<ushort> selected = [];
        foreach (ushort requested in SelectEntryEffects(battle, definition))
        {
            if (selected.Count >= maximumBindings || Stopwatch.GetElapsedTime(start) >= TimeSpan.FromMilliseconds(250))
            {
                break;
            }
            if (requested == 0)
            {
                continue;
            }
            ushort effect = NativeBattleOriginalEffects.Select(requested, definition.NativeEffectCatalog).Binding.Effect;
            if (!selected.Add(effect))
            {
                continue;
            }
            try
            {
                _ = game.ReadBattleEffectBinding(effect);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or ArgumentException)
            {
                // Optional preparation does not own failure for an action the player may never select.
            }
        }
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
