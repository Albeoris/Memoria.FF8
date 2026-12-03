using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor.Tests;

[Collection(nameof(EditorHeadlessCollection))]
public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public async Task SavesACompleteRescuePackageFromTheActualAuthoringDialogs()
    {
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_EDITOR_UI_AUTHORED_MODS_DIR");
        string? classic = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? donor = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_GAME_DIR");
        Assert.SkipUnless(output is not null && Directory.Exists(classic) && Directory.Exists(donor), "Set the installed Classic and Remastered roots and a new UI package output root.");
        using CancellationTokenSource deadline = new(TimeSpan.FromMinutes(3));
        DirectoryInfo configuration = Directory.CreateTempSubdirectory("memoria-authoring-ui-");
        try
        {
            using HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
            ExceptionDispatchInfo? failure = await session.Dispatch<ExceptionDispatchInfo?>(async () =>
            {
                EditorWindow window = new(new(classic, null, "en", null, null, null, output, "en"), new EditorProfiles(configuration.FullName));
                window.Show();
                try
                {
                    await Until(() => Member<object>(window, "assets") is not null && !Member<bool>(window, "operationRunning"), deadline.Token, "installed field catalog");
                    Trace("loaded installed catalog");
                    EditorMod mod = await NewModFromMenu(window, "authored-rescue", "Training Center Rescue workshop", deadline.Token);
                    Trace("created package from menu");
                    bool openedComposerFromScene = false;
                    foreach (int id in new[] { 226, 219 })
                    {
                        await SelectFieldFromMenu(window, id, deadline.Token);
                        Trace($"opened field {id}");
                        foreach (int language in new[] { 0, 2, 3, 4, 5, 6 })
                        {
                            if (language != 0)
                            {
                                await Dialog(window, "ChooseAlternateResourcesAsync", [], form =>
                                {
                                    ControlIn<ComboBox>(form, "ResourceVariantLanguage").SelectedIndex = language;
                                    ControlIn<TextBox>(form, "ResourceVariantDirectory").Text = donor;
                                    ControlIn<CheckBox>(form, "ResourceVariantCarry").IsChecked = false;
                                    return Task.CompletedTask;
                                }, deadline.Token);
                            }
                            EditorDocument current = Member<EditorDocument>(window, "document")!;
                            Trace($"authoring field {current.Field.Id}/{current.Field.Language}");
                            EditorDocument example = new(current.Field, null);
                            if (id == 226)
                            {
                                BuildCorridor(example, save: false);
                            }
                            else
                            {
                                BuildClearing(example, save: false);
                            }
                            foreach (FieldScriptVariableDeclaration variable in example.Patch.Variables.Where(item => !current.Patch.Variables.Contains(item)))
                            {
                                await Dialog(window, "EditVariableAsync", [null], form =>
                                {
                                    ControlIn<TextBox>(form, "VariableName").Text = variable.Name;
                                    ControlIn<ComboBox>(form, "VariableScope").SelectedIndex = variable.Scope == FieldScriptVariableScope.Global ? 1 : 0;
                                    ControlIn<TextBox>(form, "VariableInitial").Text = Number(variable.Initial);
                                    return Task.CompletedTask;
                                }, deadline.Token);
                            }
                            foreach (var (key, translations) in example.Patch.Dialogue.Where(item => !current.Patch.Dialogue.ContainsKey(item.Key)))
                            {
                                await EnterText(window, current, key, translations, deadline.Token);
                            }
                            foreach (FieldScriptEdit edit in example.ActiveEdits)
                            {
                                Task FillComposer(Window form)
                                {
                                    ControlIn<TextBox>(form, "SceneTitle").Text = edit.Title;
                                    ControlIn<TextBox>(form, "SceneAnchor").Text = Number(edit.Operation);
                                    ControlIn<TextBox>(form, "SceneSpan").Text = Number(edit.Expect.Count);
                                    ControlIn<TextBox>(form, "SceneActions").Text = edit.AuthoringSource;
                                    return Task.CompletedTask;
                                }
                                if (!openedComposerFromScene && current.Field.Id == 226 && edit.ScriptPointer == 60)
                                {
                                    await OpenComposerFromScene(window, current.Field.Handlers[edit.ScriptPointer], FillComposer, deadline.Token);
                                    openedComposerFromScene = true;
                                }
                                else
                                {
                                    await Dialog(window, "ComposeEpisodeAsync", [current, current.Field.Handlers[edit.ScriptPointer], null, null], FillComposer, deadline.Token);
                                }
                            }
                            foreach (FieldActorPatch presentation in example.Presentation.Actors.Where(item => current.Presentation.Actor(item.ObjectId) is null))
                            {
                                await EnterPresentation(window, current, presentation, deadline.Token);
                            }
                            Assert.True(current.IsDirty);
                            await SaveThroughShortcut(window, current, mod, deadline.Token);
                            Trace($"saved field {current.Field.Id}/{current.Field.Language}");
                            Assert.Equal(example.ActiveEdits.Count, new EditorDocument(current.Field, mod).ActiveEdits.Count);
                        }
                    }
                    Assert.True(openedComposerFromScene);
                    await DescribeRescueFromMenu(window, mod, deadline.Token);
                    await SelectFieldFromMenu(window, 226, deadline.Token);
                    await Dialog(window, "ChooseAlternateResourcesAsync", [], _ => Task.CompletedTask, deadline.Token);
                    EditorMod npcMod = await NewModFromMenu(window, "workshop-monitor", "Workshop monitor", deadline.Token);
                    EditorDocument npcDocument = Member<EditorDocument>(window, "document")!;
                    Assert.Equal(226, npcDocument.Field.Id);
                    await Dialog(window, "CreateNpcAsync", [new FieldEditorPick(null, 186, new(1234, 76, -242))], form =>
                    {
                        ControlIn<TextBox>(form, "NpcKey").Text = "hall_monitor";
                        ControlIn<TextBox>(form, "NpcDisplayName").Text = "Workshop Monitor";
                        return Task.CompletedTask;
                    }, deadline.Token);
                    await EnterText(window, npcDocument, "hello", new Dictionary<string, string> { ["en"] = "Keep to the path." }, deadline.Token);
                    await Dialog(window, "EditNpcHandlerAsync", [npcDocument, Assert.Single(npcDocument.Npcs), null, FieldScriptActorEvent.Talk], form =>
                    {
                        ControlIn<TextBox>(form, "NpcHandlerActions").Text = "say hello";
                        return Task.CompletedTask;
                    }, deadline.Token);
                    await SaveThroughShortcut(window, npcDocument, npcMod, deadline.Token);
                    Assert.Equal("hall_monitor", Assert.Single(new EditorDocument(npcDocument.Field, npcMod).Npcs).Name);
                    File.WriteAllText(Path.Combine(mod.Directory, "mod.ini"), "enabled = 1\n");
                    File.WriteAllText(Path.Combine(npcMod.Directory, "mod.ini"), "enabled = 0\n");
                    return null;
                }
                catch (Exception exception)
                {
                    Trace(exception.ToString());
                    return ExceptionDispatchInfo.Capture(exception);
                }
                finally
                {
                    foreach (Window dialog in window.OwnedWindows.ToArray())
                    {
                        dialog.Close();
                    }
                    window.Close();
                    for (int attempt = 0; attempt < 100 && window.IsVisible; attempt++)
                    {
                        Window? unsaved = window.OwnedWindows.SingleOrDefault(dialog => dialog.Title == "Unsaved work");
                        unsaved?.GetLogicalDescendants().OfType<Button>().Single(button => button.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        await Task.Delay(20);
                    }
                    if (window.IsVisible)
                    {
                        Field("closeAllowed").SetValue(window, true);
                        window.Close();
                    }
                }
            }, deadline.Token);
            failure?.Throw();
        }
        finally
        {
            configuration.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WritesAllLauncherDescriptionsForTheExistingUiPackageThroughProperties()
    {
        string? mods = Environment.GetEnvironmentVariable("MEMORIA_FF8_EDITOR_EXISTING_UI_MODS_DIR");
        Assert.SkipUnless(mods is not null && File.Exists(Path.Combine(mods, "Memoria", "authored-rescue", "mod.json")), "Set MEMORIA_FF8_EDITOR_EXISTING_UI_MODS_DIR to the already authored UI package root.");
        EditorMod mod = EditorMod.Open(Path.Combine(mods!, "Memoria", "authored-rescue"));
        var scripts = new[] { mod.DocumentPath("bgroad_3"), mod.DocumentPath("bgmon_6"), Path.Combine(mod.Directory, "fields", "bgmon_6.json") }.ToDictionary(path => path, File.ReadAllBytes);
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(30));
        DirectoryInfo configuration = Directory.CreateTempSubdirectory("memoria-ui-descriptions-");
        try
        {
            using HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
            ExceptionDispatchInfo? failure = await session.Dispatch<ExceptionDispatchInfo?>(async () =>
            {
                EditorWindow window = new(new(null, null, "en", null, null, null, mods, "en"), new EditorProfiles(configuration.FullName));
                window.Show();
                try
                {
                    await Until(() => !Member<bool>(window, "operationRunning"), deadline.Token, "editor loaded");
                    Field("mod").SetValue(window, mod);
                    typeof(EditorWindow).GetMethod("RefreshToolbar", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, []);
                    await DescribeRescueFromMenu(window, mod, deadline.Token);
                    return null;
                }
                catch (Exception exception)
                {
                    Trace(exception.ToString());
                    return ExceptionDispatchInfo.Capture(exception);
                }
                finally
                {
                    window.Close();
                    await Until(() => !window.IsVisible, deadline.Token, "close editor");
                }
            }, deadline.Token);
            failure?.Throw();
            Assert.All(scripts, item => Assert.Equal(item.Value, File.ReadAllBytes(item.Key)));
        }
        finally
        {
            configuration.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ReopensAuthoredRescueAsAnEditableChoiceScene()
    {
        string? mods = Environment.GetEnvironmentVariable("MEMORIA_FF8_EDITOR_EXISTING_UI_MODS_DIR");
        string? classic = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(classic) && mods is not null && File.Exists(Path.Combine(mods, "Memoria", "authored-rescue", "mod.json")), "Set the installed Classic root and already authored UI package root.");
        EditorMod mod = EditorMod.Open(Path.Combine(mods!, "Memoria", "authored-rescue"));
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(30));
        DirectoryInfo configuration = Directory.CreateTempSubdirectory("memoria-ui-scene-reopen-");
        try
        {
            using HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
            ExceptionDispatchInfo? failure = await session.Dispatch<ExceptionDispatchInfo?>(async () =>
            {
                EditorWindow window = new(new(classic, null, "en", null, null, null, mods, "en"), new EditorProfiles(configuration.FullName));
                window.Show();
                try
                {
                    await Until(() => Member<object>(window, "assets") is not null && !Member<bool>(window, "operationRunning"), deadline.Token, "installed field catalog");
                    Trace("reopen: loaded catalog");
                    Field("mod").SetValue(window, mod);
                    await SelectFieldFromMenu(window, 226, deadline.Token);
                    Trace("reopen: selected corridor");
                    Button workspace = Assert.Single(window.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, "Cutscene"));
                    workspace.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Until(() => !Member<bool>(window, "operationRunning"), deadline.Token, "open Cutscene");
                    Trace("reopen: switched to Cutscene");
                    EditorDocument current = Member<EditorDocument>(window, "document")!;
                    Assert.Contains(current.ActiveEdits, edit => edit.Title == "Ask for help and escort the player");
                    Button picker = Member<Button>(window, "scenePicker")!;
                    Flyout chooser = Assert.IsType<Flyout>(picker.Flyout);
                    chooser.ShowAt(picker);
                    Member<TextBox>(window, "sceneSearch")!.Text = "Ask for help and escort the player";
                    ListBox entries = Member<ListBox>(window, "sceneEntries")!;
                    await Until(() => entries.Items.Count == 1, deadline.Token, "find the saved rescue episode");
                    entries.SelectedIndex = 0;
                    chooser.Hide();
                    StackPanel body = Member<StackPanel>(window, "sceneBody")!;
                    await Until(() => body.GetLogicalDescendants().OfType<ComboBox>().Any(), deadline.Token, "show the rescue answer picker");
                    ComboBox branch = Assert.Single(body.GetLogicalDescendants().OfType<ComboBox>());
                    Assert.Equal(3, branch.Items.Count);
                    Assert.Contains(body.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text?.Contains("Go to field 219", StringComparison.Ordinal) == true);
                    Trace("reopen: confirmed all branches");
                    branch.SelectedIndex = 2;
                    Assert.Contains(body.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text?.Contains("I will tell an instructor.", StringComparison.Ordinal) == true);
                    Assert.DoesNotContain(body.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text?.Contains("Go to field 219", StringComparison.Ordinal) == true);
                    StackPanel inspector = Member<StackPanel>(window, "sceneInspector")!;
                    Assert.Contains(inspector.Children.OfType<Button>(), button => Equals(button.Content, "Edit scene…"));
                    Assert.Contains(inspector.Children.OfType<Button>(), button => Equals(button.Content, "Edit text"));
                    return null;
                }
                catch (Exception exception)
                {
                    Trace(exception.ToString());
                    return ExceptionDispatchInfo.Capture(exception);
                }
                finally
                {
                    foreach (Window dialog in window.OwnedWindows.ToArray())
                    {
                        dialog.Close();
                    }
                    Field("closeAllowed").SetValue(window, true);
                    window.Close();
                }
            }, deadline.Token);
            failure?.Throw();
        }
        finally
        {
            configuration.Delete(recursive: true);
        }
    }

    private static async Task DescribeRescueFromMenu(EditorWindow window, EditorMod package, CancellationToken token)
    {
        Dictionary<string, string> descriptions = new(StringComparer.Ordinal)
        {
            ["EN"] = "Help a cadet rescue his friend from a T-Rexaur in Balamb Garden's Training Center. The quest adds a choice, an escort and a card reward.",
            ["DE"] = "Hilf einem Kadetten, seinen Kameraden im Trainingsbereich des Balamb-Gardens vor einem Archeodinos zu retten. Mit einer Entscheidung, einer Eskorte und einer Kartenbelohnung.",
            ["FR"] = "Aidez un élève à sauver son camarade d'un T-Rex dans le centre d'entraînement de la BGU. La quête propose un choix, une escorte et une carte en récompense.",
            ["ES"] = "Ayuda a un cadete a rescatar a su compañero de un T-Rex en la zona de entrenamiento del Jardín de Balamb. Podrás decidir, acompañarlo y conseguir una carta.",
            ["IT"] = "Aiuta un cadetto a salvare il suo compagno da un T-Rex nel centro di addestramento del Garden di Balamb. La missione include una scelta, una scorta e una carta come ricompensa.",
            ["JA"] = "バラムガーデンの訓練施設で、アルケオダイノスに追い詰められた生徒を救出しよう。選択肢と護衛、カードの報酬があるクエストです。",
            ["RU"] = "Помогите курсанту спасти товарища от тиранозавра в тренировочном центре Сада Баламб. В задании есть выбор, сопровождение и карта в награду."
        };
        await Dialog(window, "Mod properties", () =>
        {
            MenuClick(window, "Mod properties…");
            return Until(() => !Member<bool>(window, "operationRunning"), token, "save mod properties");
        }, form =>
        {
            TabControl tabs = Assert.Single(form.GetLogicalDescendants().OfType<TabControl>());
            foreach (TabItem item in tabs.Items.OfType<TabItem>())
            {
                tabs.SelectedItem = item;
                TextBox input = Assert.Single(Assert.IsAssignableFrom<Panel>(item.Content).Children.OfType<TextBox>());
                input.Text = descriptions[Assert.IsType<string>(item.Header)];
            }
            return Task.CompletedTask;
        }, token);
        var values = new EditorModDescriptions(package);
        Assert.All(descriptions, item => Assert.Equal(item.Value, values.Value(item.Key.ToLowerInvariant())));
    }

    private static async Task SaveThroughShortcut(EditorWindow window, EditorDocument document, EditorMod mod, CancellationToken token)
    {
        await Until(() => !Member<bool>(window, "operationRunning"), token, "enable Ctrl+S");
        KeyEventArgs save = new() { RoutedEvent = InputElement.KeyDownEvent, Key = Key.S, KeyModifiers = KeyModifiers.Control };
        window.RaiseEvent(save);
        Assert.True(save.Handled);
        try
        {
            await Until(() => !Member<bool>(window, "operationRunning") && !document.IsDirty && File.Exists(mod.DocumentPath(document.Field.Name)), token, $"Ctrl+S {document.Field.Name}/{document.Field.Language}");
        }
        catch (TimeoutException exception)
        {
            throw new InvalidOperationException(Member<TextBlock>(window, "status")?.Text ?? exception.Message, exception);
        }
    }

    private static async Task<EditorMod> NewModFromMenu(EditorWindow window, string id, string name, CancellationToken token)
    {
        await Dialog(window, "New mod", () =>
        {
            MenuClick(window, "New mod…");
            return Until(() => Member<EditorMod>(window, "mod")?.Id == id && !Member<bool>(window, "operationRunning"), token, "install new empty package");
        }, form =>
        {
            ControlIn<TextBox>(form, "NewModName").Text = name;
            ControlIn<TextBox>(form, "NewModId").Text = id;
            return Task.CompletedTask;
        }, token);
        return Member<EditorMod>(window, "mod")!;
    }

    private static async Task SelectFieldFromMenu(EditorWindow window, int id, CancellationToken token)
    {
        MenuClick(window, "Open field…");
        ListBox fields = Member<ListBox>(window, "fields")!;
        await Until(() => fields.IsEffectivelyVisible && !Member<bool>(window, "operationRunning"), token, "open field picker");
        fields.SelectedItem = ItemWithId(fields.Items, id);
        fields.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        await Until(() => Member<EditorDocument>(window, "document")?.Field.Id == id && !Member<bool>(window, "operationRunning"), token, $"open field {id}");
    }

    private static async Task OpenComposerFromScene(EditorWindow window, EditorHandler owner, Func<Window, Task> fill, CancellationToken token)
    {
        Button tab = Assert.Single(window.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, "Cutscene"));
        tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => !Member<bool>(window, "operationRunning") && Member<ListBox>(window, "sceneEntries")!.Items.Count > 0, token, "open Cutscene");
        ListBox scenes = Member<ListBox>(window, "sceneEntries")!;
        scenes.SelectedItem = scenes.Items.First(item => item?.GetType().GetProperty("Scene")?.GetValue(item) is EditorScene candidate && candidate.Entry == owner);
        Button compose = Assert.Single(window.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, "New scene…"));
        await Dialog(window, "New scene", () =>
        {
            compose.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return Until(() => !Member<bool>(window, "operationRunning"), token, "apply the scene command");
        }, fill, token);
    }

    private static void MenuClick(EditorWindow window, string title)
    {
        MenuItem root = Member<MenuItem>(window, "mainMenu")!;
        MenuItem command = Assert.Single(Commands(root), item => Equals(item.Header, title));
        command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        static IEnumerable<MenuItem> Commands(MenuItem menu) => menu.Items.OfType<MenuItem>().SelectMany(item => new[] { item }.Concat(Commands(item)));
    }

    private static Task EnterText(EditorWindow window, EditorDocument current, string key, IReadOnlyDictionary<string, string> translations, CancellationToken token)
    {
        return Dialog(window, "ShowDialogueBankAsync", [current, null, window], form =>
        {
            ControlIn<TextBox>(form, "DialogueKey").Text = key;
            foreach (var (language, value) in translations)
            {
                ControlIn<TextBox>(form, "Dialogue_" + language).Text = value.Replace("{End}", "", StringComparison.Ordinal);
            }
            return Task.CompletedTask;
        }, token);
    }

    private static Task EnterPresentation(EditorWindow window, EditorDocument current, FieldActorPatch appearance, CancellationToken token)
    {
        return Dialog(window, "EditPresentationAsync", [current, appearance.ObjectId], async form =>
        {
            ComboBox donor = ControlIn<ComboBox>(form, "PresentationField");
            donor.SelectedItem = ItemWithId(donor.Items, appearance.Model.FieldId);
            ComboBox model = ControlIn<ComboBox>(form, "PresentationModel");
            await Until(() => model.Items.Count > appearance.Model.ModelId, token, "load installed donor models");
            model.SelectedItem = ItemWithId(model.Items, appearance.Model.ModelId);
            object? chosen = model.SelectedItem;
            if (appearance.BattleEnemyId is int enemyId)
            {
                ControlIn<ComboBox>(form, "PresentationSource").SelectedIndex = 1;
                ComboBox enemy = ControlIn<ComboBox>(form, "PresentationEnemy");
                await Until(() => enemy.Items.Count > 0, token, "load native battle actors");
                enemy.SelectedItem = ItemWithId(enemy.Items, enemyId);
                chosen = enemy.SelectedItem;
            }
            ComboBox clips = ControlIn<ComboBox>(form, "PresentationClip");
            await Until(() => clips.Items.Count > 0 && ReferenceEquals(chosen, clips.Tag), token, "load native actor animations");
            clips.SelectedItem = ItemWithId(clips.Items, appearance.AnimationId);
            ControlIn<ComboBox>(form, "PresentationCondition").SelectedItem = appearance.WhenVariable!.Name;
            ControlIn<TextBox>(form, "PresentationConditionValue").Text = Number(appearance.WhenVariable.EqualsValue);
        }, token);
    }

    private static async Task Dialog(EditorWindow window, string command, object?[] arguments, Func<Window, Task> fill, CancellationToken token)
    {
        await Dialog(window, command, () => Invoke(window, command, arguments), fill, token);
    }

    private static async Task Dialog(EditorWindow window, string command, Func<Task> open, Func<Window, Task> fill, CancellationToken token)
    {
        Task completion = open();
        await Until(() => window.OwnedWindows.Count > 0 || completion.IsCompleted, token, command);
        if (window.OwnedWindows.Count == 0)
        {
            await completion;
            throw new InvalidOperationException($"The command {command} did not open its authoring form.");
        }
        Window dialog = Assert.Single(window.OwnedWindows);
        try
        {
            await fill(dialog);
            Button confirm = Assert.Single(dialog.GetLogicalDescendants().OfType<Button>(), candidate => candidate.IsDefault);
            confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            try
            {
                await Until(() => completion.IsCompleted || window.OwnedWindows.Any(item => item != dialog), token, command);
            }
            catch (TimeoutException exception)
            {
                throw new InvalidOperationException(string.Join(" / ", dialog.GetLogicalDescendants().OfType<TextBlock>().Select(item => item.Text)), exception);
            }
            if (!completion.IsCompleted)
            {
                throw new InvalidOperationException(string.Join(" / ", window.OwnedWindows.SelectMany(item => item.GetLogicalDescendants().OfType<TextBlock>()).Select(item => item.Text)));
            }
            await completion;
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.Close(false);
            }
        }
    }

    private static object ItemWithId(IEnumerable<object?> items, int id) => Assert.Single(items, item => item?.GetType().GetProperty("Id")?.GetValue(item) is int value && value == id)!;

    private static Task Invoke(EditorWindow window, string name, object?[] arguments)
    {
        MethodInfo method = typeof(EditorWindow).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!;
        return Assert.IsAssignableFrom<Task>(method.Invoke(window, arguments));
    }

    private static T ControlIn<T>(Window form, string name) where T : Control => Assert.Single(form.GetLogicalDescendants().OfType<T>(), item => item.Name == name);

    private static FieldInfo Field(string name) => typeof(EditorWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static T? Member<T>(EditorWindow window, string name) => (T?)Field(name).GetValue(window);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static void Trace(string message)
    {
        if (Environment.GetEnvironmentVariable("MEMORIA_FF8_UI_AUTHORING_TRACE") is { Length: > 0 } path)
        {
            File.AppendAllText(path, message + Environment.NewLine);
        }
    }

    private static async Task Until(Func<bool> ready, CancellationToken token, string operation)
    {
        for (int attempt = 0; attempt < 200; attempt++)
        {
            token.ThrowIfCancellationRequested();
            if (ready())
            {
                return;
            }
            await Task.Delay(25, token);
        }
        throw new TimeoutException($"Authoring control did not finish: {operation}.");
    }
}
