using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public async Task SourceNavigationTracksOriginalAndInsertedCommandsInBothDirections()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            EditorHandler owner = document.Field.Handlers[60];
            const string episode = "wait 31\n# Repeat\nwait 31\nwait 32";
            document.SetEpisode(owner, 558, 0, "Delays", EditorSceneActions.Parse(episode), authoringSource: episode);
            EditorSourceMap map = EditorSourceMap.Read(document, false, out string code);
            int second = map.Offset(558, true, 2)!.Value;
            Assert.StartsWith("field.Wait(", code[second..], StringComparison.Ordinal);
            Assert.Equal(2, map.Target(second)?.Line);
            Assert.Equal(558, map.Target(map.Offset(558)!.Value)?.Operation);
            EditorSite destination = document.Field.Sites.Single(site => site.Kind == EditorSiteKind.Move && site.Operation == 647);
            EditorHandler other = document.Field.Handlers[destination.ScriptPointer];
            int relocated = map.Offset(647)!.Value;
            Assert.Equal(647, map.Target(relocated)?.Operation);
            Assert.Equal(other.Pointer.Index, map.Target(relocated)?.Script);

            await Invoke(window, "OpenCodeAsync", [other, 647, destination]);
            TextBox source = Member<TextBox>(window, "sourceEditor")!;
            Assert.Contains("MoveTo", source.SelectedText, StringComparison.Ordinal);
            SelectAt(source, second);
            MenuClick(window, "Show selection in cutscene");
            await Ready();
            Assert.Equal("Delays", Member<ListBox>(window, "sceneEntries")!.SelectedItem?.ToString());
            Button jump = Assert.Single(Member<StackPanel>(window, "sceneInspector")!.GetLogicalDescendants().OfType<Button>(), item => Equals(item.Content, "Code"));
            jump.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Ready();
            Assert.InRange(second, source.SelectionStart, source.SelectionEnd);
            const string note = "// A comment before the selected command\n";
            source.Text = note + source.Text;
            SelectAt(source, relocated + note.Length);
            MenuClick(window, "Show selection on field");
            await Ready();
            Assert.Equal(other, Member<EditorHandler>(window, "handler"));
            Assert.Equal(destination, Member<EditorSite>(window, "site"));

            Field("questionAfter").SetValue(window, true);
            await Invoke(window, "SelectHitAsync", [document, new FieldEditorPick(other.ObjectId, null, null)]);
            Assert.False(Member<bool>(window, "questionAfter"));
            EditorSite? leftClick = Member<EditorSite>(window, "site");
            Field("questionAfter").SetValue(window, true);
            window.ActorMenuItem(document, other.ObjectId).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Ready();
            Assert.Equal(leftClick, Member<EditorSite>(window, "site"));
            Assert.False(Member<bool>(window, "questionAfter"));
            Assert.True(Member<bool>(window, "sourceNavigationPending"));
            document.Save();

            Task Ready() => Until(() => !Member<bool>(window, "operationRunning"), token, "source navigation");
        });
    }

    [Fact]
    public async Task InvalidSourceStaysAvailableAfterFailedFieldSwitchAndCanBeAppliedOrDiscarded()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            await Invoke(window, "OpenCodeAsync", [document.Field.Handlers[60], 549, null]);
            TextBox source = Member<TextBox>(window, "sourceEditor")!;
            string valid = source.Text!;
            source.Text = valid + "\nBAD_CODE";
            await Switch("Cancel");
            Assert.EndsWith("BAD_CODE", source.Text, StringComparison.Ordinal);
            await Switch("Apply and continue");
            Assert.Same(document, Member<EditorDocument>(window, "document"));
            Assert.EndsWith("BAD_CODE", source.Text, StringComparison.Ordinal);
            Border errors = Member<Border>(window, "errorPanel")!;
            Assert.True(errors.IsVisible);
            Assert.False(string.IsNullOrEmpty(Member<TextBox>(window, "errorMessage")!.Text));
            SelectAt(source, 0);
            Member<Button>(window, "errorTarget")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Ready();
            Assert.Contains("BAD_CODE", source.SelectedText, StringComparison.Ordinal);
            Assert.True(errors.IsVisible);
            ClickQuestButton(window, "Dismiss");
            Assert.False(errors.IsVisible);
            await Switch("Discard text");
            Assert.Equal(219, Member<EditorDocument>(window, "document")!.Field.Id);
            await SelectFieldFromMenu(window, 226, token);
            Assert.Equal(valid, source.Text);
            source.Text = valid.Replace("MoveTo(x: Negate(", "MoveTo(x: Negate(1", StringComparison.Ordinal);
            Assert.NotEqual(valid, source.Text);
            await Switch("Apply and continue");
            Assert.Equal(219, Member<EditorDocument>(window, "document")!.Field.Id);
            Assert.True(document.IsDirty);
            document.Save();

            async Task Switch(string button)
            {
                MenuClick(window, "Open field…");
                ListBox fields = Member<ListBox>(window, "fields")!;
                await Until(() => fields.IsEffectivelyVisible && !Member<bool>(window, "operationRunning"), token, "field picker");
                fields.SelectedItem = ItemWithId(fields.Items, 219);
                fields.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                await Until(() => window.OwnedWindows.Count == 1, token, "pending source prompt");
                Window prompt = Assert.Single(window.OwnedWindows);
                Assert.Equal("Apply and continue", prompt.GetLogicalDescendants().OfType<Button>().Single(item => item.IsDefault).Content);
                ClickQuestButton(prompt, button);
                await Ready();
            }

            Task Ready() => Until(() => !Member<bool>(window, "operationRunning"), token, "source command");
        });
    }

    private static void SelectAt(TextBox source, int index)
    {
        source.CaretIndex = index;
        source.SelectionStart = index;
        source.SelectionEnd = index;
    }
}
