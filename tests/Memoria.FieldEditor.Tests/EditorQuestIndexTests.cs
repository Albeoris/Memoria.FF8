using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor.Tests;

public sealed class EditorQuestIndexTests : IDisposable
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-editor-quest-index-");
    private readonly EditorQuestIndex index = new();
    private readonly EditorMod package;
    private static readonly FieldScriptVariableDeclaration Stage = new("stage", FieldScriptVariableScope.Global, 1);
    private static readonly FieldScriptVariableDeclaration Later = new("later", FieldScriptVariableScope.Global, 1);

    public EditorQuestIndexTests()
    {
        package = EditorMod.Create(Path.Combine(temp.FullName, "mods"), "quest-index", "Quest index");
    }

    public void Dispose()
    {
        temp.Delete(recursive: true);
    }

    [Fact]
    public void UnopenedFieldReusesItsIndexUntilScriptOrPresentationContentChanges()
    {
        string script = package.DocumentPath("room");
        string presentation = Path.Combine(package.Directory, "fields", "room.json");
        EditorFile.Write(script, Script(Stage), overwrite: false);
        EditorFile.Write(presentation, Scene(Stage), overwrite: false);
        EditorQuest initial = ReadRoom();
        Assert.Same(initial, ReadRoom());
        Assert.Equal(new[] { true, false }, initial.References(Stage).Select(site => site.Write));

        RewriteWithSameMetadata(script, Script(Later));
        EditorQuest afterScript = ReadRoom();
        Assert.NotSame(initial, afterScript);
        Assert.Same(afterScript, ReadRoom());
        Assert.False(Assert.Single(afterScript.References(Stage)).Write);
        Assert.True(Assert.Single(afterScript.References(Later)).Write);

        RewriteWithSameMetadata(presentation, Scene(Later));
        EditorQuest afterScene = ReadRoom();
        Assert.Empty(afterScene.References(Stage));
        Assert.Equal(new[] { true, false }, afterScene.References(Later).Select(site => site.Write));
        File.Delete(script);
        EditorQuest presentationOnly = ReadRoom();
        Assert.Empty(presentationOnly.Patch.Variables);
        Assert.False(Assert.Single(presentationOnly.References(Later)).Write);
        File.Delete(presentation);
        Assert.Empty(index.Read(package, [], CancellationToken.None));
        Assert.Empty(index.WithDrafts([]));

        EditorQuest ReadRoom() => Assert.Single(index.Read(package, [], CancellationToken.None));

        static byte[] Script(FieldScriptVariableDeclaration variable)
        {
            FieldScriptEdit edit = new() { ScriptPointer = 3, Operation = 5, Actions = EditorSceneActions.Parse(EditorQuest.Assignment(variable, 1)) };
            FieldScriptPatch patch = new() { SchemaVersion = 1, FieldId = 92, FieldName = "room", Variables = [variable], Edits = [edit] };
            return JsonSerializer.SerializeToUtf8Bytes(patch, FieldScriptMods.JsonOptions);
        }

        static byte[] Scene(FieldScriptVariableDeclaration variable)
        {
            FieldScenePatch patch = new() { SchemaVersion = 1, FieldId = 92, FieldName = "room", Actors = [Actor(variable)] };
            return JsonSerializer.SerializeToUtf8Bytes(patch, FieldScriptMods.JsonOptions);
        }

        static void RewriteWithSameMetadata(string path, byte[] replacement)
        {
            DateTime stamp = File.GetLastWriteTimeUtc(path);
            Assert.Equal(new FileInfo(path).Length, replacement.LongLength);
            File.WriteAllBytes(path, replacement);
            File.SetLastWriteTimeUtc(path, stamp);
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OpenFieldConflictsBlockIndexReadsEvenAfterAnUnchangedRead(bool presentation)
    {
        using GameAssets assets = InstalledAssets();
        EditorDocument document = new(new EditorField(assets, 226), package);
        EditorDocument other = new(document.Field, package);
        EditorQuest original = Assert.Single(index.Read(package, [document], CancellationToken.None));
        Assert.Same(original, Assert.Single(index.Read(package, [document], CancellationToken.None)));
        if (presentation)
        {
            other.SetPresentation(11, Actor(Stage));
        }
        else
        {
            other.Declare(Stage);
        }
        other.Save();
        Assert.Throws<IOException>(() => index.Read(package, [document], CancellationToken.None));
        Assert.False(document.IsDirty);
        EditorDocument reopened = new(document.Field, package);
        EditorQuest refreshed = Assert.Single(index.Read(package, [reopened], CancellationToken.None));
        Assert.NotSame(original, refreshed);
        if (presentation)
        {
            Assert.Single(refreshed.References(Stage));
        }
        else
        {
            Assert.Contains(Stage, refreshed.Patch.Variables);
        }
        string path = presentation ? Path.Combine(package.Directory, "fields", document.Field.Name + ".json") : package.DocumentPath(document.Field.Name);
        File.Delete(path);
        reopened.Declare(Later);
        Assert.Throws<IOException>(() => index.Read(package, [reopened], CancellationToken.None));
        Assert.True(reopened.IsDirty);
    }

    [Fact]
    public async Task CachedDraftTracksSharedHistoryFormRollbackPresentationAndSave()
    {
        using GameAssets assets = InstalledAssets();
        EditorDocument first = new(new EditorField(assets, 226), package);
        EditorDocument second = new(new EditorField(assets, 219), package);
        EditorDocument[] open = [first, second];
        foreach (EditorDocument field in open)
        {
            field.Declare(Stage);
        }
        EditorDocument.SaveAll(open);
        EditorQuest[] onlyFirstOpen = index.Read(package, [first], CancellationToken.None);
        EditorQuest firstQuest = onlyFirstOpen.Single(item => item.Patch.FieldId == first.Field.Id);
        Assert.Same(firstQuest, FirstDraft());
        CheckShared(1, false);
        first.DeclareShared(Stage with { Initial = 4 }, [second]);
        Assert.NotSame(firstQuest, FirstDraft());
        CheckShared(4, true);
        second.Undo();
        CheckShared(1, false);
        first.Redo();
        CheckShared(4, true);
        second.Save();
        CheckShared(4, false);
        var saved = EditorQuest.WorldDeclarations(index.Read(package, [], CancellationToken.None), Stage.Name);
        Assert.Equal(2, saved.Length);
        Assert.All(saved, item => Assert.Equal(4, item.Variable.Initial));

        EditorQuest beforeActor = FirstDraft();
        first.SetPresentation(11, Actor(Stage));
        EditorQuest withActor = FirstDraft();
        Assert.NotSame(beforeActor, withActor);
        Assert.Same(withActor, FirstDraft());
        Assert.True(first.IsDirty);
        Assert.False(Assert.Single(withActor.References(Stage)).Write);
        first.Undo();
        Assert.False(first.IsDirty);
        Assert.Empty(FirstDraft().References(Stage));
        first.Redo();
        Assert.True(first.IsDirty);
        first.Save();
        Assert.False(first.IsDirty);

        Assert.False(await first.EditFormAsync(() =>
        {
            first.SetPresentation(11, null);
            first.Declare(Later);
            Assert.True(first.IsDirty);
            Assert.Empty(FirstDraft().References(Stage));
            Assert.Contains(Later, FirstDraft().Patch.Variables);
            return Task.FromResult(false);
        }));
        Assert.False(first.IsDirty);
        Assert.Single(FirstDraft().References(Stage));
        Assert.DoesNotContain(Later, FirstDraft().Patch.Variables);
        Assert.Single(index.Read(package, open, CancellationToken.None).Single(item => item.Patch.FieldId == first.Field.Id).References(Stage));

        EditorQuest FirstDraft() => index.WithDrafts(open).Single(item => item.Patch.FieldId == first.Field.Id);

        void CheckShared(int initial, bool dirty)
        {
            Assert.All(open, field => Assert.Equal(dirty, field.IsDirty));
            var declarations = EditorQuest.WorldDeclarations(index.WithDrafts(open), Stage.Name);
            Assert.Equal(2, declarations.Length);
            Assert.All(declarations, item => Assert.Equal(initial, item.Variable.Initial));
        }
    }

    private static FieldActorPatch Actor(FieldScriptVariableDeclaration variable) => new()
    {
        ObjectId = 11,
        Model = new() { FieldId = 226, ModelId = 1 },
        WhenVariable = new() { Name = variable.Name, EqualsValue = 1 }
    };

    private static GameAssets InstalledAssets()
    {
        string? install = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(install is not null && File.Exists(Path.Combine(install, "FF8_EN.exe")), "Set MEMORIA_FF8_GAME_DIR to installed Classic English FFVIII resources.");
        return new GameAssets(install!);
    }
}
