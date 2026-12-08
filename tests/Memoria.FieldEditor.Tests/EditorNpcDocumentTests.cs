using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor.Tests;

public sealed class EditorNpcDocumentTests
{
    [Fact]
    public void MergingNpcDraftUsesStableNamesAndKeepsUndoAndConflicts()
    {
        using GameAssets assets = InstalledAssets();
        EditorField field = new(assets, 226);
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-editor-npc-merge-");
        try
        {
            EditorMod mod = EditorMod.Create(temp.FullName, "npc-merge", "NPC merge");
            EditorDocument installed = new(field, mod);
            FieldScriptActor existing = Actor("guide");
            installed.SetNpc(existing);
            installed.Save();
            EditorDocument draft = new(field, null);
            draft.SetNpc(Actor("guide"));
            draft.SetNpc(Actor("visitor"));
            EditorDocument merged = draft.MergeInto(mod);
            Assert.Equal(new[] { "guide", "visitor" }, merged.Npcs.Select(actor => actor.Name));
            Assert.True(merged.CanUndo);
            merged.Undo();
            Assert.Equal("guide", Assert.Single(merged.Npcs).Name);
            merged.Redo();
            merged.Save();
            Assert.Equal(new[] { "guide", "visitor" }, new EditorDocument(field, mod).Npcs.Select(actor => actor.Name));
            draft.SetNpc(existing with { DisplayName = "Changed guide" });
            InvalidDataException conflict = Assert.Throws<InvalidDataException>(() => draft.MergeInto(mod));
            Assert.Contains("guide", conflict.Message, StringComparison.Ordinal);
            Assert.Null(new EditorDocument(field, mod).Npcs.Single(actor => actor.Name == "guide").DisplayName);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void NpcVisibilityAndActionsProtectTheMatchingNamedVariableDeclarations()
    {
        using GameAssets assets = InstalledAssets();
        EditorDocument draft = new(new(assets, 226), null);
        FieldScriptVariableDeclaration global = new("enabled", FieldScriptVariableScope.Global, 1);
        FieldScriptVariableDeclaration local = new("enabled", FieldScriptVariableScope.Field);
        draft.Declare(global);
        draft.Declare(local);
        FieldScriptActor actor = Actor("guide");
        draft.SetNpc(actor with
        {
            Visibility = new() { Variable = "enabled" },
            Handlers =
            [
                new() { Name = "mark", Actions = [new() { Opcode = "PSHN_L", Parameter = 1 }, new() { Write = new(FieldScriptVariableScope.Field, "enabled") }] }
            ]
        });
        Assert.Throws<InvalidDataException>(() => draft.RemoveVariable(global));
        Assert.Throws<InvalidDataException>(() => draft.RemoveVariable(local));
        draft.SetNpc(actor with { Visibility = new() { Variable = "enabled" } });
        draft.RemoveVariable(local);
        Assert.Equal(global, Assert.Single(draft.Patch.Variables));
        draft.SetNpc(actor);
        draft.RemoveVariable(global);
        Assert.Empty(draft.Patch.Variables);
    }

    [Fact]
    public void Script_only_actor_can_edit_handlers_without_acquiring_a_model_or_placement()
    {
        using GameAssets assets = InstalledAssets();
        EditorDocument draft = new(new(assets, 226), null);
        draft.SetNpc(new() { Name = "controller", ScriptOnly = true });
        draft.SetNpcHandler("controller", new() { Name = "update", Event = FieldScriptActorEvent.Update });

        FieldEditorPick pick = new(null, 186, new(1234, 76, -242));
        Assert.Throws<InvalidOperationException>(() => draft.SetNpcPlacement("controller", pick));
        Assert.Throws<InvalidOperationException>(() => draft.SetNpcDirection("controller", 64));
        FieldScriptActor actor = Assert.Single(draft.Npcs);
        Assert.True(actor.ScriptOnly);
        Assert.Null(actor.Model);
        Assert.Null(actor.Placement);
        Assert.Equal(FieldScriptActorEvent.Update, Assert.Single(actor.Handlers).Event);
    }

    private static FieldScriptActor Actor(string name)
    {
        return new() { Name = name, Model = new() { ModelId = 0 }, Placement = new() { Triangle = 186, X = 1234, Y = 76, Z = -242 } };
    }

    private static GameAssets InstalledAssets()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(path is not null && File.Exists(Path.Combine(path, "FF8_EN.exe")), "Set MEMORIA_FF8_GAME_DIR to installed Classic English FFVIII resources.");
        return new(path!);
    }
}
