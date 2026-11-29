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

    internal string SystemText(string id, string original) => localizeSystemText?.Invoke(id, original) ?? original;

    internal string FormatSystemText(string id, string original, params object?[] arguments) => Memoria.FF8.Resources.Localization.SystemTextCatalog.Format(SystemText(id, original), original, arguments);

    internal void ConfigureLocalization(LocalizationBattlePresentation presentation)
    {
        localizedActionName = presentation.ActionName;
        battleLocalization = presentation;
        resistanceRows.Clear();
        localizedCommandName = presentation.CommandName;
        localizedBattleMessage = presentation.Message;
        boundBattleMessage = presentation.BoundMessage;
        localizeSystemText = presentation.SystemText;
        localizeGlobalMessage = presentation.GlobalMessage;
    }

    internal string CombatantDisplayName(BattleCombatant actor)
    {
        string name = battleLocalization?.CombatantName(actor) ?? actor.Name;
        return !actor.IsPlayer && name.Contains('{') ? FormatBattleText(name) : name;
    }
}
