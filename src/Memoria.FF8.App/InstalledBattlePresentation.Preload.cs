using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class InstalledBattlePresentation
{
    internal static IReadOnlySet<int> PrepareActionResources(BattleSession battle, BattleDefinition definition, GameAssets game)
    {
        (ushort Binding, bool PrepareGuardianAtlas)[] effects = SelectEntryEffects(battle, definition).Where(entry => entry.Effect != 0)
            .Select(entry => (NativeBattleOriginalEffects.Select(entry.Effect, definition.NativeEffectCatalog).Binding.Effect, entry.PrepareGuardianAtlas)).ToArray();
        game.PrepareBattleEffectBindings(effects.Select(entry => entry.Binding));
        HashSet<int> guardianAtlases = effects.Where(entry => entry.PrepareGuardianAtlas).Select(entry => NativeBattleEffectIdentity.IndexFromBindingEffect(entry.Binding)).ToHashSet();
        if (SelectOdinEntryAtlas(battle, definition) is int odin)
        {
            guardianAtlases.Add(odin);
        }
        return guardianAtlases;
    }

    internal static bool HasEligibleGuardianTextureActions(BattleSession battle)
    {
        BattleDefinition definition = battle.ReadDefinition();
        return SelectOdinEntryAtlas(battle, definition).HasValue || SelectEntryEffects(battle, definition).Any(entry => entry.Effect != 0 && entry.PrepareGuardianAtlas);
    }

    private static int? SelectOdinEntryAtlas(BattleSession battle, BattleDefinition definition)
    {
        if (battle.FindOdinEffectForPreparation() != NativeBattleEffect187Profile.Effect || definition.NativeEffectCatalog.IsDefaultOrEmpty)
        {
            return null;
        }
        NativeBattleEffectBinding binding = NativeBattleOriginalEffects.Select(NativeBattleEffect187Profile.Effect, definition.NativeEffectCatalog).Binding;
        return binding is { Effect: NativeBattleEffect187Profile.Effect, Entry: NativeBattleEffect187Profile.Entry, Initializer: NativeBattleEffect187Profile.Initializer }
            ? NativeBattleEffectIdentity.IndexFromBindingEffect(binding.Effect) : null;
    }

    private static IEnumerable<(ushort Effect, bool PrepareGuardianAtlas)> SelectEntryEffects(BattleSession battle, BattleDefinition definition)
    {
        BattleCombatant[] party = battle.Combatants.Where(actor => actor.IsPlayer && actor.IsActive).ToArray();
        BattleCombatant[] guardianCommandOwners = party.Where(actor => actor.Abilities.Contains(BattleAbility.GuardianForce)).ToArray();
        HashSet<int> spells = [];
        if (party.Any(actor => actor.Abilities.Contains(BattleAbility.Draw)))
        {
            yield return (BattleSession.NativeDrawStockEffect, false);
            foreach (BattleCombatant enemy in battle.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive))
            {
                spells.UnionWith(enemy.DrawSpells.Select(spell => spell.Id));
            }
        }
        foreach (BattleActionDefinition action in definition.ActionDefinitions)
        {
            if (action is { Ability: BattleAbility.GuardianForce, Available: true, NativeAction: { } native } && party.Any(actor => battle.CanSelectExpandedGuardianForce(actor.Id, action.Id)))
            {
                yield return (native.MagicId, guardianCommandOwners.Any(actor => battle.CanSelectExpandedGuardianForce(actor.Id, action.Id)));
            }
        }
        if (party.Any(actor => actor.Abilities.Contains(BattleAbility.Item)) && battle.FindChocoboItemEffectForPreparation() is ushort chocoboEffect)
        {
            yield return (chocoboEffect, true);
        }
        foreach (BattleCombatant caster in party.Where(actor => actor.Abilities.Contains(BattleAbility.Magic)))
        {
            spells.UnionWith(caster.MagicStocks.Select(stock => stock.Id));
        }
        foreach (BattleActionDefinition action in definition.ActionDefinitions)
        {
            if (action is { Ability: BattleAbility.Magic, Available: true, NativeAction: { } native } && spells.Contains(action.Id))
            {
                yield return (native.MagicId, false);
            }
        }
    }
}
