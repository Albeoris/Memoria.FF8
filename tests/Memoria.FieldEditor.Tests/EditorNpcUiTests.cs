using System.Runtime.ExceptionServices;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public async Task PackagedNpcPreviewRefreshesAfterChangesUndoAndRedo()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? engine = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_EDITOR_ENGINE");
        Assert.SkipUnless(game is not null && File.Exists(Path.Combine(game, "FF8_EN.exe")) && engine is not null && File.Exists(engine), "Set MEMORIA_FF8_GAME_DIR and MEMORIA_FF8_FIELD_EDITOR_ENGINE for the installed NPC viewport check.");
        DirectoryInfo configuration = Directory.CreateTempSubdirectory("memoria-editor-npc-viewport-");
        using CancellationTokenSource deadline = new(TimeSpan.FromMinutes(3));
        try
        {
            using HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
            ExceptionDispatchInfo? failure = await session.Dispatch<ExceptionDispatchInfo?>(async () =>
            {
                EditorWindow window = new(new(game, engine, "en", null, GraphicsBackend.Auto, null, configuration.FullName, "en"), new EditorProfiles(configuration.FullName));
                window.Show();
                try
                {
                    await Until(() => Member<object>(window, "assets") is not null && !Member<bool>(window, "operationRunning"), deadline.Token, "open installed catalog");
                    ListBox fields = Member<ListBox>(window, "fields")!;
                    fields.SelectedItem = ItemWithId(fields.Items, 226);
                    await Invoke(window, "ChooseFieldAsync", []);
                    EditorDocument draft = Member<EditorDocument>(window, "document")!;
                    EditorViewport viewport = Member<EditorViewport>(window, "viewport")!;
                    EditorViewportCamera camera = new(1.3, new(12, -9));
                    viewport.SetCamera(camera);
                    FieldScriptActor guide = new() { Name = "guide", Model = new() { ModelId = 0 }, Placement = new() { Triangle = 186, X = 1234, Y = 76, Z = -242 } };
                    draft.SetNpc(guide);
                    await Invoke(window, "SelectAuthoredActorAsync", ["editor-draft", guide.Name]);
                    await Invoke(window, "DraftChangedAsync", []);
                    Assert.True(Guide() is { Visible: true, Active: true, Package: "editor-draft" });
                    Assert.Equal(camera, viewport.Camera);
                    Assert.NotNull(ControlIn<TextBox>(window, "NpcQuickTalk"));
                    draft.SetNpc(guide with { Visibility = new() { StoryMinimum = ushort.MaxValue } });
                    await Invoke(window, "DraftChangedAsync", []);
                    Assert.False(Guide()?.Visible);
                    Assert.Contains(Member<StackPanel>(window, "inspectorBody")!.GetLogicalDescendants().OfType<TextBlock>(), label => label.Text?.Contains("65535", StringComparison.Ordinal) == true);
                    await Invoke(window, "UndoAsync", []);
                    Assert.True(Guide()?.Visible);
                    draft.RemoveNpc(guide.Name);
                    await Invoke(window, "DraftChangedAsync", []);
                    Assert.Null(Guide());
                    await Invoke(window, "UndoAsync", []);
                    Assert.True(Guide()?.Visible);
                    Assert.Equal(camera, viewport.Camera);
                    Assert.NotNull(ControlIn<TextBox>(window, "NpcQuickTalk"));
                    await Invoke(window, "RedoAsync", []);
                    Assert.Null(Guide());
                    return null;

                    FieldEditorActor? Guide() => Member<FieldEditorScene>(window, "inspected")!.Actors.SingleOrDefault(actor => actor.Name == guide.Name);
                }
                catch (Exception exception)
                {
                    return ExceptionDispatchInfo.Capture(exception);
                }
                finally
                {
                    await CloseNpcWindowAsync(window);
                }
            }, deadline.Token);
            failure?.Throw();
        }
        finally
        {
            configuration.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task NpcDraftKeepsSelectionAfterCreationUndoAndPackageAttachment()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(game is not null && File.Exists(Path.Combine(game, "FF8_EN.exe")), "Set MEMORIA_FF8_GAME_DIR to installed Classic English FFVIII resources.");
        DirectoryInfo configuration = Directory.CreateTempSubdirectory("memoria-editor-npc-");
        using CancellationTokenSource deadline = new(TimeSpan.FromMinutes(2));
        try
        {
            using HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
            ExceptionDispatchInfo? failure = await session.Dispatch<ExceptionDispatchInfo?>(async () =>
            {
                EditorWindow window = new(new(game, null, "en", null, null, null, configuration.FullName, "en"), new EditorProfiles(configuration.FullName));
                window.Show();
                try
                {
                    await Until(() => Member<object>(window, "assets") is not null && !Member<bool>(window, "operationRunning"), deadline.Token, "open installed catalog");
                    await SelectFieldFromMenu(window, 226, deadline.Token);
                    EditorDocument draft = Member<EditorDocument>(window, "document")!;
                    FieldEditorPick location = new(null, 186, new(1234, 76, -242));
                    Member<TextBox>(window, "navigationSearch")!.Text = "unrelated";
                    await Dialog(window, "CreateNpcAsync", [location], async form =>
                    {
                        ControlIn<TextBox>(form, "NpcKey").Text = "guide";
                        ControlIn<TextBox>(form, "NpcFieldSearch").Text = "219";
                        ComboBox donor = ControlIn<ComboBox>(form, "NpcField");
                        ListBox models = ControlIn<ListBox>(form, "NpcModel");
                        await Until(() => donor.SelectedItem?.ToString()?.StartsWith("219 ·", StringComparison.Ordinal) == true && models.SelectedItem is not null, deadline.Token, "choose donor field and model");
                        Assert.NotNull(ControlIn<Image>(form, "NpcPreview").Source);
                        Assert.Contains(models.GetLogicalDescendants().OfType<Image>(), item => item.Source is not null);
                        ComboBox idle = ControlIn<ComboBox>(form, "NpcIdle");
                        Assert.NotEmpty(idle.Items);
                        idle.SelectedIndex = idle.ItemCount - 1;
                        ControlIn<ComboBox>(form, "NpcPreviewClip").SelectedIndex = 1;
                        Assert.NotNull(ControlIn<Image>(form, "NpcPreview").Source);
                    }, deadline.Token);
                    Assert.Equal(219, Assert.Single(draft.Npcs).Model?.FieldId);
                    Assert.Contains("guide", Member<ListBox>(window, "objectPicker")!.SelectedItem?.ToString());
                    TextBox line = ControlIn<TextBox>(window, "NpcQuickTalk");
                    line.Text = "Welcome!";
                    Button apply = ControlIn<Button>(window, "ApplyNpcQuickTalk");
                    await Until(() => apply.IsEnabled, deadline.Token, "edit quick reply");
                    apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Until(() => !Member<bool>(window, "operationRunning") && draft.Patch.Dialogue.Count == 1, deadline.Token, "commit quick reply");
                    await Invoke(window, "UndoAsync", []);
                    Assert.Empty(Assert.Single(draft.Npcs).Handlers);
                    await Invoke(window, "UndoAsync", []);
                    Assert.Empty(draft.Npcs);
                    await Invoke(window, "RedoAsync", []);
                    await Invoke(window, "RedoAsync", []);
                    Assert.Equal("Welcome!", ControlIn<TextBox>(window, "NpcQuickTalk").Text);
                    EditorMod package = await NewModFromMenu(window, "guides", "Guides", deadline.Token);
                    Assert.Equal("Welcome!", ControlIn<TextBox>(window, "NpcQuickTalk").Text);
                    await Dialog(window, "CreateNpcAsync", [location], async form =>
                    {
                        ControlIn<TextBox>(form, "NpcKey").Text = "copy";
                        ComboBox copy = ControlIn<ComboBox>(form, "NpcCopyAppearance");
                        copy.SelectedIndex = 0;
                        await Until(() => ControlIn<ComboBox>(form, "NpcField").SelectedItem?.ToString()?.StartsWith("219 ·", StringComparison.Ordinal) == true && ControlIn<ListBox>(form, "NpcModel").SelectedItem is not null, deadline.Token, "copy appearance");
                    }, deadline.Token);
                    await SaveThroughShortcut(window, draft, package, deadline.Token);
                    EditorDocument saved = new(draft.Field, package);
                    Assert.Equal(saved.Npcs.Single(npc => npc.Name == "guide").Model, saved.Npcs.Single(npc => npc.Name == "copy").Model);
                    Assert.Empty(saved.Npcs.Single(npc => npc.Name == "copy").Handlers);
                    return null;
                }
                catch (Exception exception)
                {
                    return ExceptionDispatchInfo.Capture(exception);
                }
                finally
                {
                    await CloseNpcWindowAsync(window);
                }
            }, deadline.Token);
            failure?.Throw();
        }
        finally
        {
            configuration.Delete(recursive: true);
        }
    }

    private static async Task CloseNpcWindowAsync(EditorWindow window)
    {
        foreach (Window dialog in window.OwnedWindows.ToArray())
        {
            dialog.Close();
        }
        await Invoke(window, "StopHostAsync", []);
        while (Member<EditorDocument>(window, "document") is { IsDirty: true, CanUndo: true } draft)
        {
            draft.Undo();
        }
        window.Close();
        await Until(() => !window.IsVisible, CancellationToken.None, "close the editor");
        await Dispatcher.UIThread.InvokeAsync(() => Assert.False(window.IsVisible), DispatcherPriority.Background);
    }
}
