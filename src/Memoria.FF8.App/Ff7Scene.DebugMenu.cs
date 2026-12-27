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
    private WorldSwitchRequest<Ff7Session>? deferredSwitch;
    private MenuController? debugRoom;
    private bool debugPointerPressed;

    public event Action? PerformanceTraceRequested;

    internal MenuController? ActiveDebugRoom => debugMenu ? debugRoom : null;

    internal CrossoverMappingMenu CreateMappingMenu(string ff8Directory, KeyboardState keys, MouseState mouse)
    {
        GameplaySaveCharacters? characters = suspendedGuests.HasPayload ? suspendedGuests.Read().Characters : null;
        return new CrossoverMappingMenu(device, installation, ff8Directory, envelope.Ff8GuestsInFf7, keys, mouse, dialogueText!, dialogueCanvas!, SharedTheme, SessionGame.Ff8, characters?.Records, characters?.ExtendedRosterEnabled ?? false,
            () => PresentationPreferences.TextScale / 100f * PresentationPreferences.UiFontSize / 24f, DebugText);
    }

    private UiTheme SharedTheme()
    {
        UiPreferences preferences = PresentationPreferences;
        return dialogueTheme?.Invoke() ?? standaloneMenuTheme.Resolve(preferences);
    }

    private string DebugText(string key, string fallback) => SystemTextCatalog.Translate(localizeSystemText, key, fallback, systemTextLanguage?.Invoke());

    private string DebugValue(string key, string fallback, string value) => SystemTextCatalog.Format(DebugText(key, fallback), fallback, value);

    private bool HasGuestGuardianProgress => identityFf8Directory is not null && HasActiveGuestMenu && suspendedGuests.HasPayload;

    private bool HasDebugEncounter => battleEntry is not null || Session?.HasPendingOrActiveBattle == true;

    private bool CanEditGuestGuardianProgress => error is null && Session is { CanCaptureSnapshot: true, ChocoboRace: null, Condor: null, Submarine: null } &&
        HasGuestGuardianProgress && !HasDebugEncounter;

    private void OpenDebugRoom()
    {
        MenuController menu = new(() => new MenuData { SupportedActions = { "ff7-debug-save", "ff7-debug-dialogue", "ff7-debug-automation" } }, ApplyDebugRoomAction)
        {
            ConnectedDebugToolsOnly = true,
            DebugSessionSave = SaveRequested is null ? null : DebugSaveEntry,
            DebugDialoguePresentation = setDialoguePreferences is null ? null : DebugDialogueEntry,
            DebugAutomation = Session is null ? null : DebugAutomationEntry
        };
        menu.ConnectPreferences(() => PresentationPreferences, Session is null ? null : ApplyPlayerMenuAction);
        ConnectMenuControls(menu);

        if (WorldSwitchRequested is not null)
        {
            deferredSwitch ??= new();
            deferredSwitch.Connect(menu, () => Session?.Battle != null ? Session : null,
                () => CanSwitchWorld ? null : DebugText("debug.ff7.switch.boundary", "Switch worlds from a place where saving is allowed."),
                RequestWorldSwitch, notice =>
                {
                    EndDebugRoomPresentation();
                    ShowNotice(notice, 4);
                }, DebugText);
        }
        if (PerformanceTraceRequested is not null)
        {
            menu.PerformanceTraceRequested += () =>
            {
                EndDebugRoomPresentation();
                PerformanceTraceRequested?.Invoke();
            };
        }
        if (HasGuestGuardianProgress)
        {
            ConnectGuestGuardianForceReset(menu);
        }

        menu.Open("debug-room");
        debugRoom = menu;
        debugPointerPressed = pointerState.LeftButton == ButtonState.Pressed;
        noticeWindow.Clear();
        SetAudioPaused(true);
        movie?.Suspend();
    }

    private MenuEntry DebugSaveEntry() => new("save", DebugText("debug.ff7.save", "Save"), DebugText("debug.ff7.save.help", "Save the current session where the game allows saving."), Action: new("ff7-debug-save"), Enabled: CanSave)
    {
        DisabledReason = CanSave ? null : DebugText("debug.ff7.save.unavailable", "Saving is unavailable here.")
    };

    private MenuEntry DebugDialogueEntry() => new("dialogue-presentation",
        DebugValue("debug.ff7.dialogue", "Dialogue presentation · {0}", UseNativeDialogue ? DebugText("debug.ff7.dialogue.original", "Original FFVII") : DebugText("debug.ff7.dialogue.common", "Common")),
        DebugText("debug.ff7.dialogue.help", "Choose which interface presents FFVII dialogue."), Action: new("ff7-debug-dialogue"));

    private MenuEntry DebugAutomationEntry() => new("debug-autoplay",
        DebugValue("debug.ff7.automation", "Auto-play · {0}", AutoPlayRunning && !AutoPlayPaused ? DebugText("debug.ff7.pause", "Pause") : DebugText("debug.ff7.start", "Start")),
        DebugText("debug.ff7.automation.help", "Start or pause automation for the current game."), Action: new("ff7-debug-automation"), Enabled: error is null);

    private void ApplyDebugRoomAction(MenuAction action)
    {
        switch (action.Kind)
        {
            case "ff7-debug-save" when CanSave:
                SaveRequested?.Invoke(Capture());
                break;
            case "ff7-debug-dialogue" when setDialoguePreferences is not null:
                ToggleDialoguePresentation();
                break;
            case "ff7-debug-automation" when Session is not null && error is null:
                ApplyAutoPlayCommand(AutoPlayRunning && !AutoPlayPaused ? "pause" : "start");
                EndDebugRoomPresentation();
                break;
        }
    }

    private void ConnectGuestGuardianForceReset(MenuController menu)
    {
        CrossoverSuspendedGuestState owner = suspendedGuests;
        long revision = owner.Revision;
        IReadOnlyDictionary<int, string>? names = null;
        bool CanEdit() => CanEditGuestGuardianProgress && ReferenceEquals(owner, suspendedGuests) && owner.Revision == revision;

        menu.ConnectGuardianForceReset(
            () => CanEdit() ? owner.ReadFieldVitals(ReadInstalledGuestFieldVitals, EnsureGuestAssets()) : null,
            id =>
            {
                int subject = GameNames.GuardianForceSubject(id);
                names ??= Ff7CharacterPresentationIdentity.ReadFf8Names(owner.Read().Progression);
                return names.GetValueOrDefault(subject) ?? EnsureGuestMenuCatalog().GuardianForceName(id) ?? GameNames.DefaultName(subject);
            },
            ids =>
            {
                if (!CanEdit())
                {
                    throw new InvalidOperationException("The suspended Guardian Force state is no longer available for editing.");
                }
                owner.ResetGuardianForceProgress(revision, ids, ReadInstalledGuestFieldVitals(), EnsureGuestAssets());
                revision = owner.Revision;
                guestPlayerMenu?.InvalidateLiveData();
            },
            CanEdit,
            () => HasDebugEncounter
                ? DebugText("debug.gf-reset.unavailable", "Guardian Force progress can be reset between encounters.")
                : DebugText("debug.scope.unavailable", "Unavailable in this scene."));
    }

    private void UpdateDebugMenu(KeyboardState keys, GamePadState pad)
    {
        MenuController menu = debugRoom!;
        UpdateSharedMenuInput(menu, keys, pad, ref debugPointerPressed);
        if (!menu.IsOpen && ReferenceEquals(debugRoom, menu))
        {
            EndDebugRoomPresentation();
        }
    }

    private void EndDebugRoomPresentation()
    {
        debugRoom?.Close();
        debugRoom = null;
        sharedInput.SuppressHeldUiInput();
        movie?.Resume();
        SetAudioPaused(focusPaused || userPaused || error is not null);
    }

    private void DrawSharedDebugMenu(Rectangle bounds)
    {
        MonoGameUiCanvas canvas = dialogueCanvas ?? throw new InvalidOperationException("FFVII debug menus require the shared presentation context.");
        DrawDebugRoom(canvas, SharedTheme(), bounds.Width, bounds.Height);
    }

    internal void DrawDebugRoom(IUiCanvas canvas, UiTheme theme, int width, int height)
    {
        if (ActiveDebugRoom is not { } menu)
        {
            return;
        }
        canvas.Fill(new(0, 0, width, height), new UiColor(0, 0, 0));
        menu.Presentation = PresentationPreferences.MenuPresentation;
        menu.PrepareViewport(width, height);
        UiView view = menu.BuildView();
        view.Resize(width, height);
        view.Draw(canvas, theme);
    }
}
