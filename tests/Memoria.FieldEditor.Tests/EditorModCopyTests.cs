using Avalonia.Controls;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public void FailedCopyPublicationDiscardsPreparedWritesWithoutTouchingTheSource()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-editor-copy-");
        try
        {
            EditorMod original = EditorMod.Create(temp.FullName, "copy-test", "Copy test");
            string root = Path.Combine(temp.FullName, "copy");
            string destination = original.CopyDestination(root);
            Assert.Throws<IOException>(() => original.CopyTo(root, staged =>
            {
                EditorFile.Commit(staged, new EditorFileUpdate(staged.DocumentPath("sample"), null, [1]));
                Directory.CreateDirectory(destination);
                File.WriteAllText(Path.Combine(destination, "existing.txt"), "existing");
            }));
            Assert.False(File.Exists(original.DocumentPath("sample")));
            Assert.Equal("existing", File.ReadAllText(Assert.Single(Directory.EnumerateFiles(destination))));
            Assert.Empty(Directory.EnumerateDirectories(Path.GetDirectoryName(destination)!, ".field-editor-copy-*"));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CopyModOffersPendingSourceAndOtherFieldDraftsAndKeepsTheOriginalUntouched(bool include)
    {
        await QuestDialogSession(false, async (window, current, token) =>
        {
            EditorMod original = current.Mod!;
            string root = Path.Combine(Directory.GetParent(original.Directory)!.FullName, "copy");
            EditorDocument other = SeedSharedVariable(window, current);
            Member<Dictionary<int, EditorDocument>>(window, "documents")!.Add(other.Field.Id, other);
            other.Declare(new("copyLocal", FieldScriptVariableScope.Field, 3));
            await Invoke(window, "OpenCodeAsync", [current.Field.Handlers[60], 549, null]);
            TextBox source = Member<TextBox>(window, "sourceEditor")!;
            string valid = source.Text!;
            string edited = valid.Replace("MoveTo(x: Negate(", "MoveTo(x: Negate(1", StringComparison.Ordinal);
            Assert.NotEqual(valid, edited);
            source.Text = edited;
            await Dialog(window, "CopyModToAsync", [original, root], form =>
            {
                CheckBox drafts = ControlIn<CheckBox>(form, "IncludeDrafts");
                Assert.True(drafts.IsChecked);
                Assert.Contains("fields: 2", drafts.Content!.ToString(), StringComparison.Ordinal);
                drafts.IsChecked = include;
                return Task.CompletedTask;
            }, token);
            EditorMod copy = Member<EditorMod>(window, "mod")!;
            Assert.Equal(original.CopyDestination(root), copy.Directory);
            Assert.Same(copy, current.Mod);
            Assert.Same(copy, other.Mod);
            string status = Member<TextBlock>(window, "status")!.Text!;
            Assert.Contains(copy.Directory, status, StringComparison.Ordinal);
            Assert.Contains($"Fields saved from drafts: {(include ? 2 : 0)}", status, StringComparison.Ordinal);
            Assert.Equal(!include, other.IsDirty);
            Assert.Equal(include ? null : edited, Member<string>(window, "pendingSource"));
            Assert.Equal(include, new EditorDocument(current.Field, copy).ActiveEdits.Count > 0);
            Assert.Equal(include, new EditorDocument(other.Field, copy).Patch.Variables.Any(variable => variable.Name == "copyLocal"));
            await Invoke(window, "SaveAllAsync", []);
            Assert.NotEmpty(new EditorDocument(current.Field, copy).ActiveEdits);
            Assert.Contains(new EditorDocument(other.Field, copy).Patch.Variables, variable => variable.Name == "copyLocal");
            Assert.Empty(new EditorDocument(current.Field, original).ActiveEdits);
            Assert.DoesNotContain(new EditorDocument(other.Field, original).Patch.Variables, variable => variable.Name == "copyLocal");
        });
    }

    [Fact]
    public async Task InvalidSourceAndStaleSecondFieldBlockCopyWithoutRedirectingAnyDraft()
    {
        await QuestDialogSession(false, async (window, current, token) =>
        {
            EditorMod original = current.Mod!;
            string root = Path.Combine(Directory.GetParent(original.Directory)!.FullName, "copy");
            EditorDocument other = SeedSharedVariable(window, current);
            Member<Dictionary<int, EditorDocument>>(window, "documents")!.Add(other.Field.Id, other);
            current.Declare(new("copyLocal", FieldScriptVariableScope.Field, 3));
            await Invoke(window, "OpenCodeAsync", [current.Field.Handlers[60], 549, null]);
            TextBox source = Member<TextBox>(window, "sourceEditor")!;
            source.Text += "\nBAD_CODE";
            Exception? failure = await Record.ExceptionAsync(CopyDrafts);
            Assert.True(failure is InvalidDataException or ArgumentException or FormatException);
            Assert.EndsWith("BAD_CODE", Member<string>(window, "pendingSource"), StringComparison.Ordinal);
            Assert.Same(original, Member<EditorMod>(window, "mod"));
            Assert.False(Directory.Exists(original.CopyDestination(root)));
            await Invoke(window, "RestoreSourceAsync", []);
            File.AppendAllText(original.DocumentPath(other.Field.Name), " ");
            await Assert.ThrowsAsync<IOException>(CopyDrafts);
            Assert.Same(original, current.Mod);
            Assert.Same(original, other.Mod);
            Assert.True(current.IsDirty);
            Assert.False(Directory.Exists(original.CopyDestination(root)));
            Assert.Empty(Directory.EnumerateDirectories(Path.Combine(root, "Memoria"), ".field-editor-copy-*"));
            current.Save();

            Task CopyDrafts() => Dialog(window, "CopyModToAsync", [original, root], _ => Task.CompletedTask, token);
        });
    }
}
