using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private readonly Button unsavedFields = new() { Name = "UnsavedFields", IsVisible = false };
    private readonly Button testOptions = new() { Name = "TestOptions", Content = "⌄" };
    private readonly Button objectButton = new();
    private readonly Button inspectorButton = new();
    private readonly Button moveTool = new();
    private readonly Button rotateTool = new();
    private readonly Button viewTool = new();
    private readonly Button zoomReset = new();
    private readonly Flyout fieldChooser = new();
    private readonly TextBlock recentFieldHeading = new() { Foreground = Secondary, IsVisible = false };
    private readonly Flyout objectChooser = new();
    private readonly MenuFlyout testProfilesMenu = new();
    private readonly TextBox codeSearch = new() { Width = 200 };
    private readonly TextBlock codeSearchResult = new() { Name = "SourceSearchResult", VerticalAlignment = VerticalAlignment.Center };
    private Control searchBar = null!;
    private readonly Flyout changesMenu = new();
    private readonly Flyout handlersMenu = new();
    private readonly EditorCommands commandRouter = new();
    private Grid fieldSplit = null!;
    private Control fieldTools = null!;
    private Control chrome = null!;
    private MenuItem mainMenu = null!;
    private bool inspectorVisible = true;
    private bool sourceNavigationPending = true;
    private int? sourceOperation;
    private WindowState originalWindowState;

    private Control BuildShell()
    {
        Grid strip = new() { ColumnDefinitions = new("Auto,*,Auto"), Background = PanelBackground, MinHeight = 40, Margin = new Thickness(0) };
        Menu commands = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0) };
        mainMenu = new MenuItem { Header = T("Menu", "Меню") };
        mainMenu.Items.Add(MenuSection(T("File", "Файл"),
            MenuCommand(T("Open field…", "Открыть поле…"), OpenFieldPickerAsync, () => assets is not null, new(Key.O, KeyModifiers.Control)),
            MenuCommand(T("Field script resource…", "Ресурс скрипта поля…"), ChooseAlternateResourcesAsync, () => document is not null),
            MenuCommand(T("Game folder…", "Папка игры…"), ChooseGameAsync),
            new Separator(),
            MenuCommand(T("Open mod…", "Открыть мод…"), OpenModAsync),
            MenuCommand(T("New mod…", "Создать мод…"), NewModAsync),
            MenuCommand(T("Reload clean fields", "Перечитать неизменённые поля"), ReloadCleanFieldsAsync, () => mod is not null && documents.Count != 0),
            MenuCommand(T("Copy mod…", "Копировать мод…"), CopyModAsync, () => mod is not null),
            MenuCommand(T("Mod properties…", "Свойства мода…"), EditModPropertiesAsync, () => mod is not null),
            MenuCommand(T("Save field", "Сохранить поле"), SaveCurrentAsync, () => document is not null, new(Key.S, KeyModifiers.Control)),
            MenuCommand(T("Save all", "Сохранить всё"), SaveAllAsync, () => unsavedFields.IsVisible, new(Key.S, KeyModifiers.Control | KeyModifiers.Shift))));
        mainMenu.Items.Add(MenuSection(T("Edit", "Правка"),
            MenuCommand(T("Undo", "Отменить"), UndoAsync, () => CanChangeHistory(true), new(Key.Z, KeyModifiers.Control)),
            MenuCommand(T("Redo", "Повторить"), RedoAsync, () => CanChangeHistory(false), new(Key.Y, KeyModifiers.Control)),
            MenuCommand(T("Apply source", "Применить код"), ApplySourceAsync, CanApplySource, new(Key.Enter, KeyModifiers.Control)),
            MenuCommand(T("Revert text", "Вернуть текст"), RestoreSourceAsync, CanApplySource),
            MenuCommand(T("Mod changes…", "Изменения мода…"), ShowChangesAsync, () => document is not null),
            MenuCommand(T("Mod dialogue…", "Реплики мода…"), EditAuthoredDialogueAsync, () => document is not null)));
        mainMenu.Items.Add(MenuSection(T("View", "Вид"),
            MenuCommand(T("Find in source…", "Найти в коде…"), ShowCodeSearchAsync, () => document is not null, new(Key.F, KeyModifiers.Control)),
            MenuCommand(T("Show selection on field", "Показать выбранное на поле"), () => NavigateFromSourceAsync(EditorWorkspaceMode.Field, requireSelection: true), () => showingCode),
            MenuCommand(T("Show selection in cutscene", "Показать выбранное в катсцене"), () => NavigateFromSourceAsync(EditorWorkspaceMode.Cutscene, requireSelection: true), () => showingCode),
            MenuCommand(T("Compare with original scene", "Сравнить с исходной сценой"), ToggleSceneComparisonAsync, () => document is not null),
            MenuCommand(T("Show or hide properties", "Показать или скрыть свойства"), ToggleInspectorAsync, () => document is not null),
            MenuCommand(T("Show or hide walkmesh", "Показать или скрыть навигационную сетку"), ToggleWalkmeshAsync, () => document is not null && host is not null),
            MenuCommand(T("Frame selection", "Кадрировать выбранное"), FrameSelectionAsync, () => viewport.Target is not null),
            MenuCommand(T("Full screen", "На весь экран"), ToggleFullScreen, null, new(Key.F11)),
            MenuCommand(T("Reload scene", "Обновить сцену"), StartPreviewAsync, () => document is not null)));
        mainMenu.Items.Add(MenuSection(T("Run", "Запуск"),
            MenuCommand(T("Test", "Тест"), PlayAsync, () => CanTest && !playing, new(Key.F5), duringPlay: true),
            MenuCommand(T("Repeat from the same start", "Повторить с того же старта"), RepeatPlayAsync, () => CanTest, new(Key.F5, KeyModifiers.Control), duringPlay: true),
            MenuCommand(T("Stop", "Остановить"), StopPlayAsync, () => playing, new(Key.F5, KeyModifiers.Shift), duringPlay: true),
            MenuCommand(T("Test profiles…", "Тестовые профили…"), ProfileMenuAsync, () => CanEditProfiles)));
        commands.Items.Add(mainMenu);
        AddToGrid(strip, commands, 0, 0);

        StackPanel tabs = Row(fieldTab, sceneTab, codeTab, sourceMode);
        AddToGrid(strip, tabs, 1, 0);
        testOptions.Flyout = testProfilesMenu;
        Avalonia.Automation.AutomationProperties.SetName(testOptions, T("Test profiles", "Варианты теста"));
        commandRouter.Bind(unsavedFields, SaveAllAsync);
        unsavedFields.Click += (_, _) => WhenReady(SaveAllAsync);
        AddToGrid(strip, Row(unsavedFields, play, testOptions), 2, 0);
        chrome = new Border { Child = strip, BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 0, 1) };

        recentFieldHeading.Text = T("Recent fields first", "Сначала недавние поля");
        fieldChooser.Content = BuildPicker(fieldSearch, fields, fieldChooser, ChooseFieldAsync, heading: recentFieldHeading);
        objectChooser.Content = BuildPicker(navigationSearch, objectPicker, objectChooser, ChooseObjectAsync, BuildDecorationsPicker(navigationSearch));
        changesMenu.Content = BuildChanges();
        BuildCodeWorkspace();
        workView.Children.Add(fieldView);
        workView.Children.Add(cutsceneView);
        workView.Children.Add(codeView);
        workView.Children.Add(loadingOverlay);
        workView.Children.Add(statusOverlay);
        DockPanel shell = new() { LastChildFill = true };
        DockPanel.SetDock(chrome, Dock.Top);
        shell.Children.Add(chrome);
        Control errors = BuildErrorPanel();
        DockPanel.SetDock(errors, Dock.Bottom);
        shell.Children.Add(errors);
        shell.Children.Add(workView);
        return shell;
    }

    private static MenuItem MenuSection(string title, params Control[] children)
    {
        MenuItem group = new() { Header = title };
        foreach (Control child in children)
        {
            group.Items.Add(child);
        }
        return group;
    }

    private async Task ToggleSceneComparisonAsync()
    {
        previewMode.SelectedIndex = previewMode.SelectedIndex == 1 ? 0 : 1;
        await NavigateWorkspaceAsync(EditorWorkspaceMode.Field);
        await StartPreviewAsync();
        SetStatus(previewMode.SelectedIndex == 1 ? T("Original scene", "Исходная сцена") : T("Scene with mod", "Сцена с модом"));
    }

    private MenuItem MenuCommand(string title, Func<Task> command, Func<bool>? available = null, KeyGesture? gesture = null, bool duringPlay = false)
    {
        MenuItem item = new() { Header = title, InputGesture = gesture };
        item.Click += (_, _) => WhenReady(command);
        commandRouter.Register(command, available, duringPlay, gesture);
        commandRouter.Bind(item, command);
        return item;
    }

    private Control BuildPicker(TextBox filter, ListBox list, Flyout chooser, Func<Task> choose, Control? decorations = null, TextBlock? heading = null)
    {
        StackPanel content = new() { MinWidth = 290, Spacing = 6, Children = { filter } };
        if (decorations is not null)
        {
            TabControl choices = new();
            choices.Items.Add(new TabItem { Header = T("Objects", "Объекты"), Content = list });
            choices.Items.Add(new TabItem { Header = T("Decorations", "Декорации"), Content = decorations });
            choices.SelectedIndex = 0;
            content.Children.Add(choices);
        }
        else
        {
            if (heading is not null)
            {
                content.Children.Add(heading);
            }
            content.Children.Add(list);
        }
        chooser.Opened += (_, _) => Dispatcher.UIThread.Post(() => filter.Focus(), DispatcherPriority.Input);
        content.AddHandler(KeyDownEvent, (_, arguments) =>
        {
            if (arguments.Key is Key.Enter && list.IsEffectivelyVisible && list.SelectedItem is not null)
            {
                chooser.Hide();
                WhenReady(choose);
                arguments.Handled = true;
            }
            else if (arguments.Key is Key.Down && list.IsEffectivelyVisible && filter.IsFocused && list.ItemCount > 0)
            {
                list.SelectedIndex = Math.Max(0, list.SelectedIndex);
                list.ContainerFromIndex(list.SelectedIndex)?.Focus();
                arguments.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        list.AddHandler(PointerReleasedEvent, (_, arguments) =>
        {
            if (arguments.InitialPressMouseButton == MouseButton.Left && arguments.Source is Visual visual && visual.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null && list.SelectedItem is not null)
            {
                chooser.Hide();
                WhenReady(choose);
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        return content;
    }

    private Task OpenFieldPickerAsync()
    {
        fieldSearch.Text = "";
        FilterFields();
        Dispatcher.UIThread.Post(() => fieldChooser.ShowAt(mainMenu), DispatcherPriority.Background);
        return Task.CompletedTask;
    }

    private Control BuildFieldWorkspace()
    {
        objectButton.Content = T("Objects", "Объекты");
        objectButton.Flyout = objectChooser;
        inspectorButton.Content = T("Properties", "Свойства");
        commandRouter.Bind(inspectorButton, ToggleInspectorAsync);
        inspectorButton.Click += (_, _) => WhenReady(ToggleInspectorAsync);
        HookTool(moveTool, "W", T("Move", "Перемещение"), EditorViewportTool.Move);
        HookTool(rotateTool, "E", T("Rotate", "Поворот"), EditorViewportTool.Rotate);
        HookTool(viewTool, "↔", T("Pan (middle mouse or Space)", "Панорама (средняя кнопка или пробел)"), EditorViewportTool.Pan);
        Button focus = CommandButton("F", FrameSelectionAsync);
        ToolTip.SetTip(focus, T("Frame selection", "Кадрировать выбранное"));
        Button zoomOut = Action("−", () => ZoomAsync(1 / 1.2));
        Button zoomIn = Action("+", () => ZoomAsync(1.2));
        zoomReset.Content = "100%";
        zoomReset.Click += (_, _) => viewport.ResetCamera();
        ToolTip.SetTip(zoomReset, T("Reset camera", "Вернуть исходный вид"));
        viewport.CameraChanged += () => zoomReset.Content = $"{Math.Round(viewport.Camera.Zoom * 100)}%";

        DockPanel overlays = new() { Margin = new Thickness(10), IsHitTestVisible = true, LastChildFill = false, VerticalAlignment = VerticalAlignment.Top };
        StackPanel caption = Row(currentTitle, modTitle);
        caption.Margin = new Thickness(8, 0);
        Border title = Panel(caption);
        DockPanel.SetDock(title, Dock.Left);
        overlays.Children.Add(title);
        StackPanel pickers = Row(objectButton, inspectorButton);
        DockPanel.SetDock(pickers, Dock.Right);
        overlays.Children.Add(pickers);

        StackPanel tools = Row(moveTool, rotateTool, viewTool, focus);
        tools.Margin = new Thickness(10, 52, 0, 0);
        tools.HorizontalAlignment = HorizontalAlignment.Left;
        tools.VerticalAlignment = VerticalAlignment.Top;
        StackPanel zoom = Row(zoomOut, zoomReset, zoomIn);
        zoom.Margin = new Thickness(10);
        zoom.HorizontalAlignment = HorizontalAlignment.Right;
        zoom.VerticalAlignment = VerticalAlignment.Bottom;
        sourceLayoutOverlay = Panel(Copy(T("Field layout preview", "Компоновка поля")), new Thickness(10));
        sourceLayoutOverlay.Padding = new Thickness(8, 4);
        sourceLayoutOverlay.HorizontalAlignment = HorizontalAlignment.Left;
        sourceLayoutOverlay.VerticalAlignment = VerticalAlignment.Bottom;
        sourceLayoutOverlay.IsVisible = false;
        fieldTools = new Grid { Children = { overlays, tools, zoom, sourceLayoutOverlay } };
        Grid canvas = new() { Children = { viewport, frameMessage, fieldTools } };
        fieldSplit = new Grid { ColumnDefinitions = new("*,246") };
        AddToGrid(fieldSplit, canvas, 0, 0);
        AddToGrid(fieldSplit, inspectorPanel, 1, 0);
        return fieldSplit;
    }

    private Control BuildHandlerPicker()
    {
        navigation.MinWidth = 210;
        navigation.MaxHeight = 260;
        handlersMenu.Content = navigation;
        Button handlers = new() { Content = T("Handlers", "Обработчики"), Flyout = handlersMenu };
        return handlers;
    }

    private void HookTool(Button button, string label, string name, EditorViewportTool tool)
    {
        button.Content = label;
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => SelectTool(tool);
    }

    private void SelectTool(EditorViewportTool tool)
    {
        viewport.Tool = tool;
        RefreshFieldTools();
        viewport.Focus();
    }

    private void RefreshFieldTools()
    {
        moveTool.Foreground = viewport.Tool == EditorViewportTool.Move ? Accent : Secondary;
        rotateTool.Foreground = viewport.Tool == EditorViewportTool.Rotate ? Accent : Secondary;
        viewTool.Foreground = viewport.Tool == EditorViewportTool.Pan ? Accent : Secondary;
    }

    private Task ToggleInspectorAsync()
    {
        inspectorVisible = !inspectorVisible;
        RefreshWorkspaceVisibility();
        return Task.CompletedTask;
    }

    private async Task FrameSelectionAsync()
    {
        if (CurrentWorkspace != EditorWorkspaceMode.Field)
        {
            await NavigateWorkspaceAsync(EditorWorkspaceMode.Field);
        }
        viewport.FrameSelection();
    }

    private Task ZoomAsync(double amount)
    {
        viewport.Zoom(amount);
        return Task.CompletedTask;
    }

    private Task ShowChangesAsync()
    {
        RefreshChanges();
        Dispatcher.UIThread.Post(() => changesMenu.ShowAt(mainMenu), DispatcherPriority.Background);
        return Task.CompletedTask;
    }

    private void RefreshWorkspaceVisibility()
    {
        bool showField = playing || CurrentWorkspace == EditorWorkspaceMode.Field;
        chrome.IsVisible = !maximizedView || !playing;
        fieldView.IsVisible = showField;
        cutsceneView.IsVisible = !playing && CurrentWorkspace == EditorWorkspaceMode.Cutscene;
        codeView.IsVisible = !playing && showingCode;
        sourceMode.IsVisible = codeView.IsVisible;
        fieldTools.IsVisible = !playing;
        inspectorPanel.IsVisible = showField && inspectorVisible && !playing;
        fieldSplit.ColumnDefinitions[1].Width = new GridLength(inspectorPanel.IsVisible ? 246 : 0);
        frameMessage.IsVisible = showField && viewport.FrameSequence == 0;
        fieldTab.Foreground = CurrentWorkspace == EditorWorkspaceMode.Field ? Accent : Secondary;
        sceneTab.Foreground = CurrentWorkspace == EditorWorkspaceMode.Cutscene ? Accent : Secondary;
        codeTab.Foreground = CurrentWorkspace == EditorWorkspaceMode.Code ? Accent : Secondary;
        RefreshFieldTools();
    }

    private async Task NavigateWorkspaceAsync(EditorWorkspaceMode mode, EditorHandler? owner = null, EditorSite? target = null, int? operation = null)
    {
        if (playing)
        {
            return;
        }
        RememberSourceView();
        if (owner is not null)
        {
            authoredSelection = null;
            handler = owner;
            site = target;
            questionAfter = false;
            sourceNavigationPending = true;
        }
        if (operation is not null)
        {
            sourceOperation = operation;
            sourceNavigationPending = true;
        }
        CurrentWorkspace = mode;
        viewport.ClearInput();
        host?.SetInput(Memoria.FF8.Platform.FieldEditing.FieldEditorInput.Unfocused);
        RefreshWorkspaceVisibility();
        RefreshDocument();
        if (showingCode)
        {
            await LoadCodeAsync();
            sourceEditor.Focus();
        }
        else if (mode == EditorWorkspaceMode.Field)
        {
            await ProjectSiteAsync();
        }
    }

    private void BuildCodeWorkspace()
    {
        sourceEditor.LineHeight = 20;
        sourceEditor.Padding = new Thickness(8, 6);
        Grid textAndLines = new() { ColumnDefinitions = new("49,*"), Background = PanelBackground };
        AddToGrid(textAndLines, new EditorSourceGutter(sourceEditor, Secondary), 0, 0);
        AddToGrid(textAndLines, sourceEditor, 1, 0);
        codeView.RowDefinitions = new("Auto,*");
        AddToGrid(codeView, textAndLines, 0, 1);
        codeSearch.Watermark = T("Find in source", "Найти в коде");
        Button previous = Action(T("Previous", "Назад"), () => SearchSourceAsync(true));
        Button next = Action(T("Next", "Далее"), () => SearchSourceAsync(false));
        ToolTip.SetTip(previous, "Shift+F3");
        ToolTip.SetTip(next, "F3");
        searchBar = Row(codeSearch, previous, next, Action(T("Close", "Закрыть"), CloseSearchAsync), codeSearchResult);
        searchBar.Margin = new Thickness(6);
        searchBar.IsVisible = false;
        AddToGrid(codeView, searchBar, 0, 0);
        codeSearch.TextChanging += (_, _) => codeSearchResult.Text = "";
        sourceEditor.TextChanging += (_, _) => codeSearchResult.Text = "";
        codeSearch.KeyDown += (_, arguments) =>
        {
            if (arguments.Key == Key.Enter && arguments.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
            {
                WhenReady(() => SearchSourceAsync(arguments.KeyModifiers == KeyModifiers.Shift));
                arguments.Handled = true;
            }
        };
    }

    private async Task ShowCodeSearchAsync()
    {
        if (!showingCode)
        {
            await NavigateWorkspaceAsync(EditorWorkspaceMode.Code);
        }
        searchBar.IsVisible = true;
        codeSearch.Focus();
        codeSearch.SelectAll();
    }

    private Task CloseSearchAsync()
    {
        searchBar.IsVisible = false;
        sourceEditor.Focus();
        return Task.CompletedTask;
    }

    private bool CanApplySource() => showingCode && sourceMode.SelectedIndex == 0 && pendingSource is not null && pendingFor == document;

    private Task SearchSourceAsync(bool backwards)
    {
        string query = codeSearch.Text ?? "";
        if (query.Length == 0)
        {
            return ShowCodeSearchAsync();
        }
        searchBar.IsVisible = true;
        int from = backwards ? Math.Min(sourceEditor.SelectionStart, sourceEditor.SelectionEnd) : Math.Max(sourceEditor.SelectionStart, sourceEditor.SelectionEnd);
        if (EditorSourceMatch.Find(sourceEditor.Text ?? "", query, from, backwards) is not { } match)
        {
            codeSearchResult.Text = T("No matches", "Совпадений нет");
            return Task.CompletedTask;
        }
        SelectSourceRange(match.Offset, match.Offset + query.Length);
        string label = $"{match.Number} / {match.Count}";
        if (match.Wrapped)
        {
            label += backwards ? T(" · Wrapped to end", " · С конца") : T(" · Wrapped to start", " · С начала");
        }
        codeSearchResult.Text = label;
        return Task.CompletedTask;
    }
}
