using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private MenuController? playerMenu;
    private Ff7KernelTextResources? menuText;
    private readonly Dictionary<int, int> menuPortraits = [];
    private MonoGameUiCanvas? nativePortraitCanvas;
    private Ff7Installation? nativePortraitResources;
    private Action<ControlsProfile>? writeSharedControls;
    private Func<int, int>? previewQuickSaveRetention;
    private Func<int, int, QuickSaveCleanupResult>? commitQuickSaveRetention;
    private bool menuPointerPressed;
    private int menuWheelDelta;
    private bool playerMenuClockChanged;
    private bool pendingPlayerMenuRequest;
    private bool nativePlayerMenuActive;
    private long? storyPlayerMenuRequest;
    private bool IsStoryPlayerMenuPending => Session?.Host.PendingStoryPlayerMenu is not null;
    private static readonly IReadOnlySet<string> PlayerPreferenceKeys = SettingsPlacement.All.Where(setting => setting.Page is "config-graphics" or "config-frame-limits" or "config-audio" or "config-interface" or "config-text" or "config-speed")
        .Select(setting => setting.LegacyKey).Except(["Native field shadows", "Achievement progress", "Native font profile", "Texture filtering", "Turn order", "Turn order position", "ATB gauges"]).Concat(UiPreferences.AutoSaveSettingKeys)
        .Concat(["Battle ATB mode", "Battle policy", "Random encounters"]).ToHashSet(StringComparer.Ordinal);

    internal MenuController? ActivePlayerMenu => titleConfigMenu?.IsOpen == true ? titleConfigMenu : guestPlayerMenu?.IsOpen == true ? guestPlayerMenu : playerMenu?.IsOpen == true ? playerMenu : null;
    internal bool IsPlayerMenuOpen => ActivePlayerMenu is not null;
    private bool CanUsePlayerMenuPhs => Session?.CanUseMenuPhs == true;
    private bool CanSwitchWorld => CanSaveMemoria && WorldSwitchRequested is not null;
    internal Action? CheckWorldSwitchInstallation { get; set; }

    internal void RequestWorldSwitch()
    {
        if (!CanSwitchWorld)
        {
            ShowNotice("Available only where saving is allowed.");
            return;
        }
        try
        {
            CheckWorldSwitchInstallation?.Invoke();
        }
        catch (GameSetupException exception)
        {
            if ((ActiveDebugRoom ?? ActivePlayerMenu) is { } menu)
            {
                menu.PresentActionRejection(exception.MenuMessage);
            }
            else
            {
                ShowNotice(exception.MenuMessage, 8);
            }
            return;
        }
        CombinedSessionSave outgoing = Capture();
        if (IsPlayerMenuOpen)
        {
            ClosePlayerMenu();
        }
        WorldSwitchRequested?.Invoke(outgoing);
    }

    private string WorldMenuHelp(MenuController menu)
    {
        return CanSaveMemoria
            ? menu.SystemText("crossworld.help", "Choose a world and assign visiting characters.")
            : menu.SystemText("debug.ff7.switch.boundary", "Switch worlds from a place where saving is allowed.");
    }

    private void EnsurePlayerMenu()
    {
        if (playerMenu is not null)
        {
            return;
        }
        playerMenu = new(ReadPlayerMenuData, ApplyPlayerMenuAction) { ShowMainScreenTitle = true, MenuCrest = new(UiImageKind.Meteor, 0), Ff7Settings = true };
        playerMenu.HasNewGamePlusLevelRules = () => ReadGuestGameplayDocument()?.NewGamePlus is not null;
        playerMenu.ConnectPreferences(() => PresentationPreferences, ApplyPlayerMenuAction);
        ConnectMenuControls(playerMenu);
        playerMenu.Register(new()
        {
            Id = "main",
            Title = "Final Fantasy VII",
            TitleText = _ => "Final Fantasy VII",
            Help = "Select a command.",
            HelpText = controller => controller.SystemText("ff7.menu.choose", "Select a command."),
            Layout = MenuLayout.Main,
            Entries = controller =>
            [
                new("items", controller.SystemText("ff7.menu.items", "Item"), controller.SystemText("ff7.menu.items.help", "View inventory and use available recovery items."), "ff7-items"),
                PartyCommand(controller, "magic", "Magic", "View spells granted by equipped materia and cast recovery magic."),
                PartyCommand(controller, "materia", "Materia", "Equip and link materia in the current party."),
                PartyCommand(controller, "equip", "Equip", "Choose weapons, armor or accessories."),
                new("status", controller.SystemText("ff7.sheet.status", "Status"), controller.SystemText("ff7.menu.status.help", "View the current party."), "ff7-status"),
                new("order", controller.SystemText("ff7.menu.order", "Order"), controller.SystemText("ff7.menu.order.help", "Change the party order or battle row."), "ff7-order"),
                PartyCommand(controller, "limit", "Limit", "View learned Limits or change the active level."),
                new("config", controller.SystemText("title.config", "Config"), controller.SystemText("ff7.menu.config.help", "Configure controls, presentation, saves and gameplay rules."), "config"),
                new("mods", controller.SystemText("ff7.menu.mods", "Mods"), controller.SystemText("ff7.menu.mods.help", "Configure FFVII enemy integration and installed packages."), "ff7-enemy-integration"),
                new("phs", controller.SystemText("ff7.menu.phs", "PHS"), CanUsePlayerMenuPhs ? controller.SystemText("ff7.menu.phs.help", "Exchange active and reserve party members.") : controller.SystemText("ff7.menu.phs.unavailable", "PHS is unavailable at this location."), "ff7-phs", Enabled: CanUsePlayerMenuPhs),
                new("save", controller.SystemText("ff7.menu.save", "Save"), controller.SystemText("ff7.menu.save.help", "Save the current continuation."), Action: new("ff7-save"), Enabled: CanSave && SaveRequested is not null),
                new("load", controller.SystemText("ff7.menu.load", "Load"), controller.SystemText("ff7.menu.load.help", "Load a saved continuation."), Action: new("ff7-load"), Enabled: ContinueRequested is not null),
                .. PartyMenuSwitchEntry(controller, toGuests: true),
                new("world", controller.SystemText("crossworld.menu", "Cross-world"), WorldMenuHelp(controller), Action: new("ff7-world"), Enabled: CanSwitchWorld),
                new("close", controller.SystemText("ff7.menu.return", "Return"), controller.SystemText("ff7.menu.return.help", "Return to the game."), Action: new("ff7-close"))
            ]
        });
        RegisterEnemyIntegrationMenu(playerMenu);
        RegisterNativeFieldRecoveryMenus(playerMenu);
        RegisterMateriaMenus(playerMenu);
        RegisterNativeCharacterMenus(playerMenu);
        RegisterStoryPartyMenu(playerMenu);
        RegisterNativeSaveMenu(playerMenu);
        RegisterPlayerCombatSettings(playerMenu);
    }

    private MenuEntry PartyCommand(MenuController menu, string id, string title, string help)
    {
        bool available = menu.Data.Characters.Where(character => character.InParty).Select(character => NativeMenuCharacterId(character.Id))
            .Any(story => id == "equip" ? CanEditNativeEquipment(story) : !IsGuestStoryCharacter(story) && (id != "limit" || !Ff7NativeCharacterIdentity.IsFlashbackAlias(story)));
        return new(id, menu.SystemText("ff7.menu." + id, title), menu.SystemText("ff7.menu." + id + ".help", help), "ff7-" + id, Enabled: available)
        {
            DisabledReason = available ? null : menu.SystemText("ff7.sheet.no-eligible-member", "No current party member can use this FFVII command.")
        };
    }

    private void ConnectMenuLanguage(MenuController menu, bool guest = false)
    {
        if (guest && localizeGuestSystemText is not null)
        {
            menu.ConnectLocalizationText(localizeGuestSystemText, guestSystemTextLanguage);
        }
        else if (localizeSystemText is not null)
        {
            menu.ConnectLocalizationText(localizeSystemText, systemTextLanguage);
        }
    }

    private void ConnectMenuControls(MenuController menu)
    {
        ConnectMenuLanguage(menu);
        if (device is not null)
        {
            menu.ReadEffectiveMsaaSamples = requested => GraphicsDeviceSettings.EffectiveSceneMsaaSamples(device, requested);
        }
        dialogueCanvas?.ConnectSettingsModel(menu, readFf7Installation: () => Session?.CurrentResources ?? installation);
        if (audioEnabled)
        {
            menu.PlaySettingsReferenceSound = audioOutput.PlayReferenceSample;
        }
        if (writeSharedControls is not null)
        {
            menu.ConnectControls(() => sharedInput.Profile, profile =>
            {
                writeSharedControls(profile);
                sharedInput.Profile = profile;
            }, () => sharedInput.ControllerPresentation, () => sharedInput.ControllerGeneration, () => sharedInput.LastInputDevice);
        }
        else
        {
            menu.ConnectReadOnlyTutorialControls(() => sharedInput.Profile, () => sharedInput.ControllerPresentation, () => sharedInput.LastInputDevice);
        }
        if (previewQuickSaveRetention is { } preview && commitQuickSaveRetention is { } commit)
        {
            menu.ConnectQuickSaveRetention(preview, commit);
        }
    }

    internal void ConfigureQuickSaveRetention(Func<int, int> preview, Func<int, int, QuickSaveCleanupResult> commit)
    {
        previewQuickSaveRetention = preview;
        commitQuickSaveRetention = commit;
    }

    internal void PersistQuickSaveRetention(int count)
    {
        UiPreferences current = dialoguePreferences?.Invoke() ?? throw new InvalidOperationException("FFVII quick-save retention requires a preference store.");
        (setDialoguePreferences ?? throw new InvalidOperationException("Shared preferences are read-only in this host."))(current with { QuickSaveCount = count });
    }

    private void PopulateQuickSaveRetention(MenuController menu, MenuData data)
    {
        if (previewQuickSaveRetention is not null)
        {
            menu.PopulateHostSettingValues(data, ["Quick saves"]);
        }
    }

    internal static void RegisterPlayerCombatSettings(MenuController menu)
    {
        menu.Register(new()
        {
            Id = "config-combat",
            Title = "Combat",
            Help = "Battle timing and encounter settings for the current game. Save normally to retain changes.",
            HelpText = controller => controller.SystemText("ff7.menu.combat.help", "Battle timing and encounter settings for the current game. Save normally to retain changes."),
            Entries = controller => controller.Ff7CombatSettingsEntries()
        });
    }

    private MenuData ReadPlayerMenuData()
    {
        Ff7Session session = Session ?? throw new InvalidOperationException("FFVII party menus require an active continuation.");
        menuText ??= Ff7KernelTextResources.Load(installation);
        MenuData data = Ff7PlayerMenuProjection.Create(session.Progress, session.Progress.Party, characterIdentity, menuText.ItemNames, menuText.ItemDescriptions, PlayerMenuLocation(session, playerMenu!), TimeSpan.FromSeconds(session.Clock.ElapsedSeconds), CanSave, PlayerMenuPortrait, session.GuestFieldVitals?.ReadAll(), session.Field.Scripts.JapaneseText, installation);
        if (session.GuestFieldVitals is CrossoverFieldVisitors visitors)
        {
            foreach (MenuCharacter character in data.Characters)
            {
                if (visitors.Profile(NativeMenuCharacterId(character.Id)) is { } member)
                {
                    character.Stats["MP"] = member.Mp;
                    character.Stats["Max MP"] = member.MaxMp;
                }
            }
        }
        if (HasActiveGuestMenu)
        {
            data.SupportedActions.Add(SwitchPartyMenuAction);
        }
        playerMenu!.PopulateHostSettingValues(data, PlayerPreferenceKeys);
        PopulateGuestGameplaySettings(data);
        PopulateQuickSaveRetention(playerMenu, data);
        return data;
    }

    private static string PlayerMenuLocation(Ff7Session session, MenuController menu) => session.World is null ? Ff7PlayerMenuProjection.FieldLocationName(session.Host.Process, session.Field.Scripts.Texts, readText: session.Field.Scripts.ReadText) ?? menu.SystemText("ff7.menu.location.field", "Field") : menu.SystemText("ff7.menu.location.world", "World map");

    private void ApplyPlayerMenuContext(MenuData data, MenuController menu)
    {
        Ff7Session session = Session!;
        data.Currency = session.Progress.Gil;
        data.Location = PlayerMenuLocation(session, menu);
        data.PlayTime = TimeSpan.FromSeconds(session.Clock.ElapsedSeconds);
        data.SeeDRank = null;
        data.ShowSeeDRank = false;
    }

    private UiImageSource PlayerMenuPortrait(Ff7CharacterDisplayIdentity identity)
    {
        if (identity.PortraitGame == SessionGame.Ff8)
        {
            return new(UiImageKind.CharacterPortrait, identity.PortraitCharacter);
        }
        return NativeMenuPortrait(identity.PortraitCharacter);
    }

    private UiImageSource NativeMenuPortrait(int characterId)
    {
        Ff7Installation selected = Session?.CurrentResources ?? installation;
        if (!ReferenceEquals(nativePortraitCanvas, dialogueCanvas) || !ReferenceEquals(nativePortraitResources, selected))
        {
            ReleaseNativeMenuPortraits();
            nativePortraitCanvas = dialogueCanvas;
            nativePortraitResources = selected;
        }
        if (!menuPortraits.TryGetValue(characterId, out int id))
        {
            Ff7MenuPortrait portrait = selected.GetMenuPortrait(characterId);
            ReadOnlySpan<uint> pixels = portrait.Pixels.Span;
            Color[] colors = new Color[pixels.Length];
            for (int index = 0; index < colors.Length; index++)
            {
                uint value = pixels[index];
                colors[index] = Color.FromNonPremultiplied((byte)(value >> 16), (byte)(value >> 8), (byte)value, (byte)(value >> 24));
            }
            id = Interlocked.Increment(ref nextNamingPortrait);
            nativePortraitCanvas!.RegisterHostImage(id, UploadTexture(portrait.Width, portrait.Height, colors));
            menuPortraits.Add(characterId, id);
        }
        return new(UiImageKind.HostArtwork, id);
    }

    private void ApplyPlayerMenuAction(MenuAction action)
    {
        if (action.Kind == SwitchPartyMenuAction)
        {
            SwitchPartyMenu(playerMenu!);
            return;
        }
        if (ApplyNativeSaveMenuAction(action) || ApplyStoryPartyMenuAction(action))
        {
            return;
        }
        if (ApplyEnemyIntegrationMenuAction(action))
        {
            return;
        }
        if (ApplyMateriaMenuAction(action) || ApplyNativeFieldRecoveryAction(action) || ApplyNativeCharacterMenuAction(action))
        {
            return;
        }
        if (action.Kind == "config")
        {
            if (ApplyGuestGameplaySetting(action))
            {
                return;
            }
            if (!PlayerPreferenceKeys.Contains(action.SubjectId) && !UiPreferences.IsAppearanceSetting(action.SubjectId))
            {
                throw new NotSupportedException("This setting is unavailable in the FFVII menu.");
            }
            if (action.SubjectId is "Battle policy" or "Random encounters")
            {
                Ff7Session session = Session ?? throw new InvalidOperationException("Encounter settings require an active FFVII continuation.");
                UiPreferences selected = PresentationPreferences.WithSetting(action.SubjectId, action.Value);
                if (action.SubjectId == "Battle policy")
                {
                    session.SetFullCombatEnabled(selected.BattlePolicy == "NewGameFullCombat");
                }
                else
                {
                    session.SetRandomEncountersEnabled(selected.RandomEncounters);
                }
                return;
            }
            if (action.SubjectId == "Battle ATB mode")
            {
                SetSharedBattleAtbMode(PresentationPreferences.WithSetting(action.SubjectId, action.Value).AtbMode);
                return;
            }
            UiPreferences current = dialoguePreferences?.Invoke() ?? new UiPreferences();
            UiPreferences updated = current.WithSetting(action.SubjectId, action.Value);
            if (updated != current)
            {
                (setDialoguePreferences ?? throw new InvalidOperationException("Shared preferences are read-only in this host."))(updated);
                playerMenu!.Presentation = updated.MenuPresentation;
            }
            return;
        }
        if (action.Kind == "ff7-save")
        {
            if (CanSave)
            {
                SaveRequested?.Invoke(Capture());
            }
            return;
        }
        if (action.Kind == "ff7-world")
        {
            RequestWorldSwitch();
            return;
        }
        ClosePlayerMenu();
        if (action.Kind == "ff7-load")
        {
            ContinueRequested?.Invoke();
        }
    }

    private bool UpdatePlayerMenu(GameTime time, KeyboardState keys, GamePadState pad)
    {
        if (UpdateNativeSaveMenu(time, keys, pad) || UpdateStoryPartyMenu(time, keys, pad))
        {
            return true;
        }
        if (Session is { HasPendingTick: false } storySession && storySession.Host.PendingStoryPlayerMenu is { } storyMenu && storyPlayerMenuRequest != storyMenu.RequestId)
        {
            storyPlayerMenuRequest = storyMenu.RequestId;
            pendingPlayerMenuRequest = false;
            OpenNativePlayerMenu(storySession, time.ElapsedGameTime);
            return true;
        }
        if ((sharedInput.GameMenuRequested || pendingPlayerMenuRequest) && ActivePlayerMenu?.IsCapturingControls != true && !(ActivePlayerMenu is { } workspace && ModWorkspaceInput.Handles(workspace)))
        {
            pendingPlayerMenuRequest = false;
            if (ActivePlayerMenu is { } openMenu)
            {
                AdvancePlayerMenuClock(time.ElapsedGameTime);
                if (openMenu.IsModSearchEditing || openMenu.IsClassicJunctionScreen)
                {
                    openMenu.Navigate(MenuInput.Cancel);
                    sharedInput.SuppressHeldUiInput();
                }
                else
                {
                    ClosePlayerMenu();
                }
                RefreshPlayerMenuPresentation();
                return true;
            }
            if (Session?.CanUsePlayerMenu != true)
            {
                pendingPlayerMenuRequest = Session is { } session && (session.HasPendingTick || session.Host.Process.GlobalCommand == Ff7GlobalCommand.Battle);
                return false;
            }
            OpenNativePlayerMenu(Session!, time.ElapsedGameTime);
            return true;
        }
        if (ActivePlayerMenu is not { } menu)
        {
            return false;
        }
        if (menuModServices is { } services && ReferenceEquals(menu, playerMenu))
        {
            services.Pump?.Invoke();
            menu.RefreshModView();
        }
        menu.AdvanceClassicJunctionTransition(time.ElapsedGameTime);
        AdvancePlayerMenuClock(time.ElapsedGameTime);
        if (menu.ScreenId == "main" && !menu.IsSelectingCharacter && (sharedInput.UiCharacterPage != 0 || sharedInput.UiPaneFocus != 0) && HasActiveGuestMenu)
        {
            SwitchPartyMenu(menu);
        }
        else if (storyPlayerMenuRequest is not null && menu.ScreenId == "main" && !menu.IsSelectingCharacter && autoPlay is { Running: true, Paused: false })
        {
            menu.Navigate(MenuInput.Cancel);
        }
        else
        {
            UpdateSharedMenuInput(menu, keys, pad, ref menuPointerPressed);
        }
        if (!IsPlayerMenuOpen)
        {
            ClosePlayerMenu();
        }
        RefreshPlayerMenuPresentation();
        return true;
    }

    private void OpenNativePlayerMenu(Ff7Session session, TimeSpan elapsed)
    {
        EnsurePlayerMenu();
        session.PublishNativeMenuPartyStatistics();
        session.Host.InitializeNativeMenuAudio();
        playerMenu!.Presentation = PresentationPreferences.MenuPresentation;
        playerMenu.Open();
        nativePlayerMenuActive = true;
        pendingPressedKeys = 0;
        sharedInput.SuppressHeldUiInput();
        menuPointerPressed = pointerState.LeftButton == ButtonState.Pressed;
        SetAudioPaused(focusPaused || userPaused || debugMenu || error is not null);
        AdvancePlayerMenuClock(elapsed);
        RefreshPlayerMenuPresentation();
    }

    private void AdvancePlayerMenuClock(TimeSpan elapsed)
    {
        uint previous = Session!.Clock.ElapsedSeconds;
        Session.AdvanceClock(elapsed);
        if (Session.Clock.ElapsedSeconds != previous)
        {
            playerMenuClockChanged = true;
        }
    }

    private void RefreshPlayerMenuPresentation()
    {
        if (playerMenuClockChanged)
        {
            TimeSpan playTime = TimeSpan.FromSeconds(Session!.Clock.ElapsedSeconds);
            playerMenu?.RefreshCachedPlayTime(playTime);
            guestPlayerMenu?.RefreshCachedPlayTime(playTime);
            playerMenuClockChanged = false;
        }
        UpdateAudio();
    }

    private void UpdateSharedMenuInput(MenuController menu, KeyboardState keys, GamePadState pad, ref bool pointerPressed)
    {
        UpdateSharedMenuInput(menu, keys, pad, ref pointerPressed, device?.Viewport);
    }

    internal void UpdateSharedMenuInput(MenuController menu, KeyboardState keys, GamePadState pad, ref bool pointerPressed, Viewport? viewport)
    {
        MouseState mouse = pointerState;
        bool pressed = mouse.LeftButton == ButtonState.Pressed;
        bool pressEdge = pressed && !pointerPressed;
        pointerPressed = pressed;
        if (!menu.UpdateControlsCapture(keys, pad, acceptsInput) && acceptsInput)
        {
            int settingsModalVersion = menu.SettingsModalVersion;
            var menuInput = semanticInput;
            MenuNavigationOwner navigationOwner = MenuNavigationOwner.Begin(menu, sharedInput, ref menuInput);
            bool searchOwnedInput = menu.IsGuardianSearchEditing || menu.IsModSearchEditing;
            bool CanDispatch() => menu.IsOpen && navigationOwner.OwnsInput(menu);

            void SuppressInputOnOwnershipChange()
            {
                navigationOwner.SuppressHeldNavigationOnChange(menu, sharedInput);
                if (!menu.IsOpen || settingsModalVersion != menu.SettingsModalVersion || searchOwnedInput != (menu.IsGuardianSearchEditing || menu.IsModSearchEditing))
                {
                    sharedInput.SuppressHeldUiInput();
                }
            }

            void Navigate(MenuInput input)
            {
                if (CanDispatch())
                {
                    menu.Navigate(input);
                    SuppressInputOnOwnershipChange();
                }
            }
            if (viewport is { } menuViewport)
            {
                menu.PrepareViewport(menuViewport.Width, menuViewport.Height);
            }
            string startingScreen = menu.ScreenId;
            if (!ModWorkspaceInput.TryDispatch(menu, sharedInput, menuInput, sliderInputFrame))
            {
                if (menu.UsesMenuPaneFocus && sharedInput.UiPaneFocus != 0)
                {
                    Navigate(sharedInput.UiPaneFocus < 0 ? MenuInput.FocusLeft : MenuInput.FocusRight);
                }
                if (menu.UsesMenuTabNavigation && (sharedInput.UiTabRequested || sharedInput.UiReverseTabRequested))
                {
                    Navigate(sharedInput.UiReverseTabRequested ? MenuInput.ReverseTab : MenuInput.Tab);
                }
                if (menu.IsEditingName && sharedInput.UiTabRequested)
                {
                    Navigate(MenuInput.Tab);
                }
                if ((menu.UsesMenuPaneFocus || menu.IsClassicJunctionScreen) && sharedInput.UiDetailRequested)
                {
                    Navigate(MenuInput.Alternate);
                }
                if (menuInput.MenuVertical != 0)
                {
                    Navigate(menuInput.MenuVertical < 0 ? MenuInput.Up : MenuInput.Down);
                }
                if (CanDispatch())
                {
                    menu.NavigateHorizontal(menuInput, sharedInput, sliderInputFrame);
                    SuppressInputOnOwnershipChange();
                }
                if (menuInput.MenuPage != 0)
                {
                    Navigate(menuInput.MenuPage < 0 ? MenuInput.PageUp : MenuInput.PageDown);
                }
                if ((ReferenceEquals(menu, guestPlayerMenu) || menu.IsModManager || menu.ScreenId == "shop-purchase") && sharedInput.UiCharacterPage != 0)
                {
                    Navigate(sharedInput.UiCharacterPage < 0 ? MenuInput.PageLeft : MenuInput.PageRight);
                }
                if (menuInput.Confirm)
                {
                    Navigate(MenuInput.Confirm);
                }
                if (menuInput.Cancel)
                {
                    Navigate(MenuInput.Cancel);
                }
            }
            if (viewport is { } pointerViewport && menu.ScreenId == startingScreen && CanDispatch())
            {
                UiView view = menu.BuildView();
                view.Resize(pointerViewport.Width, pointerViewport.Height);
                view.Pointer(mouse.X, mouse.Y, pressEdge, moved: sharedInput.PointerMoved);
                SuppressInputOnOwnershipChange();
                if (CanDispatch())
                {
                    menu.HandleMenuWheel(mouse.X, mouse.Y, menuWheelDelta);
                }
            }
        }
    }

    private void ClosePlayerMenu()
    {
        if (storyPlayerMenuRequest is long requestId)
        {
            Session?.CompleteStoryPlayerMenu(requestId);
            storyPlayerMenuRequest = null;
        }
        else if (nativePlayerMenuActive)
        {
            Session?.CompleteWorldPlayerMenu();
        }
        nativePlayerMenuActive = false;
        playerMenu?.Close();
        titleConfigMenu?.Close();
        guestPlayerMenu?.Close();
        pendingPressedKeys = 0;
        moveHorizontal = 0;
        moveVertical = 0;
        sharedInput.SuppressHeldUiInput();
        SetAudioPaused(focusPaused || userPaused || debugMenu || error is not null);
    }

    private void DrawPlayerMenu(SpriteBatch batch, Rectangle bounds)
    {
        if (ActivePlayerMenu is not { } menu)
        {
            return;
        }
        batch.Draw(pixel, bounds, Color.Black);
        menu.Presentation = PresentationPreferences.MenuPresentation;
        menu.PrepareViewport(bounds.Width, bounds.Height);
        UiView view = menu.BuildView();
        view.Resize(bounds.Width, bounds.Height);
        view.Draw(dialogueCanvas!, menu.UsesFf7CharacterSheetTheme ? menu.CreateTheme() : SharedTheme());
    }

    private void DisposePlayerMenu()
    {
        titleConfigMenu?.Close();
        titleConfigMenu?.DisconnectMods();
        titleConfigMenu = null;
        nativePlayerMenuActive = false;
        storyPlayerMenuRequest = null;
        playerMenu?.Close();
        playerMenu?.DisconnectMods();
        menuModServices = null;
        playerMenu = null;
        storyPartyMenuRequest = null;
        guestPlayerMenu?.Close();
        guestPlayerMenu = null;
        ReleaseGuestAssets();
        pendingPlayerMenuRequest = false;
        playerMenuClockChanged = false;
        ReleaseNativeMenuPortraits();
    }

    private void ReleaseNativeMenuPortraits()
    {
        foreach (int id in menuPortraits.Values)
        {
            nativePortraitCanvas!.UnregisterHostImage(id);
        }
        menuPortraits.Clear();
        nativePortraitCanvas = null;
        nativePortraitResources = null;
    }
}
