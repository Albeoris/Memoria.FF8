using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private enum SettingsPane { Content, Navigation, Inspector }

    private UiSettingsWorkspace? settingsWorkspace;
    private SettingsPane settingsPane;
    private string? settingsPaneScreen;
    private string? settingsPaneControl;
    private readonly Dictionary<(string Screen, string Pane), float> settingsScrollOffsets = [];
    private readonly Dictionary<string, string> settingsEntryFocus = new(StringComparer.Ordinal);

    private bool IsPlayerWorkspaceScreen => IsConfigSettingsScreen || ScreenId is "config-keyboard" or "config-controller" or "config-controller-settings" or WorldCameraScreen or "ff7-enemy-integration";
    private bool IsPlayerSettingsReview => ScreenId is "quick-save-editor" or "quick-save-confirm" or "hardcore-confirm" or "mode-review";
    internal bool UsesSettingsWorkspace => IsPlayerWorkspaceScreen || IsPlayerSettingsReview || IsDebugWorkspaceScreen || IsDebugDrilldownScreen || IsResponsiveSpecializedSettingsScreen;

    private string SettingsText(string key, string fallback) => SystemText("settings.workspace." + key, fallback);

    private UiElement BuildSettingsWorkspace(UiElement navigation, UiElement content, UiElement inspector, UiElement? footer = null, string? breadcrumb = null, float inspectorFraction = 0.27f)
    {
        if (settingsPaneScreen != ScreenId)
        {
            settingsPaneScreen = ScreenId;
            settingsPane = SettingsPane.Content;
            settingsPaneControl = null;
        }
        var header = new UiGrid { Gap = 6 };
        header.RowDefinitions.Add(UiGridLength.Auto);
        header.ColumnDefinitions.Add(UiGridLength.Auto);
        header.ColumnDefinitions.Add(UiGridLength.Star());
        header.ColumnDefinitions.Add(UiGridLength.Auto);
        UiButton sections = SettingsCommand("settings-sections", SettingsText("sections", "Sections"), () => FocusSettingsPane(SettingsPane.Navigation));
        Place(header, sections, 0);
        string title = breadcrumb ?? CurrentScreen.Title;
        Place(header, Panel(null, WithMeteorEmblem(Label(title, 23, UiTextFlow.Wrap))), 0, 1);
        UiButton moreDetails = SettingsCommand("settings-details", SettingsText("details", "Details"), () => FocusSettingsPane(SettingsPane.Inspector));
        Place(header, moreDetails, 0, 2);
        UiElement? closeNavigation = FocusableDescendants(navigation).FirstOrDefault(element => element.Id == "settings-navigation-back");
        UiElement? closeInspector = FocusableDescendants(inspector).FirstOrDefault(element => element.Id == "settings-inspector-back");

        settingsWorkspace = new UiSettingsWorkspace
        {
            Id = "settings-workspace",
            TextScale = TextScale,
            InspectorFraction = inspectorFraction,
            NavigationOpen = settingsPane == SettingsPane.Navigation,
            InspectorOpen = settingsPane == SettingsPane.Inspector,
            Header = header,
            Navigation = navigation,
            Content = content,
            Inspector = inspector,
            Footer = footer ?? BuildSettingsFooter(showSections: navigation.Visible),
            CompactLayoutChanged = (compactNavigation, compactInspector) =>
            {
                sections.Visible = compactNavigation;
                moreDetails.Visible = inspector.Visible;
                if (closeNavigation is not null)
                {
                    closeNavigation.Visible = compactNavigation;
                }
                if (closeInspector is not null)
                {
                    closeInspector.Visible = compactInspector;
                }
            }
        };
        return settingsWorkspace;
    }

    private UiElement BuildSettingsFooter(MenuEntry? primary = null, bool showSections = true)
    {
        var footer = new UiGrid { Gap = 6 };
        footer.RowDefinitions.Add(UiGridLength.Auto);
        footer.ColumnDefinitions.Add(UiGridLength.Star());
        footer.ColumnDefinitions.Add(UiGridLength.Auto);
        footer.ColumnDefinitions.Add(UiGridLength.Auto);
        footer.ColumnDefinitions.Add(UiGridLength.Auto);
        string moveUp = CurrentBindingText(ControlAction.MoveUp);
        string moveDown = CurrentBindingText(ControlAction.MoveDown);
        string confirm = CurrentBindingText(ControlAction.Confirm);
        string hints = showSections
            ? FormatSystemText("settings.workspace.input-hints", "{0} / {1} Move   {2} Select   {3} Sections", moveUp, moveDown, confirm, CurrentBindingText(ControlAction.UiTab))
            : FormatSystemText("settings.workspace.input-hints-basic", "{0} / {1} Move   {2} Select", moveUp, moveDown, confirm);
        ControlDevice actionDevice = IsControlsBindingList ? _controlsDevice : CurrentControlDevice;
        bool hasActionBinding = CurrentControls.GetBindings(ControlAction.Card, actionDevice).Count > 0;
        if (IsControlsBindingList && !hasActionBinding)
        {
            hints += "\n" + SystemText("settings.controls.card-actions-unbound", "Card / Actions is unbound. Assign it to open advanced options.");
        }
        Place(footer, Panel(null, Label(hints, 15, UiTextFlow.Wrap)), 0);
        if (settingsActions.Count > 0)
        {
            string label = settingsActions.Count == 1 ? settingsActions[0].Label : SettingsText("actions", "Actions");
            bool useKeyboardFallback = !IsControlsBindingList && actionDevice == ControlDevice.Controller && CurrentControls.GetBindings(ControlAction.Card, ControlDevice.Keyboard).Count > 0;
            if (hasActionBinding || useKeyboardFallback)
            {
                string binding = IsControlsBindingList ? ControlsBindingText(ControlAction.Card, actionDevice) : CurrentBindingText(ControlAction.Card);
                label = FormatSystemText("settings.workspace.action-binding", "{0} {1}", binding, label);
            }
            IReadOnlyList<SettingsAction> actions = settingsActions;
            Place(footer, SettingsCommand("settings-actions", label, () => InvokeSettingsActions(actions)), 0, 1);
        }
        if (primary is not null)
        {
            UiButton begin = SettingsCommand(primary.Id, primary.Label, () => Activate(Entries.Count - 1));
            begin.FocusChanged = focused => SelectConfigRow(focused, Entries.Count - 1);
            Place(footer, begin, 0, 2);
        }
        string back = FormatSystemText("settings.workspace.back-binding", "{0} Back", CurrentBindingText(ControlAction.Cancel));
        Place(footer, SettingsCommand("settings-back", back, Back), 0, 3);
        return footer;
    }

    private UiButton SettingsCommand(string id, string label, Action click) => new()
    {
        Id = id,
        Text = label,
        FontSize = 17 * TextScale,
        TextFlow = UiTextFlow.Wrap,
        TextInset = 12 * TextScale,
        PointerSize = 12 * TextScale,
        Click = click
    };

    private UiElement BuildSettingsInspector(string title, string? summary, string? consequences = null, UiElement? preview = null)
    {
        UiStack details = SettingsStack("settings-inspector-items");
        if (!string.IsNullOrEmpty(title))
        {
            details.Children.Add(Label(title, 24, UiTextFlow.Wrap));
        }
        if (!string.IsNullOrEmpty(summary))
        {
            details.Children.Add(Label(summary, 18, UiTextFlow.Wrap));
        }
        if (!string.IsNullOrEmpty(consequences))
        {
            details.Children.Add(Label(consequences, 16, UiTextFlow.Wrap));
        }
        if (preview is not null)
        {
            details.Children.Add(preview);
        }
        details.Children.Add(SettingsCommand("settings-inspector-back", SettingsText("close-pane", "Close pane"), () => FocusSettingsPane(SettingsPane.Content)));
        return BuildSettingsPaneScroll("inspector", details, focusable: true);
    }

    private UiStack SettingsStack(string id) => new() { Id = id, UseMeasuredSizes = true, Padding = new UiThickness(5, 2), Gap = 5 * TextScale };

    private UiElement BuildSettingsPaneScroll(string pane, UiElement content, bool focusable = false)
    {
        var key = (ScreenId, pane);
        var scroll = new UiScrollPanel { Id = "settings-scroll-" + pane, MeasureContent = true, Focusable = focusable, ScrollbarWidth = 9 };
        scroll.Children.Add(content);
        scroll.OffsetChanged = offset => settingsScrollOffsets[key] = offset;
        return Panel(null, scroll);
    }

    private void RestoreSettingsWorkspaceFocus(UiView view)
    {
        if (settingsWorkspace is not { } workspace)
        {
            return;
        }
        foreach ((string name, UiElement pane) in new[] { ("navigation", workspace.Navigation), ("content", workspace.Content), ("inspector", workspace.Inspector) })
        {
            UiScrollPanel? scroll = pane.Children.OfType<UiScrollPanel>().FirstOrDefault();
            if (scroll is not null && !scroll.Bounds.IsEmpty)
            {
                scroll.Offset = settingsScrollOffsets.GetValueOrDefault((ScreenId, name));
            }
        }
        FocusSettingsControl(view, workspace, settingsPane, reveal: !restoreSettingsModalScroll);
        restoreSettingsModalScroll = false;
    }

    private void FocusSettingsPane(SettingsPane pane)
    {
        UiView view = BuildView();
        if (settingsWorkspace is not { } workspace)
        {
            return;
        }
        settingsPane = settingsPane == pane ? SettingsPane.Content : pane;
        settingsPaneControl = settingsPane == SettingsPane.Navigation && IsPlayerWorkspaceScreen ? "settings-nav-" + PlayerSettingsCategory() : null;
        if (settingsPane == SettingsPane.Navigation && ScreenId == "debug-gameplay-rules")
        {
            settingsPaneControl = "settings-nav-debug-gameplay-" + gameplayTuningPage;
        }
        workspace.NavigationOpen = settingsPane == SettingsPane.Navigation;
        workspace.InspectorOpen = settingsPane == SettingsPane.Inspector;
        view.InvalidateLayout();
        RestoreSettingsWorkspaceFocus(view);
    }

    private void FocusSettingsControl(UiView view, UiSettingsWorkspace workspace, SettingsPane pane, bool reveal)
    {
        UiElement container = pane switch
        {
            SettingsPane.Navigation => workspace.Navigation,
            SettingsPane.Inspector => workspace.Inspector,
            _ => workspace.Content
        };
        var controls = FocusableDescendants(container).Where(control => control.Enabled && control.Visible).ToArray();
        string? selected = pane == SettingsPane.Content ? SelectedEntry?.Id : settingsPaneControl;
        UiElement? preferred = controls.FirstOrDefault(control => control.Id == selected);
        if (pane == SettingsPane.Content)
        {
            var footer = FocusableDescendants(workspace.Footer).Where(control => control.Enabled);
            preferred ??= footer.FirstOrDefault(control => control.Id == selected) ?? controls.FirstOrDefault() ?? footer.FirstOrDefault();
        }
        preferred ??= controls.FirstOrDefault();
        if (!view.Focus(preferred, reveal))
        {
            view.Focus(null);
        }
    }

    private bool CloseSettingsDrawer()
    {
        if (settingsWorkspace is not { } workspace || settingsPaneScreen != ScreenId ||
            !(workspace.CompactNavigation && workspace.NavigationOpen || workspace.CompactInspector && workspace.InspectorOpen))
        {
            return false;
        }
        FocusSettingsPane(SettingsPane.Content);
        return true;
    }

    private bool NavigateSettingsPanes(MenuInput input)
    {
        if (!UsesSettingsWorkspace)
        {
            return false;
        }
        UiView view = BuildView();
        if (settingsWorkspace is not { } workspace)
        {
            return false;
        }
        if (settingsPane == SettingsPane.Content && view.FocusedElement is { } focused && FocusableDescendants(workspace.Inspector).Contains(focused))
        {
            settingsPane = SettingsPane.Inspector;
        }
        if ((IsPlayerWorkspaceScreen || IsControlsBindingList) && input is MenuInput.Actions or MenuInput.Alternate)
        {
            InvokeSettingsActions(settingsActions);
            return true;
        }
        if (settingsPane == SettingsPane.Inspector && input is MenuInput.Left or MenuInput.FocusLeft ||
            settingsPane == SettingsPane.Navigation && input is MenuInput.Right or MenuInput.FocusRight)
        {
            FocusSettingsPane(SettingsPane.Content);
            return true;
        }
        if (workspace.Navigation.Visible && (input is MenuInput.Tab or MenuInput.FocusLeft))
        {
            FocusSettingsPane(SettingsPane.Navigation);
            return true;
        }
        if (workspace.Inspector.Visible && input is MenuInput.ReverseTab or MenuInput.FocusRight)
        {
            FocusSettingsPane(SettingsPane.Inspector);
            return true;
        }
        if (settingsPane is SettingsPane.Navigation or SettingsPane.Inspector)
        {
            if (input == MenuInput.Cancel)
            {
                FocusSettingsPane(SettingsPane.Content);
                return true;
            }
            UiElement slot = settingsPane == SettingsPane.Navigation ? workspace.Navigation : workspace.Inspector;
            if (input is MenuInput.Up or MenuInput.Down)
            {
                UiElement[] controls = FocusableDescendants(slot).Where(control => control.Enabled && control.Visible).ToArray();
                if (controls.Length > 0)
                {
                    int current = Array.IndexOf(controls, view.FocusedElement);
                    int next = (current + (input == MenuInput.Up ? -1 : 1) + controls.Length) % controls.Length;
                    view.Focus(controls[next]);
                }
            }
            else if (input is MenuInput.Left or MenuInput.Right)
            {
                UiKey key = input == MenuInput.Left ? UiKey.Left : UiKey.Right;
                if (view.FocusedElement?.Key(key) != true)
                {
                    view.MoveFocus(key, candidate => FocusableDescendants(slot).Contains(candidate));
                }
            }
            else if (input == MenuInput.Confirm)
            {
                view.Key(UiKey.Confirm);
            }
            else if (input is MenuInput.PageUp or MenuInput.PageDown && slot.Children.OfType<UiScrollPanel>().FirstOrDefault() is { } scroll)
            {
                scroll.Key(input == MenuInput.PageUp ? UiKey.PageUp : UiKey.PageDown);
            }
            if (settingsPaneScreen == ScreenId && settingsPane != SettingsPane.Content)
            {
                settingsPaneControl = view.FocusedElement?.Id;
            }
            return true;
        }
        return (IsPlayerWorkspaceScreen || IsPlayerSettingsReview || IsAppearanceEditor || IsDebugWorkspaceScreen && !IsResourceAuthoringMenu || IsDebugDrilldownScreen && ScreenId != "debug-gameplay-number") && NavigatePlayerSettingsContent(input, view, workspace);
    }

    private bool NavigatePlayerSettingsContent(MenuInput input, UiView view, UiSettingsWorkspace workspace)
    {
        UiElement? focused = view.FocusedElement;
        if (focused is UiList && input is MenuInput.Up or MenuInput.Down or MenuInput.PageUp or MenuInput.PageDown)
        {
            UiKey key = input switch { MenuInput.Up => UiKey.Up, MenuInput.Down => UiKey.Down, MenuInput.PageUp => UiKey.PageUp, _ => UiKey.PageDown };
            return view.Key(key);
        }
        if (focused is UiScrollPanel scroll && input is MenuInput.PageUp or MenuInput.PageDown)
        {
            scroll.Key(input == MenuInput.PageUp ? UiKey.PageUp : UiKey.PageDown);
            return true;
        }
        if (input is MenuInput.Up or MenuInput.Down or MenuInput.PageLeft or MenuInput.PageRight or MenuInput.PageUp or MenuInput.PageDown)
        {
            UiElement[] controls = FocusableDescendants(workspace.Content).Concat(FocusableDescendants(workspace.Footer))
                .Where(control => control.Enabled && control.Visible && control.Id is not ("settings-back" or "settings-actions") && control.Id?.StartsWith("binding-device-", StringComparison.Ordinal) != true).ToArray();
            if (controls.Length == 0)
            {
                return true;
            }
            int current = Array.IndexOf(controls, focused);
            int direction = input is MenuInput.Up or MenuInput.PageUp or MenuInput.PageLeft ? -1 : 1;
            int step = input is MenuInput.Up or MenuInput.Down ? 1 : Math.Max(1, (int)(workspace.Content.Bounds.Height / (44 * TextScale)));
            int next = step == 1 ? (current + direction + controls.Length) % controls.Length : Math.Clamp(current + direction * step, 0, controls.Length - 1);
            view.Focus(controls[next]);
            return true;
        }
        if (input is MenuInput.Left or MenuInput.Right)
        {
            if (ScreenId == "debug-shortcuts" && ChangeControlsSetting(input == MenuInput.Left ? -1 : 1))
            {
                return true;
            }
            if (IsControlsBindingList && focused?.Id == "device")
            {
                ControlDevice target = input == MenuInput.Left ? ControlDevice.Keyboard : ControlDevice.Controller;
                if (target != _controlsDevice)
                {
                    Execute(new("controls-switch-device"));
                    SoundRequested?.Invoke(MenuSound.Move);
                }
            }
            else if (ScreenId == "quick-save-editor" && focused?.Id == "quick-save-value")
            {
                ChangeQuickSaveDraft(input == MenuInput.Left ? -1 : 1);
            }
            else if (IsConfigSettingsScreen && focused is UiChoiceRow or UiToggleSettingRow or UiNumericSlider && SelectedEntry is { Action.Kind: "config" } setting && focused.Id == setting.Id)
            {
                ChangeSetting(input == MenuInput.Left ? -1 : 1);
            }
            else
            {
                bool handled = focused?.Key(input == MenuInput.Left ? UiKey.Left : UiKey.Right) == true;
                if (!handled && input == MenuInput.Left && ScreenId == "debug-gameplay-rules")
                {
                    FocusSettingsPane(SettingsPane.Navigation);
                }
            }
            return true;
        }
        if (input == MenuInput.Confirm && focused is UiNumericSlider)
        {
            return true;
        }
        return false;
    }

    internal void HandleSettingsWheel(float x, float y, int delta)
    {
        if (delta != 0 && settingsModelOption == "Anti-aliasing" && _view is { } previewView)
        {
            (float previewX, float previewY) = previewView.ToDesignPoint(x, y);
            if (settingsFullscreenModel?.Bounds.Contains(previewX, previewY) == true)
            {
                SetSettingsModelCloseUp(delta > 0);
            }
            return;
        }
        if (settingsWorkspace is not { } workspace || _view is not { } view || delta == 0)
        {
            return;
        }
        (float pointX, float pointY) = view.ToDesignPoint(x, y);
        IEnumerable<UiElement> panes = workspace.CompactNavigation && workspace.NavigationOpen ? [workspace.Navigation]
            : workspace.CompactInspector && workspace.InspectorOpen ? [workspace.Inspector] : [workspace.Content, workspace.Inspector, workspace.Navigation];
        UiScrollPanel? scroll = panes.SelectMany(pane => pane.Children.OfType<UiScrollPanel>().Concat(FocusableDescendants(pane).OfType<UiScrollPanel>())).FirstOrDefault(candidate => candidate.Bounds.Contains(pointX, pointY));
        if (scroll is not null)
        {
            scroll.ScrollBy(-delta / 120f * 66 * TextScale);
            return;
        }
        UiList? list = panes.SelectMany(FocusableDescendants).OfType<UiList>().FirstOrDefault(candidate => candidate.Bounds.Contains(pointX, pointY));
        int notches = Math.Clamp(Math.Abs(delta / 120), 1, 10);
        for (int index = 0; index < notches && list is not null; index++)
        {
            list.Key(delta > 0 ? UiKey.Up : UiKey.Down);
        }
    }

    private void RememberSettingsEntry(int index)
    {
        if (Entries.ElementAtOrDefault(index) is { } entry)
        {
            settingsEntryFocus[ScreenId] = entry.Id;
        }
        else
        {
            settingsEntryFocus.Remove(ScreenId);
        }
    }

    private UiElement BuildSettingsReview(UiElement? editor = null)
    {
        var body = new UiGrid { Gap = 8 };
        body.ColumnDefinitions.Add(UiGridLength.Star());
        body.RowDefinitions.Add(UiGridLength.Star());
        body.RowDefinitions.Add(UiGridLength.Auto);

        UiStack details = SettingsStack("settings-review-details");
        string[] lines = new[] { Message, CurrentScreen.Help }.Concat(CurrentScreen.Details(this)).Where(line => !string.IsNullOrEmpty(line)).Distinct(StringComparer.Ordinal).ToArray();
        foreach (string line in lines)
        {
            details.Children.Add(Label(line, 19, UiTextFlow.Wrap));
        }
        Place(body, BuildSettingsPaneScroll("review", details, focusable: true), 0);

        UiStack actions = SettingsStack("settings-review-actions");
        if (editor is not null)
        {
            actions.Children.Add(editor);
        }
        IReadOnlyList<MenuEntry> entries = Entries;
        for (int index = editor is null ? 0 : 1; index < entries.Count; index++)
        {
            actions.Children.Add(BuildSettingsActionRow(entries[index], index));
        }
        Place(body, Panel(null, actions), 1);
        return BuildSettingsWorkspace(new UiElement { Visible = false }, body, new UiElement { Visible = false });
    }

    private void RestorePlayerSettingsSelection()
    {
        IReadOnlyList<MenuEntry> entries = Entries;
        if (!settingsEntryFocus.TryGetValue(ScreenId, out string? id))
        {
            return;
        }
        int index = entries.ToList().FindIndex(entry => entry.Id == id);
        if (index >= 0)
        {
            _selections[ScreenId] = index;
        }
        else
        {
            _selections[ScreenId] = Math.Clamp(SelectedIndex, 0, Math.Max(0, entries.Count - 1));
        }
    }

    private string PlayerSettingsTitle(string page)
    {
        MenuEntry? category = PlayerSettingsCategories().FirstOrDefault(entry => entry.Id == page || entry.Destination == page);
        if (category is not null)
        {
            return category.Label;
        }
        return SettingsPlacement.Pages.TryGetValue(page, out SettingsPage? definition) ? SystemText("settings.page." + page, definition.Label) : CurrentScreen.Title;
    }

    private string PlayerSettingsCategory() => ScreenId switch
    {
        "config-frame-limits" or "config-graphics-api" => "config-graphics",
        "language" or "config-text" or "font-picker" or TitleMusicScreen => "config-interface",
        "config-keyboard" or "config-controller" or "config-controller-settings" or WorldCameraScreen => "config-controls",
        "config-speed" or "config-combat" or "config-magic" or "config-exploration" or "config-chocobo" => "config-gameplay",
        "ff7-enemy-integration" => "config-mods",
        _ => ScreenId
    };

    private UiElement BuildPlayerSettingsNavigation(IReadOnlyList<MenuEntry> entries)
    {
        UiStack navigation = SettingsStack("settings-navigation-items");
        string active = PlayerSettingsCategory();
        foreach (MenuEntry entry in entries)
        {
            string target = entry.Destination ?? entry.Id;
            var button = new SettingsSectionRow(entry.Id == active)
            {
                Id = "settings-nav-" + entry.Id,
                Text = entry.Label,
                FontSize = 17 * TextScale,
                TextInset = 19 * TextScale,
                PointerSize = 12 * TextScale,
                Click = () =>
                {
                    if (target != ScreenId)
                    {
                        OpenPlayerSettingsSection(target);
                    }
                    else
                    {
                        FocusSettingsPane(SettingsPane.Content);
                    }
                },
                Enabled = entry.Enabled
            };
            navigation.Children.Add(button);
        }
        if (ScreenId == "new-game-options")
        {
            navigation.Children.Clear();
            navigation.Children.Add(new SettingsSectionRow(true)
            {
                Id = "settings-nav-new-game-rules",
                Text = SettingsText("new-game-rules", "Playthrough rules"),
                FontSize = 17 * TextScale,
                TextInset = 19 * TextScale,
                Click = () => FocusSettingsPane(SettingsPane.Content)
            });
        }
        navigation.Children.Add(SettingsCommand("settings-navigation-back", SettingsText("close-pane", "Close pane"), () => FocusSettingsPane(SettingsPane.Content)));
        return BuildSettingsPaneScroll("navigation", navigation);
    }

    private void OpenPlayerSettingsSection(string target)
    {
        if (_history.Contains("config"))
        {
            while (_history.Peek() != "config")
            {
                _history.Pop();
            }
            _history.Pop();
            ScreenId = "config";
            int index = Entries.ToList().FindIndex(entry => entry.Destination == target);
            if (index >= 0)
            {
                Select(index, Entries.Count);
            }
        }
        Push(target);
    }

    private sealed class SettingsSectionRow : UiSettingRow
    {
        private readonly bool active;
        public Action? Click { get; init; }

        public SettingsSectionRow(bool active)
        {
            this.active = active;
            ContentMeasured = true;
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            if (active)
            {
                canvas.Fill(new UiRect(Bounds.X + 2, Bounds.Y + 4, 3, Math.Max(0, Bounds.Height - 8)), theme.Foreground);
            }
            DrawLabel(canvas, theme);
        }

        public override bool Key(UiKey key)
        {
            if (!Enabled || key != UiKey.Confirm)
            {
                return false;
            }
            Click?.Invoke();
            return true;
        }

        public override void Pointer(float x, float y)
        {
            if (Bounds.Contains(x, y))
            {
                Key(UiKey.Confirm);
            }
        }
    }
}
