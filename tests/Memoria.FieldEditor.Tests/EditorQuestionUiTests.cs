using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Memoria.FF8.Assets;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public async Task QuestionFormBuildsNamedBranchesThroughNestedActionPickersAndGroupsUndo()
    {
        string? install = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(install is not null && File.Exists(Path.Combine(install, "FF8_EN.exe")), "Set MEMORIA_FF8_GAME_DIR to installed Classic English FFVIII resources.");
        using CancellationTokenSource deadline = new(TimeSpan.FromMinutes(1));
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-editor-choice-ui-");
        try
        {
            using HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
            await session.Dispatch<bool>(async () =>
            {
                EditorWindow window = new(new(install, null, "en", null, null, null, temp.FullName, "en"), new EditorProfiles(temp.FullName));
                window.Show();
                try
                {
                    await Until(() => Member<GameAssets>(window, "assets") is not null && !Member<bool>(window, "operationRunning"), deadline.Token, "open field catalog");
                    EditorMod mod = await NewModFromMenu(window, "choice-ui", "Choice UI", deadline.Token);
                    await SelectFieldFromMenu(window, 226, deadline.Token);
                    EditorDocument document = window.Project.Current!;
                    EditorHandler owner = document.Field.Handlers.Single(handler => handler.Pointer.Index == 60);
                    await Dialog(window, "ComposeEpisodeAsync", [document, owner, null, null], async composer =>
                    {
                        ControlIn<TextBox>(composer, "SceneTitle").Text = "Choose";
                        Click(composer, "Question…");
                        await Until(() => composer.OwnedWindows.Count == 1, deadline.Token, "open visual question");
                        Window question = Assert.Single(composer.OwnedWindows);
                        ControlIn<TextBox>(question, "QuestionPrompt").Text = "What now?";
                        Click(question, "Add answer");
                        TextBox[] labels = question.GetLogicalDescendants().OfType<TextBox>().Where(input => input.Name == "QuestionAnswerLabel").ToArray();
                        Assert.Equal(3, labels.Length);
                        labels[0].Text = "Wait";
                        labels[1].Text = "Leave";
                        labels[2].Text = "Wait again";
                        ComboBox initial = ControlIn<ComboBox>(question, "QuestionInitial");
                        ComboBox cancel = ControlIn<ComboBox>(question, "QuestionCancel");
                        await Until(() => Equals(initial.Items[2], "Wait again"), deadline.Token, "refresh named options");
                        initial.SelectedIndex = 2;
                        cancel.SelectedIndex = 1;
                        Button[] actions = question.GetLogicalDescendants().OfType<Button>().Where(button => Equals(button.Content, "Insert action…")).ToArray();
                        Assert.Equal(3, actions.Length);
                        foreach (int branch in new[] { 0, 1, 2, 2 })
                        {
                            actions[branch].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            await Until(() => question.OwnedWindows.Count == 1, deadline.Token, "open answer action palette");
                            Window palette = Assert.Single(question.OwnedWindows);
                            palette.GetLogicalDescendants().OfType<ComboBox>().First().SelectedIndex = branch == 1 ? 4 : 3;
                            Click(palette, "OK");
                            await Until(() => actions[branch].IsEnabled && question.OwnedWindows.Count == 0, deadline.Token, "insert action");
                        }
                        Click(question, "OK");
                        await Until(() => !question.IsVisible, deadline.Token, "commit question");
                        string source = ControlIn<TextBox>(composer, "SceneActions").Text!;
                        Assert.Contains("ask question_1 1 3 3 2", source, StringComparison.Ordinal);
                        EditorSceneSyntax syntax = EditorSceneSyntax.Read(source);
                        Assert.Equal(2, EditorChoicePath.Trace(syntax, 0, 2).Visible.Count(index => syntax.Commands[index].Words[0] == "wait"));
                        Assert.DoesNotContain(EditorChoicePath.Trace(syntax, 0, 2).Visible, index => syntax.Commands[index].Words[0] == "restore-input");
                    }, deadline.Token);
                    Assert.Equal("What now?{Line}Wait{Line}Leave{Line}Wait again{End}", document.Patch.Dialogue["question_1"]["en"]);
                    Assert.Single(document.ActiveEdits);
                    document.Undo();
                    Assert.Empty(document.Patch.Dialogue);
                    Assert.Empty(document.ActiveEdits);
                    document.Redo();
                    document.Save();
                    EditorDocument reopened = new(document.Field, mod);
                    Assert.Equal(document.Compile().Program, reopened.Compile().Program);
                    var edit = Assert.Single(document.ActiveEdits);
                    EditorScene scene = new("question", owner, edit.Operation, [edit.Operation], [], false);
                    EditorQuestionBlock block = Assert.IsType<EditorQuestionBlock>(EditorQuestionBlock.Read(edit.AuthoringSource!, "question_1", "What now?\nWait\nLeave\nWait again"));
                    await Dialog(window, "EditQuestionBlockAsync", [document, scene, edit, block], question =>
                    {
                        ComboBox initial = ControlIn<ComboBox>(question, "QuestionInitial");
                        Assert.Equal("Wait again", initial.SelectedItem);
                        Assert.Equal("Leave", ControlIn<ComboBox>(question, "QuestionCancel").SelectedItem);
                        initial.SelectedIndex = 0;
                        TextBox last = question.GetLogicalDescendants().OfType<TextBox>().Last(item => item.Name == "QuestionAnswerLabel");
                        last.Text = "Wait twice";
                        return Task.CompletedTask;
                    }, deadline.Token);
                    Assert.Contains("ask question_1 1 3 1 2", Assert.Single(document.ActiveEdits).AuthoringSource!, StringComparison.Ordinal);
                    Assert.Equal("What now?{Line}Wait{Line}Leave{Line}Wait twice{End}", document.Patch.Dialogue["question_1"]["en"]);
                    document.Undo();
                    Assert.Equal(reopened.Compile().Program, document.Compile().Program);
                    Assert.Equal(reopened.Patch.Dialogue["question_1"]["en"], document.Patch.Dialogue["question_1"]["en"]);
                    return true;
                }
                finally
                {
                    foreach (Window dialog in window.OwnedWindows.ToArray())
                    {
                        dialog.Close(false);
                    }
                    Field("closeAllowed").SetValue(window, true);
                    window.Close();
                }
            }, deadline.Token);
        }
        finally
        {
            temp.Delete(recursive: true);
        }

        static void Click(Window form, string name)
        {
            Button button = Assert.Single(form.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, name));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}
