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
            configuration.Delete();
        }
    }

    [Fact]
    public async Task PackagedViewportAuthorsMovementAndQuestionThenTestsTheUnsavedDraft()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? engine = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_EDITOR_ENGINE");
        string? screenshot = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_EDITOR_CAPTURE");
        Assert.SkipUnless(game is not null && Directory.Exists(game) && engine is not null && File.Exists(engine), "Set MEMORIA_FF8_GAME_DIR and MEMORIA_FF8_FIELD_EDITOR_ENGINE for the installed viewport check.");
        DirectoryInfo configuration = Directory.CreateTempSubdirectory("memoria-field-editor-desktop-tests-");
        try
        {
            EditorProfiles profiles = new(configuration.FullName);
            profiles.Save([new(Guid.NewGuid(), "Контрольный вход", 226, State: new(17, [0], new Dictionary<int, int> { [434] = 0 }, Spawn: new(186, new(1234, 76, -242), 192)))]);
            using HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
            await session.Dispatch<bool>(async () =>
            {
                EditorWindow window = new(new(game, engine, "en", null, GraphicsBackend.Direct3D11, null, null, "ru"), profiles) { Width = 1280, Height = 720 };
                window.Show();
                try
                {
                    await Until(() => window.GetLogicalDescendants().OfType<ComboBox>().Any(combo => combo.ItemCount > 300));
                    ComboBox picker = Assert.Single(window.GetLogicalDescendants().OfType<ComboBox>(), combo => combo.Items.OfType<EditorTestProfile>().Any(profile => profile.Id != Guid.Empty));
                    picker.SelectedItem = picker.Items.OfType<EditorTestProfile>().Single(profile => profile.Id != Guid.Empty);
                    EditorViewport viewport = Assert.Single(window.GetLogicalDescendants().OfType<EditorViewport>());
                    await Until(() => viewport.FrameSequence > 0 && ButtonNamed(window, "Код").IsEnabled);
                    Assert.True(viewport.IsVisible);
                    string[] toolbar = ["Тестовые профили", "Сохранить поле", "Играть", "Сцена", "Код", "Обновить сцену", "На весь экран"];
                    Assert.All(toolbar, label =>
                    {
                        Button button = ButtonNamed(window, label);
                        Assert.True(button.TranslatePoint(default, window)!.Value.X + button.Bounds.Width <= window.ClientSize.Width, label);
                    });
                    ComboBox objects = Assert.Single(window.GetLogicalDescendants().OfType<ComboBox>(), combo => combo.Items.Any(item => item?.ToString() == "Существующие сцены"));
                    Assert.Contains(objects.Items, item => item?.ToString()?.StartsWith("s2 ·", StringComparison.Ordinal) == true);
                    object actor = Assert.Single(objects.Items, item => item?.ToString()?.StartsWith("s1 ·", StringComparison.Ordinal) == true)!;
                    Assert.Equal(actor, objects.SelectedItem);
                    objects.SelectedItem = Assert.Single(objects.Items, item => item?.ToString() == "Существующие сцены");
                    ListBox handlers = Assert.Single(window.GetLogicalDescendants().OfType<ListBox>());
                    await Until(() => handlers.ItemCount == 4 && ButtonNamed(window, "Код").IsEnabled);
                    objects.SelectedItem = actor;
                    await Until(() => ButtonNamed(window, "Код").IsEnabled && viewport.CanDragTarget);
                    Button applyPoint = ButtonNamed(window, "Применить точку");
                    StackPanel point = Assert.IsType<StackPanel>(applyPoint.GetLogicalParent());
                    point.GetLogicalDescendants().OfType<TextBox>().First().Text = "-200";
                    Click(applyPoint);
                    await Until(() => ButtonNamed(window, "Отменить").IsEnabled);
                    Point marker = viewport.TranslatePoint(viewport.TargetPosition!.Value, window)!.Value;
                    Point moved = marker + new Vector(13, 6);
                    window.MouseDown(marker, MouseButton.Left);
                    window.MouseMove(moved, RawInputModifiers.LeftMouseButton);
                    window.MouseUp(moved, MouseButton.Left);
                    await Until(() => ButtonNamed(window, "Отменить").IsEnabled && PointX(window) != "-200");
                    Click(ButtonNamed(window, "Отменить"));
                    await Until(() => ButtonNamed(window, "Повторить").IsEnabled && PointX(window) == "-200");

                    Click(ButtonNamed(window, "Добавить"));
                    Window add = await WaitForDialog(window, "Добавить правку мода");
                    ComboBox actions = Assert.Single(add.GetLogicalDescendants().OfType<ComboBox>());
                    actions.SelectedItem = "Задать вопрос после действия";
                    Click(ButtonNamed(add, "OK"));
                    Window question = await WaitForDialog(window, "Вопрос с двумя ответами");
                    TextBox[] form = question.GetLogicalDescendants().OfType<TextBox>().ToArray();
                    Assert.Equal(6, form.Length);
                    form[1].Text = "Can you help me?";
                    form[2].Text = "Help";
                    form[3].Text = "Stay with me.";
                    form[4].Text = "Go for help";
                    form[5].Text = "I will wait here.";
                    Click(ButtonNamed(question, "OK"));
                    await Until(() => ButtonNamed(window, "Код").IsEnabled && window.GetLogicalDescendants().OfType<TextBlock>().Any(label => label.Text == "Can you help me?"));
                    Click(ButtonNamed(window, "Перенести точку остановки · s1"));
                    await Until(() => viewport.CanDragTarget && ButtonNamed(window, "Код").IsEnabled);
                    if (!string.IsNullOrWhiteSpace(screenshot))
                    {
                        await Task.Delay(150);
                        using Bitmap capture = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("The editor did not render a frame.");
                        capture.Save(screenshot);
                    }
                    Click(ButtonNamed(window, "Задать вопрос · s1"));
                    await Until(() => ButtonNamed(window, "Код").IsEnabled && !viewport.CanDragTarget);
                    Click(ButtonNamed(window, "Код"));
                    await Until(() => window.GetLogicalDescendants().OfType<TextBox>().Any(box => box.IsVisible && box.Text?.Contains("field.Ask(Opcode.AASK", StringComparison.Ordinal) == true));
                    TextBox source = Assert.Single(window.GetLogicalDescendants().OfType<TextBox>(), box => box.IsVisible && box.Text?.Contains("Field_bgroad_3", StringComparison.Ordinal) == true);
                    Assert.Contains("MoveTo(x: Negate(200)", source.Text, StringComparison.Ordinal);
                    Assert.Contains("field.Ask(", source.Text![source.SelectionStart..source.SelectionEnd], StringComparison.Ordinal);
                    Assert.False(viewport.IsVisible);
                    Assert.Equal(actor, objects.SelectedItem);
                    Click(ButtonNamed(window, "Сцена"));
                    await Until(() => viewport.IsVisible && viewport.FrameSequence > 0);

                    HashSet<string> earlierStages = Directory.EnumerateDirectories(Path.GetTempPath(), "memoria-field-editor-draft-*").ToHashSet(StringComparer.OrdinalIgnoreCase);
                    Click(ButtonNamed(window, "Играть"));
                    Window inputs = await WaitForDialog(window, "Подтвердите входные данные");
                    ComboBox resolution = Assert.Single(inputs.GetLogicalDescendants().OfType<ComboBox>());
                    resolution.SelectedIndex = 1;
                    Click(ButtonNamed(inputs, "OK"));
                    await Until(() => ButtonNamed(window, "Остановить").IsEnabled && viewport.Playing && viewport.FrameSequence > 0);
                    IEnumerable<string> currentStages = Directory.EnumerateDirectories(Path.GetTempPath(), "memoria-field-editor-draft-*").Where(path => !earlierStages.Contains(path)).Select(root => Path.Combine(root, "Mods", "Memoria", "editor-draft", "field-scripts", "bgroad_3.json"));
                    string stagedPath = Assert.Single(currentStages, File.Exists);
                    FieldScriptPatch stage = System.Text.Json.JsonSerializer.Deserialize<FieldScriptPatch>(File.ReadAllBytes(stagedPath), FieldScriptMods.JsonOptions)!;
                    Assert.Contains(stage.Edits.SelectMany(edit => edit.Actions), action => action.Opcode == "AASK");
                    Assert.Contains(stage.Edits.SelectMany(edit => edit.Actions), action => action is { Opcode: "PSHN_L", Parameter: 200 });
                    Click(ButtonNamed(window, "Остановить"));
                    await Until(() => !viewport.Playing && !File.Exists(stagedPath) && viewport.FrameSequence > 0 && ButtonNamed(window, "Код").IsEnabled);
                    window.Close();
                    Window keepDraft = await WaitForDialog(window, "Несохранённые правки");
                    Click(ButtonNamed(keepDraft, "Отмена"));
                    await Until(() => window.IsVisible && ButtonNamed(window, "Код").IsEnabled);
                }
                finally
                {
                    window.Close();
                    await Until(() => !window.IsVisible || window.OwnedWindows.Any(dialog => dialog.Title == "Несохранённые правки"));
                    if (window.OwnedWindows.FirstOrDefault(dialog => dialog.Title == "Несохранённые правки") is { } discard)
                    {
                        Click(ButtonNamed(discard, "Сбросить черновик"));
                    }
                    await Until(() => !window.IsVisible);
                }
                return true;
            }, CancellationToken.None);
        }
        finally
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
            Assert.Equal(root, configuration.Parent!.FullName, ignoreCase: OperatingSystem.IsWindows());
            Assert.StartsWith("memoria-field-editor-desktop-tests-", configuration.Name, StringComparison.Ordinal);
            configuration.Delete(recursive: true);
        }
    }

    private static Button ButtonNamed(Window window, string label) => Assert.Single(window.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, label) || button.Content is TextBlock text && text.Text == label);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static string? PointX(Window window) => ((StackPanel)ButtonNamed(window, "Применить точку").GetLogicalParent()!).GetLogicalDescendants().OfType<TextBox>().First().Text;

    private static async Task<Window> WaitForDialog(Window owner, string title)
    {
        await Until(() => owner.OwnedWindows.Any(dialog => dialog.Title == title));
        return Assert.Single(owner.OwnedWindows, dialog => dialog.Title == title);
    }

    private static async Task Until(Func<bool> ready)
    {
        for (int attempt = 0; attempt < 300; attempt++)
        {
            if (ready())
            {
                return;
            }
            await Task.Delay(40);
        }
        Assert.True(ready(), "The expected editor state was not reached.");
    }
}
