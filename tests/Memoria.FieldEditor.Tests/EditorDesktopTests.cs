using System.Reflection;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor.Tests;

[Collection(nameof(EditorHeadlessCollection))]
public sealed class EditorDesktopTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure(() => new EditorApp([])).UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [Fact]
    public async Task SingleCloseDuringCatalogStartupClosesAfterTheActiveOperation()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(game is not null && Directory.Exists(game), "Set MEMORIA_FF8_GAME_DIR to installed FFVIII resources.");
        DirectoryInfo configuration = Directory.CreateTempSubdirectory("memoria-field-editor-desktop-tests-");
        try
        {
            using HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
            await session.Dispatch<bool>(async () =>
            {
                EditorWindow window = new(new(game, null, "en", null, null, null, null, "en"), new EditorProfiles(configuration.FullName));
                bool closed = false;
                List<bool> cancellation = [];
                window.Closing += (_, arguments) => cancellation.Add(arguments.Cancel);
                window.Closed += (_, _) => closed = true;
                window.Opened += (_, _) => window.Close();
                window.Show();
                await Until(() => closed);
                Assert.Equal(new[] { true, false }, cancellation);
                return true;
            }, CancellationToken.None);
        }
        finally
        {
            RemoveConfiguration(configuration);
        }
    }

    [Fact]
    public async Task PackagedWorkspacesRunTheEditedSourceAndRestoreTheEditingContext()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? engine = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_EDITOR_ENGINE");
        string? screenshot = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_EDITOR_CAPTURE");
        string? trace = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_EDITOR_TRACE");
        Assert.SkipUnless(game is not null && Directory.Exists(game) && engine is not null && File.Exists(engine), "Set MEMORIA_FF8_GAME_DIR and MEMORIA_FF8_FIELD_EDITOR_ENGINE for the installed viewport check.");
        DirectoryInfo configuration = Directory.CreateTempSubdirectory("memoria-field-editor-desktop-tests-");
        try
        {
            EditorProfiles profiles = new(configuration.FullName);
            profiles.Save([new(Guid.NewGuid(), "Контрольный вход", 226, State: new(17, [0], new Dictionary<int, int> { [434] = 0 }, Spawn: new(186, new(1234, 76, -242), 192)))]);
            using HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
            ExceptionDispatchInfo? failure = await session.Dispatch<ExceptionDispatchInfo?>(async () =>
            {
                EditorWindow window = new(new(game, engine, "en", null, GraphicsBackend.Direct3D11, null, null, "ru"), profiles) { Width = 1280, Height = 720 };
                window.Show();
                try
                {
                    await SelectProfileAsync(window, "Контрольный вход");
                    Trace("selected profile");
                    EditorViewport viewport = Assert.Single(window.GetLogicalDescendants().OfType<EditorViewport>());
                    await WaitForViewportAsync(window, viewport);
                    Assert.True(viewport.IsEffectivelyVisible);
                    Assert.True(viewport.Bounds.Width >= 989);
                    Assert.True(viewport.Bounds.Height >= 630);
                    Menu menu = Assert.Single(window.GetLogicalDescendants().OfType<Menu>());
                    MenuItem commands = Assert.IsType<MenuItem>(Assert.Single(menu.Items));
                    MenuItem view = MenuNamed(commands, "Вид");
                    MenuItem walkmesh = MenuNamed(view, "Показать или скрыть навигационную сетку");
                    walkmesh.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    await Until(() => viewport.Walkmesh.Count > 10);
                    walkmesh.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    await Until(() => viewport.Walkmesh.Count == 0);
                    MenuFlyout test = Assert.IsType<MenuFlyout>(TestOptions(window).Flyout);
                    MenuItem languages = Assert.Single(test.Items.OfType<MenuItem>(), item => Equals(item.Header, "Язык реплик в тесте"));
                    MenuNamed(languages, "Русский").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    languages = Assert.Single(test.Items.OfType<MenuItem>(), item => Equals(item.Header, "Язык реплик в тесте"));
                    Assert.NotNull(MenuNamed(languages, "✓ Русский"));
                    string[] toolbar = ["Поле", "Катсцена", "Код", "▶ Тест"];
                    Assert.All(toolbar, label =>
                    {
                        Button button = ButtonNamed(window, label);
                        Assert.True(button.TranslatePoint(default, window)!.Value.X + button.Bounds.Width <= window.ClientSize.Width, label);
                    });
                    Button objectButton = ButtonNamed(window, "Объекты");
                    Flyout objectPicker = Assert.IsType<Flyout>(objectButton.Flyout);
                    ListBox objects = ActorList(Assert.IsType<StackPanel>(objectPicker.Content));
                    Assert.Contains(objects.Items, item => item?.ToString()?.StartsWith("s2 ·", StringComparison.Ordinal) == true);
                    object actor = Assert.Single(objects.Items, item => item?.ToString()?.StartsWith("s1 ·", StringComparison.Ordinal) == true)!;
                    Assert.Equal(actor, objects.SelectedItem);
                    await Until(() => ButtonNamed(window, "Код").IsEnabled && viewport.CanDragTarget);
                    Button applyPoint = ButtonNamed(window, "Применить точку");
                    StackPanel point = Assert.IsType<StackPanel>(applyPoint.GetLogicalParent());
                    point.GetLogicalDescendants().OfType<TextBox>().First().Text = "-200";
                    Click(applyPoint);
                    await Until(() => ButtonNamed(window, "Код").IsEnabled && PointX(window) == "-200");
                    Point marker = viewport.TranslatePoint(viewport.TargetPosition!.Value, window)!.Value;
                    Point moved = marker + new Vector(13, 6);
                    window.MouseDown(marker, MouseButton.Left);
                    window.MouseMove(moved, RawInputModifiers.LeftMouseButton);
                    window.MouseUp(moved, MouseButton.Left);
                    await Until(() => ButtonNamed(window, "Код").IsEnabled && PointX(window) != "-200");
                    Press(window, Key.Z, RawInputModifiers.Control);
                    await Until(() => ButtonNamed(window, "Код").IsEnabled && PointX(window) == "-200");
                    Press(window, Key.F);
                    await Until(() => viewport.Camera.Zoom > 1 && ButtonNamed(window, "Код").IsEnabled);
                    EditorViewportCamera camera = viewport.Camera;
                    if (!string.IsNullOrWhiteSpace(screenshot))
                    {
                        await Task.Delay(150);
                        using Bitmap capture = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("The editor did not render a frame.");
                        capture.Save(screenshot);
                    }
                    Click(ButtonNamed(window, "Код"));
                    Trace("requested code");
                    await Until(() => window.GetLogicalDescendants().OfType<TextBox>().Any(box => box.IsEffectivelyVisible && box.Text?.Contains("MoveTo(x: Negate(200)", StringComparison.Ordinal) == true));
                    TextBox source = Assert.Single(window.GetLogicalDescendants().OfType<TextBox>(), box => box.IsEffectivelyVisible && box.Text?.Contains("Field_bgroad_3", StringComparison.Ordinal) == true);
                    Assert.Contains("MoveTo(x: Negate(200)", source.Text, StringComparison.Ordinal);
                    Assert.True(source.Bounds.Width > 1170);
                    Assert.False(viewport.IsEffectivelyVisible);
                    Assert.Equal(actor, objects.SelectedItem);
                    Trace("loaded code");
                    HashSet<string> earlierStages = Directory.EnumerateDirectories(Path.GetTempPath(), "memoria-field-editor-draft-*").ToHashSet(StringComparer.OrdinalIgnoreCase);
                    string valid = source.Text!;
                    source.Focus();
                    source.Text = valid + Environment.NewLine + "{{ malformed C#";
                    Press(window, Key.F5);
                    Trace("requested invalid code test");
                    await Until(() => ButtonNamed(window, "Код").IsEnabled);
                    Assert.False(viewport.Playing);
                    Assert.True(source.IsEffectivelyVisible);
                    Assert.EndsWith("{{ malformed C#", source.Text, StringComparison.Ordinal);
                    Trace("invalid source stayed open");
                    source.Text = valid.Replace("MoveTo(x: Negate(200)", "MoveTo(x: Negate(199)", StringComparison.Ordinal);
                    int caret = source.Text.IndexOf("MoveTo(x: Negate(199)", StringComparison.Ordinal);
                    source.CaretIndex = caret;
                    source.SelectionStart = caret;
                    source.SelectionEnd = caret + 6;
                    Press(window, Key.F5);
                    Trace("requested valid code test");
                    Window inputs = await WaitForDialog(window, "Подтвердите входные данные");
                    ComboBox resolution = Assert.Single(inputs.GetLogicalDescendants().OfType<ComboBox>());
                    resolution.SelectedIndex = 1;
                    Click(ButtonNamed(inputs, "OK"));
                    Trace("approved input values");
                    await WaitForViewportAsync(window, viewport, () => viewport.Playing && ButtonNamed(window, "■ Стоп").IsEnabled);
                    IEnumerable<string> currentStages = Directory.EnumerateDirectories(Path.GetTempPath(), "memoria-field-editor-draft-*").Where(path => !earlierStages.Contains(path)).Select(root => Path.Combine(root, "Mods", "Memoria", "editor-draft", "field-scripts", "bgroad_3.json"));
                    string stagedPath = Assert.Single(currentStages, File.Exists);
                    FieldScriptPatch stage = System.Text.Json.JsonSerializer.Deserialize<FieldScriptPatch>(File.ReadAllBytes(stagedPath), FieldScriptMods.JsonOptions)!;
                    Assert.Contains(stage.Edits.SelectMany(edit => edit.Actions), action => action is { Opcode: "PSHN_L", Parameter: 199 });
                    Trace("playing linked source");
                    Press(window, Key.F5, RawInputModifiers.Control);
                    await WaitForViewportAsync(window, viewport, () => viewport.Playing && !File.Exists(stagedPath) && ButtonNamed(window, "■ Стоп").IsEnabled);
                    Assert.Empty(window.OwnedWindows);
                    Trace("replayed same start");
                    Press(window, Key.F5, RawInputModifiers.Shift);
                    await WaitForViewportAsync(window, viewport, () => !viewport.Playing && ButtonNamed(window, "Код").IsEnabled && source.IsEffectivelyVisible);
                    Trace($"stopped; source selection {source.SelectionStart}..{source.SelectionEnd}, expected {caret}..{caret + 6}");
                    Assert.Equal(caret, source.SelectionStart);
                    Assert.Equal(caret + 6, source.SelectionEnd);
                    Assert.Equal(camera, viewport.Camera);
                    Trace("restored editing state");
                    window.Close();
                    Window keepDraft = await WaitForDialog(window, "Несохранённые правки");
                    Click(ButtonNamed(keepDraft, "Отмена"));
                    await Until(() => window.IsVisible && ButtonNamed(window, "Код").IsEnabled);
                }
                catch (Exception exception)
                {
                    Trace(exception.ToString());
                    return ExceptionDispatchInfo.Capture(exception);
                }
                finally
                {
                    Trace("closing");
                    foreach (Window open in window.OwnedWindows.Where(child => child.Title != "Несохранённые правки").ToArray())
                    {
                        open.Close(false);
                    }
                    window.Close();
                    await Until(() => !window.IsVisible || window.OwnedWindows.Any(dialog => dialog.IsVisible && dialog.Title == "Несохранённые правки"));
                    if (window.OwnedWindows.FirstOrDefault(dialog => dialog.IsVisible && dialog.Title == "Несохранённые правки") is { } discard)
                    {
                        Click(ButtonNamed(discard, "Сбросить черновик"));
                    }
                    await Until(() => !window.IsVisible);
                    Trace("closed");
                }
                return null;
            }, CancellationToken.None);
            failure?.Throw();
        }
        finally
        {
            RemoveConfiguration(configuration);
        }
        void Trace(string message)
        {
            if (trace is not null)
            {
                File.AppendAllText(trace, message + Environment.NewLine);
            }
        }
    }

    [Fact]
    public async Task FieldPickerClearsSearchAndKeepsRecentFieldsAcrossWindows()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(game is not null && Directory.Exists(game), "Set MEMORIA_FF8_GAME_DIR to installed FFVIII resources.");
        DirectoryInfo configuration = Directory.CreateTempSubdirectory("memoria-field-editor-desktop-tests-");
        try
        {
            using HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
            ExceptionDispatchInfo? failure = await session.Dispatch<ExceptionDispatchInfo?>(async () =>
            {
                EditorProfiles profiles = new(configuration.FullName);
                EditorOptions options = new(game, null, "en", null, null, null, null, "ru");
                EditorWindow window = new(options, profiles);
                window.Show();
                try
                {
                    Menu menu = Assert.Single(window.GetLogicalDescendants().OfType<Menu>());
                    MenuItem open = MenuNamed(MenuNamed(Assert.IsType<MenuItem>(Assert.Single(menu.Items)), "Файл"), "Открыть поле…");
                    await Until(() => open.IsEnabled);
                    await SelectAsync("142");
                    await SelectAsync("226");
                    await SelectAsync("142");
                    (Flyout chooser, TextBox filter, ListBox fields) = await OpenAsync(window);
                    AssertRecent(fields);
                    filter.Text = "bgroad_3";
                    await Until(() => fields.ItemCount == 1);
                    Assert.StartsWith("226 ·", fields.Items[0]?.ToString());
                    filter.Text = "";
                    await Until(() => fields.ItemCount > 2);
                    AssertRecent(fields);
                    string namedField = Assert.Single(fields.Items.Select(item => item?.ToString() ?? ""), item => item.StartsWith("159 ·", StringComparison.Ordinal));
                    string[] identityAndName = namedField.Split(" · ", 3, StringSplitOptions.None);
                    Assert.Equal(3, identityAndName.Length);
                    string displayName = identityAndName[2].Split(" / ", StringSplitOptions.None)[0];
                    int unfilteredCount = fields.ItemCount;
                    filter.Text = displayName.ToUpperInvariant();
                    await Until(() => fields.ItemCount < unfilteredCount);
                    Assert.Contains(fields.Items, item => item?.ToString() == namedField);
                    filter.Text = "bgroad_3";
                    chooser.Hide();
                    (chooser, filter, fields) = await OpenAsync(window);
                    Assert.Empty(filter.Text ?? "");
                    AssertRecent(fields);
                    chooser.Hide();
                    Assert.Empty(profiles.RecentFields.Load(Path.Combine(game!, "other-installation")));

                    window.Close();
                    await Until(() => !window.IsVisible);
                    window = new(options, new EditorProfiles(configuration.FullName));
                    window.Show();
                    menu = Assert.Single(window.GetLogicalDescendants().OfType<Menu>());
                    open = MenuNamed(MenuNamed(Assert.IsType<MenuItem>(Assert.Single(menu.Items)), "Файл"), "Открыть поле…");
                    await Until(() => open.IsEnabled);
                    (chooser, filter, fields) = await OpenAsync(window);
                    Assert.Empty(filter.Text ?? "");
                    AssertRecent(fields);
                    chooser.Hide();
                }
                catch (Exception exception)
                {
                    return ExceptionDispatchInfo.Capture(exception);
                }
                finally
                {
                    if (window.IsVisible)
                    {
                        window.Close();
                        await Until(() => !window.IsVisible);
                    }
                }
                return null;

                async Task SelectAsync(string identifier)
                {
                    (_, TextBox filter, ListBox fields) = await OpenAsync(window);
                    filter.Text = identifier;
                    await Until(() => fields.SelectedItem?.ToString()?.StartsWith(identifier + " ·", StringComparison.Ordinal) == true);
                    fields.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                    await Until(() => ButtonNamed(window, "Код").IsEnabled);
                }
            }, CancellationToken.None);
            failure?.Throw();
        }
        finally
        {
            RemoveConfiguration(configuration);
        }

        static async Task<(Flyout Chooser, TextBox Filter, ListBox Fields)> OpenAsync(EditorWindow window)
        {
            Flyout chooser = (Flyout)typeof(EditorWindow).GetField("fieldChooser", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            StackPanel content = Assert.IsType<StackPanel>(chooser.Content);
            ListBox fields = Assert.Single(content.Children.OfType<ListBox>());
            Press(window, Key.O, RawInputModifiers.Control);
            await Until(() => chooser.IsOpen && fields.IsEffectivelyVisible && fields.ItemCount > 0);
            return (chooser, Assert.Single(content.Children.OfType<TextBox>()), fields);
        }

        static void AssertRecent(ListBox fields)
        {
            Assert.StartsWith("142 ·", fields.Items[0]?.ToString());
            Assert.StartsWith("226 ·", fields.Items[1]?.ToString());
            Assert.Single(fields.Items, item => item?.ToString()?.StartsWith("142 ·", StringComparison.Ordinal) == true);
            Assert.Single(fields.Items, item => item?.ToString()?.StartsWith("226 ·", StringComparison.Ordinal) == true);
        }
    }

    [Fact]
    public async Task InstalledComplexFieldShowsOneWindowAcrossAllThreeWorkspaces()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? engine = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_EDITOR_ENGINE");
        string? screenshots = Environment.GetEnvironmentVariable("MEMORIA_FF8_WORKSPACE_CAPTURES");
        Assert.SkipUnless(game is not null && Directory.Exists(game) && engine is not null && File.Exists(engine), "Set MEMORIA_FF8_GAME_DIR and MEMORIA_FF8_FIELD_EDITOR_ENGINE for the installed viewport check.");
        DirectoryInfo configuration = Directory.CreateTempSubdirectory("memoria-field-editor-desktop-tests-");
        try
        {
            EditorProfiles profiles = new(configuration.FullName);
            profiles.Save([new(Guid.NewGuid(), "Коридор второго этажа", 142, State: new(620, [0], new Dictionary<int, int> { [435] = 0, [1024] = 2, [1028] = 0 }))]);
            using HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
            ExceptionDispatchInfo? failure = await session.Dispatch<ExceptionDispatchInfo?>(async () =>
            {
                EditorWindow window = new(new(game, engine, "en", null, GraphicsBackend.Direct3D11, null, null, "ru"), profiles) { Width = 1280, Height = 720 };
                window.Show();
                try
                {
                    await SelectProfileAsync(window, "Коридор второго этажа");
                    EditorViewport viewport = Assert.Single(window.GetLogicalDescendants().OfType<EditorViewport>());
                    await WaitForViewportAsync(window, viewport);
                    Flyout objects = Assert.IsType<Flyout>(ButtonNamed(window, "Объекты").Flyout);
                    objects.ShowAt(ButtonNamed(window, "Объекты"));
                    StackPanel selector = Assert.IsType<StackPanel>(objects.Content);
                    TextBox query = Assert.Single(selector.GetLogicalDescendants().OfType<TextBox>());
                    query.Text = "walkman";
                    ListBox list = ActorList(selector);
                    await Until(() => list.ItemCount == 1 && list.SelectedItem is not null);
                    list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                    await Until(() => ButtonNamed(window, "Код").IsEnabled && viewport.CanRotateTarget && viewport.Facing == 76);
                    viewport.Focus();
                    Press(window, Key.E);
                    Assert.Equal(EditorViewportTool.Rotate, viewport.Tool);
                    Point center = viewport.TargetPosition!.Value;
                    Point start = viewport.TranslatePoint(center + new Vector(33, 0), window)!.Value;
                    Point finish = viewport.TranslatePoint(center + new Vector(0, -33), window)!.Value;
                    int expected = viewport.HeadingAt(center + new Vector(0, -33))!.Value;
                    Assert.NotEqual(76, expected);
                    window.MouseDown(start, MouseButton.Left);
                    window.MouseMove(finish, RawInputModifiers.LeftMouseButton);
                    window.MouseUp(finish, MouseButton.Left);
                    await Until(() => ButtonNamed(window, "Код").IsEnabled && viewport.Facing == expected);
                    Press(window, Key.Z, RawInputModifiers.Control);
                    await Until(() => ButtonNamed(window, "Код").IsEnabled && viewport.Facing == 76);
                    Press(window, Key.Y, RawInputModifiers.Control);
                    await Until(() => ButtonNamed(window, "Код").IsEnabled && viewport.Facing == expected);
                    Press(window, Key.Z, RawInputModifiers.Control);
                    await Until(() => ButtonNamed(window, "Код").IsEnabled && viewport.Facing == 76);
                    Press(window, Key.W);
                    Assert.Equal(EditorViewportTool.Move, viewport.Tool);
                    await Until(() => ButtonNamed(window, "Код").IsEnabled);
                    await CaptureAsync(window, screenshots, "workspaces-142-field.png");

                    Click(ButtonNamed(window, "Код"));
                    await Until(() => window.GetLogicalDescendants().OfType<TextBox>().Any(box => box.IsEffectivelyVisible && box.Text?.Contains("Field_bg2f_22", StringComparison.Ordinal) == true));
                    await CaptureAsync(window, screenshots, "workspaces-142-code.png");

                    Click(ButtonNamed(window, "Катсцена"));
                    await Until(() => !viewport.IsEffectivelyVisible && ButtonNamed(window, "Код").IsEnabled);
                    await CaptureAsync(window, screenshots, "workspaces-142-scenes-before-search.png");
                    Button scenes = Assert.Single(window.GetLogicalDescendants().OfType<Button>(), button => button.IsEffectivelyVisible && button.Flyout is Flyout flyout && flyout.Content is StackPanel content && content.Children.OfType<TextBox>().Any(item => item.Watermark == "Найти сцену, актёра или реплику"));
                    Flyout scenePicker = (Flyout)scenes.Flyout!;
                    scenePicker.ShowAt(scenes);
                    StackPanel sceneMenu = Assert.IsType<StackPanel>(scenePicker.Content);
                    Assert.Single(sceneMenu.Children.OfType<TextBox>()).Text = "3110";
                    ListBox choices = Assert.Single(sceneMenu.Children.OfType<ListBox>());
                    await Until(() => choices.ItemCount > 0);
                    choices.SelectedIndex = 0;
                    scenePicker.Hide();
                    await CaptureAsync(window, screenshots, "workspaces-142-cutscene.png");
                }
                catch (Exception exception)
                {
                    if (screenshots is not null)
                    {
                        File.WriteAllText(Path.Combine(screenshots, "workspaces-142-check.log"), exception + Environment.NewLine + string.Join(Environment.NewLine, window.GetLogicalDescendants().OfType<TextBlock>().Where(item => item.IsEffectivelyVisible).Select(item => item.Text).TakeLast(12)));
                    }
                    return ExceptionDispatchInfo.Capture(exception);
                }
                finally
                {
                    window.Close();
                    await Until(() => !window.IsVisible);
                }
                return null;
            }, CancellationToken.None);
            failure?.Throw();
        }
        finally
        {
            RemoveConfiguration(configuration);
        }
    }

    private static void RemoveConfiguration(DirectoryInfo configuration)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        Assert.Equal(root, configuration.Parent!.FullName, ignoreCase: OperatingSystem.IsWindows());
        Assert.StartsWith("memoria-field-editor-desktop-tests-", configuration.Name, StringComparison.Ordinal);
        configuration.Delete(recursive: true);
    }

    private static async Task CaptureAsync(Window window, string? directory, string filename)
    {
        if (directory is not null)
        {
            await Task.Delay(150);
            Directory.CreateDirectory(directory);
            using Bitmap capture = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("The editor did not render a frame.");
            capture.Save(Path.Combine(directory, filename));
        }
    }

    private static Button ButtonNamed(Window window, string label)
    {
        string? role = label switch
        {
            "Поле" => "FieldWorkspace",
            "Катсцена" => "CutsceneWorkspace",
            "Код" => "CodeWorkspace",
            _ => null
        };
        return Assert.Single(window.GetLogicalDescendants().OfType<Button>(), button => role is not null
            ? button.Name == role
            : Equals(button.Content, label) || button.Content is TextBlock text && text.Text == label);
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static MenuItem MenuNamed(MenuItem menu, string label) => Assert.Single(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, label));

    private static Button TestOptions(Window window) => Assert.Single(window.GetLogicalDescendants().OfType<Button>(), button => button.Name == "TestOptions");

    private static ListBox ActorList(StackPanel selector)
    {
        TabControl groups = Assert.Single(selector.Children.OfType<TabControl>());
        return Assert.IsType<ListBox>(Assert.IsType<TabItem>(groups.Items[0]).Content);
    }

    private static void Press(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
    }

    private static async Task SelectProfileAsync(EditorWindow window, string name)
    {
        Button options = TestOptions(window);
        MenuFlyout popup = Assert.IsType<MenuFlyout>(options.Flyout);
        await Until(() => options.IsEnabled && popup.Items.OfType<MenuItem>().Any(item => Equals(item.Header, name)));
        popup.ShowAt(options);
        MenuItem profile = Assert.Single(popup.Items.OfType<MenuItem>(), item => Equals(item.Header, name));
        profile.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        popup.Hide();
    }

    private static string? PointX(Window window) => ((StackPanel)ButtonNamed(window, "Применить точку").GetLogicalParent()!).GetLogicalDescendants().OfType<TextBox>().First().Text;

    private static async Task<Window> WaitForDialog(Window owner, string title)
    {
        await Until(() => owner.OwnedWindows.Any(dialog => dialog.Title == title));
        return Assert.Single(owner.OwnedWindows, dialog => dialog.Title == title);
    }

    private static Task WaitForViewportAsync(Window window, EditorViewport viewport, Func<bool>? ready = null)
    {
        ready ??= () => ButtonNamed(window, "Код").IsEnabled;
        return Until(() => viewport.FrameSequence > 0 && ready(), 1500, () =>
        {
            string messages = string.Join(" | ", window.GetLogicalDescendants().OfType<TextBlock>().Where(text => text.Name is "EditorStatus" or "LoadingStage").Select(text => text.Text));
            return $"The game viewport did not open. Frame {viewport.FrameSequence}. {messages}";
        });
    }

    private static async Task Until(Func<bool> ready, int attempts = 300, Func<string>? failure = null)
    {
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            if (ready())
            {
                return;
            }
            await Task.Delay(40);
        }
        Assert.True(ready(), failure?.Invoke() ?? "The expected editor state was not reached.");
    }
}
