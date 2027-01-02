using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public sealed partial class BattleHudController
{
    private readonly Rows<BattleCombatant> partyRows = new();
    private readonly Rows<BattleCommandPresentation> commandRows = new();
    private readonly Rows<BattleAbility> commandAbilities = new();
    private readonly Rows<string> choiceLabels = new();

    // Re-evaluate the live rows on every query. A caller can keep a previous menu across
    // actor changes, so only publish a new read-only list if its contents changed.
    private sealed class Rows<T>
    {
        private readonly List<T> buffer = [];
        private IReadOnlyList<T> published = [];

        public void Clear() => buffer.Clear();
        public void Add(T value) => buffer.Add(value);

        public IReadOnlyList<T> Publish()
        {
            if (!Matches())
            {
                published = Array.AsReadOnly(buffer.ToArray());
            }
            return published;
        }

        private bool Matches()
        {
            if (published.Count != buffer.Count)
            {
                return false;
            }
            for (int i = 0; i < buffer.Count; i++)
            {
                if (!EqualityComparer<T>.Default.Equals(buffer[i], published[i]))
                {
                    return false;
                }
            }
            return true;
        }
    }

    private IReadOnlyList<BattleCombatant> ReadParty()
    {
        partyRows.Clear();
        for (int index = 0; index < session.Combatants.Count; index++)
        {
            BattleCombatant actor = session.Combatants[index];
            if (actor.IsPlayer)
            {
                partyRows.Add(actor);
            }
        }
        return partyRows.Publish();
    }

    private IReadOnlyList<BattleAbility> ReadCommands()
    {
        IReadOnlyList<BattleCommandPresentation> commands = PlayerCommandChoices;
        commandAbilities.Clear();
        for (int index = 0; index < commands.Count; index++)
        {
            commandAbilities.Add(commands[index].Ability);
        }
        return commandAbilities.Publish();
    }

    private IReadOnlyList<string> ReadChoiceLabels()
    {
        choiceLabels.Clear();
        if (ShowingScanCommandPage)
        {
            choiceLabels.Add(ScanCommandLabel);
        }
        else if (SelectingNativeSlots)
        {
            choiceLabels.Add(SystemText("battle.ui.choicelabels.do.over", "Do over"));
            choiceLabels.Add(SystemText("battle.ui.choicelabels.cast", "Cast"));
        }
        else if (SelectingGuardianFormAction)
        {
            choiceLabels.Add(SystemText("battle.ui.choicelabels.summon", "Summon"));
        }
        else if (HasGuardianFormCommands)
        {
            return GuardianFormChoiceLabels;
        }
        else if (NativeDuelChoiceLabels is { } duel)
        {
            return duel;
        }
        else if (SelectingAction)
        {
            IReadOnlyList<BattleActionDefinition> actions = ActionChoices;
            for (int index = 0; index < actions.Count; index++)
            {
                choiceLabels.Add(ChoiceLabel(actions[index]));
            }
        }
        else
        {
            IReadOnlyList<BattleCommandPresentation> commands = PlayerCommandChoices;
            for (int index = 0; index < commands.Count; index++)
            {
                choiceLabels.Add(CommandLabel(commands[index]));
            }
        }
        return choiceLabels.Publish();
    }
}
