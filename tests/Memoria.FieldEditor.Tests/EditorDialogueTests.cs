using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor.Tests;

public sealed class EditorDialogueTests
{
    [Fact]
    public void DialogueReferencesIncludeRepeatedUsesInScriptsVariantsAndNpcHandlers()
    {
        FieldScriptEdit first = new() { ScriptPointer = 2, Operation = 30, Title = "Opening", Actions = EditorSceneActions.Parse("say hello\nsay hello") };
        FieldScriptPatch patch = new()
        {
            SchemaVersion = 1,
            FieldId = 1,
            FieldName = "room",
            Edits = [first],
            Variants = [new() { Languages = ["fr"], Edits = [first with { Actions = EditorSceneActions.Parse("say hello") }] }],
            Actors = [Guide("guide")]
        };
        ILookup<string, string> uses = EditorDocument.DialogueUses(patch);
        Assert.Equal(4, uses["hello"].Count());
        Assert.Contains(uses["hello"], value => value.Contains("2:30 Opening", StringComparison.Ordinal));
        Assert.Contains(uses["hello"], value => value.Contains("fr", StringComparison.Ordinal));
        Assert.Contains(uses["hello"], value => value.Contains("guide/talk", StringComparison.Ordinal));
        Assert.Empty(uses["Hello"]);
    }

    [Fact]
    public void SharedRepliesRequireAScopeAndForkAllLanguagesWithWindowAndPosition()
    {
        using GameAssets assets = Installed();
        EditorDocument document = new(new(assets, 226), null);
        document.SetDialogueBank("hello", new Dictionary<string, string> { ["en"] = "One", ["de"] = "Eins", ["ja"] = "一" });
        document.SetDialogueBank("guide-talk", new Dictionary<string, string> { ["en"] = "Reserved" });
        document.SetNpc(Guide("guide"));
        document.SetNpc(Guide("friend"));
        Assert.Throws<InvalidDataException>(() => document.SetQuickTalk("guide", "Two"));
        Assert.Throws<InvalidDataException>(() => document.RemoveDialogue("hello"));
        document.SetQuickTalk("guide", "Two", copyForNpc: false);
        Assert.All(document.Npcs, actor => Assert.Equal("Two", document.QuickTalk(actor)?.Text));
        document.SetQuickTalk("guide", "Three", copyForNpc: true);
        FieldScriptActor guide = document.Npcs.Single(actor => actor.Name == "guide");
        Assert.Equal("guide-talk-2", document.QuickTalk(guide)?.Key);
        Assert.Equal("Two{End}", document.Patch.Dialogue["hello"]["en"]);
        Assert.Equal("Three{End}", document.Patch.Dialogue["guide-talk-2"]["en"]);
        Assert.Equal("Eins{End}", document.Patch.Dialogue["guide-talk-2"]["de"]);
        Assert.Equal("一{End}", document.Patch.Dialogue["guide-talk-2"]["ja"]);
        FieldScriptActorHandler handler = Assert.Single(guide.Handlers);
        Assert.Equal("say guide-talk-2 2 50 30", handler.AuthoringSource);
        Assert.Equal(EditorSceneActions.Parse(handler.AuthoringSource!), handler.Actions);
        document.Undo();
        Assert.False(document.Patch.Dialogue.ContainsKey("guide-talk-2"));
        Assert.All(document.Npcs, actor => Assert.Equal("hello", document.QuickTalk(actor)?.Key));
        Assert.Single(Assert.Single(document.PreviewNpcRemoval("guide")).RemainingUses);
        document.RemoveNpc("guide", removeUnusedDialogue: true);
        Assert.True(document.Patch.Dialogue.ContainsKey("hello"));
        Assert.Empty(Assert.Single(document.PreviewNpcRemoval("friend")).RemainingUses);
        document.RemoveNpc("friend");
        document.RemoveDialogue("hello");
        Assert.Equal("guide-talk", Assert.Single(document.Patch.Dialogue).Key);
        document.Undo();
        Assert.True(document.Patch.Dialogue.ContainsKey("hello"));
    }

    [Fact]
    public void RevertDefaultsToKeepingTranslationsAndProtectsLanguagesSplitOffFromTheCurrentVariant()
    {
        using GameAssets assets = Installed();
        EditorField field = new(assets, 226);
        EditorDocument draft = new(field, null);
        draft.SetDialogueBank("hello", new Dictionary<string, string> { ["en"] = "Hello", ["fr"] = "Bonjour" });
        draft.SetEpisode(field.Handlers[60], 558, 0, "Opening", EditorSceneActions.Parse("say hello"));
        EditorChange change = Assert.Single(draft.ReadChanges());
        Assert.Empty(Assert.Single(draft.PreviewRemoval(change)).RemainingUses);
        draft.Remove(change);
        Assert.Equal("Bonjour{End}", draft.Patch.Dialogue["hello"]["fr"]);
        draft.Undo();
        FieldScriptPatch shared = draft.Patch with
        {
            BaseProgramSha256 = null,
            Languages = [],
            Edits = [],
            Variants = [new() { ProgramSha256 = field.Hash, Languages = ["en", "fr"], Edits = draft.ActiveEdits }]
        };
        DirectoryInfo temp = Directory.CreateTempSubdirectory("editor-dialogue-");
        try
        {
            EditorMod mod = EditorMod.Create(temp.FullName, "dialogue", "Dialogue");
            EditorFile.Write(mod.DocumentPath(field.Name), JsonSerializer.SerializeToUtf8Bytes(shared, FieldScriptMods.JsonOptions), overwrite: false);
            EditorDocument document = new(field, mod);
            EditorChange current = Assert.Single(document.ReadChanges());
            Assert.Contains("fr", Assert.Single(Assert.Single(document.PreviewRemoval(current)).RemainingUses), StringComparison.Ordinal);
            document.Remove(current, removeUnusedDialogue: true);
            Assert.Empty(document.ActiveEdits);
            Assert.Equal("Bonjour{End}", document.Patch.Dialogue["hello"]["fr"]);
            Assert.Throws<InvalidDataException>(() => document.RemoveDialogue("hello"));
            document.Save();
            Assert.Single(EditorDocument.DialogueUses(new EditorDocument(field, mod).Patch)["hello"]);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void KeepingTranslationsDoesNotMakeRevertedDialogueAppearActive()
    {
        using GameAssets assets = Installed();
        EditorDocument document = new(new(assets, 226), null);
        EditorSite site = document.Field.Sites.Single(site => site.Kind == EditorSiteKind.Dialogue && site.Operation == 579);
        string original = document.Line(site, "en");
        document.SetLine(site, "en", "Replacement");
        Assert.Equal("Replacement", document.Line(site, "en"));
        document.Remove(Assert.Single(document.ReadChanges()));
        Assert.Equal(original, document.Line(site, "en"));
        Assert.Single(document.Patch.Dialogue);
        document.SetQuestion(site, "en", new("Come along?", "Yes", "No", "Great.", "All right."));
        Assert.NotNull(document.Question(site, "en"));
        document.Remove(Assert.Single(document.ReadChanges()));
        Assert.Null(document.Question(site, "en"));
        Assert.Equal(4, document.Patch.Dialogue.Count);
    }

    internal static FieldScriptActor Guide(string name)
    {
        return new()
        {
            Name = name,
            Model = new() { ModelId = 0 },
            Placement = new() { Triangle = 186, X = 1234, Y = 76, Z = -242 },
            Handlers = [new() { Name = "talk", Event = FieldScriptActorEvent.Talk, Actions = EditorSceneActions.Parse("say hello 2 50 30") }]
        };
    }

    private static GameAssets Installed()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(path is not null && File.Exists(Path.Combine(path, "FF8_EN.exe")), "Set MEMORIA_FF8_GAME_DIR to installed Classic English FFVIII resources.");
        return new(path!);
    }
}
