using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public async Task SiteDialogueOpensTheReferencedKeyAndPreservesAdditionalLanguages()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            EditorSite site = document.Field.Sites.Single(site => site.Kind == EditorSiteKind.Dialogue && site.Operation == 579);
            document.SetLine(site, "en", "Hello");
            string key = Assert.Single(document.Patch.Dialogue).Key;
            document.SetAuthoredText(key, "nl", "Hallo");
            document.SetDialogueBank("another", new Dictionary<string, string> { ["en"] = "Unrelated" });
            await Invoke(window, "SelectChangeAsync", [document.Field.Handlers[site.ScriptPointer], site, false]);
            await Dialog(window, "Site dialogue", () =>
            {
                ClickQuestButton(window, key);
                return Until(() => !Member<bool>(window, "operationRunning"), token, "edit the referenced key");
            }, form =>
            {
                Assert.Equal(key, ControlIn<TextBox>(form, "DialogueKey").Text);
                Assert.Contains(form.GetLogicalDescendants().OfType<TextBlock>(), item => item.Text?.Contains($"{site.ScriptPointer}:{site.Start}", StringComparison.Ordinal) == true);
                Assert.Equal("Hallo", ControlIn<TextBox>(form, "Dialogue_nl").Text);
                ControlIn<TextBox>(form, "Dialogue_nl").Text = "Hoi";
                ControlIn<TextBox>(form, "DialogueExtraLanguage").Text = "pt-BR";
                ControlIn<TextBox>(form, "DialogueExtraText").Text = "Olá\nMundo";
                return Task.CompletedTask;
            }, token);
            await SaveThroughShortcut(window, document, document.Mod!, token);
            EditorDocument saved = new(document.Field, document.Mod);
            Assert.Equal("Hoi{End}", saved.Patch.Dialogue[key]["nl"]);
            Assert.Equal("Olá{Line}Mundo{End}", saved.Patch.Dialogue[key]["pt-BR"]);
            Assert.Equal("Hello{End}", saved.Patch.Dialogue[key]["en"]);
            Assert.Equal("Unrelated{End}", saved.Patch.Dialogue["another"]["en"]);
        });
    }

    [Fact]
    public async Task PendingNpcReplyFollowsSelectionSaveTestAndCloseWithoutApply()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            EditorMod mod = document.Mod!;
            document.SetNpc(EditorDialogueTests.Guide("first") with { Handlers = [] });
            document.SetNpc(EditorDialogueTests.Guide("second") with { Handlers = [] });
            await Invoke(window, "SelectAuthoredActorAsync", [mod.Id, "first"]);
            await SaveThroughShortcut(window, document, mod, token);
            ControlIn<TextBox>(window, "NpcQuickTalk").Text = "Switch";
            Assert.True(Member<Button>(window, "unsavedFields")!.IsVisible);

            Button objects = Member<Button>(window, "objectButton")!;
            objects.Flyout!.ShowAt(objects);
            ListBox picker = Member<ListBox>(window, "objectPicker")!;
            await Until(() => picker.IsEffectivelyVisible, token, "open object picker");
            picker.SelectedItem = Assert.Single(picker.Items, item => item?.GetType().GetProperty("Name")?.GetValue(item) as string == "second");
            picker.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            await Until(() => !Member<bool>(window, "operationRunning"), token, "change NPC");
            Assert.Equal("Switch", document.QuickTalk(document.Npcs.Single(actor => actor.Name == "first"))?.Text);
            Assert.True(string.IsNullOrEmpty(ControlIn<TextBox>(window, "NpcQuickTalk").Text));

            ControlIn<TextBox>(window, "NpcQuickTalk").Text = "Save";
            await SaveThroughShortcut(window, document, mod, token);
            Assert.Equal("Save{End}", new EditorDocument(document.Field, mod).Patch.Dialogue["second-talk"]["en"]);
            ControlIn<TextBox>(window, "NpcQuickTalk").Text = "Test";
            Member<Button>(window, "play")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => window.OwnedWindows.Count > 0 || !Member<bool>(window, "operationRunning"), token, "test inputs");
            Assert.Equal("Test{End}", document.Patch.Dialogue["second-talk"]["en"]);
            foreach (Window dialog in window.OwnedWindows.ToArray())
            {
                dialog.Close(false);
            }
            await Until(() => !Member<bool>(window, "operationRunning"), token, "cancel test");
            await SaveThroughShortcut(window, document, mod, token);
            ControlIn<TextBox>(window, "NpcQuickTalk").Text = "Close";
            window.Close();
            await Until(() => window.OwnedWindows.Count == 1, token, "offer to save pending reply");
            Window confirmation = Assert.Single(window.OwnedWindows);
            Assert.Equal("Unsaved work", confirmation.Title);
            ClickQuestButton(confirmation, "Save all");
            await Until(() => !window.IsVisible, token, "close after saving");
            Assert.Equal("Close{End}", new EditorDocument(document.Field, mod).Patch.Dialogue["second-talk"]["en"]);
        });
    }

    [Fact]
    public async Task SharedNpcReplyCanBeCopiedAndUnusedTranslationsCanBeFoundAndRemoved()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            document.SetDialogueBank("hello", new Dictionary<string, string> { ["en"] = "One", ["de"] = "Eins" });
            document.SetDialogueBank("spare", new Dictionary<string, string> { ["en"] = "Unused" });
            document.SetNpc(EditorDialogueTests.Guide("first"));
            document.SetNpc(EditorDialogueTests.Guide("second"));
            await Invoke(window, "SelectAuthoredActorAsync", [document.Mod!.Id, "first"]);
            ControlIn<TextBox>(window, "NpcQuickTalk").Text = "Own";
            await Dialog(window, "Apply shared reply", () =>
            {
                ControlIn<Button>(window, "ApplyNpcQuickTalk").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return Until(() => !Member<bool>(window, "operationRunning"), token, "apply shared reply");
            }, form =>
            {
                Assert.Equal(0, ControlIn<ComboBox>(form, "NpcReplyScope").SelectedIndex);
                Assert.Contains(form.GetLogicalDescendants().OfType<TextBlock>(), item => item.Text?.Contains("second/talk", StringComparison.Ordinal) == true);
                return Task.CompletedTask;
            }, token);
            Assert.Equal("Own{End}", document.Patch.Dialogue["first-talk"]["en"]);
            Assert.Equal("Eins{End}", document.Patch.Dialogue["first-talk"]["de"]);
            Assert.Equal("One{End}", document.Patch.Dialogue["hello"]["en"]);

            MenuClick(window, "Mod dialogue…");
            await Until(() => window.OwnedWindows.Count == 1, token, "open dialogue bank");
            Window bank = Assert.Single(window.OwnedWindows);
            TextBox search = ControlIn<TextBox>(bank, "DialogueSearch");
            ListBox keys = ControlIn<ListBox>(bank, "DialogueKeys");
            search.Text = "second";
            await Until(() => keys.ItemCount == 2, token, "search by NPC use");
            Assert.Contains("hello", keys.SelectedItem?.ToString());
            search.Text = "";
            ControlIn<CheckBox>(bank, "UnusedDialogue").IsChecked = true;
            await Until(() => keys.SelectedItem?.ToString()?.Contains("spare", StringComparison.Ordinal) == true, token, "show only unused keys");
            ClickQuestButton(bank, "OK");
            await Until(() => window.OwnedWindows.Any(dialog => dialog != bank), token, "edit unused dialogue");
            Window edit = Assert.Single(window.OwnedWindows);
            ControlIn<CheckBox>(edit, "RemoveDialogue").IsChecked = true;
            ClickQuestButton(edit, "OK");
            await Until(() => !Member<bool>(window, "operationRunning"), token, "remove unused key");
            Assert.False(document.Patch.Dialogue.ContainsKey("spare"));
            Assert.Equal(2, document.Patch.Dialogue.Count);
            await SaveThroughShortcut(window, document, document.Mod!, token);
        });
    }
}
