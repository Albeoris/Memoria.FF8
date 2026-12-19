using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private MenuController? titleConfigMenu;
    private bool titleConfigPointerPressed;
    private static IEnumerable<string> TitlePreferenceKeys => PlayerPreferenceKeys.Except(["Battle ATB mode", "Battle policy", "Random encounters"]);

    internal void InitializeTitleLanguages()
    {
        if (enemyIntegrationMods is null)
        {
            AttachEnemyIntegration();
        }
        RefreshTitleLanguage();
    }

    private void RefreshTitleLanguage()
    {
        if (!IsTitle || enemyIntegrationMods is null)
        {
            return;
        }
        var selected = Mods.Localization.Ff7Localization.Apply(installation, enemyIntegrationMods.Catalog);
        if (ReferenceEquals(selected, installation))
        {
            return;
        }
        installation = selected;
        menuText = null;
        if (localizeGuestSystemText is not null && guestSystemTextLanguage is not null)
        {
            ConfigureFf7SystemTextLocalization(localizeGuestSystemText, guestSystemTextLanguage);
            if (titleConfigMenu is not null)
            {
                ConnectMenuLanguage(titleConfigMenu);
                titleConfigMenu.InvalidateLiveData();
            }
        }
    }

    private void OpenTitleConfig()
    {
        if (titleConfigMenu is null)
        {
            titleConfigMenu = new(ReadTitleConfigData, ApplyTitleConfigAction) { Ff7Settings = true, MenuCrest = new(UiImageKind.Meteor, 0), IsSettingsTitle = () => true };
            titleConfigMenu.ConnectPreferences(() => PresentationPreferences, ApplyTitleConfigAction);
            if (setDialoguePreferences is { } writePreferences)
            {
                titleConfigMenu.ConnectTitleMusic(ReadTitleMusicTracks, selection => writePreferences((dialoguePreferences?.Invoke() ?? new UiPreferences()) with { Ff7TitleMusic = selection }));
            }
            ConnectMenuControls(titleConfigMenu);
            if (enemyIntegrationMods is not null)
            {
                titleConfigMenu.ConnectFf7Languages(enemyIntegrationMods, installation.Language);
            }
        }
        titleConfigMenu.Presentation = PresentationPreferences.MenuPresentation;
        titleConfigMenu.Open("config");
        sharedInput.SuppressHeldUiInput();
        titleConfigPointerPressed = pointerState.LeftButton == ButtonState.Pressed;
    }

    private MenuData ReadTitleConfigData()
    {
        MenuData data = new();
        titleConfigMenu!.PopulateHostSettingValues(data, TitlePreferenceKeys);
        PopulateQuickSaveRetention(titleConfigMenu, data);
        return data;
    }

    private void ApplyTitleConfigAction(MenuAction action)
    {
        if (action.Kind != "config" || !TitlePreferenceKeys.Contains(action.SubjectId) && !UiPreferences.IsAppearanceSetting(action.SubjectId))
        {
            throw new NotSupportedException("This setting is unavailable in the FFVII title menu.");
        }
        UiPreferences current = dialoguePreferences?.Invoke() ?? new UiPreferences();
        UiPreferences updated = current.WithSetting(action.SubjectId, action.Value);
        if (updated != current)
        {
            (setDialoguePreferences ?? throw new InvalidOperationException("Shared preferences are read-only in this host."))(updated);
            titleConfigMenu!.Presentation = updated.MenuPresentation;
        }
    }

    private bool UpdateTitleConfig(KeyboardState keys, GamePadState pad)
    {
        if (titleConfigMenu?.IsOpen != true)
        {
            return false;
        }
        UpdateSharedMenuInput(titleConfigMenu, keys, pad, ref titleConfigPointerPressed);
        if (!titleConfigMenu.IsOpen)
        {
            sharedInput.SuppressHeldUiInput();
        }
        return true;
    }
}
