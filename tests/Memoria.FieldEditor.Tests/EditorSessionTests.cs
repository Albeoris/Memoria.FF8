using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public void SearchCountsNonOverlappingMatchesAndWrapsAtSelectionBoundaries()
    {
        const string text = "abc ABC abc";
        Assert.Null(EditorSourceMatch.Find(text, "", 0, false));
        Assert.Null(EditorSourceMatch.Find(text, "missing", 0, true));
        Assert.Equal(new EditorSourceMatch(4, 2, 3, false), EditorSourceMatch.Find(text, "abc", 3, false));
        Assert.Equal(new EditorSourceMatch(4, 2, 3, false), EditorSourceMatch.Find(text, "abc", 8, true));
        Assert.Equal(new EditorSourceMatch(8, 3, 3, true), EditorSourceMatch.Find(text, "abc", 0, true));
        Assert.Equal(new EditorSourceMatch(0, 1, 3, true), EditorSourceMatch.Find(text, "abc", text.Length, false));
        Assert.Equal(new EditorSourceMatch(0, 1, 1, true), EditorSourceMatch.Find("aaa", "aa", 2, false));
    }

    [Fact]
    public async Task TestSessionResetDiscardsCopiedSaveLanguageAndInputDecisions()
    {
        EditorTestSession session = new();
        EditorDependency[] inputs = [new("memory", 434, 1)];
        string original = Path.GetTempFileName();
        try
        {
            EditorTestProfile profile = new(Guid.NewGuid(), "Original", 226, original);
            session.Remember(await session.CaptureAsync(226, profile, "fr", CancellationToken.None));
            string copy = Assert.IsType<string>(session.Repeat(226)?.SnapshotPath);
            Assert.True(File.Exists(copy));
            Assert.Null(session.Repeat(219));
            session.Approve(226, profile, inputs);
            Assert.False(session.Approved(219, profile, inputs));
            await session.ResetAsync();
            Assert.Null(session.Repeat(226));
            Assert.False(session.Approved(226, profile, inputs));
            Assert.False(File.Exists(copy));
            Assert.True(File.Exists(original));
            EditorTestStart next = session.Repeat(226) ?? await session.CaptureAsync(226, null, null, CancellationToken.None);
            Assert.Equal(new EditorTestStart(226, null, null, null), next);
        }
        finally
        {
            await session.ResetAsync();
            File.Delete(original);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PackageChangeInvalidatesThePreviousTestEvenOnTheSameField(bool copy)
    {
        await QuestDialogSession(false, async (window, current, token) =>
        {
            EditorTestSession session = Member<EditorTestSession>(window, "testSession")!;
            string snapshot = Path.Combine(Directory.GetParent(current.Mod!.Directory)!.FullName, "start");
            File.WriteAllText(snapshot, "previous");
            EditorTestProfile profile = new(Guid.NewGuid(), "Original", current.Field.Id, snapshot);
            Field("profiles").SetValue(window, new[] { profile });
            Field("testContentLanguage").SetValue(window, "fr");
            await Invoke(window, "SelectProfileAsync", [profile]);
            EditorTestStart start = await session.CaptureAsync(current.Field.Id, profile, "fr", token);
            session.Remember(start);
            EditorDependency[] inputs = [new("memory", 434, 1)];
            session.Approve(current.Field.Id, profile, inputs);
            Assert.True(session.Approved(current.Field.Id, profile, inputs));
            Assert.True(File.Exists(session.Repeat(current.Field.Id)?.SnapshotPath));
            if (copy)
            {
                string root = Path.Combine(Directory.GetParent(current.Mod.Directory)!.FullName, "copy");
                await Invoke(window, "CopyModToAsync", [current.Mod, root]);
            }
            else
            {
                ListBox picker = Member<ListBox>(window, "fields")!;
                picker.SelectedItem = ItemWithId(picker.Items, 219);
                await NewModFromMenu(window, "another", "Another", token);
                Assert.Null(Member<string>(window, "testContentLanguage"));
                Assert.Equal("Default field entry", ToolTip.GetTip(Member<Button>(window, "testOptions")!));
            }
            Assert.Equal(current.Field.Id, Member<EditorDocument>(window, "document")!.Field.Id);
            Assert.Null(session.Repeat(current.Field.Id));
            Assert.False(session.Approved(current.Field.Id, profile, inputs));
            Assert.False(File.Exists(start.SnapshotPath));
            Assert.True(File.Exists(snapshot));
        });
    }

    [Fact]
    public async Task NpcSubroutineCanOnlyBeChosenForNamedCalls()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            FieldScriptActor guide = new() { Name = "guide", Model = new() { ModelId = 0 }, Placement = new() { Triangle = 186, X = 1234, Y = 76, Z = -242 } };
            document.SetNpc(guide);
            await Dialog(window, "EditNpcHandlerAsync", [document, guide, null, FieldScriptActorEvent.Talk], form =>
            {
                Assert.False(form.GetLogicalDescendants().OfType<CheckBox>().Single().IsEnabled);
                ControlIn<TextBox>(form, "NpcHandlerActions").Text = "wait 1";
                return Task.CompletedTask;
            }, token);
            FieldScriptActor actor = Assert.Single(document.Npcs);
            Assert.False(Assert.Single(actor.Handlers).Subroutine);
            await Dialog(window, "EditNpcHandlerAsync", [document, actor, null, null], form =>
            {
                ComboBox trigger = ControlIn<ComboBox>(form, "NpcTrigger");
                CheckBox shared = ControlIn<CheckBox>(form, "NpcSubroutine");
                Assert.True(shared.IsEnabled);
                shared.IsChecked = true;
                trigger.SelectedIndex = 4;
                Assert.False(shared.IsEnabled);
                Assert.False(shared.IsChecked);
                trigger.SelectedIndex = 0;
                Assert.True(shared.IsEnabled);
                Assert.False(shared.IsChecked);
                shared.IsChecked = true;
                ControlIn<TextBox>(form, "NpcHandlerName").Text = "greet";
                ControlIn<TextBox>(form, "NpcHandlerActions").Text = "wait 1";
                return Task.CompletedTask;
            }, token);
            Assert.True(Assert.Single(document.Npcs).Handlers.Single(item => item.Name == "greet").Subroutine);
            document.Save();
        });
    }

    [Fact]
    public async Task SourceSearchStaysOpenAndCyclesBothWaysFromKeyboardAndButtons()
    {
        await QuestDialogSession(false, async (window, document, token) =>
        {
            await Invoke(window, "OpenCodeAsync", [document.Field.Handlers[60], 549, null]);
            TextBox source = Member<TextBox>(window, "sourceEditor")!;
            source.Text = "first key\nKEY\nkey";
            source.CaretIndex = 0;
            PressKey(source, Key.F, KeyModifiers.Control);
            TextBox search = Member<TextBox>(window, "codeSearch")!;
            await Until(() => search.IsFocused, token, "focus query");
            search.Text = "key";
            PressKey(search, Key.Enter);
            Assert.True(search.IsEffectivelyVisible);
            Assert.Equal(6, source.SelectionStart);
            TextBlock result = ControlIn<TextBlock>(window, "SourceSearchResult");
            Assert.Equal("1 / 3", result.Text);
            ClickQuestButton(window, "Next");
            Assert.Equal("KEY", source.SelectedText);
            PressKey(search, Key.F3);
            Assert.Equal("3 / 3", result.Text);
            PressKey(search, Key.F3);
            Assert.StartsWith("1 / 3", result.Text, StringComparison.Ordinal);
            Assert.Contains("start", result.Text, StringComparison.Ordinal);
            ClickQuestButton(window, "Previous");
            Assert.Contains("end", result.Text, StringComparison.Ordinal);
            PressKey(search, Key.Enter, KeyModifiers.Shift);
            Assert.Equal("2 / 3", result.Text);
            PressKey(search, Key.Escape);
            Assert.False(search.IsEffectivelyVisible);
            PressKey(source, Key.F3, KeyModifiers.Shift);
            Assert.Equal("1 / 3", result.Text);
            search.Text = "missing";
            PressKey(search, Key.Enter);
            Assert.Equal("No matches", result.Text);
            await Invoke(window, "RestoreSourceAsync", []);
        });

        static void PressKey(TextBox input, Key key, KeyModifiers modifiers = KeyModifiers.None)
        {
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
        }
    }
}
