using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public async Task AlternateResourceClearsClassicDragTargetsAndReturningReopensThePreview()
    {
        string? remastered = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_GAME_DIR");
        Assert.SkipUnless(remastered is not null && File.Exists(Path.Combine(remastered, "main.zzz")), "Set MEMORIA_FF8_REMASTERED_GAME_DIR to installed Remastered resources.");
        await QuestDialogSession(true, async (window, field, token) =>
        {
            ListBox fields = Member<ListBox>(window, "fields")!;
            fields.SelectedItem = ItemWithId(fields.Items, field.Field.Id);
            await Invoke(window, "ChooseFieldAsync", []).WaitAsync(token);
            EditorViewport viewport = Assert.Single(window.GetLogicalDescendants().OfType<EditorViewport>());
            EditorDocument original = window.Project.Current!;
            await Until(() => viewport.FrameSequence > 0, token, "first Classic frame");
            FieldEditorScene initial = Assert.IsType<FieldEditorScene>(Member<FieldEditorScene>(window, "inspected"));
            Assert.Equal(original.Field.Id, initial.FieldId);
            await SelectRouteAsync(original);
            Assert.True(viewport.CanDragTarget);
            Assert.NotNull(viewport.TargetPosition);

            await ChangeResourceAsync(alternate: true);
            EditorDocument alternate = window.Project.Current!;
            Assert.True(window.Project.UsesAlternateResource);
            Assert.NotSame(original, alternate);
            Assert.Equal(original.Field.Id, alternate.Field.Id);
            await OpenFieldWorkspaceAsync();
            AssertCleared();
            await SelectRouteAsync(alternate);
            AssertCleared();
            Assert.False(alternate.IsDirty);

            await ChangeResourceAsync(alternate: false);
            Assert.False(window.Project.UsesAlternateResource);
            EditorDocument restored = window.Project.Current!;
            Assert.NotSame(alternate, restored);
            await OpenFieldWorkspaceAsync();
            await Until(() => viewport.FrameSequence > 0, token, "automatic Classic preview after returning from Remastered");
            FieldEditorScene resumed = Assert.IsType<FieldEditorScene>(Member<FieldEditorScene>(window, "inspected"));
            Assert.NotSame(initial, resumed);
            Assert.Equal(original.Field.Id, resumed.FieldId);
            Assert.NotEmpty(resumed.Triangles);
            await SelectRouteAsync(restored);
            Assert.True(viewport.CanDragTarget);
            Assert.NotNull(viewport.TargetPosition);

            async Task ChangeResourceAsync(bool alternate)
            {
                Task change = Invoke(window, "ChooseAlternateResourcesAsync", []);
                await Until(() => window.OwnedWindows.Count == 1, token, "resource variant dialog");
                Window dialog = Assert.Single(window.OwnedWindows);
                ControlIn<ComboBox>(dialog, "ResourceVariantLanguage").SelectedIndex = alternate ? 2 : 0;
                ControlIn<TextBox>(dialog, "ResourceVariantDirectory").Text = remastered;
                ControlIn<CheckBox>(dialog, "ResourceVariantCarry").IsChecked = false;
                await Accept(dialog, token);
                await change.WaitAsync(token);
            }

            async Task OpenFieldWorkspaceAsync()
            {
                ControlIn<Button>(window, "FieldWorkspace").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(() => viewport.IsEffectivelyVisible && !Member<bool>(window, "operationRunning"), token, "open Field workspace");
            }

            Task SelectRouteAsync(EditorDocument document)
            {
                EditorSite point = document.Field.Sites.First(site => site.Kind == EditorSiteKind.Move);
                EditorHandler owner = document.Field.Handlers.First(handler => handler.Pointer.Index == point.ScriptPointer);
                return Invoke(window, "NavigateWorkspaceAsync", [EditorWorkspaceMode.Field, owner, point, null]);
            }

            void AssertCleared()
            {
                Assert.Null(Member<FieldEditorScene>(window, "inspected"));
                Assert.Equal(0, viewport.FrameSequence);
                Assert.False(viewport.CanDragTarget);
                Assert.False(viewport.CanRotateTarget);
                Assert.Null(viewport.Target);
                Assert.Null(viewport.TargetPosition);
                Assert.Empty(viewport.RoutePoints);
                Assert.Empty(viewport.Walkmesh);
            }
        });
    }
}
