using System.Text.Json.Nodes;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor.Tests;

public sealed class EditorPresentationDocumentTests
{
    [Fact]
    public void InstalledClassroomHallAnimationSpeedUsesItsOwnGuardedOperandAndUndo()
    {
        string? install = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(install is not null && File.Exists(Path.Combine(install, "FF8_EN.exe")), "Set MEMORIA_FF8_GAME_DIR to installed Classic English FFVIII resources.");
        using GameAssets assets = new(install!);
        EditorField field = new(assets, 142);
        int[] modules = assets.LoadField(field.Id).Background.Select(tile => tile.AnimationId).Distinct().ToArray();
        IReadOnlyList<EditorDecorationAction> actions = modules.Select(field.DecorationActions)
            .First(actions => actions.Any(action => action is { Opcode: Jsm.Opcode.BGANIMESPEED, LiteralSite: not null })
                && actions.Any(action => action is { Opcode: Jsm.Opcode.BGANIME or Jsm.Opcode.RBGANIME, LiteralSite: not null }));
        EditorSite speed = actions.First(action => action is { Opcode: Jsm.Opcode.BGANIMESPEED, LiteralSite: not null }).LiteralSite!;
        EditorDocument document = new(field, null);
        document.SetValues(speed, [document.Value(speed, 0) + 1]);
        FieldScriptEdit edit = Assert.Single(document.ActiveEdits);
        Assert.Equal(speed.ScriptPointer, edit.ScriptPointer);
        Assert.Equal(speed.Arguments[0].Operation, edit.Operation);
        Assert.Equal(field.Word(edit.Operation), Assert.Single(edit.Expect));
        Assert.NotEqual(field.Program, document.Compile().Program);
        document.Undo();
        Assert.Equal(field.Program, document.Compile().Program);
    }

    [Fact]
    public void DecorationVisibilityPreservesItsLayerStateDepthAndOtherPresentationWhenReopened()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-field-decorations-");
        try
        {
            EditorMod mod = EditorMod.Create(Path.Combine(temp.FullName, "mods"), "decorations-test", "Decorations Test");
            string path = Path.Combine(mod.Directory, "fields", "bg2f_22.json");
            byte[] baseline = """
                {
                  "schemaVersion": 1,
                  "fieldId": 142,
                  "fieldName": "bg2f_22",
                  "backgrounds": [
                    {"layer": 1, "moduleId": 5, "state": 1, "depth": 11, "visible": true}
                  ],
                  "movement": {"rotationDegrees": 13},
                  "actors": [{"objectId": 5, "model": {"fieldId": 142, "modelId": 0}}]
                }
                """u8.ToArray();
            EditorFile.Write(path, baseline, overwrite: false);
            EditorPresentationDocument draft = new(142, "bg2f_22", mod);
            JsonObject? before = draft.Snapshot();
            FieldBackgroundPatch selected = new() { Layer = 1, ModuleId = 5, State = 1, Depth = 23, Visible = true };
            Assert.True(draft.SetBackground(selected, false));
            Assert.False(draft.SetBackground(selected, false));
            Assert.Equal(2, draft.Backgrounds.Count);
            Assert.False(draft.Background(selected)!.Visible);
            Assert.True(draft.Background(selected with { Depth = 11 })!.Visible);
            EditorMod staging = Stage(draft, mod, temp);
            Assert.Equal(baseline, File.ReadAllBytes(path));
            EditorPresentationDocument staged = new(142, "bg2f_22", staging);
            Assert.False(staged.Background(selected)!.Visible);
            Assert.True(JsonNode.DeepEquals(before!["actors"], staged.Snapshot()!["actors"]));
            Assert.True(JsonNode.DeepEquals(before["movement"], staged.Snapshot()!["movement"]));
            draft.Restore(before);
            Assert.False(draft.IsDirty);
            Assert.True(draft.SetBackground(selected, false));
            Commit(draft, mod);
            EditorPresentationDocument reopened = new(142, "bg2f_22", mod);
            Assert.False(reopened.Background(selected)!.Visible);
            Assert.True(reopened.SetBackground(selected, null));
            Commit(reopened, mod);
            Assert.Equal(JsonNode.Parse(baseline)!.AsObject()["backgrounds"]!.ToJsonString(),
                new EditorPresentationDocument(142, "bg2f_22", mod).Snapshot()!["backgrounds"]!.ToJsonString());
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void ActorEditsPreserveOtherFieldOperationsAndStageUndoWithoutChangingSource()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-field-presentation-");
        try
        {
            EditorMod mod = EditorMod.Create(Path.Combine(temp.FullName, "mods"), "presentation-test", "Presentation Test");
            string path = Path.Combine(mod.Directory, "fields", "bgmon_6.json");
            byte[] baseline = """
                {
                  "schemaVersion": 1,
                  "fieldId": 219,
                  "fieldName": "bgmon_6",
                  "backgrounds": [{"layer": 0, "moduleId": 2, "state": 1, "visible": false}],
                  "movement": {"rotationDegrees": 13},
                  "actors": [
                    {"objectId": 5, "model": {"fieldId": 219, "modelId": 4}, "direction": 23, "when": {"moduleId": 1, "state": 2}},
                    {"objectId": 9, "model": {"fieldId": 226, "modelId": 2}, "animationId": 3}
                  ]
                }
                """u8.ToArray();
            EditorFile.Write(path, baseline, overwrite: false);
            EditorPresentationDocument draft = new(219, "bgmon_6", mod);
            JsonObject? before = draft.Snapshot();
            FieldActorPatch selected = draft.Actor(5)! with { BattleEnemyId = 51, Scale = 0.75f, AnimationId = 2, WhenVariable = new() { Name = "rescueStage", EqualsValue = 2 } };
            Assert.True(draft.SetActor(5, selected));
            Assert.False(draft.SetActor(5, selected));
            Assert.True(draft.IsDirty);
            JsonObject? edited = draft.Snapshot();
            EditorMod staging = Stage(draft, mod, temp);
            string stagedFile = Path.Combine(staging.Directory, "fields", "bgmon_6.json");
            EditorPresentationDocument staged = new(219, "bgmon_6", staging);
            Assert.Equal(51, staged.Actor(5)!.BattleEnemyId);
            Assert.Equal(23f, staged.Actor(5)!.Direction);
            Assert.Equal(1, staged.Actor(5)!.When!.ModuleId);
            Assert.Equal(3, staged.Actor(9)!.AnimationId);
            Assert.Equal(2, staged.Actor(5)!.WhenVariable!.EqualsValue);
            foreach (string key in new[] { "backgrounds", "movement" })
            {
                Assert.True(JsonNode.DeepEquals(before![key], staged.Snapshot()![key]));
            }
            Assert.Equal(baseline, File.ReadAllBytes(path));
            Assert.True(draft.SetActor(5, null));
            staging = Stage(draft, mod, temp);
            Assert.Null(new EditorPresentationDocument(219, "bgmon_6", staging).Actor(5));
            draft.Restore(edited);
            staging = Stage(draft, mod, temp);
            Assert.Equal(selected, new EditorPresentationDocument(219, "bgmon_6", staging).Actor(5));
            draft.Restore(before);
            Assert.False(draft.IsDirty);
            Assert.True(File.Exists(stagedFile));
            draft.Restore(edited);
            Commit(draft, mod);
            Assert.False(draft.IsDirty);
            Assert.Equal(selected, new EditorPresentationDocument(219, "bgmon_6", mod).Actor(5));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void DeletingTheLastActorRemovesOnlyTheStagedPatchAndRefusesAnExternalSaveConflict()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-field-presentation-delete-");
        try
        {
            EditorMod mod = EditorMod.Create(Path.Combine(temp.FullName, "mods"), "presentation-test", "Presentation Test");
            EditorPresentationDocument draft = new(226, "bgroad_3", mod);
            FieldActorPatch actor = new() { ObjectId = 11, Model = new() { FieldId = 226, ModelId = 1 } };
            Assert.True(draft.SetActor(actor.ObjectId, actor));
            Commit(draft, mod);
            string sourceFile = Path.Combine(mod.Directory, "fields", "bgroad_3.json");
            Assert.True(draft.SetActor(actor.ObjectId, null));
            EditorMod stage = Stage(draft, mod, temp);
            string stagedFile = Path.Combine(stage.Directory, "fields", "bgroad_3.json");
            Assert.False(File.Exists(stagedFile));
            Assert.True(File.Exists(sourceFile));
            EditorFileUpdate pending = Assert.IsType<EditorFileUpdate>(draft.PrepareSave(mod));
            File.AppendAllText(sourceFile, "\n");
            Assert.Throws<IOException>(() => EditorFile.Commit(mod, pending));
            Assert.True(draft.IsDirty);
            Assert.True(File.Exists(sourceFile));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static EditorMod Stage(EditorPresentationDocument draft, EditorMod mod, DirectoryInfo temp)
    {
        return mod.CopyTo(Path.Combine(temp.FullName, Guid.NewGuid().ToString("N")), staged =>
        {
            EditorFileUpdate update = Assert.IsType<EditorFileUpdate>(draft.PrepareSave(staged));
            EditorFile.Commit(staged, update);
        });
    }

    private static void Commit(EditorPresentationDocument draft, EditorMod mod)
    {
        EditorFileUpdate update = Assert.IsType<EditorFileUpdate>(draft.PrepareSave(mod));
        EditorFile.Commit(mod, update);
        draft.AcceptSave(update);
    }
}
