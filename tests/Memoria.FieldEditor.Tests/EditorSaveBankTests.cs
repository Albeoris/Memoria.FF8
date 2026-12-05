using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor.Tests;

[Collection(nameof(EditorHeadlessCollection))]
public sealed class EditorSaveBankTests
{
    [Fact]
    public async Task StartingSaveDialogSwitchesBanksAndReturnsTheSelectedEntry()
    {
        DirectoryInfo configuration = Directory.CreateTempSubdirectory("memoria-field-editor-save-bank-tests-");
        try
        {
            using HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(EditorDesktopTests));
            await session.Dispatch<bool>(async () =>
            {
                EditorWindow editor = new(new(null, null, null, null, null, null, null, "ru"), new EditorProfiles(configuration.FullName));
                FieldEditorSaveEntry memoria = new(Path.Combine(configuration.FullName, "quick-0000000001.json"), FieldEditorSaveKind.Quick, 0, 226, "bgroad_3", null, null);
                FieldEditorSaveEntry original = new(Path.Combine(configuration.FullName, "slot1_save01.ff8"), FieldEditorSaveKind.Manual, 1, null, "", null, null);
                FieldEditorSaveBank[] catalog = [new(0, null, [memoria]), new(1, configuration.FullName, [original])];
                Window owner = new();
                owner.Show();
                try
                {
                    TaskCompletionSource<FieldEditorSaveBank[]> receipt = new();
                    Task<FieldEditorSaveEntry?> choice = editor.PickStartingSaveAsync(owner, original.Path, token => receipt.Task.WaitAsync(token));
                    Window dialog = Assert.Single(owner.OwnedWindows);
                    Assert.Empty(dialog.GetLogicalDescendants().OfType<TextBox>());
                    ProgressBar progress = Assert.Single(dialog.GetLogicalDescendants().OfType<ProgressBar>());
                    Assert.True(progress.IsVisible);
                    receipt.SetResult(catalog);
                    await Dispatcher.UIThread.InvokeAsync(() => Assert.False(progress.IsVisible), DispatcherPriority.Background);
                    ComboBox banks = Assert.Single(dialog.GetLogicalDescendants().OfType<ComboBox>());
                    ListBox saves = Assert.Single(dialog.GetLogicalDescendants().OfType<ListBox>());
                    Assert.Equal(1, banks.SelectedIndex);
                    Assert.Contains("Карта мира", saves.SelectedItem?.ToString());
                    banks.SelectedIndex = 0;
                    saves.SelectedIndex = 0;
                    Assert.Contains("bgroad_3", saves.SelectedItem?.ToString());
                    Button confirm = Assert.Single(dialog.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, "OK"));
                    confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(memoria, await choice);
                    return true;
                }
                finally
                {
                    foreach (Window dialog in owner.OwnedWindows.ToArray())
                    {
                        dialog.Close(false);
                    }
                    owner.Close();
                }
            }, CancellationToken.None);
        }
        finally
        {
            configuration.Delete(recursive: true);
        }
    }
}
