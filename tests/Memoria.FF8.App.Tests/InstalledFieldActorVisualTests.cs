using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class InstalledFieldActorVisualTests(ITestOutputHelper output)
{
    [Fact]
    public void PackageLocalVisualBelongsToOneScriptActorAcrossTalkAndRestore()
    {
        const int fieldId = 226;
        const string fieldName = "bgroad_3";
        const int donorField = 142;
        const string visualPath = "visuals/visitor.glb";
        string game = TestResources.GameDirectory;
        using GameAssets original = new(game);
        FieldAssets field = original.LoadField(fieldId);
        FieldAssets donor = original.LoadField(donorField);
        int donorId = Enumerable.Range(0, donor.Models.Count).First(index => donor.Models[index].Animations is [var idle, ..] && idle.Frames.Count > 0);
        FieldScriptActorModel actorModel = new() { FieldId = donorField, ModelId = donorId };
        FieldScriptActor Actor(string name, bool local)
        {
            int y = local ? 76 : 108;
            var point = Enumerable.Range(27, 105).Select(distance => (X: 1234 - distance, Triangle: FieldPartyTraceGeometry.Resolve(field.Walkmesh, 1234 - distance, y, -242)))
                .First(point => point.Triangle is int tri && FieldPartyTraceGeometry.ContainsPoint(field.Walkmesh, tri, point.X, y, -242));
            return new()
            {
                Name = name,
                Model = local ? actorModel with { VisualAsset = visualPath } : actorModel,
                Placement = new() { X = point.X, Y = y, Z = -242, Triangle = point.Triangle!.Value, Direction = 64 },
                Handlers = [new() { Name = "conversation", Event = FieldScriptActorEvent.Talk, Actions = [new() { Opcode = "PSHN_L", Parameter = 0 }, new() { Text = name }, new() { Opcode = "PSHN_L", Parameter = 36 }, new() { Opcode = "PSHN_L", Parameter = 8 }, new() { Opcode = "AMESW" }] }]
            };
        }
        FieldScriptPatch patch = new()
        {
            SchemaVersion = 1, FieldId = fieldId, FieldName = fieldName,
            Actors = [Actor("visitor", true), Actor("neighbour", false)],
            Dialogue = new() { ["visitor"] = new() { ["en"] = "The visitor speaks." }, ["neighbour"] = new() { ["en"] = "The neighbour speaks." } }
        };
        DirectoryInfo temp = Directory.CreateTempSubdirectory("field-actor-visual-");
        try
        {
            string mods = Path.Combine(temp.FullName, "Mods");
            string package = Path.Combine(mods, "Memoria", "visitor-example");
            Directory.CreateDirectory(Path.Combine(package, "visuals"));
            Directory.CreateDirectory(Path.Combine(package, "field-scripts"));
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"visitor-example","name":"Visitor example","package":"Memoria","description":{"en":"Adds two corridor visitors."}}""");
            File.WriteAllText(Path.Combine(package, "mod.ini"), "enabled = 1");
            File.WriteAllText(Path.Combine(package, "field-scripts", fieldName + ".json"), JsonSerializer.Serialize(patch, FieldScriptMods.JsonOptions));
            File.WriteAllBytes(Path.Combine(package, visualPath), InstalledFieldVisualBindingTests.PlainGlb("prop", 0));
            ModDirectories locations = new(mods, [mods], Path.Combine(temp.FullName, "settings"), Path.Combine(temp.FullName, "legacy"));
            using GameResourceHost host = new(game, temp.FullName, watch: false, modsDirectory: mods, resourceLanguage: "en", modLocations: locations);
            Assert.Contains(host.Mods.Catalog.Packages, entry => entry.Id == "Memoria/visitor-example" && entry.Status == ModEffectiveStatus.Active);
            LaunchOptions options = new() { GameDirectory = game, ModsDirectory = mods, ResourceLanguage = "en", FieldEditorFreshEntry = true, FieldEditorTargetField = fieldId };
            FieldEditorTestState setup = new(Story: 17, Party: [0], Bytes: new Dictionary<int, int> { [434] = 24 }, Spawn: new(186, new(1234, 76, -242), 192));
            GameSession session = FieldEditorStartup.CreateSession(options, setup, out SceneEventState? initial, host);
            using GameWorld world = new(session, game, resources: host.Resources, modelOverrides: host, readSceneMods: () => host.SceneMods)
            {
                EditorInitialScene = initial,
                EditorInitialParty = FieldEditorStartup.FieldParty(options, setup)
            };
            Assert.True(world.EnsureField());
            Advance(world, () => world.Events.NextTrigger.Kind == PlayerTriggerKind.Playable);
            FieldScriptActorBinding visitor = Assert.Single(world.Field!.ScriptActors, actor => actor.Name == "visitor");
            FieldScriptActorBinding neighbour = Assert.Single(world.Field.ScriptActors, actor => actor.Name == "neighbour");
            Assert.Equal(visualPath, visitor.VisualAsset);
            Assert.Null(neighbour.VisualAsset);
            int visual = CheckOwners(world);
            world.SetRenderSize(640, 448);
            world.CommitFieldPresentation();
            byte[] drawn = world.Render(TimeSpan.Zero, rareCardMarkers: false).ToArray();
            world.ApplyDebug(new(DebugSceneTarget.Actor, ActorId: visitor.ObjectId, Visible: false));
            world.CommitFieldPresentation();
            byte[] hidden = world.Render(TimeSpan.Zero, rareCardMarkers: false);
            int visiblePixels = Enumerable.Range(0, drawn.Length / 4).Count(index => !drawn.AsSpan(index * 4, 4).SequenceEqual(hidden.AsSpan(index * 4, 4)));
            Assert.True(visiblePixels > 0);
            world.ApplyDebug(new(DebugSceneTarget.Clear));
            long frame = world.Events.Frame;
            byte[] program = world.Field.Jsm.ToArray();
            File.WriteAllBytes(Path.Combine(package, visualPath), InstalledFieldVisualBindingTests.PlainGlb("prop", 0, 0.2f));
            host.Mods.Refresh();
            Assert.True(SpinWait.SpinUntil(() => host.Pump(force: true), TimeSpan.FromSeconds(15)), $"Refresh {host.Mods.View.Outcome}, pending {host.Mods.IsReloadPending}. {string.Join(Environment.NewLine, host.Mods.Diagnostics)}");
            Assert.Equal(visual, CheckOwners(world));
            Assert.Equal(frame, world.Events.Frame);
            Assert.Equal(program, world.Field.Jsm);
            Assert.Equal(program, host.Resources.Read(new($"field/{fieldName}/{fieldName}.jsm")));
            byte[] refreshed = world.Render(TimeSpan.Zero, rareCardMarkers: false);
            int refreshedPixels = Enumerable.Range(0, drawn.Length / 4).Count(index => !drawn.AsSpan(index * 4, 4).SequenceEqual(refreshed.AsSpan(index * 4, 4)));
            Assert.True(refreshedPixels > 0);
            Assert.Equal(visitor.ObjectId, world.Events.SelectInteractionTarget());
            Assert.True(world.Apply(new(PlayerActionKind.Confirm)).Accepted);
            Advance(world, () => world.Events.CurrentDialogue is { } dialogue && dialogue.ObjectId == visitor.ObjectId && world.Events.CanReceiveDialogueInput(dialogue));
            Assert.Contains("The visitor speaks.", world.Events.CurrentDialogue!.Text);
            string save = Path.Combine(temp.FullName, "conversation.ff8save");
            session.Save(save, compact: true);
            using GameWorld restored = new(new(GameSession.Load(save)), game, resources: host.Resources, modelOverrides: host, readSceneMods: () => host.SceneMods);
            Assert.True(restored.EnsureField());
            Assert.Equal(world.Events.Frame, restored.Events.Frame);
            Assert.Equal(visual, CheckOwners(restored));
            Assert.Contains("The visitor speaks.", restored.Events.CurrentDialogue!.Text);
            Assert.True(restored.Apply(new(PlayerActionKind.Confirm)).Accepted);
            Advance(restored, () => !restored.Events.IsDialogueOpen);
            output.WriteLine($"{fieldName}, visitor {visitor.ObjectId}, neighbour {neighbour.ObjectId}, native model {visitor.VisualSourceSlot}, visual {visual}, {visiblePixels} drawn pixels and {refreshedPixels} changed pixels after package refresh. Dialogue resumed at frame {world.Events.Frame}.");

            int CheckOwners(GameWorld current)
            {
                current.CommitFieldPresentation();
                ActorState owned = current.Events.Actors[visitor.ObjectId];
                ActorState other = current.Events.Actors[neighbour.ObjectId];
                Assert.True(owned.Active && owned.Visible && other.Active && other.Visible);
                Assert.Equal(other.RenderModelId, owned.RenderModelId);
                Assert.Equal(visitor.VisualSourceSlot, owned.RenderModelId);
                FieldModel originalSlot = current.Field!.Models[owned.RenderModelId];
                Assert.Null(originalSlot.VisualRig);
                Assert.Equal(donor.Models[donorId].Name, originalSlot.Name);
                Assert.Equal(donor.Models[donorId].Bones.ToArray(), originalSlot.Bones.ToArray());
                Assert.Equal(donor.Models[donorId].Vertices.ToArray(), originalSlot.Vertices.ToArray());
                Assert.Equal(other.RenderModelId, current.CreateVisual(other).ModelId);
                int presented = current.CreateVisual(owned).ModelId;
                Assert.True(presented >= current.Field.Models.Count);
                return presented;
            }
        }
        finally
        {
            temp.Delete(true);
        }
    }

    private static void Advance(GameWorld world, Func<bool> settled)
    {
        for (int step = 0; step < 700 && !settled(); step++)
        {
            world.EnsureField();
            world.Events.Step();
        }
        Assert.True(settled(), $"The scripted field actor did not settle by frame {world.Events.Frame}.");
    }
}
