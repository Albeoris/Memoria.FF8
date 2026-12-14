using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Memoria.FF8.Assets;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public async Task ComposerKeepsSelectedRangeAndSaveAllPublishesBothFieldsFromEveryEntryPoint()
    {
        string? install = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(install is not null && File.Exists(Path.Combine(install, "FF8_EN.exe")), "Set MEMORIA_FF8_GAME_DIR to installed Classic English FFVIII resources.");
        using CancellationTokenSource deadline = new(TimeSpan.FromMinutes(2));
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-editor-save-");
        try
        {
            using HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
            await session.Dispatch<bool>(async () =>
            {
                EditorWindow window = new(new(install, null, "en", null, null, null, temp.FullName, "en"), new EditorProfiles(temp.FullName));
                window.Show();
                try
                {
                    await Until(() => Member<GameAssets>(window, "assets") is not null && !Member<bool>(window, "operationRunning"), deadline.Token, "open field catalog");
                    EditorMod mod = await NewModFromMenu(window, "package-ui", "Save fields", deadline.Token);
                    await SelectFieldFromMenu(window, 226, deadline.Token);
                    EditorDocument first = Member<EditorDocument>(window, "document")!;
                    EditorHandler owner = first.Field.Handlers[60];
                    EditorSceneStep[] steps = first.Field.ReadSceneSteps(owner, owner.Script.Start + 1).Where(step => first.Field.IsAuthoringSpan(owner, step.Start, 0)).ToArray();
                    await OpenComposerFromScene(window, owner, async composer =>
                    {
                        ControlIn<TextBox>(composer, "SceneTitle").Text = "Pause here";
                        ComboBox anchor = ControlIn<ComboBox>(composer, "SceneAnchorAction");
                        ComboBox mode = ControlIn<ComboBox>(composer, "SceneInsertionMode");
                        TextBox address = ControlIn<TextBox>(composer, "SceneAnchor");
                        TextBox span = ControlIn<TextBox>(composer, "SceneSpan");
                        mode.SelectedIndex = 1;
                        int index = Array.FindIndex(steps, step => step.Operation - step.Start != steps[0].Operation - steps[0].Start);
                        Assert.True(index > 0);
                        anchor.SelectedIndex = index;
                        Assert.Equal(Number(steps[index].Start), address.Text);
                        Assert.Equal(Number(steps[index].Operation - steps[index].Start + 1), span.Text);
                        mode.SelectedIndex = 2;
                        Assert.Equal(Number(steps[index].Operation + 1), address.Text);
                        Assert.Equal("0", span.Text);
                        mode.SelectedIndex = 0;
                        Assert.Equal(Number(steps[index].Start), address.Text);
                        ClickNamed(composer, "Insert action…");
                        await Until(() => composer.OwnedWindows.Count == 1, deadline.Token, "open nested action");
                        Window action = Assert.Single(composer.OwnedWindows);
                        action.GetLogicalDescendants().OfType<ComboBox>().First().SelectedIndex = 3;
                        ClickNamed(action, "OK");
                        await Until(() => ControlIn<TextBox>(composer, "SceneActions").Text!.Contains("wait", StringComparison.Ordinal), deadline.Token, "insert wait");
                    }, deadline.Token);
                    Assert.Equal("Pause here", Assert.Single(first.ActiveEdits).Title);
                    await SelectFieldFromMenu(window, 219, deadline.Token);
                    EditorDocument second = Member<EditorDocument>(window, "document")!;
                    Button indicator = ControlIn<Button>(window, "UnsavedFields");
                    foreach (string route in new[] { "shortcut", "menu", "indicator", "close" })
                    {
                        foreach (EditorDocument item in new[] { first, second })
                        {
                            item.SetDialogueBank("line", new Dictionary<string, string> { ["en"] = route });
                        }
                        await Invoke(window, "DraftChangedAsync", []);
                        Assert.Equal("Save all (2)", indicator.Content);
                        if (route == "shortcut")
                        {
                            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.S, KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift });
                        }
                        else if (route == "menu")
                        {
                            MenuClick(window, "Save all");
                        }
                        else if (route == "indicator")
                        {
                            indicator.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        }
                        else
                        {
                            window.Close();
                            await Until(() => window.OwnedWindows.Count == 1, deadline.Token, "save before closing");
                            Window prompt = Assert.Single(window.OwnedWindows);
                            string message = string.Join(" ", prompt.GetLogicalDescendants().OfType<TextBlock>().Select(block => block.Text));
                            Assert.Contains(first.Field.Name, message);
                            Assert.Contains(second.Field.Name, message);
                            ClickNamed(prompt, "Save all");
                        }
                        await Until(() => !Member<bool>(window, "operationRunning") && !first.IsDirty && !second.IsDirty, deadline.Token, route);
                        foreach (EditorDocument item in new[] { first, second })
                        {
                            Assert.Contains(route, new EditorDocument(item.Field, mod).Patch.Dialogue["line"]["en"]);
                        }
                        if (route == "shortcut")
                        {
                            MenuClick(window, "Mod changes…");
                            StackPanel overview = Member<StackPanel>(window, "changesBody")!;
                            await Until(() => overview.IsEffectivelyVisible, deadline.Token, "show package overview");
                            Button other = overview.Children.OfType<Button>().Single(button => button.Content?.ToString()?.Contains(first.Field.Name, StringComparison.Ordinal) == true);
                            other.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            await Until(() => Member<EditorDocument>(window, "document") == first && !Member<bool>(window, "operationRunning") && overview.IsEffectivelyVisible, deadline.Token, "open changes for first field");
                            Assert.Contains(overview.GetLogicalDescendants().OfType<TextBlock>(), label => label.Text?.Contains("Pause here", StringComparison.Ordinal) == true);
                            Member<Flyout>(window, "changesMenu")!.Hide();
                        }
                    }
                    Assert.False(window.IsVisible);
                    return true;
                }
                finally
                {
                    foreach (Window dialog in window.OwnedWindows.ToArray())
                    {
                        dialog.Close(false);
                    }
                    if (window.IsVisible)
                    {
                        Field("closeAllowed").SetValue(window, true);
                        window.Close();
                    }
                }
            }, deadline.Token);
        }
        finally
        {
            temp.Delete(recursive: true);
        }

        static void ClickNamed(Window owner, string text)
        {
            Button button = Assert.Single(owner.GetLogicalDescendants().OfType<Button>(), candidate => Equals(candidate.Content, text));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}
