using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private const int BattlePolicyDebugCommand = 4;
    private const int RandomEncountersDebugCommand = 5;
    private const int PerformanceTraceDebugCommand = 6;
    private const int GuardianForceResetDebugCommand = 7;
    private static readonly int[][] DebugFamilies = [[0, 1, GuardianForceResetDebugCommand], [4, 5], [2], [3, 6]];
    private int debugFamily;
    private IEnumerable<int> DebugCommands => DebugFamilies[debugFamily].Where(index => index switch
    {
        PerformanceTraceDebugCommand => PerformanceTraceRequested is not null,
        GuardianForceResetDebugCommand => HasActiveGuestMenu,
        _ => true
    });
    public event Action? PerformanceTraceRequested;
    private UiView? debugView;
    private bool debugPointerPressed;
    private bool debugNavigationOpen;
    private bool debugInspectorOpen;
    private float debugInspectorOffset;
    private UiScrollPanel? debugInspectorScroll;
    private MenuController? guardianForceResetMenu;

    internal CrossoverMappingMenu CreateMappingMenu(string ff8Directory, KeyboardState keys, MouseState mouse)
    {
        GameplaySaveCharacters? characters = suspendedGuests.HasPayload ? suspendedGuests.Read().Characters : null;
        return new CrossoverMappingMenu(device, installation, ff8Directory, envelope.Mappings, keys, mouse, dialogueText!, dialogueCanvas!, SharedTheme, SessionGame.Ff8, characters?.Records, characters?.ExtendedRosterEnabled ?? false,
            () => PresentationPreferences.TextScale / 100f * PresentationPreferences.UiFontSize / 24f, DebugText);
    }

    private UiTheme SharedTheme()
    {
        UiPreferences preferences = PresentationPreferences;
        return dialogueTheme?.Invoke() ?? standaloneMenuTheme.Resolve(preferences);
    }

    private string DebugText(string key, string fallback) => SystemTextCatalog.Translate(localizeSystemText, key, fallback, systemTextLanguage?.Invoke());

    private string DebugValue(string key, string fallback, string value) => SystemTextCatalog.Format(DebugText(key, fallback), fallback, value);

    private bool DebugCommandEnabled(int index) => index switch
    {
        0 => CanSave,
        1 => CanSave && envelope.Ff8Payload is { Length: > 0 },
        2 => true,
        3 or BattlePolicyDebugCommand or RandomEncountersDebugCommand => !IsTitle,
        PerformanceTraceDebugCommand => PerformanceTraceRequested is not null,
        GuardianForceResetDebugCommand => CanResetGuestGuardianProgress,
        _ => false
    };

    private (string Title, string Help) DebugCommandText(int index) => index switch
    {
        0 => (DebugText("debug.ff7.save", "Save"), DebugText("debug.ff7.save.help", "Save the current session where the game allows saving.")),
        1 => (DebugText("debug.ff7.switch.ff8", "Switch world: FFVIII"), DebugText("debug.ff7.switch.help", "Continue the suspended FFVIII game from a valid save location.")),
        2 => (DebugValue("debug.ff7.dialogue", "Dialogue presentation · {0}", UseNativeDialogue ? DebugText("debug.ff7.dialogue.original", "Original FFVII") : DebugText("debug.ff7.dialogue.common", "Common")), DebugText("debug.ff7.dialogue.help", "Choose which interface presents FFVII dialogue.")),
        3 => (DebugValue("debug.ff7.automation", "Auto-play · {0}", autoPlay?.Running == true && !autoPlay.Paused ? DebugText("debug.ff7.pause", "Pause") : DebugText("debug.ff7.start", "Start")), DebugText("debug.ff7.automation.help", "Start or pause automation for the current game.")),
        BattlePolicyDebugCommand => (DebugValue("debug.ff7.battle.policy", "Battle policy · {0}", Session?.Progress.FullCombatEnabled == true ? DebugText("debug.ff7.battle.full", "Full combat") : DebugText("debug.ff7.battle.automatic", "Instant victory")), DebugText("debug.ff7.battle.policy.help", "Choose how the next encounter runs in the current game. This also applies in Config.")),
        RandomEncountersDebugCommand => (DebugValue("debug.ff7.battle.encounters", "Random encounters · {0}", Session?.Progress.RandomEncountersEnabled == false ? DebugText("debug.addactor.value.off", "Off") : DebugText("debug.addactor.value.on", "On")), DebugText("debug.ff7.battle.encounters.help", "Set native random encounters for the current game. Scripted battles remain enabled.")),
        PerformanceTraceDebugCommand => (DebugText("debug.fps-trace.start", "Start FPS trace"), DebugText("debug.fps-trace.help", "Record frame timings. Press F2 to stop and prepare a GitHub report.")),
        GuardianForceResetDebugCommand => (DebugText("debug.gf-reset.title", MenuController.GuardianForceResetTitle), DebugText("debug.gf-reset.help", MenuController.GuardianForceResetHelp)),
        _ => (DebugText("debug.room.title", "Debug Room"), DebugText("debug.ff7.navigation.help", "Choose a section, then select an action. Use Left and Right to switch sections."))
    };

    private string DebugUnavailableReason(int index) => index switch
    {
        0 => DebugText("debug.ff7.save.unavailable", "Saving is unavailable here."),
        1 when envelope.Ff8Payload is not { Length: > 0 } => DebugText("debug.ff7.switch.unavailable", "There is no suspended FFVIII game."),
        1 => DebugText("debug.ff7.switch.boundary", "Switch worlds from a place where saving is allowed."),
        3 or BattlePolicyDebugCommand or RandomEncountersDebugCommand => DebugText("debug.ff7.start-game-first", "Start or continue a game to use this action."),
        GuardianForceResetDebugCommand => DebugText("debug.gf-reset.unavailable", "Guardian Force progress can be reset between encounters."),
        _ => DebugText("debug.scope.unavailable", "Unavailable in this scene.")
    };

    private void SelectDebugFamily(int index)
    {
        debugFamily = (index + DebugFamilies.Length) % DebugFamilies.Length;
        debugSelection = -1;
        debugInspectorOffset = 0;
    }

    private void DrawSharedDebugMenu(Rectangle bounds)
    {
        if (dialogueCanvas is null)
        {
            throw new InvalidOperationException("FFVII debug menus require the shared presentation context.");
        }
        if (guardianForceResetMenu is { IsOpen: true } menu)
        {
            menu.Presentation = PresentationPreferences.MenuPresentation;
            menu.PrepareViewport(bounds.Width, bounds.Height);
            UiView resetView = menu.BuildView();
            resetView.Resize(bounds.Width, bounds.Height);
            dialogueCanvas.Fill(new(0, 0, bounds.Width, bounds.Height), new UiColor(0, 0, 0));
            resetView.Draw(dialogueCanvas, SharedTheme());
            return;
        }
        UiView view = BuildDebugMenuView(bounds.Width, bounds.Height);
        view.Draw(dialogueCanvas, SharedTheme());
        debugView = view;
    }

    private bool CanResetGuestGuardianProgress => Session?.CanUsePlayerMenu == true && battleEntry is null && HasActiveGuestMenu && suspendedGuests.TryRead() is not null;

    private void OpenGuestGuardianForceReset()
    {
        CrossoverSuspendedGuestState owner = suspendedGuests;
        long revision = owner.Revision;
        IReadOnlyDictionary<int, string> names = Ff7CharacterPresentationIdentity.ReadFf8Names(owner.Read().Progression);
        MenuController menu = new(() => new MenuData()) { Presentation = PresentationPreferences.MenuPresentation };
        menu.ConnectPreferences(() => PresentationPreferences);
        ConnectMenuLanguage(menu);
        menu.ConnectReadOnlyTutorialControls(() => sharedInput.Profile, () => sharedInput.ControllerPresentation, () => sharedInput.LastInputDevice);
        menu.ConnectGuardianForceReset(
            () => CanResetGuestGuardianProgress && ReferenceEquals(owner, suspendedGuests) && owner.Revision == revision ? owner.ReadFieldVitals(ReadInstalledGuestFieldVitals, EnsureGuestAssets()) : null,
            id =>
            {
                int subject = GameNames.GuardianForceSubject(id);
                return names.GetValueOrDefault(subject) ?? EnsureGuestMenuCatalog().GuardianForceName(id) ?? GameNames.DefaultName(subject);
            },
            ids =>
            {
                owner.ResetGuardianForceProgress(revision, ids, ReadInstalledGuestFieldVitals(), EnsureGuestAssets());
                revision = owner.Revision;
                guestPlayerMenu?.InvalidateLiveData();
            });
        menu.Open(MenuController.GuardianForceResetScreen);
        guardianForceResetMenu = menu;
        debugPointerPressed = pointerState.LeftButton == ButtonState.Pressed;
        sharedInput.SuppressHeldUiInput();
    }

    internal UiView BuildDebugMenuView(int width, int height, UiPreferences? appearance = null)
    {
        UiPreferences preferences = appearance ?? PresentationPreferences;
        float scale = preferences.TextScale / 100f * preferences.UiFontSize / 24f;
        string[] families =
        [
            DebugText("debug.family.session", "Session"),
            DebugText("debug.family.battle", "Battle"),
            DebugText("debug.family.interface", "Interface and translation"),
            DebugText("debug.family.diagnostics", "Diagnostics")
        ];
        UiStack navigation = new() { Gap = 4, UseMeasuredSizes = true };
        for (int index = 0; index < families.Length; index++)
        {
            int family = index;
            navigation.Children.Add(new UiActionSettingRow
            {
                Id = $"ff7-debug-family-{family}",
                Text = families[index],
                Value = index == debugFamily ? "›" : "",
                FontSize = 17 * scale,
                ContentMeasured = true,
                LabelWidthRatio = 0.9f,
                Click = () =>
                {
                    SelectDebugFamily(family);
                    debugNavigationOpen = false;
                }
            });
        }
        if (debugNavigationOpen)
        {
            navigation.Children.Add(new UiActionSettingRow { Id = "ff7-debug-navigation-back", Text = DebugText("common.back", "Back"), FontSize = 17 * scale, ContentMeasured = true, Click = () => debugNavigationOpen = false });
        }
        UiStack commands = new() { Gap = 6, UseMeasuredSizes = true };
        commands.Children.Add(new UiLabel { Text = families[debugFamily], FontSize = 21 * scale, TextFlow = UiTextFlow.Wrap });
        UiElement? selected = null;
        foreach (int index in DebugCommands)
        {
            (string title, _) = DebugCommandText(index);
            UiActionSettingRow command = new()
            {
                Id = $"ff7-debug-command-{index}",
                Text = title,
                FontSize = 19 * scale,
                ContentMeasured = true,
                LabelWidthRatio = 1,
                LabelLocked = !DebugCommandEnabled(index),
                Click = () =>
                {
                    debugSelection = index;
                    ActivateDebugSelection();
                }
            };
            commands.Children.Add(command);
            if (index == debugSelection && command.Enabled)
            {
                selected = command;
            }
        }
        (string selectedTitle, string help) = DebugCommandText(debugSelection);
        UiStack description = new() { Gap = 12, UseMeasuredSizes = true };
        if (debugInspectorOpen)
        {
            description.Children.Add(new UiActionSettingRow { Id = "ff7-debug-inspector-back", Text = DebugText("common.back", "Back"), FontSize = 17 * scale, ContentMeasured = true, Click = () => debugInspectorOpen = false });
        }
        description.Children.Add(new UiLabel { Text = selectedTitle, FontSize = 22 * scale, TextFlow = UiTextFlow.Wrap });
        description.Children.Add(new UiLabel { Text = help, FontSize = 17 * scale, TextFlow = UiTextFlow.Wrap });
        if (debugSelection >= 0 && !DebugCommandEnabled(debugSelection))
        {
            description.Children.Add(new UiLabel { Text = DebugUnavailableReason(debugSelection), FontSize = 17 * scale, TextFlow = UiTextFlow.Wrap });
        }
        UiPanel inspector = new() { Padding = 12, CaptionHeight = 0 };
        UiScrollPanel detailsScroll = new() { Id = "ff7-debug-inspector-scroll", MeasureContent = true, Focusable = false };
        detailsScroll.Children.Add(description);
        inspector.Children.Add(detailsScroll);

        UiButton sectionButton = new() { Id = "ff7-debug-sections", Text = DebugText("debug.ff7.sections", "Sections"), FontSize = 16 * scale, GridColumn = 1, TextFlow = UiTextFlow.Wrap, Click = () => debugNavigationOpen = !debugNavigationOpen };
        UiButton detailsButton = new() { Id = "ff7-debug-details", Text = DebugText("debug.ff7.details", "Details"), FontSize = 16 * scale, GridColumn = 2, TextFlow = UiTextFlow.Wrap, Click = () => debugInspectorOpen = !debugInspectorOpen };
        UiGrid header = new() { Columns = 3, Gap = 8 };
        header.ColumnDefinitions.Add(UiGridLength.Star(3));
        header.ColumnDefinitions.Add(UiGridLength.Star(1));
        header.ColumnDefinitions.Add(UiGridLength.Star(1));
        header.Children.Add(new UiLabel { Text = DebugText("debug.ff7.title", "Debug Room · FFVII"), FontSize = 22 * scale, TextFlow = UiTextFlow.Wrap });
        header.Children.Add(sectionButton);
        header.Children.Add(detailsButton);
        UiSettingsWorkspace workspace = new()
        {
            Navigation = DebugPanel(navigation),
            Content = DebugPanel(commands),
            Inspector = inspector,
            Header = DebugPanel(header),
            Footer = noticeWindow.Text is { Length: > 0 } notice ? DebugPanel(new UiLabel { Text = notice, FontSize = 17 * scale, TextFlow = UiTextFlow.Wrap }) : new UiElement { Visible = false },
            TextScale = scale,
            NavigationOpen = debugNavigationOpen,
            InspectorOpen = debugInspectorOpen,
            CompactLayoutChanged = (compactNavigation, compactInspector) =>
            {
                sectionButton.Visible = compactNavigation;
                detailsButton.Visible = compactInspector;
            }
        };
        UiElement root = new DebugMenuBackdrop();
        UiPanel surface = new() { DrawBackground = false, Padding = 28, CaptionHeight = 0 };
        surface.Children.Add(workspace);
        root.Children.Add(surface);
        UiView view = new(root) { DesignWidth = 1280, DesignHeight = 720, ViewportMode = UiViewportMode.Expand };
        view.Resize(width, height);
        _ = view.FocusedElement;
        view.Focus(selected);
        detailsScroll.Offset = debugInspectorOffset;
        detailsScroll.OffsetChanged = offset => debugInspectorOffset = offset;
        debugInspectorScroll = detailsScroll;
        return view;
    }

    private static UiPanel DebugPanel(UiElement child)
    {
        UiPanel panel = new() { CaptionHeight = 0, Padding = 12 };
        panel.Children.Add(child);
        return panel;
    }

    private sealed class DebugMenuBackdrop : UiElement
    {
        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            canvas.Fill(Bounds, new UiColor(0, 0, 0));
        }
    }

    private void UpdateDebugPointer()
    {
        if (debugView is null)
        {
            return;
        }
        MouseState mouse = pointerState;
        bool pressed = mouse.LeftButton == ButtonState.Pressed;
        bool clicked = pressed && !debugPointerPressed;
        debugPointerPressed = pressed;
        if (clicked)
        {
            debugView.Resize(device.Viewport.Width, device.Viewport.Height);
            debugView.Pointer(mouse.X, mouse.Y, true);
        }
    }
}
