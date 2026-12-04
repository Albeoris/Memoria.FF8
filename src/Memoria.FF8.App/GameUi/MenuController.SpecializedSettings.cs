using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal bool IsResponsiveSpecializedSettingsScreen => IsLanguageScreen || ScreenId is "font-picker" or "font-search" || IsNewGamePlusScreen || IsAppearanceEditor || IsGuardianForceResetScreen;

    internal UiElement BuildResponsiveSpecializedSettingsScreen()
    {
        if (IsGuardianForceResetScreen)
        {
            return BuildGuardianForceReset();
        }
        if (IsAppearanceEditor)
        {
            return BuildAppearanceEditor();
        }
        if (IsNewGamePlusScreen)
        {
            return BuildNewGamePlus();
        }

        if (IsLanguageScreen)
        {
            return BuildLanguageWorkspace();
        }

        return BuildFontPickerWorkspace();
    }

    private UiElement BuildSpecializedSettingsFooter(MenuEntry? primary = null, string? additionalHint = null)
    {
        UiGrid footer = new() { Gap = 6 };
        footer.RowDefinitions.Add(UiGridLength.Auto);
        footer.ColumnDefinitions.Add(UiGridLength.Star());
        footer.ColumnDefinitions.Add(UiGridLength.Auto);
        string hints = FormatSystemText("settings.specialized.input-hints", "{0} / {1} Move   {2} Select", CurrentBindingText(ControlAction.MoveUp), CurrentBindingText(ControlAction.MoveDown), CurrentBindingText(ControlAction.Confirm));
        if (!string.IsNullOrEmpty(additionalHint))
        {
            hints += "   " + additionalHint;
        }
        Place(footer, Panel(null, Label(hints, 15, UiTextFlow.Wrap)), 0);
        if (primary is not null)
        {
            footer.ColumnDefinitions.Add(UiGridLength.Auto);
            int index = Entries.Count - 1;
            UiButton action = SettingsCommand(primary.Id, primary.Label, () => Activate(index));
            action.FocusChanged = focused => SelectConfigRow(focused, index);
            Place(footer, action, 0, 1);
        }
        string back = FormatSystemText("settings.workspace.back-binding", "{0} Back", CurrentBindingText(ControlAction.Cancel));
        Place(footer, SettingsCommand("settings-back", back, Back), 0, primary is null ? 1 : 2);
        return footer;
    }
}
