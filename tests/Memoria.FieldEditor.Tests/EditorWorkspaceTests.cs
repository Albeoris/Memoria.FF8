using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor.Tests;

public sealed class EditorWorkspaceTests
{
    [Fact]
    public void ClonedProfilesKeepSeparateStartingConditionsAndResolvePartialInputs()
    {
        using TemporaryFolder folder = new();
        EditorProfiles profiles = new(folder.Path);
        var source = new EditorTestProfile(Guid.NewGuid(), "Corridor entry", 226, "entry.ff8save", new(17, [0, 3], new Dictionary<int, int> { [434] = 0 }, NamedVariables: [new("workshop", "Encounter", 1)]), true);
        EditorTestProfile clone = source with { Id = Guid.NewGuid(), Name = "Other entrance", FieldId = 215, State = source.State! with { Party = [0, 5], NamedVariables = [new("workshop", "Encounter", 2)] } };
        profiles.Save(source);
        profiles.Save(clone);
        IReadOnlyList<EditorTestProfile> restored = profiles.Load();
        Assert.Equal(17, restored[0].State!.Story);
        Assert.Equal(new[] { 0, 3 }, restored[0].State!.Party);
        Assert.Equal(new[] { 0, 5 }, restored[1].State!.Party);
        Assert.Equal(215, restored[1].FieldId);
        Assert.True(restored[1].FreshEntry);
        Assert.Equal(2, restored[1].State!.NamedVariables![0].Value);

        EditorDependency[] inputs = [new("memory", 256, 2), new("memory", 434, 1, true), new("memory", 457, 1), new("memory", 1024, 1, true), new("party", 3, 0), new("dynamic-request", -1, 0, true)];
        EditorTestProfile partial = source with { SnapshotPath = null, State = source.State with { Party = null } };
        IReadOnlyList<EditorDependency> missing = EditorTestProfile.Unspecified(inputs, partial);
        Assert.Equal(new[] { 457, 1024, 3, -1 }, missing.Select(dependency => dependency.Address));
        Assert.True(missing.Single(dependency => dependency.Address == 1024).Conditional);
        Assert.Single(EditorTestProfile.Unspecified(inputs, source));
    }

    [Fact]
    public void ExistingPackageReopensWithIndependentRoutesAndPreservesForeignDocumentsAndVariants()
    {
        using GameAssets assets = InstalledAssets();
        EditorField field = Corridor(assets);
        EditorSite first = field.Sites.Single(site => site.Kind == EditorSiteKind.Move && site.Operation == 549);
        EditorSite second = field.Sites.Single(site => site.Kind == EditorSiteKind.Move && site.Operation == 647);
        using TemporaryFolder folder = new();
        EditorMod mod = EditorMod.Create(folder.Path, "editor-test", "Editor test");
        FieldScriptEdit fixtureEdit = field.Replace(first.ScriptPointer, first.Start, 1, [new() { Opcode = "PSHN_L", Parameter = 210 }]);
        FieldScriptVariant foreign = new() { ProgramSha256 = new string('A', 64), Languages = ["fr"], Edits = [fixtureEdit] };
        FieldScriptPatch existing = new()
        {
            SchemaVersion = 1,
            FieldId = field.Id,
            FieldName = field.Name,
            Variants = [new() { ProgramSha256s = [field.Hash, new string('B', 64)], Languages = [field.Language, "fr"], Edits = [fixtureEdit] }, foreign]
        };
        byte[] otherContent = [11, 22, 33];
        EditorFile.Write(mod.DocumentPath("bgmon_6"), otherContent, overwrite: false);
        EditorFile.Write(mod.DocumentPath(field.Name), JsonSerializer.SerializeToUtf8Bytes(existing, FieldScriptMods.JsonOptions), overwrite: false);
        EditorDocument document = new(field, EditorMod.Open(mod.Directory));
        Assert.Equal(-210, document.Value(first, 0));
        Assert.Equal(-231, document.Value(second, 0));
        document.SetValues(first, [-200, -27, -242, 0]);
        document.SetValues(second, [-225, 162, -242, 0]);
        document.Undo();
        Assert.Equal(-231, document.Value(second, 0));
        document.Redo();
        Assert.Equal(-225, document.Value(second, 0));
        document.Save();
        EditorDocument reopened = new(field, EditorMod.Open(mod.Directory));
        Assert.Equal(-200, reopened.Value(first, 0));
        Assert.Equal(-225, reopened.Value(second, 0));
        Assert.Equal(162, reopened.Value(second, 1));
        Assert.Equal(4, reopened.Patch.Variants.Count);
        Assert.Equal(JsonSerializer.Serialize(foreign, FieldScriptMods.JsonOptions), JsonSerializer.Serialize(reopened.Patch.Variants[^1], FieldScriptMods.JsonOptions));
        Assert.Equal(fixtureEdit.Operation, reopened.Patch.Variants.Single(variant => FieldScriptMods.MatchesVariant(variant, field.Hash, "fr")).Edits.Single().Operation);
        Assert.Equal(210, reopened.Patch.Variants.Single(variant => FieldScriptMods.MatchesVariant(variant, new string('B', 64), "en")).Edits.Single().Actions.Single().Parameter);
        Assert.Equal(otherContent, File.ReadAllBytes(mod.DocumentPath("bgmon_6")));
        reopened.Remove(reopened.ReadChanges().Single(change => change.Site == second));
        reopened.Save();
        EditorDocument after = new(field, mod);
        Assert.Equal(-231, after.Value(second, 0));
        Assert.Equal(-200, after.Value(first, 0));
    }

    [Fact]
    public void SourceEditsPreserveAuthoredDialogueAndNamedVariables()
    {
        using GameAssets assets = InstalledAssets();
        EditorField field = Corridor(assets);
        EditorSite route = field.Sites.Single(site => site.Kind == EditorSiteKind.Move && site.Operation == 549);
        EditorSite message = field.Sites.Single(site => site.Kind == EditorSiteKind.Dialogue && site.Operation == 579);
        EditorHandler speaker = field.Handlers.Single(handler => handler.Pointer.Index == message.ScriptPointer);
        using TemporaryFolder folder = new();
        EditorMod mod = EditorMod.Create(folder.Path, "dialogue-test", "Dialogue test");
        EditorDocument document = new(field, mod);
        document.Declare(new("Desire", FieldScriptVariableScope.Global, 5));
        document.Save();
        EditorDocument reloaded = new(field, mod);
        Assert.Single(reloaded.Patch.Variables);
        Assert.Equal(field.Program, reloaded.Compile().Program);
        reloaded.SetValues(route, [-200, -27, -242, 0]);
        reloaded.SetQuestion(message, field.Language, new("Can you help me?", "Help", "Go for help", "Stay with me.", "I will wait here."));
        reloaded.Assign(speaker, new(FieldScriptVariableScope.Global, "Desire"), 7);
        FieldScriptCompilation before = reloaded.Compile();
        string code = reloaded.Source(false);
        const string original = "MoveTo(x: Negate(200), y: Negate(27), z: Negate(242), stopDistance: 0)";
        Assert.Contains(original, code, StringComparison.Ordinal);
        reloaded.ReplaceCode(code.Replace(original, original.Replace("200", "199", StringComparison.Ordinal), StringComparison.Ordinal));
        FieldScriptCompilation after = reloaded.Compile();
        Assert.Equal(before.Messages, after.Messages);
        Assert.Equal(before.Bindings!.Bindings, after.Bindings!.Bindings);
        Assert.Contains(reloaded.Patch.Edits.SelectMany(edit => edit.Actions), action => action.Text is not null);
        Assert.Contains(reloaded.Patch.Edits.SelectMany(edit => edit.Actions), action => action.Write is not null);
        Assert.NotEmpty(reloaded.Field.ExecutionDependencies(after, reloaded.ActiveEdits.Select(edit => edit.ScriptPointer).ToHashSet()));
    }

    [Fact]
    public void QuestionAfterOriginalMovementReopensWithEditableAnswersAndRemovesCleanly()
    {
        using GameAssets assets = InstalledAssets();
        EditorField field = Corridor(assets);
        EditorSite route = field.Sites.Single(site => site.Kind == EditorSiteKind.Move && site.Operation == 549 && site.ScriptPointer == 60);
        Assert.True(field.CanInsertAfter(route));
        using TemporaryFolder folder = new();
        EditorMod mod = EditorMod.Create(folder.Path, "route-question", "Route question");
        EditorDocument document = new(field, mod);
        EditorQuestion authored = new("Can you help me?", "Help", "Go for help", "Stay with me.", "I will wait here.");
        document.SetQuestion(route, field.Language, authored, after: true);
        FieldScriptEdit insertion = Assert.Single(document.ActiveEdits);
        Assert.Empty(insertion.Expect);
        Assert.Equal(route.Operation + 1, insertion.Operation);
        IReadOnlyList<FieldScriptInstruction> before = FieldScriptCompiler.ReadInstructions(field.Program);
        Assert.Equal(before[insertion.Operation].EncodedWord, insertion.Anchor);
        FieldScriptCompilation result = document.Compile();
        IReadOnlyList<FieldScriptInstruction> after = FieldScriptCompiler.ReadInstructions(result.Program);
        Assert.Equal(before[route.Operation].EncodedWord, after[route.Operation].EncodedWord);
        int shift = after.Count - before.Count;
        Assert.Equal(before[insertion.Operation].EncodedWord, after[insertion.Operation + shift].EncodedWord);
        Assert.Equal("AASK", after[insertion.Operation + 8].Opcode);
        Assert.Equal(insertion.Operation + shift, after[insertion.Operation + 18].BranchTarget);
        document.Save();
        EditorDocument reopened = new(field, mod);
        EditorChange change = Assert.Single(reopened.ReadChanges());
        Assert.Equal(route, change.Site);
        Assert.Equal(authored, reopened.Question(route, field.Language, after: true));
        reopened.SetQuestion(route, field.Language, authored with { SecondReply = "Please hurry." }, after: true);
        Assert.Equal("Please hurry.", reopened.Question(route, field.Language, after: true)?.SecondReply);
        reopened.Remove(Assert.Single(reopened.ReadChanges()), removeUnusedDialogue: true);
        Assert.Equal(field.Program, reopened.Compile().Program);
        Assert.Empty(reopened.Patch.Dialogue);
        reopened.Save();
        Assert.False(File.Exists(mod.DocumentPath(field.Name)));
    }

    [Fact]
    public void UnboundDraftCanMergeIntoExistingFieldWithoutLosingEitherRoute()
    {
        using GameAssets assets = InstalledAssets();
        EditorField field = Corridor(assets);
        EditorSite first = field.Sites.Single(site => site.Kind == EditorSiteKind.Move && site.Operation == 549);
        EditorSite second = field.Sites.Single(site => site.Kind == EditorSiteKind.Move && site.Operation == 647);
        using TemporaryFolder folder = new();
        EditorMod mod = EditorMod.Create(folder.Path, "route-merge", "Route merge");
        EditorFile.Write(mod.DocumentPath("another_field"), [1, 2, 3], overwrite: false);
        EditorDocument existing = new(field, mod);
        existing.SetValues(first, [-210, -27, -242, 0]);
        existing.Save();
        EditorDocument draft = new(field, null);
        draft.SetValues(second, [-225, 162, -242, 0]);
        EditorDocument merged = draft.MergeInto(mod);
        Assert.Null(draft.Mod);
        Assert.Equal(-210, merged.Value(first, 0));
        Assert.Equal(-225, merged.Value(second, 0));
        merged.Save();
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(mod.DocumentPath("another_field")));
        draft.SetValues(first, [-200, -27, -242, 0]);
        Assert.Throws<InvalidDataException>(() => draft.MergeInto(mod));
        Assert.Equal(-200, draft.Value(first, 0));
        Assert.Equal(-210, new EditorDocument(field, mod).Value(first, 0));
    }

    [Fact]
    public void BlockedPresentationPublicationRestoresThePreviousScriptAndKeepsTheDraft()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "This check uses a Windows file-sharing denial during publication.");
        using GameAssets assets = InstalledAssets();
        EditorField field = Corridor(assets);
        EditorSite route = field.Sites.Single(site => site.Kind == EditorSiteKind.Move && site.Operation == 549);
        using TemporaryFolder folder = new();
        EditorMod mod = EditorMod.Create(folder.Path, "field-pair", "Field pair");
        EditorDocument document = new(field, mod);
        document.SetValues(route, [-211, -27, -242, 0]);
        document.SetPresentation(route.ObjectId, new() { ObjectId = route.ObjectId, Model = new() { FieldId = field.Id, ModelId = 10 }, Direction = 8 });
        document.Save();
        string scriptPath = mod.DocumentPath(field.Name);
        string scenePath = Path.Combine(mod.Directory, "fields", field.Name + ".json");
        byte[] previousScript = File.ReadAllBytes(scriptPath);
        byte[] previousScene = File.ReadAllBytes(scenePath);
        document.SetValues(route, [-200, -27, -242, 0]);
        document.SetPresentation(route.ObjectId, new() { ObjectId = route.ObjectId, Model = new() { FieldId = field.Id, ModelId = 10 }, Direction = 16 });

        using (FileStream held = File.Open(scenePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.True(Record.Exception(document.Save) is IOException or UnauthorizedAccessException);
            Assert.Equal(previousScript, File.ReadAllBytes(scriptPath));
            Assert.Equal(previousScene, File.ReadAllBytes(scenePath));
            Assert.True(document.IsDirty);
            Assert.Equal(-200, document.Value(route, 0));
            Assert.Equal(16, document.Presentation.Actor(route.ObjectId)?.Direction);
        }

        document.Save();
        EditorDocument saved = new(field, mod);
        Assert.Equal(-200, saved.Value(route, 0));
        Assert.Equal(16, saved.Presentation.Actor(route.ObjectId)?.Direction);
        Assert.False(document.IsDirty);
    }

    [Fact]
    public void PackageCopyRejectsDescendantsAndPublishesACompleteSibling()
    {
        using TemporaryFolder folder = new();
        EditorMod original = EditorMod.Create(folder.Path, "copy-test", "Copy test");
        EditorFile.Write(original.DocumentPath("another_field"), [1, 2, 3], overwrite: false);
        Assert.Throws<IOException>(() => original.CopyTo(Path.Combine(original.Directory, "inside")));
        Assert.False(Directory.Exists(Path.Combine(original.Directory, "inside")));
        EditorMod copy = original.CopyTo(Path.Combine(folder.Path, "copy"));
        Assert.Equal(original.Id, copy.Id);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(copy.DocumentPath("another_field")));
        Assert.Empty(Directory.EnumerateDirectories(Path.GetDirectoryName(copy.Directory)!, ".field-editor-copy-*"));
    }

    [Theory]
    [InlineData("/tmp")]
    [InlineData("/var/tmp")]
    public void MacSystemAliasesIdentifyTheSamePackageDuringWritesAndCopies(string temporaryDirectory)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS system directory aliases.");
        DirectoryInfo directory = Directory.CreateDirectory(Path.Combine(temporaryDirectory, $"memoria-field-editor-alias-{Guid.NewGuid():N}"));
        try
        {
            string aliasRoot = directory.FullName;
            string canonicalRoot = "/private" + aliasRoot;
            EditorMod mod = EditorMod.Create(aliasRoot, "system-path", "System path");
            string aliasPackage = Path.Combine(aliasRoot, "Memoria", mod.Id);
            Assert.Equal(Path.Combine(canonicalRoot, "Memoria", mod.Id), mod.Directory);
            Assert.Equal(mod, EditorMod.Open(aliasPackage));

            string field = mod.DocumentPath("sample");
            string aliasField = Path.Combine(aliasPackage, Path.GetRelativePath(mod.Directory, field));
            EditorFile.Write(aliasField, [1], overwrite: false);
            EditorFile.Commit(mod, new EditorFileUpdate(aliasField, EditorFile.ReadRevision(aliasField), [2]));
            Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(field));
            Assert.Throws<IOException>(() => mod.CopyTo(Path.Combine(aliasPackage, "inside")));
            EditorMod copy = mod.CopyTo(Path.Combine(aliasRoot, "copy"));
            Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(copy.DocumentPath("sample")));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void PackageWritesAndCopiesRejectCustomLinks()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix links; Windows creation requires additional machine privileges.");
        using TemporaryFolder folder = new();
        string outside = Directory.CreateDirectory(Path.Combine(folder.Path, "outside")).FullName;
        string linkedRoot = Path.Combine(folder.Path, "linked-root");
        Directory.CreateSymbolicLink(linkedRoot, outside);

        Assert.Throws<IOException>(() => EditorMod.Create(linkedRoot, "outside", "Outside"));
        Assert.Throws<IOException>(() => EditorMod.Open(linkedRoot));
        EditorMod mod = EditorMod.Create(folder.Path, "links-test", "Links test");
        Assert.Throws<IOException>(() => mod.CopyTo(linkedRoot));
        string outsideFile = Path.Combine(outside, "outside.json");
        File.WriteAllBytes(outsideFile, [1]);
        string field = mod.DocumentPath("sample");
        Directory.CreateDirectory(Path.GetDirectoryName(field)!);
        File.CreateSymbolicLink(field, outsideFile);

        Assert.Throws<IOException>(() => EditorFile.Write(field, [2], overwrite: true));
        Assert.Throws<IOException>(() => EditorFile.Commit(mod, new EditorFileUpdate(field, EditorFile.Revision([1]), [2])));
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(outsideFile));
        Assert.False(Directory.Exists(Path.Combine(outside, "Memoria")));
    }

    [Fact]
    public void BundledRescueFieldsReopenAndResaveWithoutChangingOtherProfiles()
    {
        using GameAssets assets = InstalledAssets();
        using TemporaryFolder folder = new();
        string fixtures = Path.Combine(AppContext.BaseDirectory, "RescuePackage");
        File.Copy(Path.Combine(fixtures, "mod.json"), Path.Combine(folder.Path, "mod.json"));
        EditorMod mod = EditorMod.Open(folder.Path);
        foreach (string fieldName in new[] { "bgroad_3", "bgmon_6" })
        {
            EditorFile.Write(mod.DocumentPath(fieldName), File.ReadAllBytes(Path.Combine(fixtures, fieldName + ".json")), overwrite: false);
        }
        foreach (string fieldName in new[] { "bgroad_3", "bgmon_6" })
        {
            int fieldId = assets.ReadFieldCatalog().Single(field => field.Name == fieldName).Id;
            EditorDocument document = new(new EditorField(assets, fieldId), mod);
            Assert.NotEmpty(document.ActiveEdits);
            FieldScriptCompilation before = document.Compile();
            string variants = JsonSerializer.Serialize(document.Patch.Variants, FieldScriptMods.JsonOptions);
            string key = document.Patch.Dialogue.Keys.First();
            string originalText = document.Patch.Dialogue[key]["en"];
            document.SetAuthoredText(key, "ru", "Проверка редактора");
            document.Save();
            EditorDocument saved = new(document.Field, mod);
            Assert.Equal(variants, JsonSerializer.Serialize(saved.Patch.Variants, FieldScriptMods.JsonOptions));
            Assert.Equal(originalText, saved.Patch.Dialogue[key]["en"]);
            Assert.StartsWith("Проверка редактора", saved.Patch.Dialogue[key]["ru"], StringComparison.Ordinal);
            Assert.Equal(before.Program, saved.Compile().Program);
        }
    }

    [Fact]
    public void SavingMultipleFieldsRejectsConflictingRevisionsBeforePublishingAnyDocument()
    {
        using GameAssets assets = InstalledAssets();
        using TemporaryFolder folder = new();
        EditorMod mod = EditorMod.Create(folder.Path, "combined-save", "Workshop");
        EditorDocument first = new(new EditorField(assets, 226), mod);
        EditorDocument second = new(new EditorField(assets, 219), mod);
        foreach (EditorDocument field in new[] { first, second })
        {
            field.SetDialogueBank("line", new Dictionary<string, string> { ["en"] = field.Field.Name });
        }
        EditorDocument.SaveAll([first, second]);
        foreach (EditorDocument field in new[] { first, second })
        {
            Assert.False(field.IsDirty);
            Assert.Contains(field.Field.Name, new EditorDocument(field.Field, mod).Patch.Dialogue["line"]["en"]);
            field.SetAuthoredText("line", "en", "Second draft");
        }
        EditorDocument concurrent = new(second.Field, mod);
        concurrent.SetAuthoredText("line", "en", "External edit");
        concurrent.Save();
        Assert.Throws<IOException>(() => EditorDocument.SaveAll([first, second]));
        Assert.True(first.IsDirty);
        Assert.True(second.IsDirty);
        Assert.Contains(first.Field.Name, new EditorDocument(first.Field, mod).Patch.Dialogue["line"]["en"]);
        Assert.Contains("External edit", new EditorDocument(second.Field, mod).Patch.Dialogue["line"]["en"]);
    }

    [Fact]
    public async Task NestedFormsUndoTogetherAndCancellationPreservesRedo()
    {
        using GameAssets assets = InstalledAssets();
        EditorDocument field = new(Corridor(assets), null);
        Task<bool> EditBoth() => field.EditFormAsync(async () =>
        {
            field.SetDialogueBank("prompt", new Dictionary<string, string> { ["en"] = "Ready?" });
            return await field.EditFormAsync(() =>
            {
                field.SetDialogueBank("answer", new Dictionary<string, string> { ["en"] = "Go." });
                return Task.FromResult(true);
            });
        });
        Assert.True(await EditBoth());
        Assert.Equal(2, field.Patch.Dialogue.Count);
        field.Undo();
        Assert.False(field.IsDirty);
        Assert.False(await field.EditFormAsync(async () =>
        {
            await EditBoth();
            return false;
        }));
        Assert.False(field.IsDirty);
        Assert.True(field.CanRedo);
        field.Redo();
        Assert.Equal(2, field.Patch.Dialogue.Count);
    }

    private static GameAssets InstalledAssets()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(path is not null && File.Exists(Path.Combine(path, "FF8_EN.exe")), "Set MEMORIA_FF8_GAME_DIR to installed Classic English FFVIII resources.");
        return new GameAssets(path!);
    }

    private static EditorField Corridor(GameAssets assets)
    {
        FieldCatalogEntry entry = assets.ReadFieldCatalog().Single(field => field.Name == "bgroad_3");
        return new(assets, entry.Id);
    }

    private sealed class TemporaryFolder : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("memoria-field-editor-tests-");

        public TemporaryFolder()
        {
            Path = directory.CreateSubdirectory("contents").FullName;
        }

        public string Path { get; }

        public void Dispose()
        {
            string temp = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(System.IO.Path.GetTempPath()));
            Assert.Equal(temp, directory.Parent!.FullName, ignoreCase: OperatingSystem.IsWindows());
            Assert.StartsWith("memoria-field-editor-tests-", directory.Name, StringComparison.Ordinal);
            directory.Delete(recursive: true);
        }
    }
}
