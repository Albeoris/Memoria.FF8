using Avalonia.Controls;
using Avalonia.LogicalTree;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public void RewardFlagLookupKeepsAllWorldDeclarationsAndIgnoresFieldScope()
    {
        FieldScriptVariableDeclaration stage = new("stage", FieldScriptVariableScope.Global);
        FieldScriptVariableDeclaration local = stage with { Scope = FieldScriptVariableScope.Field };
        EditorQuest first = new(new() { SchemaVersion = 1, FieldId = 1, FieldName = "first", Variables = [local, stage] }, []);
        EditorQuest second = new(new() { SchemaVersion = 1, FieldId = 2, FieldName = "second", Variables = [stage] }, []);
        var matches = EditorQuest.WorldDeclarations([first, second], "stage");
        Assert.Equal(["first", "second"], matches.Select(item => item.Field));
        Assert.All(matches, item => Assert.Same(stage, item.Variable));
        Assert.Empty(EditorQuest.WorldDeclarations([first, second], "freshFlag"));
    }

    [Fact]
    public async Task RewardRequiresConsentForWorldFlagsFromDraftsAndUnopenedFields()
    {
        await QuestDialogSession(false, async (window, current, token) =>
        {
            EditorDocument other = new(new EditorField(Member<GameAssets>(window, "assets")!, 219), current.Mod);
            FieldScriptVariableDeclaration stage = new("stage", FieldScriptVariableScope.Global) { States = new Dictionary<int, string> { [4] = "Complete" } };
            other.Declare(stage);
            EditorHandler owner = other.Field.Handlers[9];
            int position = AfterBaseAnimation(owner, FieldScriptCompiler.ReadInstructions(other.Field.Program));
            other.SetEpisode(owner, position, 0, "Advance quest", EditorSceneActions.Parse(EditorQuest.Condition(stage, "eq", 0, EditorQuest.Assignment(stage, 4), "")));
            other.Save();
            current.Declare(new("stage", FieldScriptVariableScope.Field));
            current.Declare(new("card0Received", FieldScriptVariableScope.Global));
            current.Declare(new("active", FieldScriptVariableScope.Global, 2));
            TextBox body = new();
            await Dialog(window, "ComposeCardAsync", [current, body], async form =>
            {
                ControlIn<CheckBox>(form, "RewardOnce").IsChecked = true;
                CheckBox consent = ControlIn<CheckBox>(form, "ConfirmRewardFlag");
                TextBlock preview = ControlIn<TextBlock>(form, "RewardFlagPreview");
                Assert.True(consent.IsVisible);
                Assert.Contains(current.Field.Name, preview.Text!, StringComparison.Ordinal);
                ClickQuestButton(form, "OK");
                Assert.True(form.IsVisible);
                consent.IsChecked = true;
                TextBox flag = ControlIn<TextBox>(form, "RewardFlag");
                flag.Text = "active";
                await Until(() => !consent.IsVisible, token, "reject nonzero initial value");
                Assert.Contains("initial value 2", preview.Text!, StringComparison.Ordinal);
                ClickQuestButton(form, "OK");
                Assert.True(form.IsVisible);
                flag.Text = "stage";
                await Until(() => consent.IsVisible, token, "review the other field");
                Assert.False(consent.IsChecked);
                Assert.Contains($"Read · {other.Field.Name} · Advance quest", preview.Text!, StringComparison.Ordinal);
                Assert.Contains($"Write · {other.Field.Name} · Advance quest", preview.Text!, StringComparison.Ordinal);
                ClickQuestButton(form, "OK");
                Assert.True(form.IsVisible);
                Assert.True(string.IsNullOrEmpty(body.Text));
                Assert.DoesNotContain(current.Patch.Variables, variable => variable.Name == "stage" && variable.Scope == FieldScriptVariableScope.Global);
                consent.IsChecked = true;
            }, token);
            Assert.Contains("if-variable global stage eq 0", body.Text!, StringComparison.Ordinal);
            Assert.Contains("set global stage 1", body.Text!, StringComparison.Ordinal);
            Assert.Equal("Complete", current.Patch.Variables.Single(item => item.Name == "stage" && item.Scope == FieldScriptVariableScope.Global).States![4]);
            current.Undo();
            Assert.DoesNotContain(current.Patch.Variables, variable => variable.Name == "stage" && variable.Scope == FieldScriptVariableScope.Global);
        });
    }

    [Fact]
    public async Task RemovingAnAssignedAnswerRequiresReviewOfTheFinalSelections()
    {
        await QuestDialogSession(false, async (window, current, token) =>
        {
            EditorSceneQuestion original = new("gate", "Which gate?", [new("West", ""), new("East", ""), new("North", ""), new("South", "")], 1, 1);
            current.SetDialogueBank(original.Key, new Dictionary<string, string> { ["en"] = original.Message, ["fr"] = "Quelle porte ?{Line}Ouest{Line}Est{Line}Nord{Line}Sud" });
            string source = original.Compose();
            EditorHandler owner = current.Field.Handlers[60];
            current.SetEpisode(owner, 558, 0, "Gates", EditorSceneActions.Parse(source), authoringSource: source);
            FieldScriptEdit edit = Assert.Single(current.ActiveEdits);
            EditorScene scene = new("question", owner, edit.Operation, [edit.Operation], [], false);
            EditorQuestionBlock block = Assert.IsType<EditorQuestionBlock>(EditorQuestionBlock.Read(source, original.Key, original.Message.Replace("{Line}", "\n", StringComparison.Ordinal)));
            await Dialog(window, "EditQuestionBlockAsync", [current, scene, edit, block], async form =>
            {
                CheckBox consent = ControlIn<CheckBox>(form, "ConfirmQuestionAssignments");
                TextBlock preview = ControlIn<TextBlock>(form, "QuestionReassigned");
                ComboBox initial = ControlIn<ComboBox>(form, "QuestionInitial");
                ComboBox cancel = ControlIn<ComboBox>(form, "QuestionCancel");
                ClickQuestButton(form, "Remove");
                Assert.False(consent.IsVisible);
                Assert.Equal("East", initial.SelectedItem);
                Assert.Equal("East", cancel.SelectedItem);
                ClickQuestButton(form, "Remove");
                Assert.True(consent.IsVisible);
                Assert.Contains("Initially selected: East → North", preview.Text!, StringComparison.Ordinal);
                Assert.Contains("On cancel: East → South", preview.Text!, StringComparison.Ordinal);
                ClickQuestButton(form, "OK");
                Assert.True(form.IsVisible);
                Assert.Equal(source, Assert.Single(current.ActiveEdits).AuthoringSource);
                Assert.Equal(original.Message + "{End}", current.Patch.Dialogue["gate"]["en"]);
                consent.IsChecked = true;
                initial.SelectedIndex = 1;
                Assert.False(consent.IsChecked);
                Assert.Contains("East → South", preview.Text!, StringComparison.Ordinal);
                consent.IsChecked = true;
                TextBox last = form.GetLogicalDescendants().OfType<TextBox>().Last(item => item.Name == "QuestionAnswerLabel");
                last.Text = "South gate";
                await Until(() => consent.IsChecked == false, token, "review renamed answer");
                Assert.Contains("East → South gate", preview.Text!, StringComparison.Ordinal);
                consent.IsChecked = true;
            }, token);
            Assert.Contains("ask gate 1 2 2 2", Assert.Single(current.ActiveEdits).AuthoringSource!, StringComparison.Ordinal);
            Assert.Equal("Which gate?{Line}North{Line}South gate{End}", current.Patch.Dialogue["gate"]["en"]);
            Assert.Equal("Quelle porte ?{Line}Nord{Line}Sud{End}", current.Patch.Dialogue["gate"]["fr"]);
            current.Undo();
            Assert.Equal(source, Assert.Single(current.ActiveEdits).AuthoringSource);
        });
    }
}
