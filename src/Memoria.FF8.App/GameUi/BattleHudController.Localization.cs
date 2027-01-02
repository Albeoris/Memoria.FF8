using Memoria.FF8.Runtime;
using Memoria.FF8.Resources.Localization;

namespace Memoria.FF8.GameUi;

public sealed partial class BattleHudController
{
    private Func<BattleActionDefinition, string>? localizedActionName;
    private LocalizationBattlePresentation? battleLocalization;
    private Func<int, string, string>? localizedCommandName;
    private Func<BattleEvent, string>? localizedBattleMessage;
    private Func<BattleEvent, BoundLocalizationText?>? boundBattleMessage;
    private Func<string, string, string>? localizeSystemText;
    private Func<int, string, string>? localizeGlobalMessage;
    private readonly Dictionary<(int Command, string Original), string> formattedCommandLabels = [];
    private long formattedCommandLabelGeneration;

    internal string SystemText(string id, string original) => localizeSystemText?.Invoke(id, original) ?? original;

    internal string FormatSystemText(string id, string original, params object?[] arguments) => Memoria.FF8.Resources.Localization.SystemTextCatalog.Format(SystemText(id, original), original, arguments);

    internal void ConfigureLocalization(LocalizationBattlePresentation presentation)
    {
        localizedActionName = presentation.ActionName;
        battleLocalization = presentation;
        resistanceRows.Clear();
        formattedCommandLabels.Clear();
        localizedCommandName = presentation.CommandName;
        localizedBattleMessage = presentation.Message;
        boundBattleMessage = presentation.BoundMessage;
        localizeSystemText = presentation.SystemText;
        localizeGlobalMessage = presentation.GlobalMessage;
    }

    private string FormatCommandLabel(int command, string original)
    {
        if (LocalizationTextTrace.Enabled)
        {
            return FormatBattleText(localizedCommandName?.Invoke(command, original) ?? original);
        }
        long generation = battleLocalization?.CatalogGeneration ?? 0;
        if (formattedCommandLabelGeneration != generation)
        {
            formattedCommandLabels.Clear();
            formattedCommandLabelGeneration = generation;
        }
        var key = (command, original);
        if (formattedCommandLabels.TryGetValue(key, out string? formatted))
        {
            return formatted;
        }
        string encoded = localizedCommandName?.Invoke(command, original) ?? original;
        formatted = FormatBattleText(encoded);
        // Character names and button prompts are resolved from the current battle and input settings.
        if (!encoded.Contains("{Char", StringComparison.Ordinal) && !encoded.Contains("{Name", StringComparison.Ordinal) && !encoded.Contains("{Key", StringComparison.Ordinal))
        {
            formattedCommandLabels.Add(key, formatted);
        }
        return formatted;
    }

    internal string CombatantDisplayName(BattleCombatant actor)
    {
        if (actor.MagicPoints is not null)
        {
            return actor.Name;
        }
        string name = battleLocalization?.CombatantName(actor) ?? actor.Name;
        return !actor.IsPlayer && name.Contains('{') ? FormatBattleText(name) : name;
    }
}
