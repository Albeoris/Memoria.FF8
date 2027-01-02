using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal bool UsesModWorkspaceLayout => IsModDestination(ScreenId) || IsModDiagnosticsScreen || IsWorkshopAuthoringScreen || IsCatalogOverlayScreen || ScreenId is "mods-search" or "mods-catalog-search" or "mods-preview" or "mods-library-details" or "mod-settings";

    public float TextScale
    {
        get
        {
            if (!IsFixtureContext && (_readPreferences is not null || IsHostSettingsScreen || ScreenId is "debug-room" or "debug-autoplay" || IsNamingScreen || UseHostControls))
            {
                UiPreferences preferences = _readPreferences?.Invoke() ?? new UiPreferences();
                return preferences.TextScale / 100f * preferences.UiFontSize / 24f;
            }
            string value = Data.Settings.GetValueOrDefault("Text scale", "100%").TrimEnd('%');
            float fontScale = (IsFixtureContext ? demoFontPreferences.UiFontSize : _readPreferences?.Invoke().UiFontSize ?? 24) / 24f;
            return fontScale * (float.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out float percent) ? Math.Clamp(percent / 100, 1, 1.5f) : 1);
        }
    }
    public UiView BuildView()
    {
        RefreshBattleLoadoutPreparation();
        RefreshLocalizationView();
        RefreshAutoPlayView();
        RefreshLanguageChangeView();
        if (IsModDiagnosticsScreen)
        {
            RefreshModDiagnostics();
        }
        if (_viewControllerPresentation != CurrentControllerPresentation || _viewControlDevice != CurrentControlDevice)
        {
            _view = null;
            _viewControllerPresentation = CurrentControllerPresentation;
            _viewControlDevice = CurrentControlDevice;
        }
        if (_view is not null)
        {
            return _view;
        }
        MenuViewInputs viewInputs = new(this);
        settingsWorkspace = null;
        settingsActions = [];
        if (IsSettingsModalOpen)
        {
            return BuildSettingsModalView();
        }
        if (IsPlayerWorkspaceScreen)
        {
            RestorePlayerSettingsSelection();
        }
        bool modWorkspace = UsesModWorkspaceLayout;
        bool classicJunction = IsClassicJunctionScreen;
        var root = new UiPanel { Id = "menu-root", DrawBackground = false, Padding = IsItemImageOpen || IsTurnOrderEditor || IsBestiaryEntry || classicJunction ? 0 : modWorkspace ? 8 : IsJunctionDashboard || IsBattleLoadoutEditor ? 16 : PresentationProvider.Padding(this), CaptionHeight = 0 };
        var anchored = new UiAnchorPanel { Padding = classicJunction ? new UiThickness(60, 45) : default };
        root.Children.Add(anchored);
        if (ScreenId != NativeTutorialNotice.Screen)
        {
            anchored.Children.Add(IsTurnOrderEditor ? BuildTurnOrderEditor() : IsBestiaryEntry ? BuildBestiaryEntry() : classicJunction ? BuildClassicJunctionStage() : IsJunctionDashboard ? BuildJunctionDashboard() : IsBattleLoadoutEditor ? BuildBattleLoadoutView() : IsPlayerWorkspaceScreen ? BuildPlayerSettingsWorkspace() : IsDebugWorkspaceScreen ? BuildDebugWorkspacePage() : IsDebugDrilldownScreen ? BuildDebugDrilldownWorkspace() : IsResponsiveSpecializedSettingsScreen ? BuildResponsiveSpecializedSettingsScreen() : PresentationProvider is IMenuViewComposition composition ? composition.Compose(this, viewInputs) : PresentationProvider.Compose(this));
        }
        if (IsJunctionDashboard && BuildJunctionTransferModal() is { } junctionModal)
        {
            anchored.Children.Add(junctionModal);
        }
        if (BuildTutorialMessage() is { } tutorialMessage)
        {
            anchored.Children.Add(tutorialMessage);
        }
        bool useModViewport = UsesSettingsWorkspace || modWorkspace || IsTurnOrderEditor || IsBestiaryEntry;
        UiViewportMode viewportMode = IsItemImageOpen || IsGuardianAbilityEditor || useModViewport ? UiViewportMode.Expand : classicJunction || IsBattleLoadoutEditor || ScreenId == "magazine" ? UiViewportMode.Fit : PresentationProvider.ViewportMode;
        _view = new UiView(root) { ViewportMode = viewportMode, DesignWidth = classicJunction ? ClassicJunctionDesignWidth : modWorkspace ? Math.Min(1280, junctionViewportWidth) : useModViewport || IsBattleLoadoutEditor ? 1280 : PresentationProvider.DesignWidth(this), DesignHeight = classicJunction ? ClassicJunctionDesignHeight : modWorkspace ? Math.Min(720, junctionViewportHeight) : useModViewport || IsBattleLoadoutEditor ? 720 : PresentationProvider.DesignHeight(this), Cancel = Back };
        if (IsFf7PartyPage && PresentationProvider is ClassicMenuPresentation or VectorMenuPresentation)
        {
            _view.ViewportMode = UiViewportMode.Fit;
            _view.DesignHeight = 720;
        }
        _view.Resize(useModViewport ? junctionViewportWidth : _view.DesignWidth, useModViewport ? junctionViewportHeight : _view.DesignHeight);
        if (IsCatalogOverlayScreen)
        {
            RestoreCatalogOverlayFocus(_view);
            return _view;
        }
        if (settingsWorkspace is not null)
        {
            UiView settingsView = _view;
            RestoreSettingsWorkspaceFocus(settingsView);
            return settingsView;
        }
        if (classicJunction)
        {
            FocusClassicJunctionStage(_view);
            return _view;
        }
        if (IsBattleLoadoutEditor)
        {
            FocusBattleLoadoutView(_view);
            return _view;
        }
        if (IsJunctionDashboard)
        {
            _view.DesignWidth = JunctionAccessible ? junctionViewportWidth : 1280;
            _view.DesignHeight = JunctionAccessible ? junctionViewportHeight : 720;
            _view.Resize(_view.DesignWidth, _view.DesignHeight);
            if (junctionScroll is not null)
            {
                junctionScroll.Offset = junctionScrollOffset;
            }
            UiView dashboardView = _view;
            ApplyJunctionInteractionScope(dashboardView);
            FocusJunctionDashboard(dashboardView);
            return dashboardView;
        }
        if (ScreenId == "mod-settings" && modSettingsEditor is { } editor)
        {
            UiElement? selected = editor.NavigationControls.FirstOrDefault(element => element.Id == SelectedEntry?.Id);
            if (selected is { Enabled: false } && selected.Id == focusedModSettingsId)
            {
                editor.Scroll.EnsureVisible(selected);
            }
            else
            {
                _view.Focus(selected is { Enabled: true } ? selected : editor.NavigationControls.FirstOrDefault(element => element.Enabled));
            }
            return _view;
        }
        var focusables = FocusableDescendants(root).ToArray();
        if (ScreenId is "status-stats" or "status-info")
        {
            _view.Focus(focusables.FirstOrDefault(element => element.Id == "status-content-scroll"));
            return _view;
        }
        string? selectedCharacterId = CharacterChoices.ElementAtOrDefault(CharacterSelectionIndex)?.Id;
        string commandListId = ScreenId == "shop-junk" && SelectedIndex < Data.Characters.Count ? "weapon-characters" : "commands";
        if (ScreenId == "mods-preview")
        {
            _view.Focus(focusables.FirstOrDefault(element => element.Visible && element.Enabled && element.Id == modPreviewFocus)
                ?? focusables.FirstOrDefault(element => element.Visible && element.Enabled && element.Id is "preview-tree" or "preview-expand")
                ?? focusables.FirstOrDefault(element => element.Id == "preview-back"));
            return _view;
        }
        if (IsModDestination(ScreenId) || IsModDiagnosticsScreen)
        {
            UiElement[] available = focusables.Where(element => element.Visible && element.Enabled && !element.Bounds.IsEmpty).ToArray();
            string preferred = IsModDiagnosticsScreen ? modDiagnosticsFocus : ScreenId == "mods-create" ? createModsFocusedControlId : modFocusedControlId;
            _view.Focus(available.FirstOrDefault(element => element.Id == preferred)
                ?? available.FirstOrDefault(element => element.Id == "commands")
                ?? available.FirstOrDefault(element => IsModDiagnosticsScreen && element.Id == ModDiagnosticBack)
                ?? available.FirstOrDefault(element => IsModDiagnosticsScreen && element.Id == ModDiagnosticsTab)
                ?? available.FirstOrDefault());
            return _view;
        }
        if (MainPartyReorderFocused)
        {
            _view.Focus(focusables.FirstOrDefault(element => element.Id == MainPartySlotId(mainPartyFocus!.Value)));
            return _view;
        }
        string? selectedEntryId = viewInputs.SelectedEntry?.Id;
        _view.Focus(IsSelectingCharacter ? focusables.FirstOrDefault(element => element.Id == selectedCharacterId) : focusables.OfType<UiList>().FirstOrDefault(list => list.Id == commandListId) ?? focusables.FirstOrDefault(element => element.Id == selectedEntryId) ?? focusables.FirstOrDefault());
        return _view;
    }

    internal UiElement BuildClassicContent(MenuViewInputs? viewInputs = null)
    {
        var container = new UiElement();
        if (CurrentScreen.BuildContent is not null)
        {
            var custom = new UiPanel { DrawBackground = false, CaptionHeight = 0, Padding = new UiThickness(0) };
            container.Children.Add(custom);
            CurrentScreen.BuildContent(this, custom);
        }
        else if (CurrentScreen.Layout == MenuLayout.Main)
        {
            container.Children.Add(IsFf7PartyPage ? BuildFf7Main() : BuildMain());
        }
        else if (ScreenId.StartsWith("junction", StringComparison.Ordinal))
        {
            container.Children.Add(BuildJunction());
        }
        else if (ScreenId.StartsWith("magic", StringComparison.Ordinal))
        {
            container.Children.Add(BuildMagicPage());
        }
        else if (ScreenId.StartsWith("switch", StringComparison.Ordinal))
        {
            container.Children.Add(BuildNativeSwitch());
        }
        else if (ScreenId.StartsWith("item", StringComparison.Ordinal))
        {
            container.Children.Add(BuildItemPage());
        }
        else if (ScreenId.StartsWith("status", StringComparison.Ordinal))
        {
            container.Children.Add(BuildNativeStatus(viewInputs ?? new MenuViewInputs(this)));
        }
        else if (ScreenId == "gf" || (ScreenId.StartsWith("gf-", StringComparison.Ordinal) && !ScreenId.StartsWith("gf-ability-", StringComparison.Ordinal) && ScreenId != "gf-mod-review"))
        {
            container.Children.Add(BuildNativeGuardianForce());
        }
        else if (ScreenId is "card" or "card-detail")
        {
            container.Children.Add(BuildNativeCard());
        }
        else if (IsControlsScreen)
        {
            container.Children.Add(BuildControlsPage());
        }
        else if (IsNativeSecondaryScreen)
        {
            container.Children.Add(BuildNativeSecondary());
        }
        else
        {
            float headingSize = Math.Max(1, TextScale);
            var page = Grid(IsLanguageScreen ? [headingSize, 8] : [headingSize, 8, 0.7f * headingSize], [1]);
            container.Children.Add(page);
            Place(page, Header(), 0);
            UiElement content = CurrentScreen.Layout switch
            {
                MenuLayout.GuardianForceGrid or MenuLayout.CardGrid => BuildCollection(),
                MenuLayout.BattleHud => BuildBattle(),
                _ => BuildStandard()
            };
            Place(page, content, 1);
            if (!IsLanguageScreen)
            {
                Place(page, Footer(), 2);
            }
        }
        return container;
    }

    private UiElement BuildStandard()
    {
        bool characterPage = CurrentScreen.Layout is MenuLayout.Character or MenuLayout.Junction;
        bool collectionDetail = (ScreenId.StartsWith("gf-", StringComparison.Ordinal) && !ScreenId.StartsWith("gf-ability-", StringComparison.Ordinal) && ScreenId != "gf-mod-review") || ScreenId == "card-detail";
        bool showSummary = characterPage || collectionDetail;
        var content = Grid(showSummary ? [1.6f, 5.8f] : [1], [1]);
        if (characterPage)
        {
            var summary = Grid([1, 1], [1, 6], 2);
            Place(summary, Portrait(Character), 0, 0, 2);
            Place(summary, Label(FormatSystemText("ui.buildstandard.label.lv.hp", "Lv {0}     HP {1}     {2}", Number(Character?.Level), (Character is null ? "--" : Hp(Character)), Character?.Weapon ?? "--"), 19), 0, 1);
            Place(summary, Label(FormatSystemText("ui.buildstandard.label.commands.template", "Commands: {0}", (Character?.Commands.Count > 0 ? string.Join(" / ", Character.Commands) : "--")), 18), 1, 1);
            Place(content, Panel(Character?.Name ?? "--", summary), 0);
        }
        else if (collectionDetail)
        {
            bool card = ScreenId == "card-detail";
            var summary = Grid([1], [1, 5], 8);
            Place(summary, Artwork(card ? UiImageKind.Card : UiImageKind.GuardianForcePortrait, card ? Card?.NativeId : GuardianForce?.PortraitId), 0, 0);
            Place(summary, Label(card ? Card?.Name ?? "--" : GuardianForce?.Name ?? "--", 28), 0, 1);
            Place(content, Panel(null, summary), 0);
        }
        var panes = Grid([1], [0.95f, 1.05f]);
        Place(content, panes, showSummary ? 1 : 0);
        // Portraits are taller than wide, so the Bestiary list uses taller rows when it shows them.
        bool portraitRows = ScreenId == BestiaryListScreen && Entries.Any(entry => EntryImage(entry) is not null);
        Place(panes, Panel(null, IsHostSettingsScreen ? BuildBattleSettingsRows() : Commands(portraitRows ? 46 : 30, 19)), 0, 0);
        bool showFontPreviews = ScreenId is "config-text" or "font-picker";
        UiElement details = LanguageChangeInProgress ? Panel(null, BuildLanguageChangeDetails())
            : Panel(ScreenId == "debug-room" ? SystemText("ui.buildstandard.panel.selected.preview", "Selected preview") : CurrentScreen.Title, showFontPreviews ? BuildFontPreviews() : Details());
        Place(panes, details, 0, 1);
        return content;
    }

    private UiElement BuildFontPreviews()
    {
        UiPreferences preferences = FontPreferences;
        var previews = Grid([1], [1, 1], 8);
        var menus = Grid([1, 2], [1], 4);
        var dialogue = Grid([1, 2], [1], 4);
        Place(menus, Label(FormatSystemText("ui.buildfontpreviews.label.menus.px", "Menus: {0}px / {1}%", preferences.UiFontSize, preferences.TextScale), 15), 0);
        Place(menus, new FontPreviewElement(preferences.GetUiFontFamily(Presentation), preferences.UiFontSize * preferences.TextScale / 100f, FontPreviewSentence()) { Id = "ui-font-preview" }, 1);
        Place(dialogue, Label(FormatSystemText("ui.buildfontpreviews.label.dialogue.px.field", "Dialogue: {0}px (field)", preferences.DialogueFontSize), 15), 0);
        Place(dialogue, new FontPreviewElement(preferences.DialogueFontFamily, preferences.DialogueFontSize * 3, FontPreviewSentence()) { Id = "dialogue-font-preview" }, 1);
        Place(previews, menus, 0);
        Place(previews, dialogue, 0, 1);
        return previews;
    }

    private UiElement BuildCollection()
    {
        var content = Grid([3.7f, 1.2f], [1]);
        int columns = Math.Max(1, CurrentScreen.Columns);
        int visibleRows = CurrentScreen.Layout == MenuLayout.GuardianForceGrid ? 2 : 4;
        int page = SelectedIndex / (columns * visibleRows);
        int first = page * columns * visibleRows;
        var tiles = new UiGrid { Columns = columns, Rows = visibleRows, Gap = 6 };
        Place(content, tiles, 0);
        for (int index = first; index < Math.Min(Entries.Count, first + columns * visibleRows); index++)
        {
            int selected = index;
            MenuEntry entry = Entries[index];
            var button = new UiButton { Id = entry.Id, Click = () => Activate(selected) };
            var tile = Grid([0.5f, 2.1f, 0.55f], [1], 3);
            tile.Margin = new UiThickness(9);
            button.Children.Add(tile);
            Place(tile, Label(entry.Label, 14), 0);
            bool guardianForce = CurrentScreen.Layout == MenuLayout.GuardianForceGrid;
            int? nativeId = guardianForce ? Data.GuardianForces.FirstOrDefault(force => force.Id == entry.Id)?.PortraitId : Data.Cards.FirstOrDefault(card => card.Id == entry.Id)?.NativeId;
            Place(tile, Artwork(guardianForce ? UiImageKind.GuardianForcePortrait : UiImageKind.Card, nativeId), 1);
            string detail = CurrentScreen.Layout == MenuLayout.GuardianForceGrid ? FormatSystemText("ui.buildcollection.detail.lv.template", "Lv  {0}", Number(Data.GuardianForces.FirstOrDefault(force => force.Id == entry.Id)?.Level)) : FormatSystemText("ui.buildcollection.detail.x.template", "x{0}", (Data.Cards.FirstOrDefault(card => card.Id == entry.Id)?.Quantity.ToString() ?? "--"));
            Place(tile, Label(detail, 20), 2);
            int local = index - first;
            Place(tiles, button, local / columns, local % columns);
        }
        if (Entries.Count == 0)
        {
            Place(tiles, Label(SystemText("ui.buildcollection.label.no.collection.data", "No collection data"), 20), 0, 0, visibleRows, columns);
        }
        int pages = Math.Max(1, (Entries.Count + columns * visibleRows - 1) / (columns * visibleRows));
        Place(content, Panel(FormatSystemText("ui.buildcollection.panel.page", "Page {0} / {1}", page + 1, pages), Details()), 1);
        return content;
    }

    private UiElement BuildBattle()
    {
        var battlefield = Grid([2.5f, 2], [1, 2.6f]);
        var enemies = new UiGrid { Columns = Math.Max(1, Data.BattleTargets.Count), Gap = 20 };
        foreach (MenuBattleTarget target in Data.BattleTargets)
        {
            var enemy = Grid([2.5f, 0.6f, 0.7f], [1], 4);
            Place(enemy, new UiSigil { Seed = StableHash(target.Id), Initials = target.Name[..1] }, 0);
            Place(enemy, Label(target.Name, 18), 1);
            Place(enemy, Label(FormatSystemText("ui.buildbattle.label.hp", "HP {0} / {1}", Number(target.CurrentHp), Number(target.MaximumHp)), 16), 2);
            enemies.Children.Add(enemy);
        }
        Place(battlefield, enemies, 0, 0, 1, 2);
        Place(battlefield, Panel(CurrentScreen.Title, Commands(30, 20)), 1, 0);
        var party = new UiGrid { Columns = 1, Gap = 8 };
        foreach (MenuCharacter character in Data.Characters.Where(character => character.InParty))
        {
            var member = Grid([1, 0.6f], [1.2f, 1.5f, 1.4f], 8);
            Place(member, Label(character.Name, 22), 0, 0);
            Place(member, Label(FormatSystemText("ui.buildbattle.label.hp.alternate.template", "HP {0}", Hp(character)), 20), 0, 1);
            var atb = new UiProgressBar { Min = 0, Max = 1, Value = character.AtbProgress ?? 0, Text = character.AtbProgress.HasValue ? SystemText("ui.buildbattle.text.atb", "ATB") : SystemText("ui.buildbattle.text.atb.alternate", "ATB --") };
            Place(member, atb, 0, 2);
            Place(member, Label(string.Join(" / ", character.Conditions), 14), 1, 0, 1, 3);
            party.Children.Add(member);
        }
        var information = Grid([2, 1], [1], 6);
        Place(information, party, 0);
        Place(information, Details(), 1);
        Place(battlefield, Panel(SystemText("ui.buildbattle.panel.party", "PARTY"), information), 1, 1);
        return battlefield;
    }

    private UiElement Header()
    {
        var header = Grid([1], [4, 1]);
        Place(header, Help(), 0, 0);
        string title = LanguageChangeInProgress ? LanguageText("changing", "Changing language") : IsFixtureContext ? SystemText("ui.header.label.preview.fixture", "Preview / Fixture") : CurrentScreen.Title;
        Place(header, Panel(null, Label(title, CurrentScreen.Title.Length > 12 ? 18 : 26, UiTextFlow.Wrap)), 0, 1);
        return header;
    }

    private UiElement Help()
    {
        MenuEntry? entry = SelectedEntry;
        string help = LanguageChangeInProgress ? LanguageChangeStatus() : MainPartyReorderFocused ? MainPartyReorderHelp() : ScreenId == "main" && !ShowMainScreenTitle && !IsSelectingCharacter && entry?.Action?.Kind != "quit-game" ? FormatSystemText("ui.help.help.main.template", "{0} Menu", (entry?.Label ?? SystemText("ui.help.help.main", "Main"))) : entry?.Help ?? CurrentScreen.Help;
        string caption = ScreenId == "main" && ShowMainScreenTitle ? CurrentScreen.Title : SystemText("ui.help.panel.help", "HELP");
        UiElement text = Label(Message.Length > 0 ? Message : help, IsOriginalMenuPage ? 22 : 18, UiTextFlow.Wrap);
        return Panel(caption, ScreenId == "main" ? WithMeteorEmblem(text) : text);
    }

    private UiElement WithMeteorEmblem(UiElement text)
    {
        if (MenuCrest.Kind != UiImageKind.Meteor)
        {
            return text;
        }

        var branded = Grid([1], [1, 1], 8);
        branded.ColumnDefinitions[0] = UiGridLength.Pixel(64);
        branded.ColumnDefinitions[1] = UiGridLength.Star();
        Place(branded, new UiImage { Source = MenuCrest }, 0, 0);
        Place(branded, text, 0, 1);
        return branded;
    }

    private UiElement Footer()
    {
        if (IsNamingScreen)
        {
            return Panel(null, Label(SystemText("ui.footer.label.current.game", "Current game"), 14));
        }
        string text = $"{(IsDemo ? "DEMO · " : "")}{Data.Location}";
        return Panel(null, Label(text, 14));
    }

    private float CommandTextInset => IsOriginalMenuPage ? 35 * TextScale : 23;

    private UiList MenuList(string id, float rowHeight, float fontSize) => new()
    {
        Id = id,
        TextFlow = UiTextFlow.SingleLine,
        Paginated = true,
        PointerSize = IsOriginalMenuPage ? 20 * TextScale : 10,
        TextInset = CommandTextInset,
        RowHeight = rowHeight * TextScale,
        FontSize = fontSize * TextScale
    };

    private UiList Commands(float rowHeight, float fontSize)
    {
        IReadOnlyList<MenuEntry> entries = Entries;
        HashSet<string>? currentLanguages = ScreenId == "language" ? CurrentLanguageRows() : null;
        UiList list = MenuList("commands", rowHeight, fontSize);
        list.Focusable = Entries.Count > 0;
        list.Enabled = !IsSelectingCharacter && !(MainPartyReorderFocused && mainPartySource is not null);
        list.Items = entries.Select(entry => entry.Label).ToList();
        list.Images = entries.Select(EntryImage).ToList();
        list.TrailingImages = entries.Select(EntryMarker).ToList();
        list.EnabledItems = entries.Select(entry => entry.Enabled).ToList();
        list.TreeRow = ScreenId == "language" ? index => LanguageTreeRow(entries[index]) : null;
        list.ItemTextColor = currentLanguages is null ? null : index => currentLanguages.Contains(entries[index].Id) ? AbilityActivationColor(true) : null;
        list.HighlightSelection = !IsOriginalMenuPage;
        list.SelectedIndex = SelectedIndex;
        list.SelectionChanged = index => Select(index, Entries.Count);
        list.Confirmed = Activate;
        ConfigureCommandColumns(list);
        return list;
    }

    private UiElement Details()
    {
        if (IsLanguageScreen && languageFailure is { } failure)
        {
            return Label(failure, 17, UiTextFlow.Wrap);
        }
        if (ScreenId == "debug-room" && SelectedEntry is { Id: "world-switch" } worldSwitch)
        {
            UiLabel explanation = Label(worldSwitch.Help, 17, UiTextFlow.Wrap);
            explanation.Id = "world-switch-explanation";
            return explanation;
        }
        return new UiList { TextFlow = UiTextFlow.Wrap, Id = "details", Paginated = true, Items = CurrentScreen.Details(this).ToList(), FontSize = 17 * TextScale, RowHeight = 29 * TextScale, ShowSelection = false };
    }

    private UiElement Lines(IReadOnlyList<string> values, float fontSize)
    {
        return Label(string.Join("\n", values), fontSize, UiTextFlow.Wrap);
    }

    private UiElement Readouts(IReadOnlyList<string> values, float fontSize)
    {
        var rows = Grid(Enumerable.Repeat(1f, Math.Max(1, values.Count)).ToArray(), [1], 3);
        for (int index = 0; index < values.Count; index++)
        {
            Place(rows, Label(values[index], fontSize), index);
        }
        return rows;
    }

    private UiPanel Panel(string? caption, UiElement content)
    {
        var panel = new UiPanel { Caption = caption, Padding = IsOriginalMenuPage ? new UiThickness(8, 4) : new UiThickness(12, 8), CaptionHeight = string.IsNullOrEmpty(caption) ? 0 : (IsOriginalMenuPage ? 15 : 24) * TextScale, CaptionFontSize = UiTheme.DefaultCaptionFontSize * TextScale };
        panel.Children.Add(content);
        return panel;
    }

    private UiLabel Label(string value, float fontSize, UiTextFlow flow = UiTextFlow.SingleLine)
    {
        return new UiLabel { Text = value, FontSize = fontSize * TextScale, TextFlow = flow, VerticalAlignment = flow == UiTextFlow.Wrap ? UiAlignment.Stretch : UiAlignment.Center };
    }

    private static UiColor? HitPointColor(MenuCharacter? character)
    {
        return character?.HasCriticalHitPoints == true ? new UiColor(255, 255, 123) : null;
    }

    private UiLabel HitPointLabel(string value, float fontSize, MenuCharacter? character)
    {
        UiLabel label = Label(value, fontSize);
        label.Color = HitPointColor(character);
        return label;
    }

    private UiImageSource? EntryImage(MenuEntry entry)
    {
        MenuAction? action = entry.Action;
        if (action is null)
        {
            return null;
        }
        // Enemies already met show their turn order portrait, when a portrait pack has one.
        if (action.Kind == BestiaryOpenAction && int.TryParse(action.Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int bestiaryModel))
        {
            return BestiaryPortraitAvailable?.Invoke(bestiaryModel) == true ? new UiImageSource(UiImageKind.EnemyPortrait, bestiaryModel) : null;
        }
        if (action.Kind is "select-magic" or "junction-magic" or "junction-magic-reassign")
        {
            return Data.Magic.FirstOrDefault(magic => magic.Id == action.SubjectId && magic.CharacterId == Character?.Id)?.OwnerIcon;
        }
        if (action.Kind is "junction-command" or "junction-ability")
        {
            IReadOnlyList<MenuAbilityChoice> choices = action.Kind == "junction-command" ? Character?.AvailableCommands ?? [] : Character?.AvailableAbilities ?? [];
            return choices.FirstOrDefault(choice => choice.Id == action.SubjectId)?.Icon;
        }
        if (action.Kind is "select-command-slot" or "select-ability-slot")
        {
            IReadOnlyList<MenuAbilityChoice> choices = action.Kind == "select-command-slot" ? Character?.AvailableCommands ?? [] : Character?.AvailableAbilities ?? [];
            return choices.FirstOrDefault(choice => choice.Name == entry.Label)?.Icon;
        }
        string? characterId = action.Kind switch
        {
            "select-character" => action.SubjectId,
            "item-use" or "magic-use" or "party-switch" or "junction-exchange" or "magic-give" => action.TargetId,
            _ => null
        };
        if (characterId is not null && Data.Characters.FirstOrDefault(character => character.Id == characterId)?.NativeId is { } characterNativeId)
        {
            return new UiImageSource(UiImageKind.CharacterPortrait, characterNativeId);
        }
        if (action.Kind is "junction-gf" or "select-gf" && Data.GuardianForces.FirstOrDefault(force => force.Id == action.SubjectId)?.PortraitId is { } forceId)
        {
            return new UiImageSource(UiImageKind.GuardianForcePortrait, forceId);
        }
        if (action.Kind == "select-card" && Data.Cards.FirstOrDefault(card => card.Id == action.SubjectId)?.NativeId is { } cardId)
        {
            return new UiImageSource(UiImageKind.Card, cardId);
        }
        return action.Kind is "select-item" or "item-battle" ? Data.Items.FirstOrDefault(item => item.Id == action.SubjectId)?.Icon : null;
    }

    private UiImageSource? EntryMarker(MenuEntry entry)
    {
        if (entry.Action?.Kind is "select-magic" or "junction-magic")
        {
            return Data.Magic.FirstOrDefault(magic => magic.Id == entry.Action.SubjectId && magic.CharacterId == Character?.Id)?.Icon;
        }
        return null;
    }

    private static UiImage Portrait(MenuCharacter? character)
    {
        UiImage image = character?.Portrait is { } portrait ? new UiImage { Source = portrait } : Artwork(UiImageKind.CharacterPortrait, character?.NativeId);
        image.Id = "portrait-" + character?.Id;
        return image;
    }

    private static UiImage Artwork(UiImageKind kind, int? nativeId)
    {
        return new UiImage { Source = nativeId is { } id ? new UiImageSource(kind, id) : null };
    }

    private static UiGrid Grid(float[] rows, float[] columns, float gap = 12)
    {
        var grid = new UiGrid { Gap = gap };
        foreach (float weight in rows)
        {
            grid.RowDefinitions.Add(UiGridLength.Star(weight));
        }
        foreach (float weight in columns)
        {
            grid.ColumnDefinitions.Add(UiGridLength.Star(weight));
        }
        return grid;
    }

    private static void Place(UiElement parent, UiElement child, int row, int column = 0, int rowSpan = 1, int columnSpan = 1)
    {
        child.GridRow = row;
        child.GridColumn = column;
        child.GridRowSpan = rowSpan;
        child.GridColumnSpan = columnSpan;
        parent.Children.Add(child);
    }

    private static int StableHash(string value)
    {
        int hash = 17;
        foreach (char character in value)
        {
            hash = unchecked(hash * 31 + character);
        }
        return hash;
    }

    private static IEnumerable<UiElement> FocusableDescendants(UiElement element)
    {
        if (element.Focusable)
        {
            yield return element;
        }
        foreach (UiElement child in element.Children)
        {
            foreach (UiElement descendant in FocusableDescendants(child))
            {
                yield return descendant;
            }
        }
    }
}
