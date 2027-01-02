using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Interactivity;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public void ShortcutsAndControlsShareAvailabilityDuringWorkAndPlay()
    {
        EditorCommands router = new();
        bool available = false;
        router.Register(Save, () => available, false, new(Key.S, KeyModifiers.Control));
        router.Register(Stop, null, true, new(Key.F5, KeyModifiers.Shift));
        Func<Task> save = Assert.IsType<Func<Task>>(router.Shortcut(Key.S, KeyModifiers.Control));
        Assert.False(router.CanExecute(save, true, false));
        available = true;
        Assert.False(router.CanExecute(save, false, false));
        Assert.False(router.CanExecute(save, true, true));
        Assert.True(router.CanExecute(save, true, false));
        Assert.True(router.CanExecute(Stop, true, true));
        Assert.False(router.CanExecute(Stop, false, true));
        Assert.Null(router.Shortcut(Key.S, KeyModifiers.Alt | KeyModifiers.Control));

        static Task Save() => Task.CompletedTask;
        static Task Stop() => Task.CompletedTask;
    }

    [Fact]
    public async Task BusyWindowBlocksFieldChangesAndAllSaveRoutesUntilTheDialogCloses()
    {
        await QuestDialogSession(false, async (window, current, token) =>
        {
            current.SetDialogueBank("line", new Dictionary<string, string> { ["en"] = "Draft" });
            await Invoke(window, "DraftChangedAsync", []);
            Button save = Member<Button>(window, "unsavedFields")!;
            Assert.True(save.IsEnabled);
            MenuClick(window, "Field script resource…");
            await Until(() => window.OwnedWindows.Count == 1, token, "resource dialog");
            Assert.False(save.IsEnabled);
            Assert.False(Member<ListBox>(window, "navigation")!.IsEnabled);
            Assert.False(Member<ComboBox>(window, "previewMode")!.IsEnabled);
            Assert.False(Member<ComboBox>(window, "sourceMode")!.IsEnabled);
            MenuClick(window, "Save all");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.S, KeyModifiers = KeyModifiers.Control });
            Assert.True(current.IsDirty);
            Assert.False(File.Exists(current.Mod!.DocumentPath(current.Field.Name)));
            Assert.Single(window.OwnedWindows).Close(false);
            await Until(() => save.IsEnabled, token, "save reenabled");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => !current.IsDirty && !save.IsVisible, token, "save all fields");
            Assert.Equal("Draft{End}", new EditorDocument(current.Field, current.Mod).Patch.Dialogue["line"]["en"]);
        });
    }

    [Fact]
    public async Task HistoryFollowsFocusInCodeQuickReplyAndViewport()
    {
        await QuestDialogSession(false, async (window, current, token) =>
        {
            current.SetNpc(EditorDialogueTests.Guide("first") with { Handlers = [] });
            await Invoke(window, "SelectAuthoredActorAsync", [current.Mod!.Id, "first"]);
            await CheckText(ControlIn<TextBox>(window, "NpcQuickTalk"));
            Assert.True(string.IsNullOrEmpty(current.QuickTalk(Assert.Single(current.Npcs))?.Text));
            EditorViewport viewport = Member<EditorViewport>(window, "viewport")!;
            Assert.True(viewport.Focus());
            Shortcut(viewport, Key.Z);
            await Idle();
            Assert.Empty(current.Npcs);
            MenuClick(window, "Redo");
            await Idle();
            Assert.Single(current.Npcs);
            ButtonClick("Undo");
            await Idle();
            Assert.Empty(current.Npcs);
            Shortcut(viewport, Key.Y);
            await Idle();
            Assert.Single(current.Npcs);
            await Invoke(window, "OpenCodeAsync", [current.Field.Handlers[60], 549, null]);
            await CheckText(Member<TextBox>(window, "sourceEditor")!);
            Assert.Single(current.Npcs);
            current.Save();

            async Task CheckText(TextBox editor)
            {
                Assert.True(editor.Focus());
                string original = editor.Text ?? "";
                editor.CaretIndex = original.Length;
                editor.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "abc" });
                string edited = editor.Text!;
                Assert.EndsWith("abc", edited);
                Assert.True(editor.IsFocused);
                Assert.True(editor.CanUndo);
                MenuClick(window, "Undo");
                Assert.Equal(original, editor.Text ?? "");
                ButtonClick("Redo");
                Assert.Equal(edited, editor.Text);
                Shortcut(editor, Key.Z);
                Assert.Equal(original, editor.Text ?? "");
                Shortcut(editor, Key.Z, KeyModifiers.Control | KeyModifiers.Shift);
                Assert.Equal(edited, editor.Text);
                ButtonClick("Undo");
                Assert.Equal(original, editor.Text ?? "");
                await Idle();
                Assert.Single(current.Npcs);
            }

            Task Idle() => Until(() => !Member<bool>(window, "operationRunning"), token, "history command");

            void ButtonClick(string name)
            {
                Control content = Assert.IsAssignableFrom<Control>(Member<Flyout>(window, "changesMenu")!.Content);
                Button button = content.GetLogicalDescendants().OfType<Button>().Single(item => Equals(item.Content, name));
                Assert.True(button.IsEnabled);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }

            static void Shortcut(Control control, Key key, KeyModifiers modifiers = KeyModifiers.Control)
            {
                KeyEventArgs args = new() { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers };
                control.RaiseEvent(args);
                Assert.True(args.Handled);
            }
        });
    }
}
