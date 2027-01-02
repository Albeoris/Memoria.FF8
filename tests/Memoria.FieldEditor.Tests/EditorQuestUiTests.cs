using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public async Task QuestDialogsChooseNamedStatesSearchEnemyAndGateCardByVictoryAndReceipt()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            EditorHandler owner = document.Field.Handlers.Single(handler => handler.Pointer.Index == 60);
            await Dialog(window, "ComposeEpisodeAsync", [document, owner, null, null], async composer =>
            {
                ControlIn<TextBox>(composer, "SceneTitle").Text = "Quest";
                Window set = await OpenQuestForm(composer, "Set variable…", token);
                Window declaration = await OpenQuestForm(set, "New variable…", token);
                ControlIn<TextBox>(declaration, "VariableName").Text = "questStage";
                ControlIn<ComboBox>(declaration, "VariableScope").SelectedIndex = 1;
                ClickQuestButton(declaration, "Add state");
                ControlIn<TextBox>(declaration, "StateName").Text = "Quest complete";
                ControlIn<TextBox>(declaration, "StateValue").Text = "4";
                await Accept(declaration, token);
                ComboBox states = ControlIn<ComboBox>(set, "NamedState");
                await Until(() => states.Items.Count == 2, token, "new variable in scene");
                Assert.Contains("Quest complete", states.Items[1]!.ToString()!, StringComparison.Ordinal);
                states.SelectedIndex = 1;
                await Accept(set, token);
                Window condition = await OpenQuestForm(composer, "Condition…", token);
                ControlIn<ComboBox>(condition, "NamedState").SelectedIndex = 1;
                Window battle = await OpenQuestForm(condition, "Battle…", token);
                TextBox search = ControlIn<TextBox>(battle, "FormationSearch");
                ListBox list = ControlIn<ListBox>(battle, "Formation");
                search.Text = "T-Rexaur";
                await Until(() => list.Items.Count > 0 && list.Items.Cast<object>().All(item => item.ToString()!.Contains("T-Rexaur", StringComparison.OrdinalIgnoreCase)), token, "find T-Rexaur");
                list.SelectedItem = ItemWithId(list.Items, 61);
                Window reward = await OpenQuestForm(battle, "Give card…", token);
                ControlIn<ComboBox>(reward, "RewardCard").SelectedIndex = 35;
                ControlIn<CheckBox>(reward, "RewardOnce").IsChecked = true;
                ControlIn<TextBox>(reward, "RewardUnavailable").Text = "wait 15";
                await Accept(reward, token);
                ControlIn<TextBox>(battle, "BattleDefeat").Text = "wait 10";
                ControlIn<TextBox>(battle, "BattleEscape").Text = "wait 20";
                await Accept(battle, token);
                await Accept(condition, token);
                string source = ControlIn<TextBox>(composer, "SceneActions").Text!;
                Assert.Contains("set global questStage 4", source, StringComparison.Ordinal);
                Assert.Contains("if-variable global questStage eq 4", source, StringComparison.Ordinal);
                Assert.Contains("battle 61 0", source, StringComparison.Ordinal);
                Assert.Contains("give-card 35", source, StringComparison.Ordinal);
                Assert.Contains("set global card35Received 1", source, StringComparison.Ordinal);
                Assert.Contains("wait 15", source, StringComparison.Ordinal);
            }, token);
            document.Undo();
            Assert.Empty(document.Patch.Variables);
            Assert.Empty(document.ActiveEdits);
            document.Redo();
            document.Save();
            EditorDocument reopened = new(document.Field, document.Mod);
            var stage = reopened.Patch.Variables.Single(variable => variable.Name == "questStage");
            Assert.Equal("Quest complete", stage.States![4]);
            EditorQuest index = Assert.Single(new EditorQuestIndex().Read(document.Mod, [], token));
            Assert.Equal([true, false], index.References(stage).Select(item => item.Write));
            Assert.Equal(document.Compile().Program, reopened.Compile().Program);
        });
    }

    [Fact]
    public async Task TransferDialogSearchesDestinationPlacesPointAndTurnsTheArrivalArrow()
    {
        await PickTransfer("ComposeTransferAsync", "");
    }

    [Fact]
    public async Task SceneDestinationPickerReplacesExpandedTransferAtInsertionPoint()
    {
        string expanded = EditorSceneActions.Format(EditorSceneActions.Parse("transfer 226 92 -22 14 0 32"));
        await PickTransfer("ComposeTransferAsync", "wait 7\n" + expanded);
    }

    [Fact]
    public async Task AdditionalAnswerDestinationPickerReplacesExistingTransfer()
    {
        await PickTransfer("ChooseAnswerDestinationAsync", "wait 7\ntransfer 226 92 -22 14 0 32\n");
    }

    private static async Task PickTransfer(string command, string source)
    {
        await QuestDialogSession(true, async (window, document, token) =>
        {
            TextBox body = new() { Text = source, CaretIndex = 0 };
            Task completion = Invoke(window, command, [document, body]);
            await Until(() => window.OwnedWindows.Count == 1, token, "destination picker");
            Window chooser = Assert.Single(window.OwnedWindows);
            ControlIn<TextBox>(chooser, "TransferSearch").Text = "bgmon_6";
            ListBox fields = ControlIn<ListBox>(chooser, "TransferFields");
            await Until(() => fields.Items.Count == 1, token, "search destination");
            Assert.Contains("bgmon_6", fields.SelectedItem!.ToString()!, StringComparison.Ordinal);
            await Accept(chooser, token);
            await Until(() => window.OwnedWindows.Count == 1, token, "preview window");
            Window preview = Assert.Single(window.OwnedWindows);
            EditorViewport viewport = ControlIn<EditorViewport>(preview, "TransferPreview");
            while (viewport.Walkmesh.Count == 0)
            {
                if (token.IsCancellationRequested)
                {
                    throw new TimeoutException(string.Join(" / ", preview.GetLogicalDescendants().OfType<TextBlock>().Select(block => block.Text)));
                }
                await Task.Delay(50, token);
            }
            Point origin = viewport.TranslatePoint(default, preview)!.Value;
            for (int y = 110; y < 321 && viewport.TargetPosition is null; y += 25)
            {
                for (int x = 170; x < 475 && viewport.TargetPosition is null; x += 35)
                {
                    Point click = origin + new Vector(x, y);
                    preview.MouseDown(click, MouseButton.Left);
                    preview.MouseUp(click, MouseButton.Left);
                    await Task.Delay(75, token);
                }
            }
            await Until(() => viewport.TargetPosition is not null, token, "click walkmesh");
            Point center = viewport.TranslatePoint(viewport.TargetPosition!.Value, preview)!.Value;
            Point end = center + new Vector(0, 33);
            preview.MouseDown(center + new Vector(33, 0), MouseButton.Left);
            preview.MouseMove(end, RawInputModifiers.LeftMouseButton);
            preview.MouseUp(end, MouseButton.Left);
            TextBox angle = ControlIn<TextBox>(preview, "TransferDirection");
            Assert.NotEqual("0", angle.Text);
            await Accept(preview, token);
            await completion;
            Assert.StartsWith(source.Length > 0 ? "wait 7\ntransfer 219 " : "transfer 219 ", body.Text!.ReplaceLineEndings("\n"), StringComparison.Ordinal);
            Assert.EndsWith(" " + angle.Text, body.Text!.TrimEnd(), StringComparison.Ordinal);
            Assert.Single(EditorSceneActions.Parse(body.Text!), action => action.Opcode == "MAPJUMP3");
            Assert.Equal("MAPJUMP3", EditorSceneActions.Parse(body.Text!)[^1].Opcode);
        });
    }

    private static async Task QuestDialogSession(bool withViewport, Func<EditorWindow, EditorDocument, CancellationToken, Task> test)
    {
        string? install = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? engine = withViewport ? Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_EDITOR_ENGINE") : null;
        Assert.SkipUnless(install is not null && File.Exists(Path.Combine(install, "FF8_EN.exe")), "Set MEMORIA_FF8_GAME_DIR to installed Classic English FFVIII resources.");
        Assert.SkipUnless(!withViewport || File.Exists(engine), "Set MEMORIA_FF8_FIELD_EDITOR_ENGINE to a packaged game host.");
        using CancellationTokenSource deadline = new(TimeSpan.FromMinutes(1));
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-editor-quest-");
        try
        {
            HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
            try
            {
                ExceptionDispatchInfo? failure = await session.Dispatch<ExceptionDispatchInfo?>(async () =>
                {
                    EditorWindow window = new(new(install, engine, "en", null, GraphicsBackend.Auto, null, temp.FullName, "en"), new EditorProfiles(temp.FullName));
                    window.Show();
                    try
                    {
                        await Until(() => Member<GameAssets>(window, "assets") is not null && !Member<bool>(window, "operationRunning"), deadline.Token, "field catalog");
                        if (withViewport)
                        {
                            await test(window, new EditorDocument(new(Member<GameAssets>(window, "assets")!, 226), null), deadline.Token);
                        }
                        else
                        {
                            await NewModFromMenu(window, "quest-ui", "Quest UI", deadline.Token);
                            await SelectFieldFromMenu(window, 226, deadline.Token);
                            await test(window, window.Project.Current!, deadline.Token);
                        }
                        return null;
                    }
                    catch (Exception exception)
                    {
                        return ExceptionDispatchInfo.Capture(exception);
                    }
                    finally
                    {
                        foreach (Window dialog in window.OwnedWindows.ToArray())
                        {
                            dialog.Close(false);
                        }
                        if (window.IsVisible)
                        {
                            await window.DisposeSessionsAsync();
                            window.Close();
                        }
                    }
                }, deadline.Token);
                failure?.Throw();
            }
            finally
            {
                // A failed dispatch may resume on the headless thread. Dispose joins that thread.
                await Task.Run(session.Dispose);
            }
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static void ClickQuestButton(Window form, string name)
    {
        Button button = form.GetLogicalDescendants().OfType<Button>().First(button => Equals(button.Content, name));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task<Window> OpenQuestForm(Window parent, string name, CancellationToken token)
    {
        ClickQuestButton(parent, name);
        await Until(() => parent.OwnedWindows.Count == 1, token, name);
        return Assert.Single(parent.OwnedWindows);
    }

    private static async Task Accept(Window dialog, CancellationToken token)
    {
        ClickQuestButton(dialog, "OK");
        await Until(() => !dialog.IsVisible, token, dialog.Title!);
    }
}
