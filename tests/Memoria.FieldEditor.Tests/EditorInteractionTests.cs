using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public async Task ProfileSwitchWaitsForFieldAndPreservesCurrentProfileOnCancelOrError()
    {
        await QuestDialogSession(false, async (window, current, token) =>
        {
            EditorTestProfile first = new(Guid.NewGuid(), "Corridor", current.Field.Id);
            EditorTestProfile next = new(Guid.NewGuid(), "Clearing", 219);
            Field("profiles").SetValue(window, new[] { first, next });
            await Invoke(window, "SelectProfileAsync", [first]);
            await Invoke(window, "OpenCodeAsync", [current.Field.Handlers[60], 549, null]);
            TextBox source = Member<TextBox>(window, "sourceEditor")!;
            source.Text += "\nBAD_CODE";
            MenuFlyout profiles = Member<MenuFlyout>(window, "testProfilesMenu")!;
            foreach (string command in new[] { "Cancel", "Apply and continue", "Discard text" })
            {
                MenuItem target = profiles.Items.OfType<MenuItem>().Single(item => Equals(item.Header, next.Name));
                target.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Until(() => window.OwnedWindows.Count == 1, token, "pending profile switch");
                Assert.Contains(profiles.Items.OfType<MenuItem>(), item => Equals(item.Header, "✓ Corridor"));
                ClickQuestButton(Assert.Single(window.OwnedWindows), command);
                await Until(() => !Member<bool>(window, "operationRunning"), token, command);
                if (command != "Discard text")
                {
                    Assert.Same(current, Member<EditorDocument>(window, "document"));
                    Assert.EndsWith("BAD_CODE", source.Text, StringComparison.Ordinal);
                    Assert.Contains(profiles.Items.OfType<MenuItem>(), item => Equals(item.Header, "✓ Corridor"));
                    Assert.Equal(first.Name, ToolTip.GetTip(Member<Button>(window, "testOptions")!));
                }
            }
            Assert.Equal(219, Member<EditorDocument>(window, "document")!.Field.Id);
            Assert.Contains(profiles.Items.OfType<MenuItem>(), item => Equals(item.Header, "✓ Clearing"));
            Assert.Equal(next.Name, ToolTip.GetTip(Member<Button>(window, "testOptions")!));
        });
    }

    [Fact]
    public async Task BlockedSharedUndoAndRedoOfferTheFieldWithTheInterveningEdit()
    {
        await QuestDialogSession(false, async (window, current, token) =>
        {
            EditorDocument other = SeedSharedVariable(window, current);
            Member<Dictionary<int, EditorDocument>>(window, "documents")!.Add(other.Field.Id, other);
            current.DeclareShared(WorldStage(current) with { Initial = 4 }, [other]);
            other.Declare(new("local", FieldScriptVariableScope.Field));
            await Invoke(window, "DraftChangedAsync", []);
            Assert.False(current.CanUndo);
            await Request("Undo", other, "Cancel");
            Assert.Same(current, Member<EditorDocument>(window, "document"));
            await Request("Undo", other, "Open field");
            Assert.Equal(4, WorldStage(current).Initial);
            await Invoke(window, "UndoAsync", []);
            await Invoke(window, "UndoAsync", []);
            Assert.Equal(1, WorldStage(current).Initial);
            current.Undo();
            await Request("Redo", current, "Open field");
            await Invoke(window, "RedoAsync", []);
            await Invoke(window, "RedoAsync", []);
            Assert.Equal(4, WorldStage(current).Initial);
            Assert.Equal(4, WorldStage(other).Initial);
            current.Save();

            async Task Request(string action, EditorDocument expected, string choice)
            {
                MenuClick(window, action);
                await Until(() => window.OwnedWindows.Count == 1, token, "history explanation");
                Window prompt = Assert.Single(window.OwnedWindows);
                string selection = Assert.IsType<string>(ControlIn<ComboBox>(prompt, "HistoryFields").SelectedItem);
                Assert.Contains(expected.Field.Name, selection, StringComparison.Ordinal);
                ClickQuestButton(prompt, choice);
                await Until(() => !Member<bool>(window, "operationRunning"), token, "history navigation");
                if (choice == "Open field")
                {
                    Assert.Same(expected, Member<EditorDocument>(window, "document"));
                }
            }
        });
    }

    [Fact]
    public async Task PaletteShowsInsertionBeforeFinalTransferAndKeepsItsOperandsTogether()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            const string transfer = "transfer 219 98 -197 -1445 0 64";
            await Dialog(window, "ComposeEpisodeAsync", [document, document.Field.Handlers[60], null, null], async composer =>
            {
                ControlIn<TextBox>(composer, "SceneTitle").Text = "Approach";
                TextBox body = ControlIn<TextBox>(composer, "SceneActions");
                TextBlock hint = ControlIn<TextBlock>(composer, "NextActionPosition");
                body.Text = "wait 3\n" + transfer + "\n# note";
                body.CaretIndex = body.Text.Length;
                Assert.True(hint.IsVisible);
                Assert.Contains("line 2", hint.Text, StringComparison.Ordinal);
                Window picker = await OpenQuestForm(composer, "Insert action…", token);
                picker.GetLogicalDescendants().OfType<ComboBox>().First().SelectedIndex = 3;
                await Accept(picker, token);
                Assert.Equal("wait 3\nwait 12\n" + transfer + "\n# note", body.Text.ReplaceLineEndings("\n"));
                Assert.Contains("line 3", hint.Text, StringComparison.Ordinal);
                body.CaretIndex = 0;
                Assert.False(hint.IsVisible);
                EditorWindow.InsertSceneBlock(body, "wait 4");
                Assert.StartsWith("wait 3\nwait 4\nwait 12\n", body.Text.ReplaceLineEndings("\n"), StringComparison.Ordinal);

                string expanded = EditorSceneActions.Format(EditorSceneActions.Parse(transfer));
                body.Text = expanded;
                body.CaretIndex = expanded.Length;
                EditorWindow.InsertSceneBlock(body, "wait 1");
                EditorWindow.InsertSceneBlock(body, "wait 2");
                Assert.Equal("wait 1\nwait 2\n" + expanded.ReplaceLineEndings("\n"), body.Text.ReplaceLineEndings("\n"));
                EditorChoiceExtension.ValidateActions(body.Text);
            }, token);
            document.Undo();
        });
    }
}
