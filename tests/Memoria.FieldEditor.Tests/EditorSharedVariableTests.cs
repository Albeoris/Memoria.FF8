using Avalonia.Controls;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public async Task SharedWorldInitialPreviewsUnopenedFieldsAndSupportsAtomicHistoryAndSave()
    {
        await QuestDialogSession(false, async (window, current, token) =>
        {
            EditorDocument unopened = SeedSharedVariable(window, current);
            Dictionary<int, EditorDocument> drafts = Member<Dictionary<int, EditorDocument>>(window, "documents")!;
            Assert.DoesNotContain(unopened.Field.Id, drafts.Keys);
            await Dialog(window, "EditVariableAsync", [WorldStage(current)], async form =>
            {
                TextBox initial = ControlIn<TextBox>(form, "VariableInitial");
                initial.Text = "5";
                CheckBox consent = ControlIn<CheckBox>(form, "ConfirmWorldVariable");
                await Until(() => consent.IsVisible, token, "shared variable preview");
                TextBlock preview = ControlIn<TextBlock>(form, "WorldVariablePreview");
                Assert.Contains(current.Field.Name, preview.Text!, StringComparison.Ordinal);
                Assert.Contains(unopened.Field.Name, preview.Text!, StringComparison.Ordinal);
                Assert.Contains("1 → 5", preview.Text!, StringComparison.Ordinal);
                ClickQuestButton(form, "OK");
                Assert.True(form.IsVisible);
                Assert.False(current.IsDirty);
                Assert.DoesNotContain(unopened.Field.Id, drafts.Keys);
                consent.IsChecked = true;
                initial.Text = "6";
                await Until(() => consent.IsChecked == false, token, "renew confirmation");
                consent.IsChecked = true;
            }, token);
            EditorDocument other = drafts[unopened.Field.Id];
            Assert.Equal(6, WorldStage(current).Initial);
            Assert.Equal(6, WorldStage(other).Initial);
            Assert.Equal("Elsewhere", WorldStage(other).States![1]);
            Assert.Equal(7, other.Patch.Variables.Single(item => item.Scope == FieldScriptVariableScope.Field).Initial);
            Assert.Equal(1, WorldStage(new(other.Field, current.Mod)).Initial);
            await SaveThroughShortcut(window, current, current.Mod!, token);
            Assert.False(other.IsDirty);
            Assert.Equal(6, WorldStage(new(current.Field, current.Mod)).Initial);
            Assert.Equal(6, WorldStage(new(other.Field, current.Mod)).Initial);
            await SelectFieldFromMenu(window, other.Field.Id, token);
            Assert.Same(other, Member<EditorDocument>(window, "document"));
            await Invoke(window, "UndoAsync", []);
            Assert.Equal(1, WorldStage(current).Initial);
            Assert.Equal(1, WorldStage(other).Initial);
            await Invoke(window, "SaveAllAsync", []);
            Assert.Equal(1, WorldStage(new(current.Field, current.Mod)).Initial);
            Assert.Equal(1, WorldStage(new(other.Field, current.Mod)).Initial);
            await Invoke(window, "RedoAsync", []);
            Assert.Equal(6, WorldStage(current).Initial);
            Assert.Equal(6, WorldStage(other).Initial);
            await SaveThroughShortcut(window, other, current.Mod!, token);
            Assert.Equal(6, WorldStage(new(current.Field, current.Mod)).Initial);
        });
    }

    [Fact]
    public async Task NestedSharedDeclarationCancelsAsOneDraftAndKeepsRedo()
    {
        await QuestDialogSession(false, async (window, current, token) =>
        {
            EditorDocument other = SeedSharedVariable(window, current);
            Member<Dictionary<int, EditorDocument>>(window, "documents")!.Add(other.Field.Id, other);
            current.DeclareShared(WorldStage(current) with { Initial = 4 }, [other]);
            other.Undo();
            Task completion = Invoke(window, "OpenSceneVariablesAsync", [current]);
            await Until(() => window.OwnedWindows.Count == 1, token, "variables list");
            Window parent = Assert.Single(window.OwnedWindows);
            Window form = await OpenQuestForm(parent, "World · questStage = 1", token);
            ControlIn<TextBox>(form, "VariableInitial").Text = "8";
            CheckBox consent = ControlIn<CheckBox>(form, "ConfirmWorldVariable");
            await Until(() => consent.IsVisible, token, "shared variable preview");
            consent.IsChecked = true;
            await Accept(form, token);
            Assert.Equal(8, WorldStage(other).Initial);
            ClickQuestButton(parent, "Cancel");
            await completion;
            Assert.False(current.IsDirty);
            Assert.False(other.IsDirty);
            current.Redo();
            Assert.Equal(4, WorldStage(current).Initial);
            Assert.Equal(4, WorldStage(other).Initial);
            other.Declare(new("local", FieldScriptVariableScope.Field));
            Assert.False(current.CanUndo);
            other.Undo();
            current.Undo();
            Assert.False(current.IsDirty);
            Assert.False(other.IsDirty);
            current.Declare(new("branch", FieldScriptVariableScope.Field));
            Assert.False(other.CanRedo);
            current.Undo();
        });
    }

    private static EditorDocument SeedSharedVariable(EditorWindow window, EditorDocument current)
    {
        EditorDocument other = new(new EditorField(Member<GameAssets>(window, "assets")!, 219), current.Mod);
        current.Declare(new("questStage", FieldScriptVariableScope.Global, 1));
        other.Declare(new("questStage", FieldScriptVariableScope.Global, 1) { States = new Dictionary<int, string> { [1] = "Elsewhere" } });
        other.Declare(new("questStage", FieldScriptVariableScope.Field, 7));
        EditorDocument.SaveAll([current, other]);
        return other;
    }

    private static FieldScriptVariableDeclaration WorldStage(EditorDocument document) => document.Patch.Variables.Single(item => item.Scope == FieldScriptVariableScope.Global && item.Name == "questStage");
}
