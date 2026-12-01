using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private bool IsDebugDrilldownScreen => ScreenId is "debug-gameplay-rules" or "debug-gameplay-number" or "debug-names" or "debug-policy-confirm" or "debug-gallery" or "debug-autoplay" or "autoplay-replace-confirm" or "debug-shortcuts" or "debug-quit" or "title-exit"
        || _developerControls && ScreenId is "config-keyboard-choice" or "config-controller-choice" or "config-controls-reset" or "config-controls-conflict";

    private UiElement BuildDebugDrilldownWorkspace()
    {
        if (ScreenId == "debug-gameplay-rules")
        {
            return BuildGameplayTuning();
        }
        if (ScreenId == "debug-gameplay-number")
        {
            return BuildGameplayNumber();
        }
        if (ScreenId is "debug-policy-confirm" or "autoplay-replace-confirm" or "title-exit" or "config-controls-reset" or "config-controls-conflict")
        {
            return BuildSettingsReview();
        }

        IReadOnlyList<MenuEntry> entries = Entries;
        var rows = SettingsStack("debug-drilldown-commands");
        for (int index = 0; index < entries.Count; index++)
        {
            MenuEntry entry = entries[index];
            if (ScreenId == "debug-shortcuts" && entry.Action is { Kind: "controls-select" } binding && Enum.TryParse(entry.Id, out ControlAction action))
            {
                rows.Children.Add(BuildSettingsActionRow(entry, index, ControlsBindingText(action, _controlsDevice) + " ›", () => OpenBindingOptions(binding)));
            }
            else
            {
                rows.Children.Add(BuildSettingsActionRow(entry, index, entry.Destination is null ? "" : "›"));
            }
        }
        if (entries.Count == 0)
        {
            rows.Children.Add(Label(SystemText("debug.scope.unavailable", "Unavailable in this scene."), 19, UiTextFlow.Wrap));
        }

        var detailRows = SettingsStack("debug-drilldown-state");
        MenuEntry? selected = SelectedEntry;
        if (ScreenId == "debug-shortcuts" && selected?.Action is { Kind: "controls-select" } selectedBinding)
        {
            SettingsAction action = BindingSettingsAction(selectedBinding);
            settingsActions = [action];
            detailRows.Children.Add(SettingsCommand("settings-preview-binding-options", action.Label, action.Invoke));
        }
        foreach (string line in CurrentScreen.Details(this).Where(line => !string.IsNullOrWhiteSpace(line) && line != selected?.Help))
        {
            detailRows.Children.Add(Label(line, 16, UiTextFlow.Wrap));
        }
        string? scope = ScreenId switch
        {
            "debug-names" => SystemText("debug.scope.game", "Current game. Save normally to keep changes."),
            "debug-shortcuts" => SystemText("debug.scope.profile", "Developer bindings in this control profile."),
            "debug-gallery" => SystemText("debug.scope.gallery", "Sample data. Edits apply only inside the gallery."),
            _ => selected is { Enabled: false } ? selected.DisabledReason : null
        };
        string summary = selected?.Help ?? CurrentScreen.Help;
        if (Message.Length > 0)
        {
            summary = Message + "\n" + summary;
        }
        UiElement inspector = BuildSettingsInspector(selected?.Label ?? CurrentScreen.Title, summary, scope, detailRows);
        return BuildSettingsWorkspace(new UiElement { Visible = false }, BuildSettingsPaneScroll("content", rows), inspector);
    }

    private string DebugNameCategory(string category) => category switch
    {
        "Character" => SystemText("guardian.category.character", "Character"),
        "GF" => "GF",
        "Guardian Force" => SystemText("debug.names.guardian-force", "Guardian Force"),
        _ => SystemText("debug.names.other", "Other names")
    };
}
