using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public void DialogueTargetsDistinguishVariantsRepeatedCommandsAndExpandedActions()
    {
        const string source = "say first\r\n# say hello\r\nask hello 1 2 0 0\r\n\r\nsay hello";
        FieldScriptEdit edit = new() { ScriptPointer = 3, Operation = 5, Title = "Opening", Actions = EditorSceneActions.Parse(source), AuthoringSource = source };
        FieldScriptPatch patch = new()
        {
            SchemaVersion = 1,
            FieldId = 1,
            FieldName = "room",
            Variants = [new() { Languages = ["en"], Edits = [edit] }, new() { Languages = ["fr"], Edits = [edit] }],
            Actors = [EditorDialogueTests.Guide("guide")]
        };
        EditorDialogueUse[] uses = EditorDocument.DialogueTargets(patch).Where(use => use.Key == "hello").ToArray();
        Assert.Equal(5, uses.Length);
        Assert.Equal(0, uses[0].Variant);
        Assert.Equal(1, uses[2].Variant);
        Assert.Equal(source.IndexOf("ask", StringComparison.Ordinal), uses[0].CommandRange(source).Start);
        Assert.Equal((source.LastIndexOf("say", StringComparison.Ordinal), source.Length), uses[3].CommandRange(source));
        Assert.Equal("guide", uses[4].Actor?.Name);
        Assert.Equal("talk", uses[4].Handler?.Name);
        string fallback = EditorSceneActions.Format(uses[4].Handler!.Actions, "say unrelated");
        (int start, int end) = uses[4].CommandRange(fallback);
        Assert.Equal("text hello", fallback[start..end]);
    }

    [Fact]
    public async Task DialogueLinksPreservePendingInputAndReturnToFilteredKeyAfterSceneAndNpcEdits()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            document.SetDialogueBank("another", new Dictionary<string, string> { ["en"] = "Shared translation" });
            document.SetDialogueBank("hello", new Dictionary<string, string> { ["en"] = "Shared greeting" });
            document.SetNpc(EditorDialogueTests.Guide("guide"));
            const string episode = "say hello\n# Again\nsay hello 2 50 30";
            document.SetEpisode(document.Field.Handlers[60], 558, 0, "Opening", EditorSceneActions.Parse(episode), authoringSource: episode);
            MenuClick(window, "Mod dialogue…");
            Window bank = await Modal("Mod dialogue");
            ControlIn<TextBox>(bank, "DialogueSearch").Text = "Shared";
            ListBox keys = ControlIn<ListBox>(bank, "DialogueKeys");
            await Until(() => keys.SelectedIndex == 1, token, "filter by shared translation");
            keys.SelectedIndex = 2;
            ControlIn<TextBox>(bank, "DialogueSearch").Text = "another";
            await Until(() => keys.Items.Count == 2, token, "filter out chosen key");
            Assert.Null(keys.SelectedItem);
            ControlIn<TextBox>(bank, "DialogueSearch").Text = "Shared";
            await Until(() => keys.SelectedIndex == 2, token, "restore chosen key");
            ClickQuestButton(bank, "OK");
            Window translations = await Modal("Dialogue translations");
            TextBox greeting = ControlIn<TextBox>(translations, "Dialogue_en");
            greeting.Text = "Unsaved greeting";
            Follow(translations, 1);
            await Until(() => translations.OwnedWindows.Count == 1, token, "preview without discarding changes");
            Window preview = Assert.Single(translations.OwnedWindows);
            TextBox readOnly = ControlIn<TextBox>(preview, "DialogueUsePreview");
            Assert.True(readOnly.IsReadOnly);
            await Until(() => readOnly.SelectedText == "say hello 2 50 30", token, "focus preview");
            ClickQuestButton(preview, "Cancel");
            Assert.Equal("Unsaved greeting", greeting.Text);
            greeting.Text = "Shared greeting";
            Follow(translations, 1);
            Window scene = await Modal("Edit a scene contribution");
            TextBox body = ControlIn<TextBox>(scene, "SceneActions");
            await Until(() => body.SelectedText == "say hello 2 50 30", token, "focus second occurrence");
            body.SelectedText = "say another";
            ClickQuestButton(scene, "OK");
            bank = await Modal("Mod dialogue");
            Assert.Equal("Shared", ControlIn<TextBox>(bank, "DialogueSearch").Text);
            Assert.Contains("hello · 2 uses", ControlIn<ListBox>(bank, "DialogueKeys").SelectedItem?.ToString());
            ClickQuestButton(bank, "OK");
            translations = await Modal("Dialogue translations");
            Follow(translations, 1);
            Window npc = await Modal("NPC scene");
            TextBox handler = ControlIn<TextBox>(npc, "NpcHandlerActions");
            await Until(() => handler.SelectedText == "text hello", token, "focus NPC handler");
            ClickQuestButton(npc, "Cancel");
            bank = await Modal("Mod dialogue");
            Assert.Equal("Shared", ControlIn<TextBox>(bank, "DialogueSearch").Text);
            Assert.Equal(2, ControlIn<ListBox>(bank, "DialogueKeys").SelectedIndex);
            ClickQuestButton(bank, "Cancel");
            await Until(() => !Member<bool>(window, "operationRunning"), token, "close dialogue search");
            Assert.Equal("Shared greeting{End}", document.Patch.Dialogue["hello"]["en"]);
            document.Save();

            async Task<Window> Modal(string title)
            {
                await Until(() => window.OwnedWindows.Any(dialog => dialog.Title == title), token, title);
                return Assert.Single(window.OwnedWindows);
            }

            static void Follow(Window form, int index)
            {
                Button link = form.GetLogicalDescendants().OfType<Button>().Where(button => button.Name == "OpenDialogueUse").ElementAt(index);
                link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        });
    }
}
