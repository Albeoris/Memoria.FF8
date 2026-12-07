using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private NativeTutorialPlayer? displayedTutorial;
    private MenuController? tutorialParentMenu;
    private bool nativeTutorialBrowserOpen;
    private double tutorialSeconds;
    private (ResourceService? Owner, NativeTutorialMenuCatalogs Catalogs)? nativeTutorialMenuCatalogs;

    private void ConnectNativeTutorialUi(MenuController menu)
    {
        ResourceService? owner = resourceHost?.Resources;
        if (nativeTutorialMenuCatalogs is not { } connected || !ReferenceEquals(connected.Owner, owner))
        {
            // The installed lesson data has the original source contract. Session callbacks are rebound below.
            using GameAssets assets = new(options.GameDirectory);
            connected = (owner, assets.ReadNativeTutorialMenuCatalogs());
            nativeTutorialMenuCatalogs = connected;
        }
        if (resourceHost is not null)
        {
            LocalizationBattlePresentation localization = new(resourceHost.Resources);
            menu.ConfigureNativeTutorialLocalization(localization.Table, localization.BoundTable);
            string occurrenceScope = Guid.NewGuid().ToString("N");
            menu.TutorialDialoguePresented += (binding, channel, id, rendered) => ObserveBoundAuthoringDialogue(binding, channel, occurrenceScope + ":" + id, rendered);
        }
        menu.ConnectNativeTutorials(connected.Catalogs.Demos, connected.Catalogs.Browser, () => events?.Scene.UnlockedTutorials ?? new SortedSet<int>(), id =>
        {
            world ??= CreateWorld();
            world.BeginMenuTutorial(id);
        });
        menu.ConnectNativeTutorialExam(connected.Catalogs.Exam, session, () => resourceHost?.GameplayPolicy.MenuRules ?? NativeMenuRules.Original, rules =>
        {
            if (events is not null)
            {
                rules.ApplyInformationUnlocks(events.Scene.UnlockedTutorials);
            }
        });
    }

    private bool UpdateNativeTutorialUi(TimeSpan elapsed, InputFrame input)
    {
        if (world is null)
        {
            return false;
        }
        if (!options.ControlStep && events is not null && (events.Scene.NativeTutorial is not null || events.Scene.NativeMenuTutorial is not null))
        {
            events.ObserveNativeMenuButtons(keyboard.HeldFieldButtons);
        }
        NativeTutorialPlayer? current = world.Tutorial;
        if (current is not null)
        {
            PresentTutorial(current);
            current.Menu.PrepareViewport(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
            PlayerActionKind pressed = input.Cancel || keyboard.UiCancelRequested ? PlayerActionKind.Cancel : input.Confirm || keyboard.UiConfirmRequested ? PlayerActionKind.Confirm : PlayerActionKind.Wait;
            if (pressed != PlayerActionKind.Wait && current.WaitingForInput)
            {
                ApplyTutorialInput(new PlayerAction(pressed));
            }
            tutorialSeconds += options.ControlStep ? 0 : elapsed.TotalSeconds;
            while (tutorialSeconds + 1e-9 >= 1d / NativeTutorialPlayer.CallbacksPerSecond && displayedTutorial is not null)
            {
                tutorialSeconds -= 1d / NativeTutorialPlayer.CallbacksPerSecond;
                ApplyTutorialInput(new PlayerAction(PlayerActionKind.Wait));
            }
            SynchronizeUiMoviePause();
            return true;
        }
        RestoreTutorialParent();
        if (events?.Scene.NativeTutorial is { TutorialId: null })
        {
            if (!nativeTutorialBrowserOpen)
            {
                gameMenus!.Open("tutorial");
                nativeTutorialBrowserOpen = true;
            }
            else if (!gameMenus!.IsOpen)
            {
                world.Apply(new PlayerAction(PlayerActionKind.Cancel));
                nativeTutorialBrowserOpen = false;
                drainUiButtons = true;
                fieldSeconds = 0;
                return true;
            }
        }
        return false;
    }

    private void PresentTutorial(NativeTutorialPlayer current)
    {
        if (ReferenceEquals(displayedTutorial, current))
        {
            current.RefreshPresentation();
            return;
        }
        if (tutorialParentMenu is null && events?.Scene.NativeMenuTutorial is { } menuRequest)
        {
            if (!gameMenus!.IsOpen || gameMenus.ScreenId != "tutorial-native-online-help")
            {
                gameMenus.Open("tutorial");
                gameMenus.Push("tutorial-native-online-help");
            }
            gameMenus.SelectEntry("tutorial-native-online-help", $"tutorial-{menuRequest.TutorialId}");
            nativeTutorialBrowserOpen = events.Scene.NativeTutorial is { TutorialId: null };
        }
        tutorialParentMenu ??= gameMenus;
        displayedTutorial = current;
        gameMenus = current.Menu;
        if (resourceHost is not null)
        {
            LocalizationBattlePresentation localization = new(resourceHost.Resources);
            gameMenus.ConfigureNativeTutorialLocalization(localization.Table, localization.BoundTable);
            string occurrenceScope = Guid.NewGuid().ToString("N");
            gameMenus.TutorialDialoguePresented += (binding, channel, id, rendered) => ObserveBoundAuthoringDialogue(binding, channel, occurrenceScope + ":" + id, rendered);
            gameMenus.ConnectLocalizationText(resourceHost.Resources.Localize, () => resourceHost.EffectiveContentLanguage);
        }
        gameMenus.ConnectReadOnlyTutorialControls(() => keyboard.Profile, () => keyboard.ControllerPresentation, () => keyboard.LastInputDevice);
        current.RefreshPresentation();
        gameMenus.SoundRequested += sound => fieldAudio?.PlayUiSound(sound);
        tutorialSeconds = 0;
    }

    private void ApplyTutorialInput(PlayerAction action)
    {
        NativeTutorialPlayer player = displayedTutorial ?? world!.Tutorial ?? throw new InvalidOperationException("No tutorial owns this input.");
        world!.Apply(action);
        if (player.IsComplete)
        {
            RestoreTutorialParent();
            drainUiButtons = true;
            fieldSeconds = 0;
        }
    }

    private void RestoreTutorialParent()
    {
        if (tutorialParentMenu is null)
        {
            return;
        }
        gameMenus = tutorialParentMenu;
        gameMenus.Presentation = uiPreferences.MenuPresentation;
        tutorialParentMenu = null;
        displayedTutorial = null;
        tutorialSeconds = 0;
        gameMenus.InvalidateLiveData();
    }
}
