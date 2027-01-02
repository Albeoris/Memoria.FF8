using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private readonly Func<MenuData>? _liveProvider;
    private readonly Action<MenuAction>? _liveAction;
    private readonly Dictionary<string, MenuScreenDefinition> _screens = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _selections = new(StringComparer.Ordinal);
    private readonly Stack<string> _history = new();
    private MenuData? _demo;
    private MenuData? _liveData;
    private bool sortMagicByName;
    private MenuSound? actionSound;
    private bool actionRejected;
    private string _characterId = "";
    private string weaponShopCharacterId = "";
    private string _gfId = "";
    private string _itemId = "";
    internal string BattleOrderSource { get; private set; } = "";
    private int? nativeItemSlot;
    private string _magicId = "";
    private string _cardId = "";
    private string _recipeId = "";
    private string _exchangeId = "";
    private string _junctionSlot = "HP";
    private string _saveSlotId = "";
    private string _battleTargetId = "";
    private string _battleCommand = "Attack";
    private int _commandSlot = 1;
    private int _abilitySlot;
    private UiView? _view;
    private int _testQuestion;
    private int _testCorrect;
    private string _characterSelectionDestination = "";
    private int _characterSelectionIndex;

    public MenuController(Func<MenuData>? liveProvider = null, Action<MenuAction>? liveAction = null)
    {
        _liveProvider = liveProvider;
        _liveAction = liveAction;
        MenuCatalog.Register(this);
        RegisterShopPurchaseScreen();
        RegisterFontPickerScreen();
        RegisterAppearanceEditor();
        RegisterTurnOrderEditor();
        RegisterBestiaryEntryScreen();
        RegisterQuickSaveRetentionScreen();
        RegisterGameplayTuningScreens();
        RegisterBattleLoadoutScreens();
        RegisterNamingScreens();
        RegisterChocoboWorldScreens();
        RegisterChocoboJourneyScreen();
        RegisterMagazineScreens();
        RegisterItemImageScreen();
        RegisterJunctionDashboard();
        RegisterModDiagnostics();
    }

    public bool IsOpen { get; private set; }
    internal int SessionVersion { get; private set; }
    internal bool IsDebugRoomOpen => IsOpen && (ScreenId == "debug-room" || _history.Contains("debug-room"));
    internal bool ShowMainScreenTitle { get; init; }
    public event Action? BattleDebugRequested;
    public event Action? PerformanceTraceRequested;
    public event Action? QuitRequested;
    public event Action? ReturnToTitleRequested;
    public event Action<string>? ScreenOpened;
    public event Action<MenuSound>? SoundRequested;
    internal Func<bool>? DeferRootClose { get; set; }
    public void SetActionSound(MenuSound sound)
    {
        actionSound = sound;
    }

    internal void PresentActionRejection(string text)
    {
        actionRejected = true;
        Message = text;
        SetActionSound(MenuSound.Error);
        _view = null;
    }

    public bool BattleDebugAvailable => BattleDebugRequested is not null;
    internal bool PerformanceTraceAvailable => PerformanceTraceRequested is not null;
    public bool QuitAvailable => QuitRequested is not null;
    internal bool CanRequestExit => QuitAvailable && !IsDemo && !IsFixtureContext && !Ff7Settings;
    public bool ReturnToTitleAvailable => ReturnToTitleRequested is not null;
    public bool IsDemo { get; private set; }
    public bool IsFixtureContext { get; private set; }
    public string ScreenId { get; private set; } = "main";
    private string message = "";
    private Func<string>? systemMessage;
    public string Message
    {
        get => systemMessage?.Invoke() ?? message;
        private set
        {
            systemMessage = null;
            message = value;
        }
    }

    private void SetSystemMessage(Func<string> text)
    {
        systemMessage = text;
    }
    public MenuData Data
    {
        get
        {
            if (IsFixtureContext || IsDemo)
            {
                return _demo!;
            }
            if (_liveData is null)
            {
                _liveData = _liveProvider?.Invoke() ?? new MenuData();
                if (sortMagicByName)
                {
                    SortMagicByName(_liveData);
                }
            }
            return _liveData;
        }
    }
    private static void SortMagicByName(MenuData data)
    {
        data.Magic.Sort((left, right) =>
        {
            int name = string.Compare(left.Name, right.Name, StringComparison.CurrentCultureIgnoreCase);
            return name != 0 ? name : string.Compare(left.Id, right.Id, StringComparison.Ordinal);
        });
    }

    public IReadOnlyCollection<MenuScreenDefinition> Definitions
    {
        get
        {
            EnsureNativeTutorialMenus();
            return _screens.Values.Select(LocalizeSystemScreen).ToArray();
        }
    }

    public IReadOnlyList<string> ScreenIds
    {
        get
        {
            EnsureNativeTutorialMenus();
            return _screens.Keys.ToArray();
        }
    }
    public MenuScreenDefinition CurrentScreen => GetScreen(ScreenId);
    internal MenuScreenDefinition GetScreen(string id) => LocalizeSystemScreen(_screens[id]);
    public int SelectedIndex => IsJunctionDashboard ? Math.Max(0, Entries.ToList().FindIndex(entry => entry.Id == junctionFocus)) : IsBattleLoadoutEditor ? SelectedBattleLoadoutIndex() : _selections.GetValueOrDefault(ScreenId);
    public IReadOnlyList<MenuEntry> Entries => LocalizeSystemEntries(CurrentScreen.Entries(this));
    public MenuEntry? SelectedEntry
    {
        get
        {
            IReadOnlyList<MenuEntry> entries = Entries;
            return entries.Count == 0 ? null : entries[Math.Clamp(SelectedIndex, 0, entries.Count - 1)];
        }
    }
    public MenuCharacter? Character => _characterId.Length > 0 ? Data.Characters.FirstOrDefault(c => c.Id == _characterId) ?? (IsJunctionDashboard && junctionVisited.Contains(_characterId) ? Data.JunctionPlanner?.Snapshot.Characters.FirstOrDefault(c => c.Id == _characterId) : null) : Data.Characters.FirstOrDefault(c => c.InParty) ?? Data.Characters.FirstOrDefault();
    public string ExchangeId => _exchangeId;
    public bool IsSelectingCharacter => _characterSelectionDestination.Length > 0;
    public string CharacterSelectionDestination => _characterSelectionDestination;
    public int CharacterSelectionIndex => _characterSelectionIndex;
    public IReadOnlyList<MenuCharacter> CharacterChoices => Data.Characters.Where(character => !string.IsNullOrWhiteSpace(character.Id)).OrderByDescending(character => character.InParty).ToArray();
    public MenuGuardianForce? GuardianForce => Data.GuardianForces.FirstOrDefault(g => g.Id == _gfId) ?? Data.GuardianForces.FirstOrDefault();
    public MenuItem? Item => _itemId.Length == 0 ? Data.Items.FirstOrDefault() : Data.Items.FirstOrDefault(item => item.Id == _itemId && (nativeItemSlot is null || item.NativeItemSlot == nativeItemSlot));
    public MenuMagic? Magic => _magicId.Length > 0 ? Data.Magic.FirstOrDefault(m => m.Id == _magicId && m.CharacterId == Character?.Id) : Data.Magic.FirstOrDefault(m => m.CharacterId == Character?.Id);
    public MenuCard? Card => Data.Cards.FirstOrDefault(c => c.Id == _cardId) ?? Data.Cards.FirstOrDefault();
    public MenuRecipe? Recipe => _recipeId.Length > 0 ? Data.Recipes.FirstOrDefault(r => r.Id == _recipeId) : Data.Recipes.FirstOrDefault();
    public MenuSaveSlot? SaveSlot => Data.SaveSlots.FirstOrDefault(s => s.Id == _saveSlotId) ?? Data.SaveSlots.FirstOrDefault();
    public MenuBattleTarget? BattleTarget => Data.BattleTargets.FirstOrDefault(t => t.Id == _battleTargetId) ?? Data.BattleTargets.FirstOrDefault();
    public string BattleCommand => _battleCommand;
    public string JunctionSlot => _junctionSlot;
    public int CommandSlot => _commandSlot;
    public int AbilitySlot => _abilitySlot;
    public int TestQuestion => _testQuestion;
    public int TestCorrect => _testCorrect;
    public UiView? View => _view;

    public void Register(MenuScreenDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(definition.Id))
        {
            throw new ArgumentException("A menu screen requires a stable ID.", nameof(definition));
        }
        _screens[definition.Id] = definition;
        _view = null;
    }

    private string ResolveOpeningScreen(string screenId)
    {
        screenId = ResolveJunctionDashboard(screenId);
        EnsureNativeTutorialScreen(screenId);
        return screenId;
    }

    public void Open(string screenId = "main", bool demo = false)
    {
        SessionVersion++;
        CancelSliderRepeat();
        if (screenId == BattleLoadoutScreen)
        {
            if (!IsOpen || !IsBattleLoadoutEditor)
            {
                Open("debug-battle", demo);
                Execute(new("loadout-open"));
            }
            return;
        }
        if (RequestBattleLoadoutExit(() => Open(screenId, demo)))
        {
            return;
        }
        CancelPendingCatalogComparison();
        ClearPreviewIndex();
        CloseModPreview();
        catalogSearchEditing = false;
        screenId = ResolveSettingsAlias(screenId);
        screenId = ResolveOpeningScreen(screenId);
        if (!demo && screenId is "save" or "save-confirm")
        {
            throw new InvalidOperationException("Open Save from the main menu to access player save slots.");
        }
        if (!_screens.ContainsKey(screenId))
        {
            throw new ArgumentException($"Unknown menu screen '{screenId}'.", nameof(screenId));
        }
        CloseAbilityShop();
        DismissSettingsModal(returnToSettings: false);
        IsFixtureContext = demo && !screenId.StartsWith("debug-", StringComparison.Ordinal);
        ClearBattleLearningReview();
        ClearAngeloLearningReview();
        exitGame = null;
        pendingJunctionExchange = null;
        pendingGuardianForceTransfer = null;
        classicJunctionGuardianEditedCharacter = null;
        classicJunctionVisit = null;
        ResetClassicJunctionTransition();
        CancelControlsCapture();
        _nameTarget = null;
        _nameOptions = null;
        _acceptName = null;
        _nameHighSurrogate = null;
        if (IsDemo != demo)
        {
            _magicId = "";
            _recipeId = "";
            _refinementAbilityId = "";
        }
        IsDemo = demo;
        _liveData = null;
        if (demo)
        {
            _demo ??= MenuDemoData.Create();
            if (sortMagicByName)
            {
                SortMagicByName(_demo);
            }
            BattleLimitFamily? family = MenuLimitFamilies.ForScreen(screenId);
            var fixtureCharacter = _demo.Characters.FirstOrDefault(c => MenuLimitFamilies.Resolve(c) == (family == BattleLimitFamily.AngelWing ? BattleLimitFamily.Combine : family));
            if (fixtureCharacter != null)
            {
                _characterId = fixtureCharacter.Id;
            }
        }
        if (!Data.Characters.Any(character => character.Id == _characterId))
        {
            _characterId = "";
        }
        IsOpen = true;
        ScreenId = screenId;
        settingsPaneScreen = null;
        PrepareControlsScreen(screenId);
        InitializeScreenCursor(screenId);
        if (screenId.StartsWith("config-controller", StringComparison.Ordinal))
        {
            _controlsDevice = ControlDevice.Controller;
        }
        else if (screenId.StartsWith("config-keyboard", StringComparison.Ordinal))
        {
            _controlsDevice = ControlDevice.Keyboard;
        }
        _history.Clear();
        _characterSelectionDestination = "";
        ResetMainPartyReorder();
        if (demo && CurrentScreen.Layout == MenuLayout.BattleHud && Character?.InParty != true)
        {
            _characterId = Data.Characters.FirstOrDefault(character => character.InParty)?.Id ?? "";
        }
        Message = "";
        _view = null;
        ScreenOpened?.Invoke(ScreenId);
    }

    public void InvalidateLiveData()
    {
        string? selected = ScreenId.StartsWith("status", StringComparison.Ordinal) || ScreenId is "magic-use" or "magic-stock" or "magic-exchange" or "junction-stock" ? SelectedEntry?.Id : null;
        int previousIndex = SelectedIndex;
        _liveData = null;
        _view = null;
        if (ScreenId.StartsWith("status", StringComparison.Ordinal))
        {
            RefreshStatusSelection(selected, previousIndex);
            return;
        }
        if (selected is not null)
        {
            int index = Entries.ToList().FindIndex(entry => entry.Id == selected);
            if (index >= 0)
            {
                _selections[ScreenId] = index;
            }
        }
    }

    internal void RefreshCachedPlayTime(TimeSpan playTime)
    {
        if (_liveData is not { } data)
        {
            return;
        }

        bool displayChanged = data.PlayTime?.Ticks / TimeSpan.TicksPerMinute != playTime.Ticks / TimeSpan.TicksPerMinute;
        data.PlayTime = playTime;
        if (ScreenId == "main" && IsFf7PartyPage && ff7Time is not null)
        {
            ff7Time.Text = Ff7PlayTime(playTime);
        }
        else if (displayChanged && ScreenId == "main")
        {
            _view = null;
        }
    }

    private static string? AbilityShopDestination(MenuAction? action) => action?.Kind switch
    {
        "call-shop-open" => "shop",
        "junk-shop-open" => "shop-junk",
        _ => null
    };

    private void CloseAbilityShop()
    {
        if (IsOpen && ScreenId.StartsWith("shop", StringComparison.Ordinal) && Data.SupportedActions.Contains("ability-shop-close"))
        {
            Execute(new MenuAction("ability-shop-close"));
        }
    }

    public void Close()
    {
        CancelPendingCatalogComparison();
        ClearPreviewIndex();
        installedSearchEditing = false;
        catalogSearchEditing = false;
        CancelSliderRepeat();
        if (RequestBattleLoadoutExit(Close))
        {
            return;
        }
        CloseAbilityShop();
        DismissSettingsModal(returnToSettings: false);
        junctionEditor = "";
        junctionPlan = null;
        junctionReview = false;
        classicJunctionVisit = null;
        ResetClassicJunctionTransition();
        ClearBattleLearningReview();
        ClearAngeloLearningReview();
        exitGame = null;
        if (ScreenId == "mode-review")
        {
            cancelMagicRules?.Invoke();
            cancelMagicRules = null;
            applyMagicRules = null;
            _liveData = null;
        }
        CancelControlsCapture();
        IsOpen = false;
        SessionVersion++;
        CloseModPreview();
        catalogSearchEditing = false;
        _nameTarget = null;
        _nameOptions = null;
        _acceptName = null;
        _nameHighSurrogate = null;
        _view = null;
        _history.Clear();
        _characterSelectionDestination = "";
        ResetMainPartyReorder();
    }

    public void Navigate(MenuInput input)
    {
        if (!IsOpen || IsCapturingControls)
        {
            return;
        }
        if (NavigateTurnOrderEditor(input) || NavigateBestiaryEntry(input))
        {
            return;
        }
        if (NavigateShopPurchase(input))
        {
            return;
        }
        if (NavigateSettingsModal(input) || NavigateSettingsPanes(input))
        {
            return;
        }
        if (NavigateNewGamePlus(input))
        {
            return;
        }
        if (NavigateBattleLoadoutEditor(input))
        {
            return;
        }
        if (NavigateJunctionDashboard(input))
        {
            return;
        }
        if (NavigateModManager(input))
        {
            return;
        }
        if (IsRosterScreen && input is MenuInput.PageLeft or MenuInput.PageRight)
        {
            BuildView().Key(input == MenuInput.PageLeft ? UiKey.PageUp : UiKey.PageDown);
            return;
        }
        if (NavigateGuardianEditor(input))
        {
            return;
        }
        if (NavigateNaming(input))
        {
            return;
        }
        if (IsItemImageOpen)
        {
            if (input == MenuInput.Cancel)
            {
                Back();
            }
            return;
        }
        if (TryNavigateMagazine(input))
        {
            return;
        }
        if (TryNavigateNativeTutorialBrowser(input))
        {
            return;
        }
        if (TryNavigateNativeTutorialExam(input))
        {
            return;
        }
        if (IsSelectingCharacter)
        {
            NavigateCharacterSelection(input);
            return;
        }
        if (NavigateMainPartyReorder(input))
        {
            return;
        }
        if (NavigateGuardianGrid(input) || NavigateClassicJunction(input))
        {
            return;
        }
        if (ScreenId == "junction-gf-confirm" && input is MenuInput.PageLeft or MenuInput.PageRight)
        {
            return;
        }
        if (NavigateAbilityJunction(input))
        {
            return;
        }
        if (NavigateMagicJunction(input))
        {
            return;
        }
        if (NavigateNativeSwitch(input) || NavigateFf7CharacterSheet(input) || NavigateStatusContent(input))
        {
            return;
        }
        var entries = Entries;
        if (IsHostSettingsScreen && input is MenuInput.Up or MenuInput.Down)
        {
            Select(SelectedIndex + (input == MenuInput.Up ? -1 : 1), entries.Count);
            return;
        }
        if (input is MenuInput.Left or MenuInput.Right && ChangeControlsSetting(input == MenuInput.Left ? -1 : 1))
        {
            return;
        }
        UiView view = BuildView();
        if (input is MenuInput.PageLeft or MenuInput.PageRight && (ScreenId is "item-battle-order" or "item-battle-position" || IsFf7PartyPage))
        {
            if (!IsFf7PartyPage || view.FocusedElement is UiList { Orientation: UiOrientation.Vertical, Paginated: true } or UiScrollPanel)
            {
                view.Key(input == MenuInput.PageLeft ? UiKey.PageUp : UiKey.PageDown);
            }
            return;
        }
        if (view.FocusedElement is UiList { Orientation: UiOrientation.Horizontal } navigation &&
            (navigation.Id == "inventory-navigation" || navigation.Id == "commands" && ScreenId is "item" or "magic" or "ff7-item-commands") &&
            input is MenuInput.Left or MenuInput.Right or MenuInput.Up or MenuInput.Down or MenuInput.Confirm)
        {
            bool rootNavigation = navigation.Id == "commands";
            view.Key(input switch
            {
                MenuInput.Left => UiKey.Left,
                MenuInput.Right => UiKey.Right,
                MenuInput.Up => rootNavigation ? UiKey.Left : UiKey.Up,
                MenuInput.Down => rootNavigation ? UiKey.Right : UiKey.Down,
                _ => UiKey.Confirm
            });
            return;
        }
        if (view.FocusedElement is not UiList && (input is MenuInput.Up or MenuInput.Down || input is MenuInput.Left or MenuInput.Right && !IsConfigSettingsScreen && !IsHostSettingsScreen && ScreenId != "quick-save-editor"))
        {
            view.Key(input switch
            {
                MenuInput.Left => UiKey.Left,
                MenuInput.Right => UiKey.Right,
                MenuInput.Up => UiKey.Up,
                _ => UiKey.Down
            });
            string? focusedId = view.FocusedElement?.Id;
            int focusedIndex = -1;
            for (int index = 0; index < entries.Count; index++)
            {
                if (entries[index].Id == focusedId)
                {
                    focusedIndex = index;
                    break;
                }
            }
            if (focusedIndex >= 0 && focusedIndex != SelectedIndex)
            {
                Select(focusedIndex, entries.Count);
            }
            return;
        }
        if (view.FocusedElement is UiList { Orientation: UiOrientation.Vertical, Paginated: true } list && !(ScreenId == "shop-junk" && input is MenuInput.Up or MenuInput.Down) &&
            (input is MenuInput.PageUp or MenuInput.PageDown || input is MenuInput.Left or MenuInput.Right && !IsConfigSettingsScreen && !IsHostSettingsScreen || list.Id != "commands" && input is MenuInput.Up or MenuInput.Down))
        {
            view.Key(input switch
            {
                MenuInput.Left => UiKey.Left,
                MenuInput.Right => UiKey.Right,
                MenuInput.Up => UiKey.Up,
                MenuInput.Down => UiKey.Down,
                MenuInput.PageUp => UiKey.PageUp,
                _ => UiKey.PageDown
            });
            return;
        }
        var columns = Math.Max(1, CurrentScreen.Columns);
        switch (input)
        {
            case MenuInput.Tab:
                BuildView().Key(UiKey.Tab);
                break;
            case MenuInput.PageUp:
            case MenuInput.PageDown:
                BuildView().Key(input == MenuInput.PageUp ? UiKey.PageUp : UiKey.PageDown);
                break;
            case MenuInput.Up:
                Select(SelectedIndex - columns, entries.Count);
                break;
            case MenuInput.Down:
                Select(SelectedIndex + columns, entries.Count);
                break;
            case MenuInput.Left:
                if (ChangeControlsSetting(-1))
                {
                }
                else if (IsConfigSettingsScreen || IsHostSettingsScreen || ScreenId == "quick-save-editor")
                {
                    ChangeSetting(-1);
                }
                else
                {
                    Select(SelectedIndex - 1, entries.Count);
                }
                break;
            case MenuInput.Right:
                if (ChangeControlsSetting(1))
                {
                }
                else if (IsConfigSettingsScreen || IsHostSettingsScreen || ScreenId == "quick-save-editor")
                {
                    ChangeSetting(1);
                }
                else
                {
                    Select(SelectedIndex + 1, entries.Count);
                }
                break;
            case MenuInput.PageLeft:
                ChangePageSubject(-1);
                break;
            case MenuInput.PageRight:
                ChangePageSubject(1);
                break;
            case MenuInput.Alternate:
                if (ScreenId is "ability" or "gf-learn" or "gf-abilities" && SelectedEntry?.Action?.Kind == "gf-passive-toggle")
                {
                    Activate(SelectedIndex);
                }
                else if (ScreenId.StartsWith("status", StringComparison.Ordinal) && ScreenId != "status-limit")
                {
                    Push("status-limit");
                }
                break;
            case MenuInput.Confirm:
                if (_view?.Key(UiKey.Confirm) != true)
                {
                    Activate(SelectedIndex);
                }
                break;
            case MenuInput.Cancel:
                Back();
                break;
        }
    }

    private bool NavigateMagicJunction(MenuInput input)
    {
        if (ScreenId is not ("junction-magic" or "junction-element" or "junction-status") || input is not (MenuInput.Left or MenuInput.Right))
        {
            return false;
        }
        string destination = (ScreenId, input) switch
        {
            ("junction-magic", MenuInput.Left) => "junction-element",
            ("junction-element", MenuInput.Left) => "junction-status",
            ("junction-element", MenuInput.Right) => "junction-magic",
            ("junction-status", MenuInput.Right) => "junction-element",
            _ => ScreenId
        };
        if (destination != ScreenId)
        {
            ScreenId = destination;
            Message = "";
            _view = null;
            SoundRequested?.Invoke(MenuSound.Move);
            ScreenOpened?.Invoke(ScreenId);
        }
        return true;
    }

    public void Push(string screenId)
    {
        CancelSliderRepeat();
        ResetMainPartyReorder();
        if (screenId == BattleLoadoutScreen && battleLoadoutEditor is null)
        {
            Execute(new("loadout-open"));
            return;
        }
        if (screenId != BattleLoadoutScreen && RequestBattleLoadoutExit(() => Push(screenId)))
        {
            return;
        }
        screenId = ResolveOpeningScreen(screenId);
        if (!_screens.ContainsKey(screenId))
        {
            SetSystemMessage(() => FormatSystemText("ui.push.message.screen.is.not.registered", "Screen \u0027{0}\u0027 is not registered.", screenId));
            return;
        }
        if (ScreenId == "debug-gallery")
        {
            if (!_screens[screenId].GalleryEligible)
            {
                SetSystemMessage(() => SystemText("ui.push.message.this.tool.has.no.isolated.fixture.adapter", "This tool has no isolated fixture adapter."));
                return;
            }
            IsFixtureContext = true;
            _demo ??= MenuDemoData.Create();
        }
        DismissSettingsModal(returnToSettings: false);
        if (!IsModDestination(ScreenId) || !IsModDestination(screenId))
        {
            _history.Push(ScreenId);
        }
        bool preserveClassicPicker = IsClassicJunctionScreen;
        string source = ScreenId;
        ScreenId = screenId;
        BeginClassicJunctionCategoryTransition(source);
        PrepareControlsScreen(screenId);
        InitializeScreenCursor(screenId, preserveClassicPicker);
        if (screenId == "item-battle-position")
        {
            _selections[screenId] = _selections.GetValueOrDefault("item-battle-order");
        }
        ScreenOpened?.Invoke(ScreenId);
        Message = "";
        _view = null;
    }

    internal Action<string>? Scene3DAction { get; set; }

    public void Back()
    {
        BackCore(playSound: true);
    }

    internal void BackCore(bool playSound)
    {
        CancelSliderRepeat();
        if (RequestRosterExit() || CancelMainPartyReorder())
        {
            return;
        }
        if (DismissSettingsModal())
        {
            SoundRequested?.Invoke(MenuSound.Cancel);
            return;
        }
        if (CloseSettingsDrawer())
        {
            return;
        }
        if (BackFromLanguage())
        {
            return;
        }
        if (BackFromBattleLoadoutEditor())
        {
            return;
        }
        if (ScreenId == "field-scene-3d-edit" && Scene3DAction is not null)
        {
            Scene3DAction("close");
            return;
        }
        if (ScreenId == "mods-preview")
        {
            CloseModPreview();
        }
        if (BackNewGamePlus())
        {
            return;
        }
        if (ScreenId == "shop-junk" && SelectedIndex >= Data.Characters.Count && Data.Characters.Count > 0)
        {
            _selections[ScreenId] = Math.Max(0, Data.Characters.FindIndex(character => character.Id == weaponShopCharacterId));
            Message = "";
            _view = null;
            SoundRequested?.Invoke(MenuSound.Cancel);
            return;
        }
        if (BackFromJunctionDashboard())
        {
            return;
        }
        if ((ScreenId == "junction" || _history.Count == 0 && ScreenId != "junction-hp-confirm") && RequestClassicJunctionHitPointsNotice(MenuInput.Cancel))
        {
            return;
        }
        if (ScreenId == "localization-review" && (localizationPreparation is not null || localizationWriting is not null))
        {
            localizationCancellation?.Cancel();
            localizationProgress = "Cancelling…";
            return;
        }
        if (ScreenId is "gf-ability-dirty" or "gf-ability-review")
        {
            guardianAfterDiscard = null;
        }
        if (BackFromBattleLearning())
        {
            return;
        }
        if (ScreenId == "switch-junction-confirm")
        {
            pendingJunctionExchange = null;
        }
        if (ScreenId == "junction-gf-confirm")
        {
            pendingGuardianForceTransfer = null;
        }
        if (ScreenId == "mode-review")
        {
            cancelMagicRules?.Invoke();
            cancelMagicRules = null;
            applyMagicRules = null;
            _liveData = null;
        }
        if (IsNamePrompt)
        {
            DeleteNameCharacter();
            return;
        }
        if (playSound)
        {
            SoundRequested?.Invoke(MenuSound.Cancel);
        }
        if (IsSelectingCharacter)
        {
            _characterSelectionDestination = "";
            Message = "";
            _view = null;
            return;
        }
        if (IsCapturingControls)
        {
            CancelControlsCapture();
            return;
        }
        if (ScreenId is "shop" or "shop-junk" && _history.Count > 0)
        {
            CloseAbilityShop();
        }
        if (LeaveClassicJunctionOptionsAfterGuardianForceEdit())
        {
            return;
        }
        if (_history.TryPop(out var previous))
        {
            string source = ScreenId;
            ScreenId = previous;
            BeginClassicJunctionCategoryTransition(source);
            if (ScreenId == "debug-gallery")
            {
                IsFixtureContext = false;
            }
            PrepareControlsScreen(ScreenId);
            ScreenOpened?.Invoke(ScreenId);
            Message = "";
            _view = null;
        }
        else
        {
            if (DeferRootClose?.Invoke() != true)
            {
                Close();
            }
        }
    }

    private void Select(int index, int count)
    {
        int start = 0;
        if (ScreenId == "shop-junk")
        {
            int characterCount = Data.Characters.Count;
            if (SelectedIndex < characterCount)
            {
                count = characterCount;
            }
            else
            {
                start = characterCount;
                count -= characterCount;
            }
        }
        int next = count == 0 ? start : start + ((index - start) % count + count) % count;
        if (next != SelectedIndex)
        {
            CancelSliderRepeat();
            if (ScreenId is "shop-junk" or "ability" || IsClassicJunctionScreen || IsFf7PartyPage)
            {
                Message = "";
            }
            SoundRequested?.Invoke(MenuSound.Move);
        }
        _selections[ScreenId] = next;
        if (IsPlayerWorkspaceScreen)
        {
            RememberSettingsEntry(next);
        }
        RememberControlsSelection();
        if (ScreenId == "font-picker" && SelectedEntry?.Id.StartsWith("family:", StringComparison.Ordinal) == true)
        {
            selectedFontId = SelectedEntry.Id;
        }
        if (ScreenId == "mods" && SelectedEntry?.Action is { Kind: "mod-open-card" or "mod-toggle" or "mod-settings-open" } modAction)
        {
            selectedModId = modAction.SubjectId;
            modSelectedOrdinal = Math.Max(0, Array.FindIndex(InstalledModRows(), row => row.Id.Equals(selectedModId, StringComparison.OrdinalIgnoreCase)));
            modFocusedControlId = "commands";
        }
        else if (ScreenId == "mods" && SelectedEntry is { } modEntry)
        {
            modFocusedControlId = modEntry.Id;
        }
        else if (ScreenId == "mods-create" && SelectedEntry is { } createEntry)
        {
            createModsFocusedControlId = createEntry.Id;
        }
        _view = null;
    }

    private void BeginCharacterSelection(string destination)
    {
        IReadOnlyList<MenuCharacter> choices = CharacterChoices;
        if (choices.Count == 0)
        {
            SetSystemMessage(() => SystemText("ui.begincharacterselection.message.no.characters.are.available", "No characters are available."));
            return;
        }
        _characterSelectionDestination = destination;
        _characterSelectionIndex = Math.Max(0, Array.FindIndex(choices.ToArray(), character => character.Id == _characterId));
        SetSystemMessage(() => SystemText("ui.begincharacterselection.message.select.a.character", "Select a character."));
        _view = null;
    }

    private void NavigateCharacterSelection(MenuInput input)
    {
        IReadOnlyList<MenuCharacter> choices = CharacterChoices;
        if (input == MenuInput.Cancel)
        {
            Back();
            return;
        }
        if (choices.Count == 0)
        {
            SetSystemMessage(() => SystemText("ui.navigatecharacterselection.message.no.characters.are.available", "No characters are available."));
            return;
        }
        if (input == MenuInput.Confirm)
        {
            string? focusedId = _view?.FocusedElement?.Id;
            ChooseCharacter(choices.Any(character => character.Id == focusedId) ? focusedId! : choices[Math.Clamp(_characterSelectionIndex, 0, choices.Count - 1)].Id);
            return;
        }
        int direction = input switch
        {
            MenuInput.Up or MenuInput.Left or MenuInput.PageLeft => -1,
            MenuInput.Down or MenuInput.Right or MenuInput.PageRight or MenuInput.Tab => 1,
            _ => 0
        };
        if (direction == 0)
        {
            return;
        }
        int next = (_characterSelectionIndex + direction + choices.Count) % choices.Count;
        if (next != _characterSelectionIndex)
        {
            SoundRequested?.Invoke(MenuSound.Move);
        }
        _characterSelectionIndex = next;
        _view = null;
    }

    public void ChooseCharacter(string id)
    {
        if (!IsSelectingCharacter || !CharacterChoices.Any(character => character.Id == id))
        {
            return;
        }
        string destination = _characterSelectionDestination;
        _characterId = id;
        _magicId = "";
        _characterSelectionDestination = "";
        Push(destination);
        SoundRequested?.Invoke(MenuSound.Confirm);
    }

    private void ChangePageSubject(int delta)
    {
        if (ScreenId is "gf-learn" or "gf-abilities")
        {
            var guardianForces = Data.GuardianForces;
            if (guardianForces.Count == 0)
            {
                return;
            }
            int guardianForceIndex = guardianForces.FindIndex(force => force.Id == GuardianForce?.Id);
            _gfId = guardianForces[(guardianForceIndex + delta + guardianForces.Count) % guardianForces.Count].Id;
            _selections[ScreenId] = Math.Clamp(SelectedIndex, 0, Math.Max(0, Entries.Count - 1));
            FocusBattleLearnedAbility();
            _view = null;
            return;
        }
        var characters = Data.Characters;
        if (characters.Count == 0)
        {
            SetSystemMessage(() => SystemText("ui.changepagesubject.message.character.data.is.unavailable", "Character data is unavailable."));
            return;
        }
        var index = characters.FindIndex(c => c.Id == Character?.Id);
        _characterId = characters[(index + delta + characters.Count) % characters.Count].Id;
        _magicId = "";
        if (!IsDemo)
        {
            _abilitySlot = Math.Clamp(_abilitySlot, 0, Math.Max(0, (Character?.AbilitySlots ?? 2) - 1));
        }
        ReconcileStatusSubject();
        _view = null;
    }

    private void Activate(int index)
    {
        if (IsSelectingCharacter)
        {
            return;
        }
        ResetMainPartyReorder();
        var entries = Entries;
        if (index < 0 || index >= entries.Count)
        {
            return;
        }
        if (ScreenId == "shop-junk" && (index < Data.Characters.Count) != (SelectedIndex < Data.Characters.Count))
        {
            return;
        }
        _selections[ScreenId] = index;
        var entry = entries[index];
        if (IsPlayerWorkspaceScreen)
        {
            settingsEntryFocus[ScreenId] = entry.Id;
        }
        Activate(entry);
    }

    private void Activate(MenuEntry entry)
    {
        bool captureBinding = IsControlsBindingList && entry.Action?.Kind == "controls-select";
        if (!entry.Enabled)
        {
            Message = entry.DisabledReason ?? entry.Help;
            if (ScreenId.StartsWith("ability", StringComparison.Ordinal) || IsClassicJunctionScreen || IsFf7PartyPage)
            {
                SoundRequested?.Invoke(MenuSound.Error);
            }
            _view = null;
            return;
        }
        if (ScreenId == "main" && (entry.Destination is "junction" or "status" || entry.Destination == "magic" && !Data.SharedMagicStock))
        {
            BeginCharacterSelection(entry.Destination);
            SoundRequested?.Invoke(MenuSound.Confirm);
            return;
        }
        actionSound = null;
        if (entry.Action != null)
        {
            Execute(entry.Action);
            if (ScreenId == "shop-junk" && entry.Action.Kind == "weapon-character" && Message.Length == 0 && Data.Items.Count > 0)
            {
                weaponShopCharacterId = entry.Id;
                _selections[ScreenId] = Data.Characters.Count;
            }
        }
        if (entry.Destination != null && (IsDemo || AbilityShopDestination(entry.Action) is null))
        {
            Push(entry.Destination);
        }
        if (captureBinding)
        {
            Execute(new("controls-capture", Value: "return-to-list"));
        }
        if (entry.Action?.Kind is not ("menu-back" or "name-save"))
        {
            SoundRequested?.Invoke(actionSound ?? MenuSound.Confirm);
        }
        _view = null;
    }

    private void ChangeSetting(int direction, int steps = 1)
    {
        if (ScreenId == "quick-save-editor" && SelectedEntry?.Id == "quick-save-value")
        {
            ChangeQuickSaveDraft(direction * steps);
            return;
        }
        if (SelectedEntry?.Enabled != true)
        {
            return;
        }
        var setting = MenuSettings.Definitions.FirstOrDefault(s => s.Id == SelectedEntry?.Id);
        if (setting == null)
        {
            return;
        }
        if (IsConfigSettingsScreen)
        {
            setting = ResolveConfigSetting(setting);
        }
        if (setting.Id is "UI font" or "Dialogue font" or "Quick saves")
        {
            return;
        }
        var current = IsHostSettingsScreen || setting.Id == "UI font" && (IsDemo || _readPreferences is not null) ? HostSettingValue(setting.Id) : Data.Settings.GetValueOrDefault(setting.Id);
        if (IsConfigSettingsScreen && TryConfigNumbers(setting, out float[] numbers))
        {
            float number = float.TryParse(current?.TrimEnd('%'), System.Globalization.CultureInfo.InvariantCulture, out float parsed) ? parsed : numbers[0];
            if (setting.Id is "Music volume" or "Effect volume" or "Voice volume")
            {
                float volume = Math.Clamp(number + direction * steps, 0, 100);
                if (volume != number)
                {
                    SetConfigValue(setting, volume);
                }
                return;
            }
            int numberIndex = direction > 0 ? Array.FindIndex(numbers, candidate => candidate > number) : Array.FindLastIndex(numbers, candidate => candidate < number);
            if (numberIndex < 0)
            {
                numberIndex = direction > 0 ? numbers.Length - 1 : 0;
            }
            float next = numbers[Math.Clamp(numberIndex + direction * (steps - 1), 0, numbers.Length - 1)];
            if (next != number)
            {
                SetConfigValue(setting, next);
                SoundRequested?.Invoke(MenuSound.Move);
            }
            return;
        }
        var index = Array.IndexOf(setting.Values, current);
        Execute(new MenuAction(IsHostSettingsScreen ? "host-config" : "config", setting.Id, Value: setting.Values[(index + direction + setting.Values.Length) % setting.Values.Length]));
        SoundRequested?.Invoke(MenuSound.Move);
    }

    internal string PendingAngeloMove { get; private set; } = "";

    public void Execute(MenuAction action)
    {
        _view = null;
        if (ExecuteShopPurchaseAction(action))
        {
            return;
        }
        if (RejectUnavailableChocoboWorldMode(action))
        {
            return;
        }
        if (ExecuteBestiaryAction(action) || ExecuteRoster(action) || ExecuteAppearanceAction(action) || ExecuteLanguageAction(action) || ExecuteNewGamePlus(action) || ExecuteGuardianForceReset(action) || ExecuteTitleMusicAction(action))
        {
            return;
        }
        if (TryExecuteJunctionDashboard(action))
        {
            return;
        }
        if (ExecuteClassicJunctionHitPointsNotice(action))
        {
            return;
        }
        if (TryHandleLocalizationAction(action))
        {
            return;
        }
        if (action.Kind == "angelo-learn" && ScreenId == "status-angelo-warning" && !PendingAngeloIsValid())
        {
            ReconcileStatusSubject();
            return;
        }
        if (action.Kind == "angelo-confirm")
        {
            pendingAngeloOwner = Character?.Id ?? "";
            PendingAngeloMove = action.SubjectId;
            Push("status-angelo-warning");
            SelectEntry("status-angelo-warning", "no");
            return;
        }
        if (action.Kind == "angelo-cancel")
        {
            Back();
            return;
        }
        if (ExecuteHardcoreConfirmation(ref action))
        {
            return;
        }
        if (ExecuteChocoboWorldAction(action))
        {
            return;
        }
        if (ExecuteBattleLoadoutAction(action) || ExecuteFixtureAction(action) || ExecuteFontPickerAction(action) || ExecuteQuickSaveRetentionAction(action) || ExecuteGameplayTuningAction(action))
        {
            return;
        }
        if (ExecuteJunctionExchangeConfirmation(action))
        {
            return;
        }
        if (ExecuteGuardianForceTransfer(action))
        {
            return;
        }
        if (ExecuteTitleExitAction(action))
        {
            return;
        }
        if (ExecuteMagicRulesAction(action))
        {
            return;
        }
        if (TryExecuteNativeTutorialBrowser(action))
        {
            return;
        }
        if (TryExecuteNativeTutorialExam(action))
        {
            return;
        }
        if (ExecuteGuardianEditorAction(action))
        {
            return;
        }
        if (ExecuteModAction(action))
        {
            return;
        }
        if (ExecuteNamingAction(action))
        {
            return;
        }
        if (ExecuteHostSettingsAction(action))
        {
            return;
        }
        if (ExecuteAutoPlayAction(action))
        {
            return;
        }
        if (ExecuteControlsAction(action))
        {
            return;
        }
        if (action.Kind == "field-scene-3d" && Scene3DAction is not null)
        {
            Scene3DAction(action.SubjectId);
            return;
        }
        if (ExecuteModelBrowserAction(action) || ExecuteSceneInspectorAction(action) || ExecuteWorldSwitchAction(action) || ExecuteLocalizationWorkbenchAction(action) || ExecuteLightingAuthoringAction(action))
        {
            return;
        }
        switch (action.Kind)
        {
            case "debug-save":
                if (IsOpen && ScreenId == "debug-session" && canSaveDebugSession?.Invoke() == true)
                {
                    saveDebugSession?.Invoke();
                }
                return;
            case "return-to-title":
                if (IsOpen && ScreenId == "debug-quit")
                {
                    ReturnToTitleRequested?.Invoke();
                }
                return;
            case "start-fps-trace":
                if (IsOpen && ScreenId is ("debug-room" or "debug-diagnostics") && PerformanceTraceRequested is not null)
                {
                    bool fromDiagnostics = ScreenId == "debug-diagnostics";
                    Back();
                    if (fromDiagnostics && IsOpen && ScreenId == "debug-room")
                    {
                        Back();
                    }
                    PerformanceTraceRequested.Invoke();
                }
                return;
            case "quit-game":
                if (IsOpen && ScreenId == "main" && CanRequestExit && !IsSelectingCharacter)
                {
                    QuitRequested?.Invoke();
                }
                return;
            case "open-battle-debug":
                if (BattleDebugRequested is null)
                {
                    SetSystemMessage(() => SystemText("ui.execute.message.the.battle.laboratory.is.not.connected.to.this", "The battle laboratory is not connected to this menu host."));
                    return;
                }
                BattleDebugRequested.Invoke();
                return;
            case "menu-back":
                Back();
                return;
            case "select-character":
                bool changedCharacter = _characterId != action.SubjectId;
                _characterId = action.SubjectId;
                _magicId = "";
                if (changedCharacter)
                {
                    ReconcileStatusSubject();
                }
                return;
            case "select-gf":
                _gfId = action.SubjectId;
                return;
            case "select-battle-row":
                BattleOrderSource = action.SubjectId;
                return;
            case "select-item":
                _itemId = action.SubjectId;
                nativeItemSlot = action.NativeItemSlot;
                if (!IsDemo && ScreenId == "item-use" && Item?.NativeMagazinePages.Length > 0)
                {
                    ShowMagazinePage(0);
                }
                return;
            case "magazine-page":
                ShowMagazinePage(_magazineIndex + int.Parse(action.Value, System.Globalization.CultureInfo.InvariantCulture));
                return;
            case "select-magic":
                _magicId = action.SubjectId;
                return;
            case "select-card":
                _cardId = action.SubjectId;
                return;
            case "select-refinement-ability":
                _refinementAbilityId = action.SubjectId;
                _recipeId = Data.Recipes.FirstOrDefault(recipe => RefinementAbilityId(recipe) == _refinementAbilityId)?.Id ?? "";
                return;
            case "select-refinement-target":
                _characterId = action.SubjectId;
                return;
            case "select-recipe":
                _recipeId = action.SubjectId;
                _refinementAbilityId = Recipe is { } recipe ? RefinementAbilityId(recipe) : "";
                return;
            case "select-exchange":
                _exchangeId = action.SubjectId;
                if (ScreenId == "switch-party-target" && _exchangeId == EmptySwitchSlotId)
                {
                    InitializeScreenCursor(ScreenId);
                }
                return;
            case "select-slot":
                _junctionSlot = action.SubjectId;
                return;
            case "select-save-slot":
                _saveSlotId = action.SubjectId;
                return;
            case "select-battle-command":
                _battleCommand = action.SubjectId;
                return;
            case "select-battle-gf":
                _battleCommand = "GF";
                _gfId = action.SubjectId;
                return;
            case "select-battle-target":
                _battleTargetId = action.SubjectId;
                return;
            case "select-command-slot":
                _commandSlot = int.Parse(action.SubjectId);
                return;
            case "select-ability-slot":
                _abilitySlot = int.Parse(action.SubjectId);
                return;
            case "test-answer":
                if (!IsDemo)
                {
                    SetSystemMessage(() => SystemText("ui.execute.message.the.original.seed.test.bank.and.rank.mutation", "The original SeeD test bank and rank mutation contract are not available."));
                    return;
                }
                if (action.Value == (_testQuestion % 2 == 0 ? "Yes" : "No"))
                {
                    _testCorrect++;
                }
                _testQuestion++;
                SetSystemMessage(() => _testQuestion >= 10 ? FormatSystemText("ui.execute.message.fixture.completed.10.no.native.seed.rank.changed", "Fixture completed: {0}/10. No native SeeD rank changed.", _testCorrect) : FormatSystemText("ui.execute.message.fixture.answer.recorded.10", "Fixture answer recorded ({0}/10).", _testQuestion));
                return;
            case "test-reset":
                _testQuestion = 0;
                _testCorrect = 0;
                return;
            case "demo-reset":
                if (IsDemo)
                {
                    _demo = MenuDemoData.Create();
                    SetSystemMessage(() => SystemText("ui.execute.message.all.synthetic.fixture.changes.reset", "All synthetic fixture changes reset."));
                }
                return;
        }
        bool editedClassicGuardianForce = IsClassicJunctionGuardianEdit(action);
        if (!IsDemo)
        {
            string? abilityShop = AbilityShopDestination(action);
            if (abilityShop is not null && !IsOpen)
            {
                return;
            }
            if (action.Kind is "magic-use" or "magic-transfer")
            {
                if (Magic is not { Quantity: > 0 } selectedMagic)
                {
                    SetSystemMessage(() => SystemText("ui.execute.message.selected.magic.stock.is.no.longer.available.select", "Selected magic stock is no longer available. Select a spell again."));
                    return;
                }
                action = action with { SubjectId = selectedMagic.Id, TargetId = action.Kind == "magic-transfer" && action.TargetId.Length == 0 ? _exchangeId : action.TargetId };
                if (Character?.CurrentHp is null || Data.Characters.FirstOrDefault(character => character.Id == action.TargetId)?.CurrentHp is null)
                {
                    SetSystemMessage(() => SystemText("ui.execute.message.magic.requires.exact.saved.hp.values.for.the", "Magic requires exact saved HP values for the selected characters."));
                    return;
                }
            }
            var supported = Data.SupportedActions.Contains(action.Kind) || Data.SupportedActions.Contains($"{action.Kind}:{action.SubjectId}");
            if (!supported || _liveAction == null)
            {
                SetSystemMessage(() => FormatSystemText("ui.execute.message.unsupported.native.contract.this.view.remains.read.only", "Unsupported native contract: {0}. This view remains read-only.", action.Kind));
                return;
            }
            if (action.Kind is "junction-gf" or "junction-gf-reassign" or "junction-command" or "junction-ability" or "junction-magic" or "junction-off" or "junction-auto" && Character is null)
            {
                SetSystemMessage(() => SystemText("ui.execute.message.selected.character.data.is.unavailable", "Selected character data is unavailable."));
                return;
            }
            action = action.Kind switch
            {
                "party-switch" or "junction-exchange" => action with { SubjectId = _exchangeId },
                "item-use" => action with { SubjectId = Item?.Id ?? "", NativeItemSlot = Item?.NativeItemSlot },
                "magic-native-sort" => action with { TargetId = Character?.Id ?? "" },
                "junction-gf" => action with { TargetId = Character?.Id ?? "" },
                "junction-off" => action with { TargetId = Character?.Id ?? "" },
                "junction-auto" => action with { TargetId = Character?.Id ?? "" },
                "attack-mode" => action with { TargetId = Character?.Id ?? "" },
                "junction-command" => action with { TargetId = Character?.Id ?? "", Value = (_commandSlot - 1).ToString(System.Globalization.CultureInfo.InvariantCulture) },
                "junction-ability" => action with { TargetId = Character?.Id ?? "", Value = _abilitySlot.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                "junction-magic-reassign" => action with { TargetId = Character?.Id ?? "", Value = _junctionSlot },
                "junction-magic" => action with { TargetId = Character?.Id ?? "", Value = _junctionSlot },
                "gf-learn" or "gf-passive-toggle" when action.TargetId.Length == 0 => action with { TargetId = GuardianForce?.Id ?? "" },
                _ => action
            };
            if (!PrepareClassicJunctionMutation(action, out var junctionBefore))
            {
                return;
            }
            if (!ApplyLiveMenuAction(action))
            {
                return;
            }
            if (junctionBefore is not null && readClassicJunctionVitals?.Invoke() is { } junctionAfter)
            {
                classicJunctionVisit?.ObserveMutation(junctionBefore, junctionAfter);
            }
            if (editedClassicGuardianForce)
            {
                classicJunctionGuardianEditedCharacter = action.TargetId;
            }
            if (abilityShop is not null && Data.SupportedActions.Contains("ability-shop-close"))
            {
                Push(abilityShop);
            }
            if (action.Kind == BattleItemArrangementMenu.Exchange && ScreenId == "item-battle-position")
            {
                _selections["item-battle-order"] = SelectedIndex;
                BackCore(false);
            }
            if (action.Kind == "angelo-learn" && ScreenId == "status-angelo-warning")
            {
                Back();
            }
            if (action.Kind == "native-refine" && ScreenId == "ability-refine" && _history.TryPeek(out string? refinementParent) && refinementParent is "ability-recipes" or "ability-refine-target")
            {
                BackCore(false);
                if (ScreenId == "ability-refine-target" && !RefinementRecipients().Any(entry => entry.Enabled))
                {
                    BackCore(false);
                }
            }
            if (action.Kind == "native-refine" && ScreenId == "ability-recipes")
            {
                _selections[ScreenId] = Math.Clamp(SelectedIndex, 0, Math.Max(0, Entries.Count - 1));
            }
            if (action.Kind == "item-use" && !Data.Items.Any(item => item.Id == action.SubjectId && item.Quantity > 0 && item.NativeFieldUseSupported))
            {
                while (_history.Count > 0 && _history.Peek() != "item-use")
                {
                    _history.Pop();
                }
                if (_history.Count > 0)
                {
                    _history.Pop();
                }
                ScreenId = "item-use";
                _itemId = "";
                nativeItemSlot = null;
            }
            if (action.Kind is "party-switch" or "junction-exchange")
            {
                ScreenId = _history.TryPop(out string? sourceScreen) ? sourceScreen : action.Kind == "party-switch" ? "switch-party" : "switch-junction";
                ScreenOpened?.Invoke(ScreenId);
            }
            if (IsClassicJunctionScreen)
            {
                CompleteClassicJunctionAction(action);
            }
            else if (action.Kind is "junction-magic" or "junction-auto")
            {
                ScreenId = _history.TryPop(out string? previous) ? previous : action.Kind == "junction-auto" ? "junction" : "junction-magic";
                ScreenOpened?.Invoke(ScreenId);
                _view = null;
            }
            Message = "";
            return;
        }
        if (!ApplyDemo(action))
        {
            SetSystemMessage(() => FormatSystemText("ui.applydemo.message.unsupported.contract.no.fixture.mutation.is.defined", "Unsupported contract: {0}. No fixture mutation is defined.", action.Kind));
        }
        else if (IsClassicJunctionScreen)
        {
            if (editedClassicGuardianForce)
            {
                classicJunctionGuardianEditedCharacter = Character?.Id;
            }
            CompleteClassicJunctionAction(action);
        }
    }

    private bool ApplyDemo(MenuAction action)
    {
        var data = Data;
        var character = Character;
        var targetId = action.Kind == "magic-transfer" && action.TargetId.Length == 0 ? _exchangeId : action.TargetId;
        var target = data.Characters.FirstOrDefault(c => c.Id == targetId);
        switch (action.Kind)
        {
            case "battle-preview":
                SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.target.preview.no.combat.effect.was.executed", "Fixture {0} target preview: {1}. No combat effect was executed.", action.Value, data.BattleTargets.FirstOrDefault(t => t.Id == action.TargetId)?.Name ?? target?.Name ?? action.TargetId));
                break;
            case "battle-draw":
                if (action.Value == "Stock" && Magic is { } drawn)
                {
                    var quantity = Math.Min(3, 100 - drawn.Quantity);
                    drawn.Quantity += quantity;
                    SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.stocked.native.draw.formulas.are.unsupported", "Fixture stocked {0} {1}; native Draw formulas are unsupported.", quantity, drawn.Name));
                }
                else
                {
                    SetSystemMessage(() => SystemText("ui.applydemo.message.fixture.cast.preview.selected.no.combat.spell.was", "Fixture Cast preview selected; no combat spell was executed."));
                }
                break;
            case "card-mod":
                if (Card is { Quantity: > 0, RefinementItemId: not null, RefinementQuantity: > 0 } card)
                {
                    var output = data.Items.FirstOrDefault(i => i.Id == card.RefinementItemId);
                    if (output != null)
                    {
                        card.Quantity--;
                        output.Quantity += card.RefinementQuantity.Value;
                        SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.card.mod.produced.original.card.recipes.are", "Fixture Card Mod produced {0} {1}; original card recipes are not inferred.", card.RefinementQuantity, output.Name));
                    }
                }
                break;
            case "load":
                SetSystemMessage(() => SystemText("ui.applydemo.message.fixture.load.confirmation.accepted.no.native.save.or", "Fixture load confirmation accepted. No native save or game state was loaded."));
                break;
            case "limit-setting":
                var limitOwner = target ?? character;
                if (limitOwner != null)
                {
                    limitOwner.LimitSettings[action.SubjectId] = action.Value;
                    if (action.SubjectId is "Auto" or "Indicator" or "Duel-Auto" or "Angel Wing")
                    {
                        limitOwner.LimitToggles[action.SubjectId] = action.Value == "On";
                    }
                    SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture", "Fixture {0} {1}: {2}.", limitOwner.Name, action.SubjectId, action.Value));
                }
                break;
            case "slot-do-over":
                var slotOwner = target ?? character;
                if (slotOwner is { SlotPreview.Count: > 0 })
                {
                    var preview = int.TryParse(slotOwner.LimitSettings.GetValueOrDefault("Preview index"), out var oldPreview) ? oldPreview : 0;
                    slotOwner.LimitSettings["Preview index"] = ((preview + 1) % slotOwner.SlotPreview.Count).ToString();
                    SetSystemMessage(() => SystemText("ui.applydemo.message.fixture.slot.preview.advanced.original.random.outcomes.are", "Fixture Slot preview advanced; original random outcomes are not simulated."));
                }
                break;
            case "slot-select":
                SetSystemMessage(() => SystemText("ui.applydemo.message.fixture.spell.preview.selected.no.battle.spell.was", "Fixture spell preview selected. No battle spell was cast."));
                break;
            case "config":
                data.Settings[action.SubjectId] = action.Value;
                SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.alternate", "Fixture {0}: {1}", action.SubjectId, action.Value));
                break;
            case "item-use":
                if (Item is { Quantity: > 0 } item && target != null)
                {
                    if (item.DemoHealing > 0)
                    {
                        target.CurrentHp = Math.Min(target.MaximumHp ?? 0, (target.CurrentHp ?? 0) + item.DemoHealing);
                        item.Quantity--;
                        SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.restored.s.hp", "Fixture: {0} restored {1}\u0027s HP.", item.Name, target.Name));
                    }
                    else if (item.Name is "Antidote" or "Remedy")
                    {
                        target.SavedStatuses = 0;
                        target.Conditions.Clear();
                        item.Quantity--;
                        SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.conditions.cleared.on", "Fixture: conditions cleared on {0}.", target.Name));
                    }
                    else
                    {
                        SetSystemMessage(() => SystemText("ui.applydemo.message.this.fixture.item.has.no.simulated.field.effect", "This fixture item has no simulated field effect."));
                    }
                }
                break;
            case "item-sort":
                data.Items.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal));
                SetSystemMessage(() => SystemText("ui.applydemo.message.fixture.inventory.sorted.by.name", "Fixture inventory sorted by name."));
                break;
            case "item-move":
                var sourceIndex = data.Items.FindIndex(i => i.Id == _itemId);
                var targetIndex = data.Items.FindIndex(i => i.Id == action.TargetId);
                if (sourceIndex >= 0 && targetIndex >= 0)
                {
                    (data.Items[sourceIndex], data.Items[targetIndex]) = (data.Items[targetIndex], data.Items[sourceIndex]);
                    SetSystemMessage(() => SystemText("ui.applydemo.message.fixture.item.positions.exchanged", "Fixture item positions exchanged."));
                }
                break;
            case "magic-use":
                if (Magic is { Quantity: > 0, DemoHealing: > 0 } magic && target != null)
                {
                    target.CurrentHp = Math.Min(target.MaximumHp ?? 0, (target.CurrentHp ?? 0) + magic.DemoHealing);
                    magic.Quantity--;
                    SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.cast.on", "Fixture: cast {0} on {1}.", magic.Name, target.Name));
                }
                else
                {
                    SetSystemMessage(() => SystemText("ui.applydemo.message.this.fixture.spell.has.no.simulated.field.effect", "This fixture spell has no simulated field effect."));
                }
                break;
            case "magic-transfer":
                if (Magic is { Quantity: > 0 } stock && target != null && target.Id != stock.CharacterId)
                {
                    var destination = data.Magic.FirstOrDefault(m => m.CharacterId == target.Id && m.Id == stock.Id);
                    if (destination != null)
                    {
                        var requested = int.TryParse(action.Value, out var amount) ? Math.Max(0, amount) : stock.Quantity;
                        var quantity = Math.Min(requested, Math.Min(stock.Quantity, 100 - destination.Quantity));
                        stock.Quantity -= quantity;
                        destination.Quantity += quantity;
                        SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.transferred.to", "Fixture: transferred {0} {1} to {2}.", quantity, stock.Name, target.Name));
                    }
                }
                break;
            case "magic-sort":
                data.Magic.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal));
                SetSystemMessage(() => SystemText("ui.applydemo.message.fixture.magic.stocks.sorted.by.name", "Fixture magic stocks sorted by name."));
                break;
            case "junction-gf-reassign":
            case "junction-gf":
                if (character != null)
                {
                    if (!character.GuardianForceIds.Remove(action.SubjectId))
                    {
                        foreach (var owner in data.Characters)
                        {
                            owner.GuardianForceIds.Remove(action.SubjectId);
                        }
                        character.GuardianForceIds.Add(action.SubjectId);
                    }
                    SetSystemMessage(() => SystemText("ui.applydemo.message.fixture.gf.ownership.toggled.native.junction.effects.are", "Fixture GF ownership toggled. Native junction effects are not calculated."));
                }
                break;
            case "junction-magic-reassign":
            case "junction-magic":
                if (character != null)
                {
                    if (action.SubjectId == "0")
                    {
                        character.Junctions.Remove(_junctionSlot);
                    }
                    else
                    {
                        character.Junctions[_junctionSlot] = action.Value;
                    }
                    SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.junction.native.stat.effects.are.not.calculated", "Fixture {0} junction: {1}. Native stat effects are not calculated.", _junctionSlot, action.Value));
                }
                break;
            case "junction-off":
                if (character != null)
                {
                    character.Junctions.Clear();
                    if (action.Value == "All")
                    {
                        character.GuardianForceIds.Clear();
                    }
                    SetSystemMessage(() => SystemText("ui.applydemo.message.fixture.junctions.removed", "Fixture junctions removed."));
                }
                break;
            case "junction-auto":
                if (character != null)
                {
                    var slot = action.Value == "Magic" ? "Mag" : action.Value == "Defense" ? "Vit" : "Str";
                    character.Junctions[slot] = "Ultima";
                    SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.assigned.ultima.original.auto.optimization.is.unsupported", "Fixture {0} assigned Ultima; original Auto optimization is unsupported.", slot));
                }
                break;
            case "junction-command":
                if (character != null)
                {
                    var slot = _commandSlot;
                    while (character.Commands.Count <= slot)
                    {
                        character.Commands.Add("Empty");
                    }
                    character.Commands[slot] = action.Value;
                    SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.command.slot", "Fixture command slot {0}: {1}.", slot + 1, action.Value));
                }
                break;
            case "junction-ability":
                if (character != null)
                {
                    while (character.Abilities.Count <= _abilitySlot)
                    {
                        character.Abilities.Add("Empty");
                    }
                    character.Abilities[_abilitySlot] = action.Value;
                    SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.ability.slot", "Fixture ability slot {0}: {1}.", _abilitySlot + 1, action.Value));
                }
                break;
            case "gf-learn":
                if (GuardianForce != null)
                {
                    GuardianForce.Learning = action.Value;
                    GuardianForce.LearningAbilityId = action.SubjectId;
                    SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.is.learning", "Fixture {0} is learning {1}.", GuardianForce.Name, action.Value));
                }
                break;
            case "party-switch":
                var source = data.Characters.FirstOrDefault(c => c.Id == _exchangeId);
                if (source != null && target != null)
                {
                    (source.InParty, target.InParty) = (target.InParty, source.InParty);
                    SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.party.membership.exchanged", "Fixture party membership exchanged: {0} / {1}.", source.Name, target.Name));
                }
                break;
            case "junction-exchange":
                var other = data.Characters.FirstOrDefault(c => c.Id == _exchangeId);
                if (other != null && target != null)
                {
                    var oldJunctions = other.Junctions.ToArray();
                    other.Junctions.Clear();
                    foreach (var pair in target.Junctions)
                    {
                        other.Junctions[pair.Key] = pair.Value;
                    }
                    target.Junctions.Clear();
                    foreach (var pair in oldJunctions)
                    {
                        target.Junctions[pair.Key] = pair.Value;
                    }
                    var oldGfs = other.GuardianForceIds.ToArray();
                    other.GuardianForceIds.Clear();
                    other.GuardianForceIds.AddRange(target.GuardianForceIds);
                    target.GuardianForceIds.Clear();
                    target.GuardianForceIds.AddRange(oldGfs);
                    var oldCommands = other.Commands.ToArray();
                    other.Commands.Clear();
                    other.Commands.AddRange(target.Commands);
                    target.Commands.Clear();
                    target.Commands.AddRange(oldCommands);
                    var oldAbilities = other.Abilities.ToArray();
                    other.Abilities.Clear();
                    other.Abilities.AddRange(target.Abilities);
                    target.Abilities.Clear();
                    target.Abilities.AddRange(oldAbilities);
                    foreach (var spell in data.Magic)
                    {
                        if (spell.CharacterId == other.Id)
                        {
                            spell.CharacterId = target.Id;
                        }
                        else if (spell.CharacterId == target.Id)
                        {
                            spell.CharacterId = other.Id;
                        }
                    }
                    SetSystemMessage(() => SystemText("ui.applydemo.message.fixture.gf.magic.command.ability.and.stat.junctions", "Fixture GF, magic, command, ability and stat junctions exchanged."));
                }
                break;
            case "refine":
                if (Recipe is { } recipe && character != null)
                {
                    var ingredient = data.Items.FirstOrDefault(i => i.Id == recipe.IngredientId);
                    var result = data.Magic.FirstOrDefault(m => m.Id == recipe.ResultId && m.CharacterId == character.Id);
                    if (ingredient != null && result != null)
                    {
                        var available = Math.Min(ingredient.Quantity / recipe.IngredientQuantity, (100 - result.Quantity) / recipe.ResultQuantity);
                        var requested = action.Value == "All" ? available : int.TryParse(action.Value, out var amount) ? Math.Max(0, amount) : 1;
                        var count = Math.Min(requested, available);
                        if (count > 0)
                        {
                            ingredient.Quantity -= recipe.IngredientQuantity * count;
                            result.Quantity += recipe.ResultQuantity * count;
                            SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.recipe.produced", "Fixture recipe \u00D7{0} produced {1} {2}.", count, recipe.ResultQuantity * count, recipe.ResultName));
                        }
                        else
                        {
                            SetSystemMessage(() => SystemText("ui.applydemo.message.fixture.recipe.lacks.ingredients.or.exceeds.the.100", "Fixture recipe lacks ingredients or exceeds the 100 stock capacity."));
                        }
                    }
                    else
                    {
                        SetSystemMessage(() => SystemText("ui.applydemo.message.fixture.recipe.lacks.ingredients.or.exceeds.the.100", "Fixture recipe lacks ingredients or exceeds the 100 stock capacity."));
                    }
                }
                break;
            case "save":
                var save = data.SaveSlots.FirstOrDefault(s => s.Id == action.SubjectId);
                if (save != null)
                {
                    save.Summary = $"DEMO {character?.Name} · {data.Location}";
                    SetSystemMessage(() => SystemText("ui.applydemo.message.fixture.slot.updated.in.memory.no.game.save", "Fixture slot updated in memory. No game save was written."));
                }
                break;
            case "shop-buy":
            case "shop-sell":
                var shopItem = data.Items.FirstOrDefault(i => i.Id == action.SubjectId);
                if (shopItem != null && shopItem.Price.HasValue && data.Currency.HasValue)
                {
                    if (action.Kind == "shop-buy" && int.TryParse(action.Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int quantity) && quantity > 0 && quantity <= ShopPurchaseMaximum(shopItem))
                    {
                        data.Currency -= (long)shopItem.Price * quantity;
                        shopItem.Quantity += quantity;
                        SetSystemMessage(() => FormatSystemText("shop.purchase.demo-bought", "Fixture bought {0} {1}.", quantity, shopItem.Name));
                    }
                    else if (action.Kind == "shop-sell" && shopItem.Quantity > 0)
                    {
                        data.Currency += shopItem.Price / 2;
                        shopItem.Quantity--;
                        SetSystemMessage(() => FormatSystemText("ui.applydemo.message.fixture.sold.one", "Fixture sold one {0}.", shopItem.Name));
                    }
                }
                break;
            default:
                return false;
        }
        return true;
    }

    public static string Number(int? value) => value?.ToString() ?? "?";
    public static string Number(long? value) => value?.ToString() ?? "?";
    public static string Hp(MenuCharacter character) => $"{character.HpDisplay ?? Number(character.CurrentHp)} / {Number(character.MaximumHp)}";

}
