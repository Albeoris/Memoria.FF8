using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Resources;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow : Window
{
    private static readonly IBrush ShellBackground = new SolidColorBrush(Color.FromRgb(22, 25, 28));
    private static readonly IBrush PanelBackground = new SolidColorBrush(Color.FromRgb(31, 35, 39));
    private static readonly IBrush Edge = new SolidColorBrush(Color.FromRgb(55, 62, 67));
    private static readonly IBrush Secondary = new SolidColorBrush(Color.FromRgb(181, 190, 195));
    private static readonly IBrush Accent = new SolidColorBrush(Color.FromRgb(160, 232, 220));
    private readonly EditorOptions options;
    private readonly EditorText text;
    private readonly EditorProfiles profileStore;
    private readonly Dictionary<int, EditorDocument> documents = [];
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer frameTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly ComboBox fields = new() { MinWidth = 212, MaxWidth = 340 };
    private readonly TextBox fieldSearch = new() { Width = 136 };
    private readonly ComboBox profilePicker = new() { MinWidth = 162, MaxWidth = 242 };
    private readonly TextBox navigationSearch = new();
    private readonly ComboBox objectPicker = new();
    private readonly ListBox navigation = new();
    private readonly ComboBox sitePicker = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel inspectorBody = new() { Spacing = 9 };
    private readonly StackPanel changesBody = new() { Spacing = 5 };
    private readonly TextBlock status = new() { Foreground = Secondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 4) };
    private readonly TextBlock currentTitle = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock modTitle = new() { Foreground = Secondary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 200 };
    private readonly TextBlock frameMessage = new() { Foreground = Secondary, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16), IsHitTestVisible = false };
    private readonly TextBox sourceEditor = new() { AcceptsReturn = true, AcceptsTab = true, FontFamily = new FontFamily("Consolas, Menlo, monospace"), FontSize = 14, TextWrapping = TextWrapping.NoWrap };
    private readonly EditorViewport viewport = new();
    private readonly Grid workView = new();
    private readonly Grid codeView = new() { RowDefinitions = new RowDefinitions("Auto,*") };
    private readonly Border workspacePanel;
    private readonly Border navigationPanel;
    private readonly Border changesPanel;
    private readonly Border inspectorPanel;
    private readonly StackPanel workspaceBar;
    private readonly Button save;
    private readonly Button undo;
    private readonly Button redo;
    private readonly Button play;
    private readonly Button stop;
    private readonly Button sceneTab;
    private readonly Button codeTab;
    private readonly Button fullScreen;
    private readonly Button editPreset;
    private readonly Button applySource;
    private readonly Button restoreSource;
    private readonly ComboBox sourceMode = new();
    private readonly ComboBox previewMode = new() { MinWidth = 125 };

    private IReadOnlyList<FieldChoice> fieldCatalog = [];
    private IReadOnlyList<EditorTestProfile> profiles = [];
    private IResourceSource? source;
    private GameAssets? assets;
    private string? gameDirectory;
    private EditorMod? mod;
    private EditorDocument? document;
    private EditorHandler? handler;
    private EditorSite? site;
    private bool questionAfter;
    private FieldEditorPlayHost? host;
    private FieldEditorScene? inspected;
    private string? stagedRoot;
    private bool refreshing;
    private bool operationRunning;
    private bool closeRequested;
    private bool closing;
    private bool closeAllowed;
    private bool showingCode;
    private bool playing;
    private bool maximizedView;
    private string loadedSource = "";
    private byte[]? sourceBase;
    private string? pendingSource;
    private EditorDocument? pendingFor;
    private (int Width, int Height) lastViewport;
    private (int X, int Y)? pendingPick;
    private FieldEditorPick? lastPick;
    private Task? picking;
    private int dragVersion;

    public EditorWindow(EditorOptions options, EditorProfiles? profilesStore = null)
    {
        this.options = options;
        profileStore = profilesStore ?? new(ApplicationPaths.Current.Configuration);
        text = new(options.UiLanguage);
        Title = T("Memoria · Field editor", "Memoria · Редактор поля");
        Width = 1500;
        Height = 920;
        MinWidth = 870;
        MinHeight = 570;
        Background = ShellBackground;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        save = Action(T("Save field", "Сохранить поле"), SaveAsync);
        undo = Action(T("Undo", "Отменить"), UndoAsync);
        redo = Action(T("Redo", "Повторить"), RedoAsync);
        play = Action(T("Play", "Играть"), PlayAsync);
        stop = Action(T("Stop", "Остановить"), StopPlayAsync);
        sceneTab = Action(T("Scene", "Сцена"), () => SetModeAsync(false));
        codeTab = Action(T("Code", "Код"), () => SetModeAsync(true));
        fullScreen = Action(T("Full screen", "На весь экран"), ToggleFullScreen);
        editPreset = Action(T("Test profiles", "Тестовые профили"), ProfileMenuAsync);
        applySource = Action(T("Apply source", "Применить код"), ApplySourceAsync);
        restoreSource = Action(T("Revert text", "Вернуть текст"), RestoreSourceAsync);
        fields.SelectionChanged += (_, _) => WhenReady(ChooseFieldAsync);
        profilePicker.SelectionChanged += (_, _) => WhenReady(ProfileChangedAsync);
        lifeLayout();

        navigationSearch.TextChanged += (_, _) => RefreshNavigation();
        objectPicker.SelectionChanged += (_, _) => WhenReady(ChooseObjectAsync);
        fieldSearch.TextChanged += (_, _) => FilterFields();
        navigation.SelectionChanged += (_, _) => WhenReady(ChooseHandlerAsync);
        sitePicker.SelectionChanged += (_, _) => WhenReady(ChooseSiteAsync);
        sourceEditor.TextChanged += (_, _) => SourceChanged();
        sourceMode.SelectionChanged += (_, _) => WhenReady(LoadCodeAsync);
        previewMode.SelectionChanged += (_, _) => WhenReady(StartPreviewAsync);
        frameTimer.Tick += (_, _) => StepViewport();
        viewport.InspectPointer += (x, y) => WhenReady(() => PickActorAsync(x, y));
        viewport.MovePointer += QueueMove;
        viewport.CompleteMove += () => WhenReady(CommitMoveAsync);
        viewport.CancelMove += ResetMove;
        Opened += (_, _) => WhenReady(OpenInitialAsync);
        Closing += OnClosingEditor;
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);

        workspaceBar = Row(currentTitle, sceneTab, codeTab, previewMode, Action(T("Reload scene", "Обновить сцену"), StartPreviewAsync), fullScreen);
        workspaceBar.Margin = new Thickness(10, 7);
        workspacePanel = Panel(BuildWorkspace());
        navigationPanel = Panel(BuildNavigation());
        inspectorPanel = Panel(BuildInspector());
        changesPanel = Panel(BuildChanges());
        Content = BuildShell();
        RefreshToolbar();

        void lifeLayout()
        {
            sourceEditor.MinHeight = 200;
            ScrollViewer.SetHorizontalScrollBarVisibility(sourceEditor, ScrollBarVisibility.Auto);
            ScrollViewer.SetVerticalScrollBarVisibility(sourceEditor, ScrollBarVisibility.Auto);
            sourceMode.ItemsSource = new[] { T("Working source", "Черновик"), T("Original source", "Исходный код") };
            sourceMode.SelectedIndex = 0;
            previewMode.ItemsSource = new[] { T("Modified scene", "Сцена с модом"), T("Original scene", "Исходная сцена") };
            previewMode.SelectedIndex = 0;
            navigationSearch.Watermark = T("Find by name or ID", "Поиск по имени или ID");
            objectPicker.HorizontalAlignment = HorizontalAlignment.Stretch;
            fieldSearch.Watermark = T("Field name or ID", "Имя или ID поля");
        }
    }

    private string T(string english, string russian) => text.Get(english, russian);

    private Control BuildShell()
    {
        DockPanel root = new() { LastChildFill = true };
        StackPanel headerRows = new() { Margin = new Thickness(9, 7), Spacing = 6 };
        headerRows.Children.Add(Row(Heading(T("Field editor", "Редактор поля")), Action(T("Game folder", "Папка игры"), ChooseGameAsync), fieldSearch, fields, profilePicker, editPreset));
        headerRows.Children.Add(Row(Action(T("Open mod", "Открыть мод"), OpenModAsync), Action(T("New mod", "Создать мод"), NewModAsync), Action(T("Copy mod", "Копировать мод"), CopyModAsync), modTitle, save, play, stop));
        Control header = Panel(headerRows, margin: new Thickness(12, 9));
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);
        Grid middle = new() { ColumnDefinitions = new ColumnDefinitions("225,10,*,10,282"), RowDefinitions = new RowDefinitions("*,10,Auto"), Margin = new Thickness(12, 0, 12, 2) };
        AddToGrid(middle, navigationPanel, 0, 0, 3);
        AddToGrid(middle, workspacePanel, 2, 0);
        AddToGrid(middle, changesPanel, 2, 2);
        AddToGrid(middle, inspectorPanel, 4, 0, 3);
        root.Children.Add(middle);
        return root;
    }

    private Control BuildWorkspace()
    {
        DockPanel panel = new() { LastChildFill = true };
        DockPanel.SetDock(workspaceBar, Dock.Top);
        panel.Children.Add(workspaceBar);
        workView.Children.Add(viewport);
        workView.Children.Add(frameMessage);
        workView.Children.Add(codeView);
        Grid.SetRow(sourceEditor, 1);
        codeView.Children.Add(Row(sourceMode, applySource, restoreSource));
        codeView.Children.Add(sourceEditor);
        codeView.IsVisible = false;
        panel.Children.Add(workView);
        return panel;
    }

    private Control BuildNavigation()
    {
        DockPanel panel = new() { LastChildFill = true, Margin = new Thickness(10) };
        StackPanel header = EditorDialogs.FormColumn(Heading(T("Objects and scenes", "Объекты и сцены")), navigationSearch, objectPicker, Copy(T("Handlers", "Обработчики")));
        header.MinWidth = 0;
        header.Margin = new Thickness(0, 0, 0, 9);
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);
        panel.Children.Add(navigation);
        return panel;
    }

    private Control BuildInspector()
    {
        DockPanel panel = new() { LastChildFill = true, Margin = new Thickness(11) };
        Control title = Heading(T("Properties", "Свойства"));
        title.Margin = new Thickness(0, 0, 0, 10);
        DockPanel.SetDock(title, Dock.Top);
        panel.Children.Add(title);
        panel.Children.Add(new ScrollViewer { Content = inspectorBody });
        return panel;
    }

    private Control BuildChanges()
    {
        StackPanel panel = new() { Spacing = 8, Margin = new Thickness(10) };
        panel.Children.Add(Row(Heading(T("Mod changes", "Изменения мода")), Action(T("Add", "Добавить"), AddChangeAsync), Action(T("Mod dialogue", "Реплики мода"), EditAuthoredDialogueAsync), undo, redo));
        panel.Children.Add(new ScrollViewer { Content = changesBody, MaxHeight = 175 });
        return panel;
    }

    private static void AddToGrid(Grid grid, Control control, int column, int row, int rowSpan = 1)
    {
        Grid.SetColumn(control, column);
        Grid.SetRow(control, row);
        Grid.SetRowSpan(control, rowSpan);
        grid.Children.Add(control);
    }

    private static Border Panel(Control child, Thickness margin = default) => new() { Background = PanelBackground, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Margin = margin, Child = child };

    private static StackPanel Row(params Control[] controls)
    {
        StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = 7 };
        foreach (Control control in controls)
        {
            row.Children.Add(control);
        }
        return row;
    }

    private static TextBlock Heading(string title) => new() { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private static TextBlock Copy(string value, IBrush? colour = null) => new() { Text = value, Foreground = colour ?? Secondary, TextWrapping = TextWrapping.Wrap };

    private Button Action(string title, Func<Task> command)
    {
        Button button = new() { Content = title, VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => WhenReady(command);
        return button;
    }

    private void WhenReady(Func<Task> action)
    {
        if (!refreshing && !operationRunning && !closeRequested && !closing)
        {
            _ = RunAsync(action);
        }
    }

    private async Task RunAsync(Func<Task> action)
    {
        operationRunning = true;
        RefreshToolbar();
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            SetStatus(exception.Message);
        }
        finally
        {
            operationRunning = false;
            if (closeRequested)
            {
                Dispatcher.UIThread.Post(StartRequestedClose);
            }
            else if (!closing)
            {
                RefreshToolbar();
            }
        }
    }

    private void SetStatus(string message) => status.Text = message;

    private void RefreshToolbar()
    {
        bool ready = !operationRunning && !closeRequested && !closing;
        save.IsEnabled = ready && document is not null;
        undo.IsEnabled = ready && document?.CanUndo == true;
        redo.IsEnabled = ready && document?.CanRedo == true;
        play.IsEnabled = ready && document is not null && !playing;
        stop.IsEnabled = ready && playing;
        sceneTab.IsEnabled = ready && document is not null;
        codeTab.IsEnabled = ready && document is not null;
        previewMode.IsVisible = !showingCode;
        previewMode.IsEnabled = ready && !playing && document is not null;
        applySource.IsEnabled = ready && sourceMode.SelectedIndex == 0 && pendingSource is not null && pendingFor == document;
        restoreSource.IsEnabled = applySource.IsEnabled;
        modTitle.Text = mod is null ? T("Unsaved mod", "Черновик мода") : mod.Name + (document?.IsDirty == true ? " *" : "");
        sceneTab.Foreground = showingCode ? Secondary : Accent;
        codeTab.Foreground = showingCode ? Accent : Secondary;
    }

    private void OnKey(object? sender, KeyEventArgs arguments)
    {
        if (arguments.Key == Key.F11)
        {
            WhenReady(ToggleFullScreen);
            arguments.Handled = true;
        }
        else if (!playing && arguments.KeyModifiers.HasFlag(KeyModifiers.Control) && arguments.Source is not TextBox)
        {
            Func<Task>? action = arguments.Key switch { Key.S => SaveAsync, Key.Z => UndoAsync, Key.Y => RedoAsync, _ => null };
            if (action is not null)
            {
                WhenReady(action);
                arguments.Handled = true;
            }
        }
    }

    private Task ToggleFullScreen()
    {
        maximizedView = !maximizedView;
        navigationPanel.IsVisible = !maximizedView;
        changesPanel.IsVisible = !maximizedView;
        inspectorPanel.IsVisible = !maximizedView;
        if (workspacePanel.Parent is Grid middle)
        {
            middle.ColumnDefinitions[0].Width = new GridLength(maximizedView ? 0 : 225);
            middle.ColumnDefinitions[1].Width = new GridLength(maximizedView ? 0 : 10);
            middle.ColumnDefinitions[3].Width = new GridLength(maximizedView ? 0 : 10);
            middle.ColumnDefinitions[4].Width = new GridLength(maximizedView ? 0 : 282);
            middle.RowDefinitions[1].Height = new GridLength(maximizedView ? 0 : 10);
        }
        WindowState = maximizedView ? WindowState.FullScreen : WindowState.Normal;
        fullScreen.Content = maximizedView ? T("Leave full screen", "Выйти из полноэкранного режима") : T("Full screen", "На весь экран");
        return Task.CompletedTask;
    }
}
