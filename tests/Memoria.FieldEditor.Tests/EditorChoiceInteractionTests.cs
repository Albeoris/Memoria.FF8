using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

namespace Memoria.FieldEditor.Tests;

public sealed class EditorChoiceInteractionTests
{
    [Fact]
    public void AnswerDestinationReplacesOnlyTheFinalTransferAndRejectsUnreachableActions()
    {
        const string old = "transfer 226 92 -22 14 0 32";
        const string next = "transfer 219 98 -197 -1445 0 64";
        const string prefix = "wait 5\r\nif-result eq 0 other\r\n" + old + "\r\nlabel other\r\nwait 4\r\n  ";
        const string notes = "\r\n# Keep this note.\r\n";
        string updated = EditorChoiceExtension.SetDestination(prefix + old + notes, next);
        Assert.Equal(prefix + next + notes, updated);
        Assert.Equal(updated, EditorChoiceExtension.SetDestination(updated, next));
        string expanded = EditorSceneActions.Format(EditorSceneActions.Parse(old));
        Assert.Equal(next, EditorChoiceExtension.SetDestination(expanded, next));
        Assert.Throws<InvalidDataException>(() => EditorChoiceExtension.SetDestination("native MAPJUMP3 5", next));
        EditorChoiceExtension.ValidateActions(updated);
        Assert.Equal("wait 2\n" + next, EditorChoiceExtension.SetDestination("wait 2", next).ReplaceLineEndings("\n").TrimEnd());
        Assert.Throws<InvalidDataException>(() => EditorChoiceExtension.ValidateActions(old + "\n" + next));
        Assert.Throws<InvalidDataException>(() => EditorChoiceExtension.ValidateActions(old + "\n# note\nlabel unused\nwait 1"));
        Assert.Throws<InvalidDataException>(() => EditorChoiceExtension.ValidateActions("native mapjump3 32\nwait 1"));
        EditorSceneQuestion nested = new("travel", "Leave?", [new("Leave", old), new("Stay", "wait 6")], 0, 1);
        EditorChoiceExtension.ValidateActions(nested.Compose() + "\nwait 4");
    }
}

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public async Task SceneSearchAndClicksEditTheSelectedQuestionOccurrence()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            EditorHandler owner = document.Field.Handlers.Single(handler => handler.Pointer.Index == 60);
            EditorSceneQuestion first = new("gate", "Which gate?", [new("West", "wait 11"), new("East", "wait 12")], 0, 1);
            EditorSceneQuestion second = new("ticket", "Which ticket?", [new("Single", "wait 21"), new("Return", "wait 22")], 1, 0);
            EditorSceneQuestion third = first with { Answers = [new("West", "wait 31"), new("East", "wait 32")], Initial = 1 };
            document.SetDialogueBank(first.Key, new Dictionary<string, string> { ["en"] = first.Message, ["fr"] = "Quelle porte ?{Line}Ouest{Line}Est" });
            document.SetDialogueBank(second.Key, new Dictionary<string, string> { ["en"] = second.Message });
            string indented = third.Compose().Replace("ask gate", "\task  gate", StringComparison.Ordinal).Replace("if-result ", "# branch\n   if-result\t ", StringComparison.Ordinal);
            string source = (first.Compose() + "\n\n# Another question\n" + second.Compose() + "\n" + indented).ReplaceLineEndings("\r\n");
            await OpenComposerFromScene(window, owner, composer =>
            {
                ControlIn<TextBox>(composer, "SceneTitle").Text = "Ticket booth";
                ControlIn<TextBox>(composer, "SceneActions").Text = source;
                return Task.CompletedTask;
            }, token);
            StackPanel body = Member<StackPanel>(window, "sceneBody")!;
            StackPanel inspector = Member<StackPanel>(window, "sceneInspector")!;
            ListBox entries = Member<ListBox>(window, "sceneEntries")!;
            TextBox search = Member<TextBox>(window, "sceneSearch")!;
            search.Text = second.Prompt;
            await Until(() => entries.Items.Count == 1 && Picker("SceneQuestion").SelectedIndex == 1, token, "find the second question");
            Assert.Contains(inspector.Children.OfType<TextBlock>(), value => value.Text?.Contains(second.Prompt, StringComparison.Ordinal) == true);
            Assert.Equal("Single", Picker("SceneChoicePath").Items[1]);
            Picker("SceneChoicePath").SelectedIndex = 1;
            Assert.True(Visible(21));
            Assert.False(Visible(22));
            Assert.True(Visible(11) && Visible(12) && Visible(31) && Visible(32));
            search.Text = first.Prompt;
            await Until(() => entries.Items.Count == 2, token, "find both uses of one key");
            entries.SelectedIndex = 1;
            Assert.Equal(2, Picker("SceneQuestion").SelectedIndex);
            Assert.Equal(0, Picker("SceneChoicePath").SelectedIndex);
            Picker("SceneQuestion").SelectedIndex = 1;
            ClickQuestion(first.Prompt, 1);
            Assert.Equal(2, Picker("SceneQuestion").SelectedIndex);
            Picker("SceneChoicePath").SelectedIndex = 2;
            Assert.False(Visible(31));
            Assert.True(Visible(32));
            Assert.True(Visible(11) && Visible(12) && Visible(21) && Visible(22));
            await Dialog(window, "Edit selected question", () =>
            {
                ClickQuestButton(window, "Edit question and answers…");
                return Until(() => !Member<bool>(window, "operationRunning"), token, "commit question edits");
            }, question =>
            {
                Assert.Equal(1, ControlIn<ComboBox>(question, "QuestionInitial").SelectedIndex);
                TextBox answer = question.GetLogicalDescendants().OfType<TextBox>().First(control => control.Name == "QuestionAnswerActions");
                Assert.Equal("wait 31", answer.Text);
                answer.Text = "wait 33";
                ControlIn<TextBox>(question, "QuestionPrompt").Text = "Which exit?";
                return Task.CompletedTask;
            }, token);
            string updated = Assert.Single(document.ActiveEdits).AuthoringSource!.ReplaceLineEndings("\n");
            string original = source.ReplaceLineEndings("\n");
            int offset = original.LastIndexOf("ask  gate", StringComparison.Ordinal);
            Assert.StartsWith(original[..offset], updated, StringComparison.Ordinal);
            Assert.Contains("wait 33", updated, StringComparison.Ordinal);
            Assert.DoesNotContain("wait 31", updated, StringComparison.Ordinal);
            Assert.Equal(first.Message + "{End}", document.Patch.Dialogue[first.Key]["en"]);
            string newKey = EditorSceneSyntax.Read(updated).Commands.Last(command => command.Words[0] == "ask").Words[1];
            Assert.Equal(original.Replace("ask  gate", "ask  " + newKey, StringComparison.Ordinal).Replace("wait 31", "wait 33", StringComparison.Ordinal), updated);
            Assert.StartsWith("Which exit?", document.Patch.Dialogue[newKey]["en"], StringComparison.Ordinal);
            Assert.Equal(document.Patch.Dialogue[first.Key]["fr"], document.Patch.Dialogue[newKey]["fr"]);
            Assert.Equal(2, Picker("SceneQuestion").SelectedIndex);
            document.Undo();
            Assert.Equal(original, Assert.Single(document.ActiveEdits).AuthoringSource!.ReplaceLineEndings("\n"));
            Assert.False(document.Patch.Dialogue.ContainsKey(newKey));

            ComboBox Picker(string name) => body.GetLogicalDescendants().OfType<ComboBox>().Single(picker => picker.Name == name);

            bool Visible(int frames) => body.GetLogicalDescendants().OfType<TextBlock>().Any(value => value.Text?.Contains($"Wait · frames {frames}", StringComparison.Ordinal) == true);

            void ClickQuestion(string prompt, int occurrence)
            {
                Button question = body.GetLogicalDescendants().OfType<Button>().Where(button => button.Content is TextBlock value && value.Text?.Contains(prompt, StringComparison.Ordinal) == true).ElementAt(occurrence);
                question.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        });
    }
}
