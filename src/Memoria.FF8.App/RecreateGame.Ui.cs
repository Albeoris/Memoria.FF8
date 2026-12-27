using Memoria.FF8.GameUi;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed record UiControlCommand(string? Screen = null, bool Demo = true, MenuInput? Input = null, float? X = null, float? Y = null, bool Pressed = false, string? Search = null, int? Variant = null, UiEditCommand? Edit = null, string? Text = null, int? Language = null, bool? Release = null, string? AuthoringKey = null, bool Shift = false, bool Control = false);

internal sealed partial class RecreateGame
{
    private MenuController? gameMenus;
    private int? previousMenuWheel;
    private MonoGameUiCanvas? uiCanvas;
    private UiTheme uiTheme => CreateUiTheme();
    private MenuTheme? uiThemes;

    private UiTheme CreateUiTheme(float fontSize = 16, byte backgroundAlpha = 255)
    {
        uiThemes ??= new MenuTheme(FormatListPageLabel);
        return uiThemes.Resolve(uiPreferences, fontSize: fontSize, backgroundAlpha: backgroundAlpha);
    }
    private bool previousPresentationTogglePressed;
    private UiPreferences uiPreferences = new();
    private GameplayPreferences newGameMagicPreferences = new();
    private bool uiMovieSuspended;
    private LiveMenuCatalog? liveMenuCatalog;
    private NativeRefinementDefinitions? nativeRefinementDefinitions;
    private bool previousUiMousePressed;
    private bool uiControlPointerPressed;
    private bool drainUiButtons;
    private DialogueState? nativeNamePrompt;
    private bool suppressNativeNameInput;
    private readonly GlobalSettingsPaths globalSettings;
    private string UiPreferencesPath => globalSettings.UiPreferencesPath;
    private string ControlsPreferencesPath => globalSettings.ControlsPreferencesPath;

    private bool PresentAngeloLearning(NativeLimitProgress? before)
    {
        if (gameMenus?.PresentAngeloLearning(before, session.State.LimitProgress) != true)
        {
            return false;
        }
        keyboard.SuppressHeldUiInput();
        SynchronizeUiMoviePause();
        return true;
    }

    private void InitializeGameUi(BattleDifficulty? startupDifficulty, bool deferFf8Tutorials)
    {
        newGameMagicPreferences = newGameMagicPreferences with { ChocoboWorldMode = DefaultChocoboWorldMode };
        session.Restore(ChocoboWorldSettings.Migrate(session.State, resourceHost!.Resources.Source.Edition));
        uiCanvas = new MonoGameUiCanvas(GraphicsDevice, batch, pixel, text, options.GameDirectory, resourceHost?.Resources, itemId => FindInventoryItemOverride(itemId)?.Use?.Image, ReadCrossoverCardArtwork, FindEnemyPortrait);
        uiCanvas.SetCrossoverPortraits(crossWorldAppearance);
        if (!File.Exists(UiPreferencesPath))
        {
            uiPreferences.Save(UiPreferencesPath);
        }
        ApplyDisplaySettings();
        text.FontFamily = uiPreferences.UiFontFamily;
        fieldAudio?.SetOutputPreferences(uiPreferences.MusicVolume, uiPreferences.SoundVolume, uiPreferences.VoiceVolume);
        keyboard.Profile = ControlsProfile.Load(ControlsPreferencesPath);
        if (!File.Exists(ControlsPreferencesPath))
        {
            keyboard.Profile.Save(ControlsPreferencesPath);
        }
        InitializeSessionMenus(startupDifficulty, deferFf8Tutorials);
        if (options.DebugUiScreen is string screen)
        {
            gameMenus!.Open(screen, true);
        }
        else if (options.OpenModManager)
        {
            gameMenus!.Open("mods-catalog");
        }
        else if (session.State.CompletedGame is not null)
        {
            OpenNewGamePlusSource(session.State);
        }
    }

    private void InitializeSessionMenus(BattleDifficulty? startupDifficulty = null, bool? deferFf8Tutorials = null)
    {
        gameMenus?.DisconnectMods();
        gameMenus = new MenuController(ReadLiveMenuData, ApplyLiveMenuAction) { Presentation = uiPreferences.MenuPresentation, IsSettingsTitle = () => session.State.Scene == SceneKind.Title, ReadEffectiveMsaaSamples = requested => GraphicsDeviceSettings.EffectiveSceneMsaaSamples(GraphicsDevice, requested) };
        gameMenus.ConnectClassicJunctionVisit(() => session.State.CharacterVitals, vitals => session.SetCharacterVitals(vitals, updateFieldCheckpoints: true));
        uiCanvas!.ConnectSettingsModel(gameMenus, resourceHost);
        uiCanvas.ConnectSettingsBattleTexture(gameMenus);
        if (options.AudioEnabled)
        {
            gameMenus.PlaySettingsReferenceSound = audioOutput.PlayReferenceSample;
        }
        InitializeChocoboWorldIntegration();
        InitializeAutoPlayUi();
        MenuController sessionMenu = gameMenus;
        if (deferFf8Tutorials ?? InFf7)
        {
            sessionMenu.DeferNativeTutorialMenus(() => ConnectNativeTutorialUi(sessionMenu));
        }
        else
        {
            ConnectNativeTutorialUi(sessionMenu);
        }
        gameMenus.ScreenOpened += screen =>
        {
            if (!gameMenus.IsFixtureContext && !gameMenus.IsDemo && screen is "main" or "card")
            {
                if (session.VisitCardMenu())
                {
                    gameMenus.InvalidateLiveData();
                    if (events?.FieldId == session.State.FieldId)
                    {
                        session.SetEventState(events.Capture());
                    }
                }
            }
        };
        resourceHost!.RequestGameplayDifficulty(startupDifficulty ?? (session.State.Scene == SceneKind.Title ? uiPreferences.Difficulty : session.State.GameplayPreferences.Difficulty));
        if (fieldEditor is null)
        {
            gameMenus.ConnectMods(resourceHost.Mods);
            gameMenus.ConnectModLibrary(resourceHost.ModLibrary, () => InGameModCatalog(session.State.Scene, crossover));
            ConnectLanguagePicker();
            gameMenus.ConnectModSearchClipboard(authoringClipboard.Paste, authoringClipboard.Copy);
            ModPreviewResourcesProfile previewProfile = CatalogPreviewPresentation.CreateProfile(options.GameDirectory, options.ModelSourceDirectory, resourceHost.Resources.ResourceLanguage) with
            {
                Ff7GameDirectory = options.Ff7GameDirectory,
                Ff7ResourceLanguage = options.Ff7ResourceLanguage,
                ResolveFieldActorModel = CatalogFieldActorModel,
                CompareFieldScene = CatalogPreviewPresentation.CompareFieldScene
            };
            gameMenus.ConnectModPreview(previewProfile, movieClock.ToolsDirectory, options.AudioEnabled, audioOutput);
            ConnectGuardianAbilityEditor();
            ConnectBattleLoadoutEditor();
            ConnectLocalizationTools();
            ConnectLocalizationWorkbench();
            ConnectLightingAuthoring();
            ConnectScene3DAuthoring();
            ConnectScene3DEditorDetails();
        }
        gameMenus.ConnectGameplayTuning(() =>
        {
            world ??= CreateWorld();
            return world.ReadGameplayTuning();
        }, tuning =>
        {
            world ??= CreateWorld();
            world.EditGameplayTuning(tuning);
        }, field => world?.GameplayTuningUnavailableReason(field) ?? resourceHost.GameplayPolicy.UnavailableReason(field), () => world?.GameplayTuningStatus ?? "Changes apply to this playthrough.");
        gameMenus.ConnectPreferences(ReadCurrentUiPreferences, ApplyLiveMenuAction);
        gameMenus.ConnectTitleMusic(ReadTitleMusicTracks, ApplyTitleMusicSetting);
        gameMenus.HasNewGamePlusLevelRules = () => session.State.NewGamePlus is not null;
        gameMenus.ConnectQuickSaveRetention(count => playerSaves.PreviewQuickSaveCount(count), CommitQuickSaveRetention);
        gameMenus.ConnectNaming(ReadDebugNames, (subject, name) => world!.Rename(subject, name));
        gameMenus.ConnectGuardianForceReset(ReadGuardianResetVitals, ReadGuardianResetName, ResetGuardianForceProgress);
        gameMenus.ConnectEncounterPolicyConsequence(() => world?.HasPendingBattle == true || world?.Battle?.Outcome == BattleOutcome.Active);
        gameMenus.ConnectBattleSource(() => ActiveBattle is null ? "No active battle" : debugBattle is not null ? "Laboratory battle" : "Game battle");
        gameMenus.ConnectBattleSettings(() => ActiveBattle?.Outcome == BattleOutcome.Active, victory => ApplyBattleCommand(new BattleInput(victory ? BattleInputKind.InstantVictory : BattleInputKind.InstantDefeat)));
        gameMenus.ConnectInstantOutcomes(() => ActiveBattle is not null || world?.ActiveTripleTriad is not null, () => CanCompleteInstantOutcome, CompleteInstantOutcome, () => ActiveBattle is null && world?.ActiveTripleTriad is not null);
        gameMenus.SoundRequested += sound => fieldAudio?.PlayUiSound(sound);
        gameMenus.DeferRootClose = () =>
        {
            if (!IsPlayerGameplayMenu || gameMenus.ScreenId != "main")
            {
                return false;
            }
            BeginPlayerMenuTransition(false);
            return true;
        };
        gameMenus.ConnectControls(() => keyboard.Profile, profile =>
        {
            profile.Save(ControlsPreferencesPath);
            keyboard.Profile = profile;
        }, () => keyboard.ControllerPresentation, () => controller!.Generation, () => keyboard.LastInputDevice);
        gameMenus.QuitRequested += ShowWindowCloseConfirmation;
        gameMenus.ReturnToTitleRequested += ReturnToTitleScreen;
        if (fieldEditor is null)
        {
            gameMenus.BattleDebugRequested += OpenBattleDebug;
            gameMenus.PerformanceTraceRequested += StartPerformanceTrace;
            gameMenus.ModelBrowserRequested += OpenModelBrowser;
            gameMenus.TexturesRequested += OpenTextureBrowser;
            gameMenus.ConnectSceneInspector(() => SceneInspectorAvailable, OpenSceneInspector);
        }
        deferredSwitch.Connect(gameMenus, () => debugBattle == null && session.HasActiveBattle ? session : null, Ff8WorldSwitchUnavailable, OpenCrossoverSetup, notice =>
        {
            gameMenus.Close();
            keyboard.SuppressHeldUiInput();
            SynchronizeUiMoviePause();
            ShowSaveNotice(notice);
        }, LocalizeAuthored);
    }

    private MenuData ReadLiveMenuData()
    {
        MenuData data;
        if (events?.CalledWorkshop is not null || IsNativeWeaponShopActive)
        {
            EnsureLiveMenuCatalog();
            data = NativeWeaponShopMenuProjection.Build(events!.CalledWorkshop ?? events.PartyMenu!.WeaponShop!, session.State.CharacterVitals, liveMenuCatalog!, id => LiveMenuData.CharacterName(session.State, checked((byte)id), events.Scene.Names, liveMenuCatalog));
        }
        else if (events?.CalledShop is not null || IsNativeShopActive)
        {
            EnsureLiveMenuCatalog();
            data = NativeShopMenuProjection.Build(events!.CalledShop ?? events.PartyMenu!.Shop!, liveMenuCatalog!);
        }
        else
        {
            EnsureLiveMenuCatalog();
            GameState menuState = events?.PartyMenu is { Kind: NativeFieldMenuKind.Normal, Phase: NativePartyMenuPhase.Active } activeMenu && session.State.WorldControls is { } controls ? session.State with { WorldControls = controls with { Menu209 = activeMenu.NativeEntrySelection } } : session.State;
            if (menuState.GameplayPreferences.BattleAllyCount == 0 && world is { } currentWorld)
            {
                menuState = menuState with { GameplayPreferences = menuState.GameplayPreferences with { BattleAllyCount = currentWorld.ConfiguredBattleAllyCount } };
            }
            data = LiveMenuData.Build(menuState, events?.Scene.Names, liveMenuCatalog!, placeId: events?.Scene.PlaceId, menuRules: resourceHost?.GameplayPolicy.MenuRules);
            world?.ProjectFieldVisitors(data, liveMenuCatalog);
            if (CanEditRenzokukenOptions)
            {
                data.SupportedActions.Add("limit-setting");
            }
            NativeShopMenuProjection.AugmentAbilities(data, menuState, liveMenuCatalog!, resourceHost?.GameplayPolicy.MenuRules);
            if (session.State.CharacterVitals is not null && session.State.Economy is not null)
            {
                nativeRefinementDefinitions ??= ReadLiveRefinementDefinitions();
                NativeRefinementMenuProjection.Augment(data, session.State, nativeRefinementDefinitions, liveMenuCatalog!, resourceHost?.GameplayPolicy.MenuRules);
                NativeRefinementMenuProjection.AugmentCrossoverCards(data, session.State, liveMenuCatalog!, crossover?.Ff7?.Progress.Inventory, ReadCrossoverFf7ItemName);
            }
        }
        if (events?.HasAbilityShop == true)
        {
            data.SupportedActions.Add("ability-shop-close");
        }
        data.Settings["Music volume"] = uiPreferences.MusicVolume + "%";
        data.Settings["Cursor"] = uiPreferences.CursorMemory ? "Memory" : "Initial";
        data.Settings["Enemy spell names"] = uiPreferences.ShowEnemySpellNames ? "On" : "Off";
        data.SupportedActions.Add("config:Enemy spell names");
        gameMenus?.PopulateHostSettingValues(data, ["Battle HP gauges", "Highlight HP changes"]);
        data.Settings["Scan hints"] = uiPreferences.BattleScanHints.ToString();
        data.SupportedActions.Add("config:Scan hints");
        data.Settings["Turn order"] = uiPreferences.BattleTurnOrder.ToString();
        data.SupportedActions.Add("config:Turn order");
        data.Settings["Turn order position"] = uiPreferences.BattleTurnOrderPosition.ToString();
        data.SupportedActions.Add("config:Turn order position");
        data.Settings["ATB gauges"] = uiPreferences.BattleAtbGauges.ToString();
        data.SupportedActions.Add("config:ATB gauges");
        data.Settings["Quick saves"] = uiPreferences.QuickSaveCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        data.Settings["Achievement progress"] = uiPreferences.AchievementNotifications.ToString();
        data.SupportedActions.Add("config:Achievement progress");
        data.SupportedActions.Add("config:Quick saves");
        gameMenus?.PopulateHostSettingValues(data, UiPreferences.AutoSaveSettingKeys);
        data.Settings["Field message"] = uiPreferences.FieldMessageSpeed.ToString();
        data.Settings["Vibration"] = keyboard.Profile.VibrationEnabled ? "On" : "Off";
        data.Settings["Effect volume"] = uiPreferences.SoundVolume + "%";
        data.Settings["Voice volume"] = uiPreferences.VoiceVolume + "%";
        data.SupportedActions.Add("config:Voice volume");
        data.Settings["UI presentation"] = uiPreferences.MenuPresentation == MenuPresentation.Vector ? "Vector" : "Custom";
        data.SupportedActions.Add("config:UI presentation");
        data.Settings["Text scale"] = uiPreferences.TextScale + "%";
        data.Settings["UI font"] = uiPreferences.UiFontFamily;
        data.Settings["UI font size"] = uiPreferences.UiFontSize.ToString();
        data.Settings["Text fonts"] = uiPreferences.TextFontMode.ToString();
        data.Settings["Text layout"] = uiPreferences.TextLayoutMode == GameTextLayoutMode.OriginalCompatible ? "Original-compatible" : "Adaptive";
        data.Settings["Native font profile"] = uiPreferences.NativeFontProfileId;
        data.Settings["Dialogue font"] = uiPreferences.DialogueFontFamily;
        data.Settings["Dialogue font size"] = uiPreferences.DialogueFontSize.ToString();
        GameplayPreferences magicPreferences = newGamePlusPreferences ?? (session.State.Scene == SceneKind.Title ? newGameMagicPreferences : session.State.PendingGameplayPreferences ?? session.State.GameplayPreferences);
        magicPreferences = (magicPreferences with { Difficulty = ReadCurrentUiPreferences().Difficulty }).NormalizeForDifficulty();
        data.Settings["Shared magic stock"] = magicPreferences.SharedMagicStock ? "On" : "Off";
        data.Settings["Infinite magic"] = magicPreferences.InfiniteMagic ? "On" : "Off";
        data.MagicPreferencesUnavailableReason = newGamePlusDraft is null ? MagicRuleBoundaryUnavailableReason : null;
        data.Settings["Chocobo World"] = ChocoboWorldSettings.Label(magicPreferences.ChocoboWorldMode ?? DefaultChocoboWorldMode);
        data.ChocoboWorldUnavailableReason = newGamePlusDraft is null ? ChocoboWorldBoundaryUnavailableReason : null;
        data.SupportedActions.Add("config:Chocobo World");
        data.SupportedActions.UnionWith(["config:Shared magic stock", "config:Infinite magic", "attack-mode"]);
        data.Settings["Invincibility once per battle"] = ReadCurrentUiPreferences().InvincibilityOncePerBattle ? "On" : "Off";
        data.SupportedActions.Add("config:Invincibility once per battle");
        if (session.State.Scene is SceneKind.Field or SceneKind.WorldMap && ActiveBattle is null && !session.HasActiveBattle && session.State.PendingBattleEncounter is null && session.InputConfiguration is { } timingInput)
        {
            bool forced = resourceHost?.GameplayPolicy.StatusTimingPolicy?.Wait?.ForceWait == true;
            if (forced && !timingInput.BattleWait && gameMenus?.ScreenId is "config" or "config-combat")
            {
                session.SetInputConfiguration(timingInput.WithBattleWait(true));
            }
            data.Settings["ATB"] = forced || timingInput.BattleWait ? "Wait" : "Active";
            data.BattleWaitForced = forced;
            data.SupportedActions.Add("config:ATB");
        }
        if (session.State.Scene != SceneKind.Title && session.InputConfiguration is { } experienceInput &&
            resourceHost?.GameplayPolicy.Apply(session.State.GameplayPreferences.Tuning).UseSavedExperienceSetting == true)
        {
            data.Settings["Experience gains"] = experienceInput.ExperienceDisabled ? "Off" : "On";
            data.ExperienceGainsPreferenceLocked = ActiveBattle is not null || session.HasActiveBattle || session.State.PendingBattleEncounter is not null;
            data.SupportedActions.Add("config:Experience gains");
        }
        data.Settings["Limit once per turn"] = ReadCurrentUiPreferences().LimitOncePerTurn ? "On" : "Off";
        data.LimitOncePerTurnForced = IsLimitOncePerTurnForced();
        data.SupportedActions.Add("config:Limit once per turn");
        data.Settings["Selphie card Slots"] = ReadCurrentUiPreferences().SelphieCardSlots ? "On" : "Off";
        data.SupportedActions.Add("config:Selphie card Slots");
        data.SupportedActions.UnionWith(["config:Weapon magazine required", "config:Weapon upgrade order"]);
        data.Settings["Weapon magazine required"] = ReadCurrentUiPreferences().WeaponMagazineRequired ? "On" : "Off";
        data.Settings["Weapon upgrade order"] = ReadCurrentUiPreferences().WeaponUpgradeOrder ? "On" : "Off";
        data.Settings["Card Mod once"] = ReadCurrentUiPreferences().CardModOnce ? "On" : "Off";
        data.SupportedActions.Add("config:Card Mod once");
        data.Settings["Draw once per spell"] = ReadCurrentUiPreferences().DrawOncePerSpell ? "On" : "Off";
        data.SupportedActions.Add("config:Draw once per spell");
        data.Settings["Difficulty"] = ReadCurrentUiPreferences().Difficulty.ToString();
        data.SupportedActions.Add("config:Difficulty");
        data.Settings["Battle ATB mode"] = ReadCurrentUiPreferences().AtbMode == BattleAtbMode.Normal ? "Classic" : "Turn Based";
        UiPreferences battlePreferences = ReadCurrentUiPreferences();
        data.Settings["Battle roster size"] = Math.Max(3, battlePreferences.BattleAllyCount).ToString(System.Globalization.CultureInfo.InvariantCulture);
        data.Settings["Additional enemies"] = battlePreferences.AdditionalEnemies.ToString(System.Globalization.CultureInfo.InvariantCulture);
        data.SupportedActions.UnionWith(["config:Battle roster size", "config:Additional enemies"]);
        data.Settings["Gunblade trigger"] = ReadCurrentUiPreferences().GunbladeMode.ToString();
        data.Settings["GF Transformations"] = ReadCurrentUiPreferences().GuardianFormsEnabled ? "On" : "Off";
        data.GuardianFormsPreferenceLocked = ActiveBattle is not null || session.HasActiveBattle || session.State.PendingBattleEncounter is not null;
        data.InvincibilityOncePerBattlePreferenceLocked = data.GuardianFormsPreferenceLocked;
        data.LimitOncePerTurnPreferenceLocked = data.GuardianFormsPreferenceLocked;
        data.SelphieCardSlotsPreferenceLocked = data.GuardianFormsPreferenceLocked;
        data.DrawOncePerSpellPreferenceLocked = data.GuardianFormsPreferenceLocked;
        data.SupportedActions.Add("config:GF Transformations");
        data.Settings["Battle policy"] = ReadCurrentUiPreferences().BattlePolicyLabel;
        UiPreferences currentTriadPreferences = ReadCurrentUiPreferences();
        TripleTriadSettings triadSettings = currentTriadPreferences.TripleTriad;
        data.Settings["Triple Triad width"] = triadSettings.Width.ToString(System.Globalization.CultureInfo.InvariantCulture);
        data.Settings["Triple Triad height"] = triadSettings.Height.ToString(System.Globalization.CultureInfo.InvariantCulture);
        data.Settings["Triple Triad blocked cells"] = triadSettings.BlockedCellCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        data.Settings["Triple Triad hand size"] = triadSettings.HandSize.ToString(System.Globalization.CultureInfo.InvariantCulture);
        data.Settings["Triple Triad Random redraws"] = triadSettings.RandomRedraws.ToString(System.Globalization.CultureInfo.InvariantCulture);
        data.Settings["Triple Triad assistance"] = triadSettings.Assistance.ToString();
        data.Settings["Triple Triad modified Same/Plus"] = triadSettings.UseModifiedSamePlus ? "On" : "Off";
        data.SupportedActions.UnionWith(UiPreferences.TripleTriadSettingKeys.Select(key => "config:" + key));
        data.Settings["Rare card markers"] = uiPreferences.RareCardMarkers ? "On" : "Off";
        data.Settings["Random encounters"] = ReadCurrentUiPreferences().RandomEncounters ? "On" : "Off";
        data.SupportedActions.Add("config:Music volume");
        data.SupportedActions.Add("config:Cursor");
        data.SupportedActions.Add("config:Field message");
        data.SupportedActions.Add("config:Vibration");
        data.SupportedActions.Add("config:Rare card markers");
        data.SupportedActions.Add("config:Effect volume");
        data.SupportedActions.Add("config:Text scale");
        data.SupportedActions.Add("config:UI font");
        data.SupportedActions.Add("config:UI font size");
        data.SupportedActions.Add("config:Text fonts");
        data.SupportedActions.Add("config:Text layout");
        data.SupportedActions.Add("config:Native font profile");
        data.SupportedActions.Add("config:Dialogue font");
        data.SupportedActions.Add("config:Dialogue font size");
        data.SupportedActions.Add("config:Battle ATB mode");
        data.SupportedActions.Add("config:Gunblade trigger");
        data.SupportedActions.Add("config:Battle policy");
        data.SupportedActions.Add("config:Random encounters");
        data.Settings["Window mode"] = uiPreferences.BorderlessWindow ? "Borderless" : "Windowed";
        data.SupportedActions.Add("config:Window mode");
        data.Settings["On focus loss"] = uiPreferences.FocusLossLabel;
        data.SupportedActions.Add("config:On focus loss");
        data.Settings["Native field shadows"] = uiPreferences.NativeFieldShadows ? "On" : "Off";
        data.SupportedActions.Add("config:Native field shadows");
        data.Settings["Field side bars"] = uiPreferences.BlurFieldSideBars ? "Blur" : "Black";
        data.SupportedActions.Add("config:Field side bars");
        data.Settings["V-Sync"] = uiPreferences.VSync ? "On" : "Off";
        data.Settings["Graphics backend"] = uiPreferences.Graphics.Backend.ToString();
        data.SupportedActions.Add("config:Graphics backend");
        data.Settings["Anti-aliasing"] = uiPreferences.Graphics.AntiAliasingLabel;
        data.SupportedActions.Add("config:Anti-aliasing");
        data.Settings["Texture filtering"] = uiPreferences.Graphics.TextureFiltering ? "On" : "Off";
        data.SupportedActions.Add("config:Texture filtering");
        data.Settings["Field FPS"] = uiPreferences.FieldFps.ToString(System.Globalization.CultureInfo.InvariantCulture);
        data.Settings["World FPS"] = uiPreferences.WorldFps.ToString();
        data.Settings["Battle FPS"] = uiPreferences.BattleFps.ToString();
        data.Settings["World movement speed"] = uiPreferences.WorldMovementSpeedPercent + "%";
        data.Settings["Field movement speed"] = uiPreferences.FieldMovementSpeedPercent + "%";
        data.Settings["Battle speed"] = uiPreferences.BattleSpeedPercent + "%";
        data.Settings["Fast-forward multiplier"] = uiPreferences.FastForwardMultiplier.ToString(System.Globalization.CultureInfo.InvariantCulture);
        data.SupportedActions.UnionWith(["config:World movement speed", "config:Field movement speed", "config:Battle speed", "config:Fast-forward multiplier"]);
        data.Settings["Menu FPS"] = uiPreferences.MenuFps == 0 ? "Unlimited" : uiPreferences.MenuFps.ToString();
        data.Settings["Show FPS"] = uiPreferences.ShowFps ? "On" : "Off";
        data.SupportedActions.Add("config:Show FPS");
        data.SupportedActions.UnionWith(["config:V-Sync", "config:Field FPS", "config:World FPS", "config:Battle FPS", "config:Menu FPS"]);
        if (session.State.Scene == SceneKind.Title)
        {
            data.SupportedActions.UnionWith(["new-game-start", "new-game-crossworld"]);
        }
        data.SaveAvailable = session.State.Scene != SceneKind.Title && !fieldFaulted && !data.CommandSeals.HasFlag(NativeCommandSeal.Save);
        if (data.SaveAvailable)
        {
            data.SupportedActions.Add("save");
        }
        return data;
    }

    private void EnsureLiveMenuCatalog()
    {
        if (liveMenuCatalog is null)
        {
            using var assets = new GameAssets(options.GameDirectory, resources: resourceHost?.Resources);
            LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
            catalog.FindItemOverride = FindInventoryItemOverride;
            catalog.InterfaceLanguage = () => resourceHost?.EffectiveContentLanguage;
            catalog.FindAbilityDescriptionOverride = (ability, language) => resourceHost?.GuardianRules.Description(ability, language);
            catalog.FindGuardianForm = guardianForce => resourceHost?.GuardianForms.SupportsGuardianForce(guardianForce) == true;
            liveMenuCatalog = catalog;
        }
    }

    private NativeRefinementDefinitions ReadLiveRefinementDefinitions()
    {
        using var assets = new GameAssets(options.GameDirectory, resources: resourceHost?.Resources);
        return assets.ReadNativeRefinementDefinitions();
    }

    private bool CanRefineCardAtSelectedGuardianLevel(int cardId)
    {
        if (resourceHost?.GameplayPolicy.MenuRules.RequireLearnedGuardianRefinementLevel != true)
        {
            return true;
        }
        nativeRefinementDefinitions ??= ReadLiveRefinementDefinitions();
        int recipe = nativeRefinementDefinitions.FindRecipeIndex(115, cardId);
        return recipe >= 0 && session.State.CharacterVitals is { } vitals && nativeRefinementDefinitions.LearnedAbilityLevels(vitals).TryGetValue(115, out int level)
            && NativeRefinementDefinitions.MeetsLevelRequirement(nativeRefinementDefinitions.Recipe(115, recipe), level, requireLearnedGuardianLevel: true);
    }

    private NativeCharacterVitals? ReadGuardianResetVitals()
    {
        return !InFf7 && !fieldFaulted && session.State.Scene is SceneKind.Field or SceneKind.WorldMap &&
            ActiveBattle is null && !session.HasActiveBattle && session.State.PendingBattleEncounter is null &&
            battleEntryTransition is null && world?.HasPendingBattle != true ? session.State.CharacterVitals : null;
    }

    private string ReadGuardianResetName(int id)
    {
        EnsureLiveMenuCatalog();
        return LiveMenuData.GuardianForceName(session.State, id, events?.Scene.Names, liveMenuCatalog);
    }

    private void ResetGuardianForceProgress(IReadOnlyCollection<int> ids)
    {
        NativeCharacterVitals current = ReadGuardianResetVitals() ?? throw new InvalidOperationException("Guardian Force progress can be reset between encounters.");
        using GameAssets assets = new(options.GameDirectory, resources: resourceHost?.Resources);
        NativeCharacterVitals reset = current.ResetGuardianForceProgress(ids, assets.ReadNewGameCharacterVitals());
        session.SetCharacterVitals(reset, updateFieldCheckpoints: true);
    }

    private IReadOnlyList<DebugNameTarget> ReadDebugNames()
    {
        if (world is null || ActiveBattle is not null || session.State.Scene is not (SceneKind.Field or SceneKind.WorldMap) || fieldFaulted)
        {
            return [];
        }
        List<DebugNameTarget> targets = [];
        foreach (int identity in Enumerable.Range(0, 11))
        {
            int subject = GameNames.CharacterSubject(identity);
            targets.Add(new DebugNameTarget(subject, world.Events.Scene.Names.GetValueOrDefault(subject, GameNames.DefaultName(subject)), "Character"));
        }
        targets.Add(new DebugNameTarget(2, world.Events.Scene.Names.GetValueOrDefault(2, "Angelo"), "Character"));
        foreach (int identity in Enumerable.Range(0, 16))
        {
            if (session.State.CharacterVitals?.IsGuardianRemoved(identity) == true)
            {
                continue;
            }
            int subject = GameNames.GuardianForceSubject(identity);
            targets.Add(new DebugNameTarget(subject, world.Events.Scene.Names.GetValueOrDefault(subject, GameNames.DefaultName(subject)), "GF"));
        }
        targets.Add(new DebugNameTarget(GameNames.GrieverSubject, world.Events.Scene.Names.GetValueOrDefault(GameNames.GrieverSubject, GameNames.DefaultName(GameNames.GrieverSubject)), "Entity"));
        targets.Add(new DebugNameTarget(GameNames.BokoSubject, world.Events.Scene.Names.GetValueOrDefault(GameNames.BokoSubject) ?? NativePocketStationText.ChocoboName(session.State.PocketStation) ?? GameNames.DefaultName(GameNames.BokoSubject), "Entity"));
        return targets;
    }

    private bool CanEditRenzokukenOptions => !InFf7 && session.State.Scene is SceneKind.Field or SceneKind.WorldMap && session.LimitProgress?.Options978 is not null && ActiveBattle is null && !session.HasActiveBattle && session.State.PendingBattleEncounter is null;

    private void ApplyLiveMenuAction(MenuAction action)
    {
        try
        {
            ApplyLiveMenuActionCore(action);
        }
        catch (Exception exception) when (action.Kind == "config" && !UiPreferences.IsAppearanceSetting(action.SubjectId) && exception is not OperationCanceledException)
        {
            reportBreadcrumbs.Add("settings", action.SubjectId);
            CaptureErrorIncident(exception, "game settings", force: true);
            error = $"Could not apply the setting: {action.SubjectId}.";
            ErrorReporter.SuppressHeldPointer(physicalInput.ReadMouse());
            gameMenus?.Close();
            keyboard.SuppressHeldUiInput();
            drainUiButtons = true;
            Console.Error.WriteLine(exception);
        }
    }

    private void ApplyLiveMenuActionCore(MenuAction action)
    {
        if (action.Kind == "config" && UiPreferences.IsAppearanceSetting(action.SubjectId))
        {
            ApplyAppearancePreferences(uiPreferences.WithSetting(action.SubjectId, action.Value));
            return;
        }
        if (newGamePlusDraft is not null && action.Kind == "config")
        {
            if (action.SubjectId is "Shared magic stock" or "Infinite magic" or "Chocobo World")
            {
                GameplayPreferences preferences = newGamePlusPreferences!;
                newGamePlusPreferences = action.SubjectId switch
                {
                    "Shared magic stock" => preferences with { SharedMagicStock = action.Value == "On" },
                    "Infinite magic" => preferences with { InfiniteMagic = action.Value == "On" },
                    _ => preferences with { ChocoboWorldMode = ChocoboWorldSettings.Parse(action.Value) }
                };
            }
            else
            {
                newGamePlusDraft.Settings = NewGameSettings.Normalize(newGamePlusDraft.Settings.WithSetting(action.SubjectId, action.Value, true));
            }
            newGamePlusPreferences = ResolveNewGamePlusPreferences(newGamePlusDraft.Settings);
            newGamePlusDraft.ConvertMagic(newGamePlusPreferences);
            gameMenus!.InvalidateLiveData();
            return;
        }
        if (action is { Kind: "config", SubjectId: "ATB" })
        {
            if (action.Value is not ("Active" or "Wait") || session.State.Scene is not (SceneKind.Field or SceneKind.WorldMap) || ActiveBattle is not null || session.HasActiveBattle || session.State.PendingBattleEncounter is not null || session.InputConfiguration is not { } timingInput)
            {
                throw new InvalidOperationException("Battle menu timing requires an active save between battles.");
            }
            bool forced = resourceHost?.GameplayPolicy.StatusTimingPolicy?.Wait?.ForceWait == true;
            session.SetInputConfiguration(timingInput.WithBattleWait(forced || action.Value == "Wait"));
            gameMenus?.InvalidateLiveData();
            return;
        }
        if (action is { Kind: "config", SubjectId: "Experience gains" })
        {
            if (action.Value is not ("On" or "Off") || session.State.Scene == SceneKind.Title || ActiveBattle is not null || session.HasActiveBattle ||
                session.State.PendingBattleEncounter is not null || session.InputConfiguration is not { } experienceInput ||
                resourceHost?.GameplayPolicy.Apply(session.State.GameplayPreferences.Tuning).UseSavedExperienceSetting != true)
            {
                throw new InvalidOperationException("Experience gains require an active saved rule between battles.");
            }
            session.SetInputConfiguration(experienceInput.WithExperienceDisabled(action.Value == "Off"));
            gameMenus?.InvalidateLiveData();
            return;
        }
        if (ApplyChocoboWorldMenuAction(action))
        {
            return;
        }
        if (ApplyHardcoreMenuAction(action))
        {
            return;
        }
        if (ApplyMagicRulesMenuAction(action))
        {
            return;
        }
        if (action.Kind == "limit-setting")
        {
            if (!CanEditRenzokukenOptions || action.Value is not ("On" or "Off"))
            {
                throw new InvalidOperationException("Renzokuken options require a saved game between battles.");
            }
            NativeRenzokukenOption option = action.SubjectId switch
            {
                "Auto" => NativeRenzokukenOption.Auto,
                "Indicator" => NativeRenzokukenOption.Indicator,
                _ => throw new InvalidDataException("Invalid Renzokuken option.")
            };
            session.SetRenzokukenOption(option, action.Value == "On");
            return;
        }
        if (action.Kind == "angelo-learn")
        {
            if (!action.SubjectId.StartsWith("limit-", StringComparison.Ordinal) || !int.TryParse(action.SubjectId.AsSpan("limit-".Length), out int index))
            {
                throw new InvalidDataException("Invalid Angelo training ability.");
            }
            session.SelectAngeloLearning(index);
            return;
        }
        if (action.Kind == "new-game-start")
        {
            if (newGamePlusDraft is not null)
            {
                ConfigureNewGamePlus();
                return;
            }
            StartNewGameSession();
            return;
        }
        if (action.Kind == MenuController.PartyReorderAction)
        {
            PlayerActionResult result = world!.Apply(MenuController.MainPartyReorderInput(action));
            if (!result.Accepted)
            {
                gameMenus!.SetActionSound(MenuSound.Error);
            }
            fieldSeconds = 0;
            return;
        }
        if (action.Kind == "party-switch")
        {
            PlayerActionResult result = world!.Apply(NativePartySwitchMenuProjection.PlayerAction(action));
            if (!result.Accepted)
            {
                ShowSaveNotice("The current menu does not permit this party-member exchange.");
            }
            fieldSeconds = 0;
            return;
        }
        if (NativeMagicMenuProjection.IsAction(action))
        {
            PlayerAction magicAction = NativeMagicMenuProjection.PlayerAction(action);
            (int Source, int Spell, int Target)? magicUse = action.Kind == "magic-use" ? NativeMagicMenuInput.Validate(magicAction) : null;
            NativeCharacterVital? targetBefore = magicUse is { } selection ? session.State.CharacterVitals!.Records[selection.Target] : null;
            var beforeCast = crossover;
            PlayerActionResult result = world!.Apply(magicAction);
            if (!result.Accepted)
            {
                throw new NotSupportedException(result.Detail ?? "The current game state cannot accept a magic action.");
            }
            if (magicUse is { } use)
            {
                NativeCharacterVital targetAfter = session.State.CharacterVitals!.Records[use.Target];
                bool changed = !ReferenceEquals(beforeCast, crossover) || targetBefore!.HitPoints != targetAfter.HitPoints || targetBefore.Status != targetAfter.Status;
                gameMenus!.SetActionSound(liveMenuCatalog!.FieldMagicUseSound(use.Spell, changed));
            }
            fieldSeconds = 0;
            return;
        }
        if (NativeRefinementMenuProjection.TryCrossoverCardAction(action, out CrossoverCardKey cardKey, out int cardBatches))
        {
            if (!RefineCrossoverCard(cardKey, cardBatches))
            {
                gameMenus!.PresentActionRejection("Card Mod requires enough cards and room for every resulting item.");
            }
            fieldSeconds = 0;
            return;
        }
        if (action.Kind == "card-mod" && liveMenuCatalog is not null)
        {
            if (session.InputConfiguration?.CommandSeals.HasFlag(NativeCommandSeal.GuardianForce) == true)
            {
                throw new InvalidOperationException(NativeFieldMenuSeals.BlockedMessage);
            }
            if (!action.SubjectId.StartsWith("card-", StringComparison.Ordinal) || !int.TryParse(action.SubjectId.AsSpan(5), out int cardId) || liveMenuCatalog.CardRefinement(cardId) is not { } recipe || !CanRefineCardAtSelectedGuardianLevel(cardId) || !session.RefineCard(recipe))
            {
                gameMenus!.PresentActionRejection("Card Mod requires its learned GF ability, enough cards and room for the complete item result. With Card Mod once enabled, this card must not have been refined in this game.");
                return;
            }
            session.SetEventState(events!.Capture());
            return;
        }
        if (NativeJunctionMenuProjection.IsAction(action))
        {
            PlayerActionResult result = world!.Apply(NativeJunctionMenuProjection.PlayerAction(action));
            if (!result.Accepted)
            {
                throw new NotSupportedException(result.Detail ?? "The current game state cannot accept a menu action.");
            }
            fieldSeconds = 0;
            return;
        }
        if (action.Kind == "native-refine")
        {
            PlayerActionResult result = world!.Apply(NativeRefinementMenuProjection.PlayerAction(action));
            if (!result.Accepted)
            {
                gameMenus!.PresentActionRejection(result.Detail ?? "The current interaction does not permit refinement.");
            }
            fieldSeconds = 0;
            return;
        }
        if (action.Kind is "call-shop-open" or "junk-shop-open" or "ability-shop-close")
        {
            PlayerAction input = action.Kind switch
            {
                "call-shop-open" => new PlayerAction(PlayerActionKind.OpenCallShop, int.Parse(action.SubjectId, System.Globalization.CultureInfo.InvariantCulture)),
                "junk-shop-open" => new PlayerAction(PlayerActionKind.OpenJunkShop),
                _ => new PlayerAction(PlayerActionKind.CloseAbilityShop)
            };
            PlayerActionResult result = world!.Apply(input);
            if (!result.Accepted)
            {
                throw new InvalidOperationException(result.Detail);
            }
            fieldSeconds = 0;
            return;
        }
        if (action.Kind is "shop-buy" or "shop-sell" && (IsNativeShopActive || events?.CalledShop is not null))
        {
            PlayerActionResult result = world!.Apply(NativeShopMenuProjection.PurchaseAction(action));
            if (!result.Accepted)
            {
                gameMenus!.PresentActionRejection(result.Detail ?? gameMenus!.SystemText("shop.purchase.refused", "The shop cannot accept this transaction."));
            }
            fieldSeconds = 0;
            return;
        }
        if (action.Kind is "weapon-character" or "weapon-remodel" && (IsNativeWeaponShopActive || events?.CalledWorkshop is not null))
        {
            PlayerActionResult result = world!.Apply(NativeWeaponShopMenuProjection.PlayerAction(action));
            if (!result.Accepted)
            {
                throw new NotSupportedException(result.Detail);
            }
            fieldSeconds = 0;
            return;
        }
        if (action.Kind is "item-sort" or BattleItemArrangementMenu.Exchange && session.State.Scene is SceneKind.Field or SceneKind.WorldMap)
        {
            if (session.InputConfiguration?.CommandSeals.HasFlag(NativeCommandSeal.Item) == true)
            {
                throw new InvalidOperationException(NativeFieldMenuSeals.BlockedMessage);
            }
            NativeEconomy economy = session.State.Economy ?? throw new NotSupportedException("Item sorting requires the saved inventory.");
            session.SetEconomy(action.Kind == BattleItemArrangementMenu.Exchange
                ? BattleItemArrangementMenu.Apply(economy, resourceHost?.GameplayPolicy.MenuRules ?? NativeMenuRules.Original, liveMenuCatalog!.ExtendedBattleItems, action)
                : economy.SortItems());
            if (session.State.Scene == SceneKind.Field)
            {
                session.SetEventState(events!.Capture());
            }
            return;
        }
        if (action.Kind == "magic-native-sort" && session.State.Scene is SceneKind.Field or SceneKind.WorldMap)
        {
            session.SetCharacterVitals(NativeMagicMenuProjection.RearrangeStock(action, session.State, liveMenuCatalog), updateFieldCheckpoints: true);
            return;
        }
        if (action.Kind is "item-use" or "item-battle" && session.State.Scene is SceneKind.Field or SceneKind.WorldMap)
        {
            int itemId = int.Parse(action.SubjectId.AsSpan("item-".Length), System.Globalization.CultureInfo.InvariantCulture);
            int row = action.Kind == "item-battle" ? 0 : int.Parse(action.TargetId.AsSpan(action.TargetId.StartsWith("item-target-", StringComparison.Ordinal) ? "item-target-".Length : "character-".Length), System.Globalization.CultureInfo.InvariantCulture);
            int countBefore = session.State.Economy!.Items.Where(item => item.ItemId == itemId).Sum(item => item.Count);
            PlayerActionResult result = world!.Apply(new PlayerAction(PlayerActionKind.UseFieldItem, itemId, Text: string.IsNullOrEmpty(action.Value) ? null : action.Value, Quantity: row) { NativeItemSlot = action.NativeItemSlot });
            if (!result.Accepted)
            {
                if (result is { PresentMenuRejection: true, Detail: string feedback })
                {
                    gameMenus!.PresentActionRejection(feedback);
                    return;
                }
                throw new NotSupportedException(result.Detail ?? "The current field cannot accept item use.");
            }
            int countAfter = session.State.Economy!.Items.Where(item => item.ItemId == itemId).Sum(item => item.Count);
            if (liveMenuCatalog?.FieldItem(itemId) is { } itemDefinition && NativeMenuUseFeedback.Item(itemDefinition.Type, countAfter < countBefore) is { } sound)
            {
                gameMenus!.SetActionSound(sound);
            }
            if (action.Kind == "item-battle")
            {
                gameMenus!.Close();
            }
            fieldSeconds = 0;
            return;
        }
        if (action.Kind == "magazine-read" && session.State.Scene is SceneKind.Field or SceneKind.WorldMap)
        {
            int itemId = int.Parse(action.SubjectId.AsSpan("item-".Length), System.Globalization.CultureInfo.InvariantCulture);
            int pageId = int.Parse(action.Value, System.Globalization.CultureInfo.InvariantCulture);
            PlayerActionResult result = world!.Apply(new PlayerAction(PlayerActionKind.ReadMagazinePage, itemId, Quantity: pageId));
            if (!result.Accepted)
            {
                throw new NotSupportedException(result.Detail ?? "The current field cannot open this magazine page.");
            }
            fieldSeconds = 0;
            return;
        }
        if (action.Kind == "save")
        {
            if (session.InputConfiguration?.CommandSeals.HasFlag(NativeCommandSeal.Save) == true)
            {
                throw new InvalidOperationException(NativeFieldMenuSeals.BlockedMessage);
            }
            previousSaveMousePressed = previousUiMousePressed;
            OpenPlayerSaveMenu(PlayerSaveMenuMode.Save);
            return;
        }
        if (action.Kind == "config")
        {
            if (action.SubjectId == "Quick saves")
            {
                throw new InvalidOperationException("Use the quick-save retention editor to review and save this limit.");
            }
            if (action.SubjectId == "Vibration")
            {
                bool enabled = action.Value switch
                {
                    "On" => true,
                    "Off" => false,
                    _ => throw new ArgumentException("Vibration requires On or Off.")
                };
                ControllerSettings settings = keyboard.Profile.Controller;
                ControlsProfile profile = keyboard.Profile.WithControllerSettings(settings.LeftStickDeadZone, settings.RightStickDeadZone, settings.WalkRunThreshold, vibrationEnabled: enabled);
                profile.Save(ControlsPreferencesPath);
                keyboard.Profile = profile;
                return;
            }
            bool allowDifficultyChange = session.State.Scene == SceneKind.Title || gameMenus?.ScreenId == "new-game-options";
            UiPreferences nextPreferences = ReadCurrentUiPreferences().WithSetting(action.SubjectId, action.Value, allowDifficultyChange);
            ApplyCurrentBattleSettings(nextPreferences, action.SubjectId);
            UiPreferences installationPreferences = uiPreferences.WithInstallationSetting(action.SubjectId, action.Value, session.State.Scene != SceneKind.Title, allowDifficultyChange);
            installationPreferences.Save(UiPreferencesPath);
            uiPreferences = installationPreferences;
            SynchronizeMenuPresentation();
            gameMenus?.InvalidateLiveData();
            if (action.SubjectId != "Graphics backend")
            {
                ApplyDisplaySettings();
            }
            if (action.SubjectId == "Graphics backend")
            {
                RequestGraphicsRestartConfirmation(uiPreferences.Graphics.Backend);
            }
            text.FontFamily = uiPreferences.UiFontFamily;
            fieldAudio?.SetOutputPreferences(uiPreferences.MusicVolume, uiPreferences.SoundVolume, uiPreferences.VoiceVolume);
            return;
        }
        throw new NotSupportedException($"Live menu action '{action.Kind}' requires a supported game-owned command.");
    }

    private QuickSaveCleanupResult CommitQuickSaveRetention(int count, int confirmedRemovalCount)
    {
        UiPreferences accepted = uiPreferences.WithInstallationSetting("Quick saves", count.ToString(System.Globalization.CultureInfo.InvariantCulture), session.State.Scene != SceneKind.Title);
        QuickSaveCleanupResult result = playerSaves.CommitQuickSaveCount(count, confirmedRemovalCount, () =>
        {
            accepted.Save(UiPreferencesPath);
            uiPreferences = accepted;
        });
        ff8PlayerSaves.SetQuickSaveCount(count);
        ff7PlayerSaves.SetQuickSaveCount(count);
        gameMenus?.InvalidateLiveData();
        return result;
    }

    private UiPreferences ReadCurrentUiPreferences()
    {
        if (newGamePlusDraft is not null)
        {
            return newGamePlusDraft.Settings with
            {
                MenuPresentation = uiPreferences.MenuPresentation,
                SelectedAppearancePresetId = uiPreferences.SelectedAppearancePresetId,
                CustomJunctionLayout = uiPreferences.CustomJunctionLayout,
                CustomSaveLoadLayout = uiPreferences.CustomSaveLoadLayout,
                AutosaveSlotColor = uiPreferences.AutosaveSlotColor,
                QuickSaveSlotColor = uiPreferences.QuickSaveSlotColor,
                AppearanceLibrary = uiPreferences.AppearanceLibrary,
                PackageAppearancePresets = uiPreferences.PackageAppearancePresets,
                AppearanceDraft = uiPreferences.AppearanceDraft
            };
        }
        if (session.State.Scene == SceneKind.Title)
        {
            return uiPreferences;
        }
        GameplayPreferences gameplay = session.State.PendingGameplayPreferences ?? session.State.GameplayPreferences;
        return uiPreferences with
        {
            BattlePolicy = session.State.FullBattlePlaythrough == true ? "NewGameFullCombat" : "ResearchInstantVictory",
            RandomEncounters = session.State.RandomEncounters?.Enabled == true,
            BattleAllyCount = gameplay.BattleAllyCount == 0 ? world?.ConfiguredBattleAllyCount ?? 0 : gameplay.BattleAllyCount,
            AdditionalEnemies = gameplay.AdditionalEnemies,
            WeaponMagazineRequired = gameplay.WeaponMagazineRequired,
            WeaponUpgradeOrder = gameplay.WeaponUpgradeOrder,
            CardModOnce = gameplay.CardModOnce,
            LimitOncePerTurn = gameplay.LimitOncePerTurn,
            InvincibilityOncePerBattle = gameplay.InvincibilityOncePerBattle,
            SelphieCardSlots = gameplay.SelphieCardSlots,
            DrawOncePerSpell = gameplay.DrawOncePerSpell,
            Difficulty = gameplay.Difficulty,
            AtbMode = gameplay.AtbMode,
            GunbladeMode = gameplay.GunbladeMode,
            BattleAssist = gameplay.BattleAssist,
            TripleTriad = gameplay.TripleTriad,
            GuardianFormsEnabled = gameplay.GuardianFormsEnabled
        };
    }

    private bool IsLimitOncePerTurnForced()
    {
        return ActiveBattle?.ForceLimitOncePerTurn
            ?? session.State.Battle?.Definition.Tuning.ForceLimitOncePerTurn
            ?? resourceHost?.GameplayPolicy.ForcesLimitOncePerTurn
            ?? session.State.GameplayPreferences.Tuning.ForceLimitOncePerTurn;
    }

    private void ApplyCurrentBattleSettings(UiPreferences preferences, string key)
    {
        if (key == "Draw once per spell" && (ActiveBattle is not null || session.HasActiveBattle || session.State.PendingBattleEncounter is not null) && preferences.DrawOncePerSpell != session.State.GameplayPreferences.DrawOncePerSpell)
        {
            throw new InvalidOperationException("Draw once per spell cannot change until the battle ends.");
        }
        if (key == "Invincibility once per battle" && (ActiveBattle is not null || session.HasActiveBattle || session.State.PendingBattleEncounter is not null) && preferences.InvincibilityOncePerBattle != session.State.GameplayPreferences.InvincibilityOncePerBattle)
        {
            throw new InvalidOperationException("Invincibility once per battle cannot change until the battle ends.");
        }
        if (key == "Limit once per turn" && (ActiveBattle is not null || session.HasActiveBattle || session.State.PendingBattleEncounter is not null) && preferences.LimitOncePerTurn != session.State.GameplayPreferences.LimitOncePerTurn)
        {
            throw new InvalidOperationException("Limit once per turn cannot change until the battle ends.");
        }
        if (key == "Limit once per turn" && IsLimitOncePerTurnForced())
        {
            throw new InvalidOperationException("The active rules require one Limit roll per ATB cycle.");
        }
        if (key == "Selphie card Slots" && (ActiveBattle is not null || session.HasActiveBattle || session.State.PendingBattleEncounter is not null) && preferences.SelphieCardSlots != session.State.GameplayPreferences.SelphieCardSlots)
        {
            throw new InvalidOperationException("Selphie card Slots cannot change until the battle ends.");
        }
        if (key == "GF Transformations" && ActiveBattle is { } active && preferences.GuardianFormsEnabled != active.GuardianFormsEnabled)
        {
            throw new InvalidOperationException("GF Transformations cannot change until the battle ends.");
        }
        if (session.State.Scene != SceneKind.Title && key is "Battle policy" or "Random encounters")
        {
            world ??= CreateWorld();
            if (key == "Battle policy")
            {
                world.ApplyBattleInput(new BattleInput(BattleInputKind.ConfigurePlaythrough, FullCombat: preferences.BattlePolicy == "NewGameFullCombat"));
            }
            else if (key == "Random encounters")
            {
                world.ApplyBattleInput(new BattleInput(BattleInputKind.ConfigureEncounters, RandomEncounters: preferences.RandomEncounters));
            }
        }
        if (session.State.Scene != SceneKind.Title && (UiPreferences.TripleTriadSettingKeys.Contains(key) || key is "Weapon magazine required" or "Weapon upgrade order" or "Card Mod once" or "Draw once per spell" or "Limit once per turn" or "Invincibility once per battle" or "Selphie card Slots" or "Difficulty" or "Battle ATB mode" or "Gunblade trigger" or "Battle Assist" or "GF Transformations" or "Battle roster size" or "Additional enemies"))
        {
            world ??= CreateWorld();
            GameplayPreferences current = session.State.PendingGameplayPreferences ?? session.State.GameplayPreferences;
            world.ConfigureGameplayPreferences(current with
            {
                BattleAllyCount = key == "Battle roster size" ? preferences.BattleAllyCount : current.BattleAllyCount,
                AdditionalEnemies = preferences.AdditionalEnemies,
                WeaponMagazineRequired = preferences.WeaponMagazineRequired,
                WeaponUpgradeOrder = preferences.WeaponUpgradeOrder,
                CardModOnce = preferences.CardModOnce,
                LimitOncePerTurn = preferences.LimitOncePerTurn,
                InvincibilityOncePerBattle = preferences.InvincibilityOncePerBattle,
                SelphieCardSlots = preferences.SelphieCardSlots,
                DrawOncePerSpell = preferences.DrawOncePerSpell,
                Difficulty = preferences.Difficulty,
                AtbMode = preferences.AtbMode,
                GunbladeMode = preferences.GunbladeMode,
                BattleAssist = preferences.BattleAssist,
                TripleTriad = preferences.TripleTriad,
                GuardianFormsEnabled = preferences.GuardianFormsEnabled
            });
        }
        if (key == "Difficulty" && debugBattle is not null)
        {
            debugBattle.SetDifficulty(preferences.Difficulty);
        }
        if (key == "Battle ATB mode" && ActiveBattle is not null && ActiveBattle.Mode != preferences.AtbMode)
        {
            ApplyBattleCommand(new BattleInput(BattleInputKind.SetMode, Mode: preferences.AtbMode));
        }
        if (key == "Gunblade trigger" && ActiveBattle is not null && ActiveBattle.GunbladeMode != preferences.GunbladeMode)
        {
            ApplyBattleCommand(new BattleInput(BattleInputKind.SetGunbladeMode, GunbladeMode: preferences.GunbladeMode));
        }
    }

    private bool UpdateGameUi(TimeSpan elapsed, InputFrame input, bool hostOnly = false)
    {
        return UpdateGameUi(elapsed, input, GraphicsDevice.Viewport, hostOnly);
    }

    internal bool UpdateGameUi(TimeSpan elapsed, InputFrame input, Viewport viewport, bool hostOnly)
    {
        if (!hostOnly && SynchronizeNativeSaveMenu())
        {
            return true;
        }
        if (!hostOnly && UpdateNativeTutorialUi(elapsed, input))
        {
            return true;
        }
        if (gameMenus is null)
        {
            return false;
        }
        if (!hostOnly)
        {
            PresentPendingMagicModeReview();
            SynchronizeNativeNamePrompt();
        }
        if (!hostOnly && !gameMenus.IsOpen && !saveMenu.IsOpen && IsNativeGridMenuActive)
        {
            gameMenus.Open(IsNativeWeaponShopActive ? "shop-junk" : IsNativeShopActive ? "shop" : "main", false);
        }
        bool nativeMainWasOpen = !hostOnly && IsNativeGridMenuActive && gameMenus.IsOpen && !gameMenus.IsDemo && !gameMenus.IsNamePrompt;
        bool menuWasOpen = gameMenus.IsOpen;
        MouseState mouse = physicalInput.ReadMouse();
        int wheelDelta = previousMenuWheel is int previousWheel ? mouse.ScrollWheelValue - previousWheel : 0;
        previousMenuWheel = mouse.ScrollWheelValue;
        bool mousePressed = physicalInput.CanRead && mouse.LeftButton == ButtonState.Pressed;
        bool mousePressEdge = mousePressed && !previousUiMousePressed;
        previousUiMousePressed = mousePressed;
        if (saveMenu.IsOpen)
        {
            return false;
        }
        bool searchOwnedInput = gameMenus.IsGuardianSearchEditing || gameMenus.IsModSearchEditing;
        MenuNavigationOwner navigationOwner = MenuNavigationOwner.Begin(gameMenus, keyboard, ref input);
        bool searchOwnershipChanged = false;
        int settingsModalVersion = gameMenus.SettingsModalVersion;
        bool SettingsModalChanged() => gameMenus.SettingsModalVersion != settingsModalVersion;
        void CompleteMenuDispatch(string previousScreen)
        {
            navigationOwner.SuppressHeldNavigationOnChange(gameMenus, keyboard);
            if (SettingsModalChanged())
            {
                keyboard.SuppressHeldUiInput();
            }
            if (previousScreen != gameMenus.ScreenId && previousScreen is "mods-actions" or "mods-diagnostics" or "gf-mod-review")
            {
                searchOwnershipChanged = true;
                keyboard.SuppressHeldUiInput();
            }
            if (searchOwnedInput != (gameMenus.IsGuardianSearchEditing || gameMenus.IsModSearchEditing))
            {
                searchOwnershipChanged = true;
                keyboard.SuppressHeldUiInput();
            }
        }
        void DispatchMenuInput(MenuInput command)
        {
            if (!navigationOwner.OwnsInput(gameMenus) || searchOwnershipChanged || SettingsModalChanged() || playerMenuTransition is not null)
            {
                return;
            }
            string previousScreen = gameMenus.ScreenId;
            gameMenus.Navigate(command);
            CompleteMenuDispatch(previousScreen);
        }
        bool openMenu = keyboard.GameMenuRequested && !ModWorkspaceInput.Handles(gameMenus) && (gameMenus.IsOpen || !ControllerGameplayInput.WorldOwnsMenu(session.State));
        if (openMenu && (gameMenus.IsSettingsModalOpen || gameMenus.IsModSearchEditing || gameMenus.IsScene3DCanvasScreen || gameMenus.ScreenId is Scene3DExitScreen or "mods-preview" or "mods-library-details" or "mods-actions" or "mods-diagnostics" or "gf-mod-review"))
        {
            DispatchMenuInput(MenuInput.Cancel);
            return true;
        }
        if (openMenu && (gameMenus.IsGuardianAbilityWorkspace || gameMenus.IsModManager))
        {
            DispatchMenuInput(MenuInput.Actions);
            return true;
        }
        if (keyboard.DebugRoomRequested && !gameMenus.IsNamePrompt && !gameMenus.IsSettingsModalOpen)
        {
            if (gameMenus.IsDebugRoomOpen || gameMenus.IsSelectingCharacter || gameMenus.IsGuardianAbilityWorkspace || gameMenus.IsJunctionDashboard || gameMenus.IsBattleLoadoutEditor || gameMenus.IsScene3DCanvasScreen || gameMenus.ScreenId == Scene3DExitScreen)
            {
                DispatchMenuInput(MenuInput.Cancel);
                drainUiButtons |= !gameMenus.IsOpen;
                SynchronizeUiMoviePause();
                return true;
            }
            CaptureGameplayTextures();
            if (gameMenus.IsOpen)
            {
                gameMenus.Push("debug-room");
            }
            else
            {
                gameMenus.Open("debug-room", true);
            }
            keyboard.SuppressHeldUiInput();
            SynchronizeUiMoviePause();
            return true;
        }
        else if (openMenu && !gameMenus.IsNamePrompt)
        {
            if (gameMenus.IsOpen)
            {
                if (gameMenus.IsGuardianAbilityWorkspace || gameMenus.IsJunctionDashboard || gameMenus.IsClassicJunctionScreen || gameMenus.IsBattleLoadoutEditor)
                {
                    DispatchMenuInput(MenuInput.Cancel);
                }
                else
                {
                    if (IsPlayerGameplayMenu && !gameMenus.IsDebugRoomOpen && !gameMenus.IsDemo)
                    {
                        BeginPlayerMenuTransition(false);
                        return true;
                    }
                    gameMenus.Close();
                }
            }
            else if (ActiveBattle is not null)
            {
                gameMenus.Open("config", false);
            }
            else if (session.State.Scene == SceneKind.Title || session.State.Scene == SceneKind.WorldMap && session.State.World?.DrawPoint is null || session.State.Scene == SceneKind.Field && events?.CanOpenFieldMenu == true)
            {
                bool gameplayMenu = !hostOnly && !IsNativeGridMenuActive && session.State.Scene is SceneKind.Field or SceneKind.WorldMap;
                if (gameplayMenu)
                {
                    BeginPlayerMenuTransition(true);
                }
                else
                {
                    gameMenus.Open("main", false);
                }
                if (!hostOnly && session.State.Scene == SceneKind.Field && session.VibrationProcess is { } vibration)
                {
                    session.SetVibrationProcess(vibration.StopForSceneTransition());
                }
                if (gameplayMenu)
                {
                    return true;
                }
            }
        }
        if (menuWasOpen && !gameMenus.IsOpen)
        {
            drainUiButtons = true;
        }
        navigationOwner.SuppressHeldNavigationOnChange(gameMenus, keyboard);
        SynchronizeUiMoviePause();
        if (!gameMenus.IsOpen)
        {
            if (CompleteNativeNormalMenu(nativeMainWasOpen))
            {
                return true;
            }
            if (drainUiButtons && keyboard.HasHeldUiButtons)
            {
                if (!hostOnly && events?.PartyMenu is not null)
                {
                    UpdatePartyMenu(gameplayClock.Advance(elapsed, session.State.Scene, events?.IsScriptedInterface == true), default);
                }
                return true;
            }
            drainUiButtons = false;
            SynchronizeUiMoviePause();
            return false;
        }
        if (suppressNativeNameInput)
        {
            suppressNativeNameInput = false;
            return true;
        }
        bool wasTypingName = gameMenus.IsTypingName || gameMenus.IsGuardianSearchEditing || gameMenus.IsModSearchEditing;
        gameMenus.PrepareViewport(viewport.Width, viewport.Height);
        string startingScreen = gameMenus.ScreenId;
        if (gameMenus.IsTurnOrderEditor)
        {
            gameMenus.UpdateTurnOrderEditorInput(keyboard.MenuHorizontalHeld, keyboard.MenuVerticalHeld, keyboard.SampleTime);
        }
        bool workspaceInput = navigationOwner.OwnsInput(gameMenus) && ModWorkspaceInput.TryDispatch(gameMenus, keyboard, input, sliderInputFrame);
        if (workspaceInput)
        {
            CompleteMenuDispatch(startingScreen);
            searchOwnershipChanged |= startingScreen != gameMenus.ScreenId;
        }
        else
        {
            if (keyboard.UiSwitchColumnRequested && gameMenus.IsGuardianAbilityEditor)
            {
                DispatchMenuInput(MenuInput.SwitchColumn);
            }
            if (keyboard.UiPaneFocus != 0 && gameMenus.UsesMenuPaneFocus)
            {
                DispatchMenuInput(keyboard.UiPaneFocus < 0 ? MenuInput.FocusLeft : MenuInput.FocusRight);
            }
            if (input.MenuVertical < 0)
            {
                DispatchMenuInput(MenuInput.Up);
            }
            if (input.MenuVertical > 0)
            {
                DispatchMenuInput(MenuInput.Down);
            }
            if (navigationOwner.OwnsInput(gameMenus) && !searchOwnershipChanged && !SettingsModalChanged())
            {
                string previousScreen = gameMenus.ScreenId;
                if (gameMenus.IsTurnOrderEditor && input.MenuHorizontal != 0)
                {
                    gameMenus.Navigate(input.MenuHorizontal < 0 ? MenuInput.Left : MenuInput.Right);
                }
                else if (!gameMenus.IsTurnOrderEditor)
                {
                    gameMenus.NavigateHorizontal(input, keyboard, sliderInputFrame);
                }
                CompleteMenuDispatch(previousScreen);
            }
            if (input.MenuPage != 0)
            {
                DispatchMenuInput(input.MenuPage < 0 ? MenuInput.PageUp : MenuInput.PageDown);
            }
            if (keyboard.UiCharacterPage < 0)
            {
                DispatchMenuInput(MenuInput.PageLeft);
            }
            if (keyboard.UiCharacterPage > 0)
            {
                DispatchMenuInput(MenuInput.PageRight);
            }
            if (keyboard.UiDetailRequested)
            {
                DispatchMenuInput(MenuInput.Alternate);
            }
            if (input.Confirm || keyboard.UiConfirmRequested)
            {
                DispatchMenuInput(MenuInput.Confirm);
                if (saveMenu.IsOpen || chocoboJourneyActive || windowCloseDecision is not null)
                {
                    return true;
                }
            }
            if (input.Cancel || keyboard.UiCancelRequested)
            {
                DispatchMenuInput(MenuInput.Cancel);
            }
        }
        if (playerMenuTransition is not null)
        {
            return true;
        }
        if (gameMenus.IsOpen)
        {
            if (keyboard.UiTabRequested && gameMenus.IsEditingName)
            {
                DispatchMenuInput(MenuInput.Tab);
            }
            gameMenus.PrepareViewport(viewport.Width, viewport.Height);
            UiView view = gameMenus.BuildView();
            view.Resize(viewport.Width, viewport.Height);
            if (navigationOwner.OwnsInput(gameMenus) && !workspaceInput && (keyboard.UiTabRequested || keyboard.UiReverseTabRequested) && !gameMenus.IsEditingName)
            {
                if (gameMenus.UsesMenuTabNavigation)
                {
                    DispatchMenuInput(keyboard.UiReverseTabRequested ? MenuInput.ReverseTab : MenuInput.Tab);
                }
                else
                {
                    view.Key(UiKey.Tab);
                }
            }
            if (navigationOwner.OwnsInput(gameMenus) && !searchOwnershipChanged && !SettingsModalChanged())
            {
                bool dragInput = !mousePressed || mousePressEdge || keyboard.PointerMoved;
                if (!dragInput || !gameMenus.TurnOrderEditorPointer(mouse.X, mouse.Y, mousePressed))
                {
                    view.Pointer(mouse.X, mouse.Y, mousePressEdge, moved: keyboard.PointerMoved);
                }
                navigationOwner.SuppressHeldNavigationOnChange(gameMenus, keyboard);
                if (chocoboJourneyActive || windowCloseDecision is not null)
                {
                    return true;
                }
                if (SettingsModalChanged())
                {
                    keyboard.SuppressHeldUiInput();
                }
                if (searchOwnedInput != (gameMenus.IsGuardianSearchEditing || gameMenus.IsModSearchEditing))
                {
                    searchOwnershipChanged = true;
                    keyboard.SuppressHeldUiInput();
                }
            }
            if (navigationOwner.OwnsInput(gameMenus) && !searchOwnershipChanged && !SettingsModalChanged() && physicalInput.CanRead && gameMenus.IsOpen)
            {
                gameMenus.HandleMenuWheel(mouse.X, mouse.Y, wheelDelta);
            }
        }
        if (wasTypingName != (gameMenus.IsTypingName || gameMenus.IsGuardianSearchEditing || gameMenus.IsModSearchEditing))
        {
            keyboard.SuppressHeldNameInput();
        }
        if (!gameMenus.IsOpen)
        {
            drainUiButtons = true;
            CompleteNativeNormalMenu(nativeMainWasOpen);
        }
        else if (!hostOnly && !saveMenu.IsOpen && !gameMenus.IsNamePrompt && !gameMenus.IsDemo && !gameMenus.IsDebugRoomOpen && IsNativeGridMenuActive)
        {
            UpdatePartyMenu(gameplayClock.Advance(elapsed, session.State.Scene, events?.IsScriptedInterface == true), default);
        }
        SynchronizeUiMoviePause();
        return true;
    }

    private bool SynchronizeNativeNamePrompt()
    {
        bool queuedOpened = SynchronizeQueuedEntityName();
        if (world?.PendingEntityName is not null || queuedOpened)
        {
            return queuedOpened;
        }
        if (gameMenus is null || events?.CurrentDialogue is not { IsNamePrompt: true } visibleDialogue)
        {
            return false;
        }
        DialogueState dialogue = events.DialogueTemplates.Single(item => item.Channel == visibleDialogue.Channel);
        if (ReferenceEquals(nativeNamePrompt, dialogue) && gameMenus.IsNamePrompt)
        {
            return false;
        }
        nativeNamePrompt = dialogue;
        suppressNativeNameInput = true;
        presentedDialogue = dialogue;
        (selectedChoice, enteredName) = DialoguePresentation.ResolveDraft(dialogue, session.State.DialogueDraft, events.PendingNameDefault ?? throw new InvalidOperationException("A native name prompt requires a default name."));
        int subject = events.PendingNameSubject ?? throw new InvalidOperationException("A native name prompt requires a naming subject.");
        gameMenus.OpenNamePrompt(subject, enteredName, name =>
        {
            PlayerActionResult result = world!.Apply(new PlayerAction(PlayerActionKind.EnterName, Text: name));
            if (!result.Accepted)
            {
                throw new NotSupportedException(result.Detail ?? "The current game state cannot accept the name.");
            }
            enteredName = name;
            dialoguePages.Complete(dialogue);
            session.SetDialogueDraft(null);
            nativeNamePrompt = null;
            fieldSeconds = 0;
            drainUiButtons = true;
        }, new NamePromptOptions(DefaultName: world!.ReadNameDefault(subject)));
        fieldSeconds = 0;
        return true;
    }

    private void UpdateControlsCapturePointer()
    {
        MouseState mouse = physicalInput.ReadMouse();
        bool pressed = physicalInput.CanRead && mouse.LeftButton == ButtonState.Pressed;
        UiView view = gameMenus!.BuildView();
        view.Resize(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        view.Pointer(mouse.X, mouse.Y, pressed && !previousUiMousePressed);
        previousUiMousePressed = pressed;
    }

    private bool IsNativeNormalMenuActive => events?.PartyMenu is { Kind: NativeFieldMenuKind.Normal, Phase: NativePartyMenuPhase.Active };
    private bool IsNativeShopActive => events?.PartyMenu is { Kind: NativeFieldMenuKind.Shop, Phase: NativePartyMenuPhase.Active, Shop: not null };
    private bool IsNativeWeaponShopActive => events?.PartyMenu is { Kind: NativeFieldMenuKind.WeaponShop, Phase: NativePartyMenuPhase.Active, WeaponShop: not null };
    private bool IsNativeGridMenuActive => IsNativeNormalMenuActive || IsNativeShopActive || IsNativeWeaponShopActive;

    private bool CompleteNativeNormalMenu(bool wasPresented)
    {
        if (!wasPresented || ErrorReportOwnsInput || gameMenus!.IsOpen || saveMenu.IsOpen || !IsNativeGridMenuActive)
        {
            return false;
        }
        PlayerActionResult result = world!.Apply(new PlayerAction(PlayerActionKind.Cancel));
        if (!result.Accepted)
        {
            throw new NotSupportedException(result.Detail);
        }
        fieldSeconds = 0;
        drainUiButtons = true;
        return true;
    }

    private void SynchronizeUiMoviePause()
    {
        bool pause = fieldEditor?.Paused == true || TraceModalOpen || worldTransfer is not null || focusPaused || userPaused || updateSave.Paused || playerMenuTransition is not null || gameMenus?.IsOpen == true || drainUiButtons || battleDebug is not null || debugBattle is not null || sceneInspector is not null || modelBrowser is not null || textureBrowser is not null || lightingEditor is not null || localizationWorkbench.CapturesSimulation || authoringCandidates is not null;
        fieldAudio?.SetVoicePresentationPaused(pause);
        if (pause && !uiMovieSuspended)
        {
            movie?.Suspend();
            startupMovie?.Suspend();
            uiMovieSuspended = true;
        }
        else if (!pause && uiMovieSuspended)
        {
            movie?.Resume();
            startupMovie?.Resume();
            uiMovieSuspended = false;
        }
    }

    private void UpdateMenuPresentationHotkey(KeyboardState keys, bool capturing)
    {
        bool pressed = keys.IsKeyDown(Keys.F7);
        if (physicalInput.CanRead && !capturing && pressed && !previousPresentationTogglePressed)
        {
            MenuPresentation presentation = uiPreferences.MenuPresentation == MenuPresentation.Vector ? MenuPresentation.Classic : MenuPresentation.Vector;
            ApplyAppearancePreferences(uiPreferences with { MenuPresentation = presentation });
        }
        previousPresentationTogglePressed = pressed;
    }

    private void SynchronizeMenuPresentation()
    {
        if (gameMenus is not null)
        {
            gameMenus.Presentation = uiPreferences.MenuPresentation;
        }
        if (saveMenu.SwitchLayout(uiPreferences.SaveLoadLayout))
        {
            savesWindowUi = null;
        }
    }

    private void ApplyAppearancePreferences(UiPreferences preferences)
    {
        preferences.Save(UiPreferencesPath);
        uiPreferences = preferences;
        text.FontFamily = preferences.UiFontFamily;
        SynchronizeMenuPresentation();
        gameMenus?.InvalidateLiveData();
    }

    private IReadOnlyList<Mods.UiAppearancePreset>? publishedAppearancePresets;

    private void SynchronizeAppearancePresets()
    {
        IReadOnlyList<Mods.UiAppearancePreset>? published = resourceHost?.Mods.Catalog.UiAppearancePresets;
        if (ReferenceEquals(publishedAppearancePresets, published))
        {
            return;
        }
        publishedAppearancePresets = published;
        uiPreferences = uiPreferences with
        {
            PackageAppearancePresets = published?.Select(preset => new GameUi.UiAppearancePreset(preset.Id, preset.DisplayName, new UiAppearanceStyle
            {
                WindowColor = preset.WindowColor,
                FocusColor = preset.FocusColor,
                Texture = preset.Texture,
                BorderThickness = preset.BorderThickness,
                ComfortableRows = preset.ComfortableRows,
                NavigationLeft = preset.NavigationLeft
            })).ToArray() ?? []
        };
        gameMenus?.InvalidateLiveData();
    }

    private ItemOverride? FindInventoryItemOverride(int itemId) => resourceHost?.ItemOverrides.Find(itemId);

    // Read from the live catalog at draw time, so enabling or reordering a portrait pack applies without a restart.
    private ModFile? FindEnemyPortrait(int modelId) => resourceHost?.Mods.Catalog is { } catalog ? EnemyPortraitMods.Find(catalog, modelId) : null;

    private void DrawGameUi(Rectangle bounds)
    {
        SynchronizeMenuPresentation();
        if (gameMenus?.IsOpen == true && (!saveMenu.IsOpen || saveMenu.ClassicDrawParent) && uiCanvas is not null)
        {
            if (!gameMenus.IsScene3DCanvasScreen)
            {
                batch.Draw(pixel, bounds, Color.Black);
            }
            gameMenus.PrepareViewport(bounds.Width, bounds.Height);
            UiView view = gameMenus.BuildView();
            uiCanvas.UseNativeFonts = NativeGameFonts && !gameMenus.IsLanguageScreen;
            view.Resize(bounds.Width, bounds.Height);
            view.Draw(uiCanvas, gameMenus.CreateTheme());
        }
        DrawPlayerMenuTransition(bounds);
    }

    private object DispatchUiControl(ControlRequest request)
    {
        SynchronizeMenuPresentation();
        if (gameMenus is null)
        {
            throw new InvalidOperationException("UI is not initialized.");
        }
        SynchronizeNativeNamePrompt();
        UiControlCommand command = request.Ui ?? new UiControlCommand();
        if (TryDispatchLocalizationAuthoringControl(request, command) || TryDispatchModelBrowserControl(request, command) || TryDispatchSceneInspectorControl(request, command))
        {
            SynchronizeUiMoviePause();
            return GameUiStatus()!;
        }
        INativeTutorialPresentation? tutorial = world?.Tutorial;
        if (tutorial is not null)
        {
            PresentTutorial(tutorial);
            if (request.Command.Equals("ui-close", StringComparison.OrdinalIgnoreCase))
            {
                ApplyTutorialInput(new PlayerAction(PlayerActionKind.Cancel));
            }
            else if (request.Command.Equals("ui-input", StringComparison.OrdinalIgnoreCase))
            {
                ApplyTutorialInput(new PlayerAction(command.Input switch { MenuInput.Confirm => PlayerActionKind.Confirm, MenuInput.Cancel => PlayerActionKind.Cancel, null => PlayerActionKind.Wait, _ => throw new InvalidOperationException("The tutorial owns semantic menu selection; only confirmation/cancellation is player input.") }));
            }
            else if (!request.Command.Equals("ui-status", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Close the native tutorial at its original confirmation boundary before opening another menu.");
            }
            return GameUiStatus()!;
        }
        if (gameMenus.IsNamePrompt && (request.Command.Equals("ui-close", StringComparison.OrdinalIgnoreCase) || request.Command.Equals("ui-open", StringComparison.OrdinalIgnoreCase) || request.Command.Equals("debug-room", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Confirm the required name prompt before changing screens.");
        }
        bool nativeMainWasOpen = IsNativeGridMenuActive && gameMenus.IsOpen && !gameMenus.IsDemo && !gameMenus.IsNamePrompt;
        if (request.Command.Equals("ui-close", StringComparison.OrdinalIgnoreCase))
        {
            gameMenus.Close();
        }
        else if (request.Command.Equals("ui-open", StringComparison.OrdinalIgnoreCase) || request.Command.Equals("debug-room", StringComparison.OrdinalIgnoreCase))
        {
            gameMenus.Open(command.Screen ?? "debug-room", command.Demo);
        }
        else if (request.Command.Equals("ui-input", StringComparison.OrdinalIgnoreCase))
        {
            if (!gameMenus.IsOpen)
            {
                throw new InvalidOperationException("Open a menu before sending UI input.");
            }
            if (command.Input is MenuInput input)
            {
                gameMenus.Navigate(input);
            }
            if (command.X is float x && command.Y is float y)
            {
                UiView view = gameMenus.BuildView();
                view.Resize(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
                view.Pointer(x, y, command.Pressed && !uiControlPointerPressed);
                uiControlPointerPressed = command.Pressed;
            }
        }
        else if (!request.Command.Equals("ui-status", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("UI commands: debug-room, ui-open, ui-close, ui-input, ui-status.");
        }
        CompleteNativeNormalMenu(nativeMainWasOpen);
        SynchronizeUiMoviePause();
        return GameUiStatus()!;
    }

    private object? GameUiStatus()
    {
        return gameMenus is null ? null : new { gameMenus.IsOpen, gameMenus.IsDemo, gameMenus.ScreenId, gameMenus.Message, gameMenus.ScreenIds, Entries = gameMenus.Entries.Select(entry => new { entry.Id, entry.Label, entry.Enabled }).ToArray(), gameMenus.SelectedIndex, AutomaticPlay = ReadAutoPlayMenuState(), Tutorial = world?.Tutorial?.Status, SceneInspector = SceneInspectorUiStatus(), ModelBrowser = ModelBrowserUiStatus(), Localization = LocalizationAuthoringControlStatus() };
    }
}
