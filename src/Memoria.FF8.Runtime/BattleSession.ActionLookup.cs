namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    public BattleActionDefinition? GetActionDefinition(BattleAbility ability, int id)
    {
        return installedActions.Find(ability, id) is { } action ? action with { Statuses = action.Statuses?.ToArray() } : null;
    }

    private sealed class InstalledActionCatalog
    {
        private readonly Dictionary<(BattleAbility Ability, int Id), BattleActionDefinition> actions;
        private readonly Dictionary<(byte Command, ushort Id, byte? Crisis), BattleNativeAction?> nativeActions;

        internal InstalledActionCatalog(BattleDefinition definition)
        {
            actions = new(definition.ActionDefinitions.Length);
            foreach (BattleActionDefinition action in definition.ActionDefinitions)
            {
                actions.Add((action.Ability, action.Id), action);
            }
            foreach (BattleCombatantDefinition actor in definition.Combatants.Concat(definition.PartyReplacementCandidates.Values))
            {
                if (actor.MagicPoints is not { } pool)
                {
                    continue;
                }
                foreach ((int slot, int template) in pool.Templates)
                {
                    if (slot <= ushort.MaxValue || (slot & ushort.MaxValue) != template || !pool.Spells.ContainsKey(slot) || Find(BattleAbility.Magic, template) is not { NativeAction: not null } action)
                    {
                        throw new InvalidDataException("A visiting spell must reference an installed spell template.");
                    }
                    actions.TryAdd((BattleAbility.Magic, slot), action with { Id = slot });
                }
            }
            nativeActions = new(definition.NativeActions.Length);
            foreach (BattleNativeAction action in definition.NativeActions)
            {
                var key = (action.Command, action.ActionId, action.CrisisLevel);
                if (!nativeActions.TryAdd(key, action))
                {
                    // Keep the original ambiguity check at the point that selects this native command.
                    nativeActions[key] = null;
                }
            }
        }

        internal BattleActionDefinition? Find(BattleAbility ability, int id) => actions.GetValueOrDefault((ability, id));

        internal BattleNativeAction? FindNative(byte command, ushort id, byte? crisis)
        {
            bool hasOrdinary = nativeActions.TryGetValue((command, id, null), out BattleNativeAction? ordinary);
            if (crisis is not null && nativeActions.TryGetValue((command, id, crisis), out BattleNativeAction? specific))
            {
                return hasOrdinary ? null : specific;
            }
            return ordinary;
        }
    }
}
