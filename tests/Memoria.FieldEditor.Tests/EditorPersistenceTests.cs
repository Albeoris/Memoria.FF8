using Memoria.FF8.Assets;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor.Tests;

public sealed class EditorPersistenceTests : IDisposable
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-editor-persistence-");

    private string Root => Path.Combine(temp.FullName, "mods");

    public void Dispose()
    {
        temp.Delete(recursive: true);
    }

    [Fact]
    public async Task SimultaneousProfileAddsMergeAndStaleUpdatesAreRejectedPerIdentity()
    {
        EditorProfiles first = new(Root);
        EditorProfiles second = new(Root);
        Assert.Empty(first.Load());
        Assert.Empty(second.Load());
        EditorTestProfile a = new(Guid.NewGuid(), "First", State: new(17, [0, 3], new Dictionary<int, int> { [434] = 0 }));
        EditorTestProfile b = new(Guid.NewGuid(), "Second");
        await Task.WhenAll(Task.Run(() => first.Save(a)), Task.Run(() => second.Save(b)));
        IReadOnlyList<EditorTestProfile> stale = second.Load();
        Assert.Equal(new[] { a.Id, b.Id }, stale.Select(profile => profile.Id));
        EditorTestProfile current = a with { State = a.State! with { Party = [0, 5] } };
        first.Save(current, a);
        IReadOnlyList<EditorTestProfile> merged = second.Save(b with { Name = "Renamed" }, stale[1]);
        Assert.Equal(new[] { 0, 5 }, merged[0].State!.Party);
        Assert.Throws<IOException>(() => second.Save(stale[0] with { Name = "Stale" }, stale[0]));
        Assert.Throws<IOException>(() => second.Save(a));
        Assert.Equal(new[] { "First", "Renamed" }, first.Load().Select(profile => profile.Name));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[{}]")]
    public void BrokenProfileFileCannotBeOverwrittenByAnAlreadyOpenEditor(string broken)
    {
        EditorProfiles store = new(Root);
        Assert.Empty(store.Load());
        string file = Path.Combine(Root, "field-editor", "test-profiles.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, broken);
        Assert.Throws<InvalidDataException>(() => store.Load());
        Assert.Throws<InvalidDataException>(() => store.Save(new(Guid.NewGuid(), "New")));
        Assert.Equal(broken, File.ReadAllText(file));
    }

    [Theory]
    [InlineData("replace")]
    [InlineData("remove")]
    [InlineData("invalid")]
    public void RecheckPackageBeforePublishingOrStagingEvenWithoutAnyFieldFiles(string change)
    {
        EditorMod source = EditorMod.Create(Root, "first", "First");
        string descriptor = Path.Combine(source.Directory, NativeModDescriptor.FileName);
        if (change == "remove")
        {
            Directory.Delete(source.Directory, recursive: true);
        }
        else
        {
            File.WriteAllBytes(descriptor, change == "replace" ? EditorMod.Descriptor("second", "Second") : []);
        }
        EditorFileUpdate script = new(source.DocumentPath("sample"), null, [1]);
        EditorFileUpdate presentation = new(Path.Combine(source.Directory, "fields", "sample.json"), null, [2]);
        Assert.Throws<IOException>(() => EditorFile.Commit(source, script, presentation));
        Assert.Throws<IOException>(() => EditorPackageSnapshot.Stage(source, []));
        string destination = Path.Combine(temp.FullName, "copy");
        Assert.Throws<IOException>(() => EditorDocument.CopyPackage(source, destination, [], includeDrafts: false));
        Assert.False(Directory.Exists(source.CopyDestination(destination)));
        Assert.False(Directory.Exists(Path.GetDirectoryName(script.Path)));
        Assert.False(Directory.Exists(Path.GetDirectoryName(presentation.Path)));
        Assert.Equal(change != "remove", Directory.Exists(source.Directory));
    }

    [Fact]
    public void RevisionTracksIndependentScriptAndPresentationAddEditAndDelete()
    {
        EditorMod source = EditorMod.Create(Root, "first", "First");
        string script = source.DocumentPath("sample");
        string presentation = Path.Combine(source.Directory, "fields", "sample.json");
        EditorFieldRevision empty = new("sample", null, null);
        Assert.Empty(empty.ChangedFiles(source));
        EditorFile.Commit(source, new EditorFileUpdate(script, null, [1]), new EditorFileUpdate(presentation, null, [2]));
        Assert.Equal(new[] { Path.Combine("field-scripts", "sample.json"), Path.Combine("fields", "sample.json") }, empty.ChangedFiles(source));
        EditorFieldRevision loaded = new("sample", EditorFile.ReadRevision(script), EditorFile.ReadRevision(presentation));
        Assert.Empty(loaded.ChangedFiles(source));
        File.WriteAllBytes(script, [3]);
        Assert.Equal(Path.Combine("field-scripts", "sample.json"), Assert.Single(loaded.ChangedFiles(source)));
        File.Delete(presentation);
        Assert.Equal(2, loaded.ChangedFiles(source).Count());
    }

    [Fact]
    public void SnapshotRejectsStaleCleanDestinationAndStagesOnlyExplicitEditsAndDeletions()
    {
        string? install = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(install is not null && File.Exists(Path.Combine(install, "FF8_EN.exe")), "Set MEMORIA_FF8_GAME_DIR to installed Classic English FFVIII resources.");
        using GameAssets assets = new(install!);
        EditorMod source = EditorMod.Create(Root, "workshop", "Workshop");
        EditorDocument origin = new(new EditorField(assets, 226), source);
        EditorDocument destination = new(new EditorField(assets, 219), source);
        EditorDocument other = new(destination.Field, source);
        origin.SetDialogueBank("origin", new Dictionary<string, string> { ["en"] = "Draft" });
        other.SetDialogueBank("arrival", new Dictionary<string, string> { ["en"] = "First" });
        other.Save();
        CheckConflictAndReload("field-scripts");
        other.SetAuthoredText("arrival", "en", "Second");
        other.Save();
        CheckConflictAndReload("field-scripts");
        other.RemoveDialogue("arrival");
        other.Save();
        CheckConflictAndReload("field-scripts");
        other.SetDialogueBank("arrival", new Dictionary<string, string> { ["en"] = "Third" });
        other.Save();
        CheckConflictAndReload("field-scripts");
        FieldActorPatch actor = new() { ObjectId = 11, Model = new() { FieldId = 226, ModelId = 1 } };
        other.SetPresentation(actor.ObjectId, actor);
        other.Save();
        CheckConflictAndReload("fields");
        string file = source.DocumentPath(destination.Field.Name);
        File.AppendAllText(file, "\n");
        destination = new(destination.Field, source);
        byte[] original = File.ReadAllBytes(file);
        destination.SetPresentation(actor.ObjectId, null);
        StageAndCheck(expectDeletion: false);
        destination.RemoveDialogue("arrival");
        StageAndCheck(expectDeletion: true);
        Assert.True(origin.IsDirty);
        Assert.True(destination.IsDirty);
        Assert.False(File.Exists(source.DocumentPath(origin.Field.Name)));
        Assert.Equal(original, File.ReadAllBytes(file));
        Assert.NotNull(new EditorDocument(destination.Field, source).Presentation.Actor(actor.ObjectId));

        void CheckConflictAndReload(string folder)
        {
            string conflict = Path.Combine(folder, destination.Field.Name + ".json");
            IOException error = Assert.Throws<IOException>(() => EditorPackageSnapshot.Stage(source, [origin, destination]));
            Assert.Contains(conflict, error.Message, StringComparison.Ordinal);
            string copy = Path.Combine(temp.FullName, "copy");
            Assert.Throws<IOException>(() => EditorDocument.CopyPackage(source, copy, [origin, destination], includeDrafts: false));
            Assert.False(Directory.Exists(source.CopyDestination(copy)));
            Assert.True(origin.IsDirty);
            Assert.Same(source, origin.Mod);
            destination = Assert.Single(EditorPackageSnapshot.ReloadChanged(source, [destination])).Next;
        }

        void StageAndCheck(bool expectDeletion)
        {
            string root = EditorPackageSnapshot.Stage(source, [origin, destination]);
            try
            {
                EditorMod staged = EditorMod.Open(source.CopyDestination(EditorPackageSnapshot.ModsDirectory(root)));
                Assert.Contains("Draft", new EditorDocument(origin.Field, staged).Patch.Dialogue["origin"]["en"]);
                Assert.Null(new EditorDocument(destination.Field, staged).Presentation.Actor(actor.ObjectId));
                string path = staged.DocumentPath(destination.Field.Name);
                if (expectDeletion)
                {
                    Assert.False(File.Exists(path));
                }
                else
                {
                    Assert.Equal(original, File.ReadAllBytes(path));
                }
            }
            finally
            {
                EditorStaging.Remove(root);
            }
        }
    }
}
