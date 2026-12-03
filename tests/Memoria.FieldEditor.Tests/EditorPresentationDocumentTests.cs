using System.Text.Json.Nodes;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor.Tests;

public sealed class EditorPresentationDocumentTests
{
    [Fact]
    public void ActorEditsPreserveOtherFieldOperationsAndStageUndoWithoutChangingSource()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-field-presentation-");
        try
        {
            EditorMod mod = EditorMod.Create(temp.FullName, "presentation-test", "Presentation Test");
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
            string staging = Path.Combine(temp.FullName, "stage");
            draft.WriteToStage(staging);
            string stagedFile = Path.Combine(staging, "fields", "bgmon_6.json");
            EditorPresentationDocument staged = new(219, "bgmon_6", new(staging, mod.Id, mod.Name));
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
            draft.WriteToStage(staging);
            Assert.Null(new EditorPresentationDocument(219, "bgmon_6", new(staging, mod.Id, mod.Name)).Actor(5));
            draft.Restore(edited);
            draft.WriteToStage(staging);
            Assert.Equal(selected, new EditorPresentationDocument(219, "bgmon_6", new(staging, mod.Id, mod.Name)).Actor(5));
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
            EditorMod mod = EditorMod.Create(temp.FullName, "presentation-test", "Presentation Test");
            EditorPresentationDocument draft = new(226, "bgroad_3", mod);
            FieldActorPatch actor = new() { ObjectId = 11, Model = new() { FieldId = 226, ModelId = 1 } };
            Assert.True(draft.SetActor(actor.ObjectId, actor));
            Commit(draft, mod);
            string sourceFile = Path.Combine(mod.Directory, "fields", "bgroad_3.json");
            string stage = Path.Combine(temp.FullName, "stage");
            string stagedFile = Path.Combine(stage, "fields", "bgroad_3.json");
            EditorFile.Write(stagedFile, File.ReadAllBytes(sourceFile), overwrite: false);
            Assert.True(draft.SetActor(actor.ObjectId, null));
            draft.WriteToStage(stage);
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

    private static void Commit(EditorPresentationDocument draft, EditorMod mod)
    {
        EditorFileUpdate update = Assert.IsType<EditorFileUpdate>(draft.PrepareSave(mod));
        EditorFile.Commit(mod, update);
        draft.AcceptSave(update);
    }
}
