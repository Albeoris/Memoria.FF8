using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private bool ExecuteHardcoreConfirmation(ref MenuAction action)
    {
        if (action.Kind == "hardcore-confirm")
        {
            if (ScreenId != "hardcore-confirm")
            {
                return true;
            }
            Back();
            _liveData = null;
            if (!IsConfigSettingsScreen || !ConfigEntries().Any(entry => entry.Id == "Difficulty" && entry.Enabled))
            {
                return true;
            }
            action = new MenuAction("config", "Difficulty", Value: "Hardcore");
            return false;
        }
        if (action.Kind != "config" || action.SubjectId != "Difficulty" || action.Value != "Hardcore" || ConfigValue("Difficulty") == "Hardcore")
        {
            return false;
        }
        bool newGame = ScreenId == "new-game-options" || IsSettingsTitle?.Invoke() == true;
        string Warning() => newGame ? SystemText("ui.hardcore.new-game.warning", "You can disable Hardcore until Begin. After that it is permanent. These rules will be enabled and locked On:") : SystemText("ui.executehardcoreconfirmation.warning.are.you.sure.this.change.is.permanent.hardcore", "Are you sure? This change is permanent. Hardcore cannot be disabled, and these rules will be enabled and locked On:");
        string[] Rules() => GameplayPreferences.NewGameOptions.Where(option => option.RequiredOnHardcore).Select(option => LocalizeSettingLabel(option.Label, MagicUiText.SettingLabel(option.Label))).ToArray();
        Register(new MenuScreenDefinition
        {
            Id = "hardcore-confirm",
            Title = SystemText("ui.executehardcoreconfirmation.panel.enable.hardcore", "Enable Hardcore?"),
            TitleText = c => c.SystemText("ui.executehardcoreconfirmation.panel.enable.hardcore", "Enable Hardcore?"),
            Help = Warning(),
            HelpText = _ => Warning(),
            Entries = _ =>
            [
                new MenuEntry("no", SystemText("ui.executehardcoreconfirmation.entry.label.no", "No"), SystemText("ui.executehardcoreconfirmation.entry.help.keep.the.current.difficulty.and.rules", "Keep the current difficulty and rules."), Action: new MenuAction("menu-back")),
                new MenuEntry("yes", SystemText("ui.executehardcoreconfirmation.entry.label.yes.enable.hardcore", "Yes, enable Hardcore"), Warning(), Action: new MenuAction("hardcore-confirm"))
            ],
            Details = _ => [Warning(), .. Rules()],
            BuildContent = (menus, root) => root.Children.Add(menus.BuildPlayerSettingsReview())
        });
        Push("hardcore-confirm");
        Select(0, Entries.Count);
        return true;
    }
}
