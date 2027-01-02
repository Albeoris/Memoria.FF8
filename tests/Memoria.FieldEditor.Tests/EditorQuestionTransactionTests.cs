using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public async Task RejectedSubmissionRestoresSharedFieldsAndKeepsEarlierFormEdits()
    {
        await QuestDialogSession(false, async (window, current, _) =>
        {
            EditorDocument other = SeedSharedVariable(window, current);
            var original = current.Patch;
            current.DeclareShared(WorldStage(current) with { Initial = 4 }, [other]);
            other.Undo();
            await current.EditFormAsync(() =>
            {
                current.SetDialogueBank("gate", new Dictionary<string, string> { ["en"] = "Which gate?" });
                var draft = current.Patch;
                Assert.Throws<InvalidDataException>(() => current.ApplyAtomically(() =>
                {
                    current.DeclareShared(WorldStage(current) with { Initial = 8 }, [other]);
                    current.SetDialogueBank("empty", new Dictionary<string, string>());
                }));
                Assert.Same(draft, current.Patch);
                Assert.Equal(1, WorldStage(other).Initial);
                Assert.True(other.CanRedo);
                current.ApplyAtomically(() => current.DeclareShared(WorldStage(current) with { Initial = 6 }, [other]));
                return Task.FromResult(true);
            });
            Assert.False(other.CanRedo);
            Assert.Equal(6, WorldStage(other).Initial);
            other.Undo();
            Assert.Same(original, current.Patch);
            Assert.Equal(1, WorldStage(other).Initial);
            current.Redo();
            Assert.Equal("Which gate?{End}", current.Patch.Dialogue["gate"]["en"]);
            Assert.Equal(6, WorldStage(other).Initial);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectedQuestionLeavesNoDialogueChangesWhenRetried(bool shared)
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            EditorHandler owner = document.Field.Handlers.Single(handler => handler.Pointer.Index == 60);
            EditorSceneQuestion original = new("gate", "Which gate?", [new("West", ""), new("East", "wait 12")], 0, 1);
            document.SetDialogueBank(original.Key, new Dictionary<string, string> { ["en"] = original.Message, ["fr"] = "Quelle porte ?{Line}Ouest{Line}Est" });
            string source = original.Compose();
            if (shared)
            {
                source += Environment.NewLine + original.Compose();
            }
            await OpenComposerFromScene(window, owner, composer =>
            {
                ControlIn<TextBox>(composer, "SceneTitle").Text = "Choose a gate";
                ControlIn<TextBox>(composer, "SceneActions").Text = source;
                return Task.CompletedTask;
            }, token);
            var before = document.Patch;
            var edit = Assert.Single(document.ActiveEdits);
            EditorScene scene = new("gate", owner, edit.Operation, [edit.Operation], [], false);
            EditorQuestionBlock block = Assert.IsType<EditorQuestionBlock>(EditorQuestionBlock.Read(edit.AuthoringSource!, original.Key, "Which gate?\nWest\nEast"));
            await Dialog(window, "EditQuestionBlockAsync", [document, scene, edit, block], question =>
            {
                TextBox prompt = ControlIn<TextBox>(question, "QuestionPrompt");
                TextBox answer = question.GetLogicalDescendants().OfType<TextBox>().First(control => control.Name == "QuestionAnswerActions");
                prompt.Text = "Rejected prompt?";
                answer.Text = "say missing_key";
                ClickQuestButton(question, "OK");
                Assert.True(question.IsVisible);
                Assert.Contains(question.GetLogicalDescendants().OfType<TextBlock>(), item => item.Text?.Contains("missing_key", StringComparison.Ordinal) == true);
                Assert.Same(before, document.Patch);
                prompt.Text = original.Prompt;
                answer.Text = shared ? "wait 14" : "";
                return Task.CompletedTask;
            }, token);
            Assert.Single(document.Patch.Dialogue);
            Assert.Equal(original.Message + "{End}", document.Patch.Dialogue[original.Key]["en"]);
            if (shared)
            {
                Assert.Contains("wait 14", Assert.Single(document.ActiveEdits).AuthoringSource!, StringComparison.Ordinal);
            }
            document.Undo();
            if (shared)
            {
                Assert.Same(before, document.Patch);
            }
            else
            {
                Assert.Empty(document.ActiveEdits);
            }
        });
    }
}
