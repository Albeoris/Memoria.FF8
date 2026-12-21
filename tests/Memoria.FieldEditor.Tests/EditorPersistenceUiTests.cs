using System.Runtime.ExceptionServices;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public async Task BrokenProfilesLeaveTheEditorOpenWithTheDefaultEntryAndAWritableProject()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-editor-profile-tests-");
        try
        {
            string path = Path.Combine(temp.CreateSubdirectory("field-editor").FullName, "test-profiles.json");
            File.WriteAllText(path, "{");
            using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(30));
            using HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
            ExceptionDispatchInfo? failure = await session.Dispatch<ExceptionDispatchInfo?>(async () =>
            {
                EditorWindow window = new(new(null, null, null, null, null, null, temp.FullName, "en"), new EditorProfiles(temp.FullName));
                window.Show();
                try
                {
                    await Until(() => window.GetLogicalDescendants().OfType<TextBlock>().Any(label => label.Text == "Choose an installed FFVIII game folder."), deadline.Token, "open without profiles");
                    Assert.Contains("test-profiles.json", ControlIn<TextBox>(window, "EditorError").Text);
                    MenuFlyout menu = Assert.IsType<MenuFlyout>(ControlIn<Button>(window, "TestOptions").Flyout);
                    Assert.Contains(menu.Items.OfType<MenuItem>(), item => item.Header?.ToString()?.Contains("Default field entry", StringComparison.Ordinal) == true);
                    Assert.False(Assert.Single(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, "Manage profiles…")).IsEnabled);
                    EditorMod mod = await NewModFromMenu(window, "profile-check", "Profile check", deadline.Token);
                    Assert.Equal(mod.Id, EditorMod.Open(mod.Directory).Id);
                    Assert.Equal("{", File.ReadAllText(path));
                    return null;
                }
                catch (Exception exception)
                {
                    return ExceptionDispatchInfo.Capture(exception);
                }
                finally
                {
                    window.Close();
                }
            }, deadline.Token);
            failure?.Throw();
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SaveShortcutAndSaveAllRefuseAReplacedDescriptorAndPreserveBothDrafts()
    {
        await QuestDialogSession(false, async (window, current, token) =>
        {
            EditorMod mod = current.Mod!;
            await SelectFieldFromMenu(window, 219, token);
            EditorDocument second = window.Project.Current!;
            current.SetPresentation(11, new() { ObjectId = 11, Model = new() { FieldId = 226, ModelId = 1 } });
            second.SetDialogueBank("line", new Dictionary<string, string> { ["en"] = "Second" });
            await Invoke(window, "DraftChangedAsync", []);
            string descriptor = Path.Combine(mod.Directory, NativeModDescriptor.FileName);
            byte[] original = File.ReadAllBytes(descriptor);
            foreach (bool all in new[] { false, true })
            {
                string replacement = all ? "replacement-all" : "replacement-one";
                File.WriteAllBytes(descriptor, EditorMod.Descriptor(replacement, "Replacement"));
                if (all)
                {
                    MenuClick(window, "Save all");
                }
                else
                {
                    window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.S, KeyModifiers = KeyModifiers.Control });
                }
                await Until(() => !Member<bool>(window, "operationRunning"), token, "refuse save");
                Assert.Contains(replacement, ControlIn<TextBox>(window, "EditorError").Text);
                Assert.True(current.IsDirty);
                Assert.True(second.IsDirty);
                Assert.Empty(Directory.GetDirectories(mod.Directory));
            }
            File.WriteAllBytes(descriptor, original);
            MenuClick(window, "Save all");
            await Until(() => !Member<bool>(window, "operationRunning"), token, "save recovered package");
            Assert.NotNull(new EditorDocument(current.Field, mod).Presentation.Actor(11));
            Assert.Contains("Second", new EditorDocument(second.Field, mod).Patch.Dialogue["line"]["en"]);
        });
    }

    [Fact]
    public async Task InvalidPeerScriptDoesNotOfferFreshEntryForAnExactProfile()
    {
        await QuestDialogSession(true, async (window, field, token) =>
        {
            EditorMod mod = await NewModFromMenu(window, "bad-peer", "Bad peer", token);
            EditorDocument origin = new(field.Field, mod);
            window.Project.Select(origin);
            using GameAssets assets = new(Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR")!);
            EditorField peer = new(assets, 219);
            EditorDocument valid = new(peer, mod);
            valid.Declare(new("stage", Memoria.FF8.Runtime.FieldScriptVariableScope.Global));
            valid.Save();
            var invalid = valid.Patch with { Variables = [valid.Patch.Variables[0], valid.Patch.Variables[0]] };
            File.WriteAllBytes(mod.DocumentPath(peer.Name), System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(invalid, FieldScriptMods.JsonOptions));
            EditorDocument broken = new(peer, mod);
            window.Project.Track(broken);
            InvalidDataException failure = Assert.Throws<InvalidDataException>(() => broken.Compile());
            EditorTestSession session = Member<EditorTestSession>(window, "testSession")!;
            EditorTestProfile profile = new(Guid.NewGuid(), "Exact", field.Field.Id, "entry.ff8save");
            session.Remember(new(field.Field.Id, profile, profile.SnapshotPath, null));
            MenuClick(window, "Repeat from the same start");
            await Until(() => window.OwnedWindows.Count != 0 || !Member<bool>(window, "operationRunning"), token, "input prompt or compiler error");
            if (window.OwnedWindows.Count > 0)
            {
                Window inputs = Assert.Single(window.OwnedWindows);
                Assert.Equal("Confirm test inputs", inputs.Title);
                Assert.Single(inputs.GetLogicalDescendants().OfType<ComboBox>()).SelectedIndex = 1;
                await Accept(inputs, token);
            }
            await Until(() => window.OwnedWindows.Count != 0 || !Member<bool>(window, "operationRunning"), token, "compile peer");
            Assert.Empty(window.OwnedWindows);
            Assert.Contains(failure.Message, ControlIn<TextBox>(window, "EditorError").Text);
        });
    }

    [Fact]
    public async Task TestPreviewAndTransferRefuseStaleDestinationAndReloadKeepsTheOriginDraft()
    {
        await QuestDialogSession(true, async (window, field, token) =>
        {
            EditorMod mod = await NewModFromMenu(window, "transfer-check", "Transfer check", token);
            EditorDocument origin = new(field.Field, mod);
            window.Project.Select(origin);
            using GameAssets assets = new(Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR")!);
            EditorDocument destination = new(new EditorField(assets, 219), mod);
            window.Project.Track(destination);
            origin.SetDialogueBank("line", new Dictionary<string, string> { ["en"] = "Draft" });
            EditorDocument other = new(destination.Field, mod);
            other.SetDialogueBank("arrival", new Dictionary<string, string> { ["en"] = "External" });
            other.Save();
            string filename = destination.Field.Name + ".json";
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F5 });
            await Until(() => window.OwnedWindows.Count != 0 || !Member<bool>(window, "operationRunning"), token, "test inputs or conflict");
            if (window.OwnedWindows.Count != 0)
            {
                Window inputs = Assert.Single(window.OwnedWindows);
                Assert.Equal("Confirm test inputs", inputs.Title);
                Assert.Single(inputs.GetLogicalDescendants().OfType<ComboBox>()).SelectedIndex = 1;
                await Accept(inputs, token);
            }
            await Until(() => !Member<bool>(window, "operationRunning"), token, "refuse stale test");
            Assert.Contains(filename, ControlIn<TextBox>(window, "EditorError").Text);
            ClickQuestButton(window, "Dismiss");
            MenuClick(window, "Reload scene");
            await Until(() => !Member<bool>(window, "operationRunning"), token, "refuse stale preview");
            Assert.Contains(filename, ControlIn<TextBox>(window, "EditorError").Text);

            TextBox body = new() { Text = "" };
            Task transfer = Invoke(window, "ComposeTransferAsync", [origin, body]);
            await Until(() => window.OwnedWindows.Count == 1, token, "destination chooser");
            Window chooser = Assert.Single(window.OwnedWindows);
            ListBox choices = ControlIn<ListBox>(chooser, "TransferFields");
            TextBox search = ControlIn<TextBox>(chooser, "TransferSearch");
            choices.SelectedItem = ItemWithId(choices.Items, destination.Field.Id);
            search.Text = origin.Field.Name;
            await Until(() => choices.Items.Count == 1, token, "exclude destination");
            Assert.Null(choices.SelectedItem);
            search.Text = "";
            await Until(() => choices.Items.Count > 1, token, "restore destination");
            Assert.Equal(ItemWithId(choices.Items, destination.Field.Id), choices.SelectedItem);
            search.Text = destination.Field.Name;
            await Until(() => choices.Items.Count == 1, token, "select destination");
            await Accept(chooser, token);
            await Until(() => window.OwnedWindows.Count == 1, token, "arrival preview");
            Window preview = Assert.Single(window.OwnedWindows);
            await Until(() => preview.GetLogicalDescendants().OfType<TextBlock>().Any(label => label.Text?.Contains(filename, StringComparison.Ordinal) == true), token, "reject stale arrival");
            Assert.Empty(ControlIn<EditorViewport>(preview, "TransferPreview").Walkmesh);
            preview.Close(false);
            await transfer;
            Assert.Equal("", body.Text);
            MenuClick(window, "Reload clean fields");
            // Reload starts a new game process. Use the session deadline, not the control polling limit.
            while (Member<bool>(window, "operationRunning"))
            {
                await Task.Delay(25, token);
            }
            Assert.Equal(origin.Field.Id, Member<Memoria.FF8.Platform.FieldEditing.FieldEditorScene>(window, "inspected")?.FieldId);
            Assert.Same(origin, window.Project.Current);
            Assert.True(origin.IsDirty);
            Assert.Contains("External", window.Project.Fields[219].Patch.Dialogue["arrival"]["en"]);
            Assert.False(File.Exists(mod.DocumentPath(origin.Field.Name)));
            origin.Undo();
        });
    }
}
