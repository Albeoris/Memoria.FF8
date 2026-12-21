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

internal enum EditorWorkspaceMode
{
    Field,
    Cutscene,
    Code
}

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
    internal EditorDocumentSet Project { get; } = new();
    private IReadOnlyDictionary<int, EditorDocument> documents => Project.Fields;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer frameTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly ListBox fields = new() { MinWidth = 260, Height = 290 };
    private readonly TextBox fieldSearch = new();
    private readonly TextBox navigationSearch = new();
    private readonly ListBox objectPicker = new() { Height = 245 };
    private readonly ListBox navigation = new();
    private readonly ComboBox sitePicker = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel inspectorBody = new() { Spacing = 9 };
    private readonly StackPanel changesBody = new() { Spacing = 5 };
    private readonly TextBlock status = new() { Name = "EditorStatus", Foreground = Secondary, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock currentTitle = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock modTitle = new() { Foreground = Secondary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 200 };
    private readonly TextBlock frameMessage = new() { Foreground = Secondary, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16), IsHitTestVisible = false };
    private readonly TextBlock loadingMessage = Copy("");
    private readonly ProgressBar loadingProgress = new() { Maximum = 12 };
    private readonly Border loadingOverlay;
    private Border sourceLayoutOverlay = null!;
    private readonly TextBox sourceEditor = new() { AcceptsReturn = true, AcceptsTab = true, FontFamily = new FontFamily("Consolas, Menlo, monospace"), FontSize = 14, TextWrapping = TextWrapping.NoWrap };
    private readonly EditorViewport viewport = new();
    private readonly Grid workView = new();
    private readonly Grid codeView = new();
    private readonly Border statusOverlay;
    private readonly Border inspectorPanel;
    private readonly Control cutsceneView;
    private readonly Control fieldView;
    private readonly Button play;
    private readonly Button fieldTab;
    private readonly Button sceneTab;
    private readonly Button codeTab;
    private readonly ComboBox sourceMode = new() { MinWidth = 105, Margin = new Thickness(5, 0), IsVisible = false };
    private readonly ComboBox previewMode = new() { MinWidth = 125 };

    private IReadOnlyList<FieldChoice> fieldCatalog = [];
    private IReadOnlyList<EditorTestProfile> profiles = [];
    private IResourceSource? source;
    private GameAssets? assets;
    private string? gameDirectory;
    private EditorMod? mod => Project.Package;
    private EditorDocument? document => Project.Current;
    private EditorHandler? handler;
    private EditorSite? site;
    private bool questionAfter;
    private EditorViewportSession? session;
    private FieldEditorPlayHost? host => session is { } current && current.Matches(Project, gameDirectory) ? current.Host : null;
    private FieldEditorScene? inspected;
    private bool refreshing;
    private bool operationRunning;
    private bool closeRequested;
    private bool closing;
    private bool closeAllowed;
    private EditorWorkspaceMode CurrentWorkspace { get; set; }
    private bool showingCode => CurrentWorkspace == EditorWorkspaceMode.Code;
    private bool playing => session?.Playing == true;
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
        MinWidth = 620;
        MinHeight = 480;
        Background = ShellBackground;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        play = new Button { VerticalAlignment = VerticalAlignment.Center };
        play.Click += (_, _) => WhenReady(PlayCommand);
        fieldTab = Action(T("Field", "Поле"), () => NavigateFromSourceAsync(EditorWorkspaceMode.Field));
        sceneTab = Action(T("Cutscene", "Катсцена"), () => NavigateFromSourceAsync(EditorWorkspaceMode.Cutscene));
        codeTab = Action(T("Code", "Код"), () => NavigateWorkspaceAsync(EditorWorkspaceMode.Code));
        fieldTab.Name = "FieldWorkspace";
        sceneTab.Name = "CutsceneWorkspace";
        codeTab.Name = "CodeWorkspace";
        lifeLayout();

        navigationSearch.TextChanged += (_, _) => RefreshNavigation();
        fieldSearch.TextChanged += (_, _) => FilterFields();
        navigation.SelectionChanged += (_, _) => WhenReady(ChooseHandlerAsync);
        sitePicker.SelectionChanged += (_, _) => WhenReady(ChooseSiteAsync);
        sourceEditor.PropertyChanged += (_, change) =>
        {
            if (change.Property == TextBox.TextProperty)
            {
                SourceChanged();
            }
        };
        sourceMode.SelectionChanged += (_, _) => WhenReady(LoadCodeAsync);
        previewMode.SelectionChanged += (_, _) => WhenReady(StartPreviewAsync);
        frameTimer.Tick += (_, _) => StepViewport();
        viewport.InspectPointer += (x, y) => WhenReady(() => PickActorAsync(x, y));
        viewport.ContextPointer += (x, y, point) => WhenReady(() => ShowFieldContextAsync(x, y, point));
        viewport.StartMove += BeginMove;
        viewport.MovePointer += QueueMove;
        viewport.CompleteMove += () => WhenReady(CommitMoveAsync);
        viewport.CancelMove += () =>
        {
            ResetMove();
            WhenReady(async () =>
            {
                await RefreshDraftPoseAsync();
                await ProjectSiteAsync();
            });
        };
        viewport.StartRotate += BeginRotate;
        viewport.RotatePointer += UpdateRotate;
        viewport.CompleteRotate += () => WhenReady(CommitRotateAsync);
        viewport.CancelRotate += () => WhenReady(ProjectSiteAsync);
        Opened += (_, _) => WhenReady(OpenInitialAsync);
        Closing += OnClosingEditor;
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        AddHandler(GotFocusEvent, TrackEditingFocus, RoutingStrategies.Bubble, handledEventsToo: true);

        inspectorPanel = Panel(BuildInspector());
        statusOverlay = Panel(status);
        statusOverlay.Padding = new Thickness(10, 6);
        statusOverlay.Margin = new Thickness(10);
        statusOverlay.HorizontalAlignment = HorizontalAlignment.Center;
        statusOverlay.VerticalAlignment = VerticalAlignment.Bottom;
        statusOverlay.IsVisible = false;
        statusOverlay.IsHitTestVisible = false;
        loadingMessage.Name = "LoadingStage";
        loadingOverlay = Panel(new StackPanel { Spacing = 10, Children = { loadingMessage, loadingProgress } }, new Thickness(16));
        loadingOverlay.Padding = new Thickness(16);
        loadingOverlay.MinWidth = 280;
        loadingOverlay.MaxWidth = 420;
        loadingOverlay.HorizontalAlignment = HorizontalAlignment.Center;
        loadingOverlay.VerticalAlignment = VerticalAlignment.Center;
        loadingOverlay.IsVisible = false;
        loadingOverlay.IsHitTestVisible = false;
        statusTimer.Tick += (_, _) =>
        {
            statusTimer.Stop();
            statusOverlay.IsVisible = false;
        };
        cutsceneView = BuildCutsceneWorkspace();
        fieldView = BuildFieldWorkspace();
        Content = BuildShell();
        RefreshWorkspaceVisibility();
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

    private Control BuildInspector()
    {
        DockPanel panel = new() { LastChildFill = true, Margin = new Thickness(11) };
        Control title = Row(Heading(T("Properties", "Свойства")), BuildHandlerPicker());
        title.Margin = new Thickness(0, 0, 0, 10);
        DockPanel.SetDock(title, Dock.Top);
        panel.Children.Add(title);
        StackPanel body = new() { Spacing = 8, Children = { routeInspector, inspectorBody } };
        panel.Children.Add(new ScrollViewer { Content = body });
        return panel;
    }

    private Control BuildChanges()
    {
        StackPanel panel = new() { Spacing = 8, Margin = new Thickness(10), Width = 480 };
        panel.Children.Add(Row(Action(T("Add", "Добавить"), AddChangeAsync), CommandButton(T("Mod dialogue", "Реплики мода"), EditAuthoredDialogueAsync), CommandButton(T("Undo", "Отменить"), UndoAsync), CommandButton(T("Redo", "Повторить"), RedoAsync)));
        panel.Children.Add(new ScrollViewer { Content = changesBody, MaxHeight = 460 });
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

    private bool Ready => !operationRunning && !closeRequested && !closing;
    private bool CanTest => document is not null && gameDirectory is not null && !UsesAlternateFieldResource;
    private Func<Task> PlayCommand => playing ? StopPlayAsync : PlayAsync;
    private TextBox? editingFocus;
    private TextBox? HistoryEditor => editingFocus is { IsReadOnly: false, IsEffectivelyVisible: true, IsEffectivelyEnabled: true } editor && GetTopLevel(editor) == this ? editor : null;

    private bool CanChangeHistory(bool backwards)
    {
        if (HistoryEditor is { } editor)
        {
            return backwards ? editor.CanUndo : editor.CanRedo;
        }
        return document?.HasHistory(backwards) == true;
    }

    private void TrackEditingFocus(object? sender, GotFocusEventArgs args)
    {
        if (args.Source is MenuItem or Menu || args.Source == editingFocus)
        {
            return;
        }
        if (editingFocus is not null)
        {
            editingFocus.PropertyChanged -= HistoryChanged;
        }
        editingFocus = args.Source as TextBox;
        if (editingFocus is not null)
        {
            editingFocus.PropertyChanged += HistoryChanged;
        }
        commandRouter.Refresh(Ready, playing);
    }

    private void HistoryChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property == TextBox.CanUndoProperty || args.Property == TextBox.CanRedoProperty)
        {
            commandRouter.Refresh(Ready, playing);
        }
    }

    private Button CommandButton(string title, Func<Task> command)
    {
        Button button = Action(title, command);
        button.Focusable = command != UndoAsync && command != RedoAsync;
        commandRouter.Bind(button, command);
        return button;
    }

    private Button Action(string title, Func<Task> command)
    {
        Button button = new() { Content = title, VerticalAlignment = VerticalAlignment.Center };
        button.Click += async (_, _) =>
        {
            // Modal forms run inside the command that opened them. Their own controls remain usable.
            if (TopLevel.GetTopLevel(button) is not Window owner || owner == this)
            {
                WhenReady(command);
                return;
            }
            button.IsEnabled = false;
            try
            {
                await command();
            }
            catch (Exception exception)
            {
                await EditorDialogs.MessageWindow(T("Cannot complete action", "Не удалось выполнить действие"), exception.Message).ShowDialog(owner);
            }
            finally
            {
                button.IsEnabled = true;
            }
        };
        return button;
    }

    private void WhenReady(Func<Task> action)
    {
        if (refreshing || !commandRouter.CanExecute(action, Ready, playing))
        {
            return;
        }
        if (HistoryEditor is { } editor && (action == UndoAsync || action == RedoAsync))
        {
            if (action == UndoAsync)
            {
                editor.Undo();
            }
            else
            {
                editor.Redo();
            }
            return;
        }
        _ = RunAsync(action);
    }

    private async Task RunAsync(Func<Task> action)
    {
        operationRunning = true;
        RefreshToolbar();
        try
        {
            EditorDocument? pendingReply = HasPendingNpcReply ? document : null;
            if (pendingReply is not null && action != CloseEditorAsync && !await FlushNpcReplyAsync())
            {
                return;
            }
            await action();
            if (pendingReply is not null && document == pendingReply && !playing && !closing)
            {
                await RefreshNpcPreviewAsync();
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            ReportError(exception.Message);
        }
        finally
        {
            loadingOverlay.IsVisible = false;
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

    private void SetStatus(string message)
    {
        status.Text = message;
        statusOverlay.IsVisible = message.Length > 0;
        statusTimer.Stop();
        if (statusOverlay.IsVisible && !closing)
        {
            statusTimer.Start();
        }
    }

    private void RefreshToolbar()
    {
        bool ready = Ready;
        play.IsEnabled = commandRouter.CanExecute(PlayCommand, ready, playing);
        navigation.IsEnabled = sitePicker.IsEnabled = objectPicker.IsEnabled = fields.IsEnabled = ready && !playing;
        inspectorBody.IsEnabled = changesBody.IsEnabled = ready && !playing;
        sceneEntries.IsEnabled = sceneSearch.IsEnabled = cutsceneView.IsEnabled = ready && !playing;
        fieldTools.IsEnabled = ready && !playing;
        viewport.IsHitTestVisible = ready;
        play.Content = playing ? T("■ Stop", "■ Стоп") : T("▶ Test", "▶ Тест");
        fieldTab.IsEnabled = ready && !playing;
        sceneTab.IsEnabled = ready && !playing && document is not null;
        codeTab.IsEnabled = ready && !playing && document is not null;
        testOptions.IsEnabled = ready && !playing;
        objectButton.IsEnabled = ready && !playing && document is not null;
        previewMode.IsEnabled = ready && !playing && document is not null;
        sourceMode.IsEnabled = ready && !playing;
        sourceEditor.IsReadOnly = !ready || playing || sourceMode.SelectedIndex == 1;
        errorTarget.IsEnabled = ready && !playing && errorLocation is not null;
        modTitle.Text = mod is null ? (document?.IsDirty == true ? T("Draft *", "Черновик *") : "") : mod.Name + (document?.IsDirty == true ? " *" : "");
        EditorDocument[] dirty = UnsavedDocuments();
        unsavedFields.IsVisible = dirty.Length > 0;
        unsavedFields.Content = T($"Save all ({dirty.Length})", $"Сохранить всё ({dirty.Length})");
        ToolTip.SetTip(unsavedFields, string.Join(Environment.NewLine, dirty.Select(item => item.Field.Name)));
        commandRouter.Refresh(ready, playing);
    }

    private void OnKey(object? sender, KeyEventArgs arguments)
    {
        bool shift = arguments.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (commandRouter.Shortcut(arguments.Key, arguments.KeyModifiers) is { } command)
        {
            WhenReady(command);
            arguments.Handled = true;
        }
        else if (!playing && showingCode && arguments.Key == Key.F3 && arguments.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            WhenReady(() => SearchSourceAsync(shift));
            arguments.Handled = true;
        }
        else if (!playing && showingCode && searchBar.IsVisible && arguments.Key == Key.Escape)
        {
            WhenReady(CloseSearchAsync);
            arguments.Handled = true;
        }
        else if (arguments.Key == Key.Escape && viewport.CancelGesture())
        {
            arguments.Handled = true;
        }
        else if (Ready && !playing && viewport.IsFocused && arguments.KeyModifiers == KeyModifiers.None && arguments.Key is Key.W or Key.E or Key.F)
        {
            if (arguments.Key == Key.F)
            {
                WhenReady(FrameSelectionAsync);
            }
            else
            {
                SelectTool(arguments.Key == Key.W ? EditorViewportTool.Move : EditorViewportTool.Rotate);
            }
            arguments.Handled = true;
        }
    }

    private Task ToggleFullScreen()
    {
        maximizedView = !maximizedView;
        if (maximizedView)
        {
            originalWindowState = WindowState;
        }
        WindowState = maximizedView ? WindowState.FullScreen : originalWindowState;
        RefreshWorkspaceVisibility();
        return Task.CompletedTask;
    }
}
