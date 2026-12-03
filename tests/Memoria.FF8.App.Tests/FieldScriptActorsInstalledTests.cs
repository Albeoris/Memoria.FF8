using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class FieldScriptActorsInstalledTests
{
    [Fact]
    public void IndependentPackageActorsUseTheInstalledFieldTalkAndCanReopenAnActiveConversation()
    {
        const int fieldId = 226;
        const int donorField = 142;
        const string fieldName = "bgroad_3";
        const string firstPackage = "example-pupil";
        const string secondPackage = "example-visitor";
        const string dialogue = "The library closes soon.";
        string game = TestResources.GameDirectory;
        using GameAssets original = new(game);
        FieldAssets stockField = original.LoadField(fieldId);
        FieldAssets donor = original.LoadField(donorField);
        int donorModel = Enumerable.Range(0, donor.Models.Count).First(index => donor.Models[index].Animations is [var idle, ..] && idle.Frames.Count > 0);
        JsmProgram stock = JsmProgram.Read(stockField.Jsm);
        var points = Enumerable.Range(27, 105).Select(distance => (X: 1234 - distance, Y: 76)).ToArray();
        var location = points.Select(point => (point.X, point.Y, Triangle: FieldPartyTraceGeometry.Resolve(stockField.Walkmesh, point.X, point.Y, -242)))
            .First(point => point.Triangle is int tri && FieldPartyTraceGeometry.ContainsPoint(stockField.Walkmesh, tri, point.X, point.Y, -242));
        FieldScriptActor actor = new()
        {
            Name = "pupil",
            DisplayName = "Library pupil",
            Model = new() { FieldId = donorField, ModelId = donorModel },
            Placement = new() { X = location.X, Y = location.Y, Z = -242, Triangle = location.Triangle!.Value, Direction = 64 },
            Visibility = new() { StoryMinimum = 17, StoryMaximum = 17, PartyMember = 0, Variable = "open" },
            Handlers =
            [
                new() { Name = "markSeen", Subroutine = true, Actions = [Push(1), new() { Write = new(FieldScriptVariableScope.Global, "talked") }] },
                new()
                {
                    Name = "conversation",
                    Event = FieldScriptActorEvent.Talk,
                    Actions = [new() { Opcode = "REQEW", Call = new() { Actor = "courier", Handler = "reply" } },
                        new() { Opcode = "GJMP", Call = new() { Actor = "pupil", Handler = "markSeen" } },
                        Push(0), new() { Text = "greeting" }, Push(36), Push(8), new() { Opcode = "AMESW" }]
                }
            ]
        };
        string root = TestResources.ArtifactFile(Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "Mods");
        Install(firstPackage, actor, dialogue);
        Install(secondPackage, actor with { DisplayName = "Visiting pupil", Visibility = new() { StoryMinimum = 500 } }, "A different reply.");
        ModDirectories locations = new(mods, [mods], Path.Combine(root, "settings"), Path.Combine(root, "legacy-mods"));
        using GameResourceHost resources = new(game, applicationBaseDirectory: root, watch: false, modsDirectory: mods, resourceLanguage: "en", modLocations: locations);
        Assert.All(new[] { firstPackage, secondPackage }, package =>
        {
            var installed = resources.Mods.Catalog.Packages.SingleOrDefault(entry => entry.Id == $"Memoria/{package}");
            Assert.True(installed is { Status: ModEffectiveStatus.Active }, string.Join(" | ", resources.Mods.Diagnostics.Select(item => item.Code + ": " + item.Message)));
        });
        LaunchOptions options = new() { GameDirectory = game, ModsDirectory = mods, ResourceLanguage = "en", FieldEditorFreshEntry = true, FieldEditorTargetField = fieldId };
        FieldEditorTestState test = new(Story: 17, Party: [0], Bytes: new Dictionary<int, int> { [434] = 24 }, Spawn: new(186, new(1234, 76, -242), 192));
        GameSession session = FieldEditorStartup.CreateSession(options, test, out SceneEventState? startupScene, resources);
        using GameWorld world = Open(session, startupScene, FieldEditorStartup.FieldParty(options, test));
        world.EnsureField();
        Advance(world, () => world.Events.NextTrigger.Kind == PlayerTriggerKind.Playable);
        FieldAssets composed = Assert.IsType<FieldAssets>(world.Field);
        Assert.True(composed.Models.Count > stockField.Models.Count);
        FieldScriptActorBinding pupil = Assert.Single(composed.ScriptActors, binding => binding.Package == firstPackage && binding.Name == "pupil");
        FieldScriptActorBinding visitor = Assert.Single(composed.ScriptActors, binding => binding.Package == secondPackage && binding.Name == "pupil");
        Assert.NotEqual(pupil.ObjectId, visitor.ObjectId);
        JsmProgram program = JsmProgram.Read(composed.Jsm, composed.ScriptActors.Count);
        Assert.Equal(stock.NativeObjects, program.NativeObjects.Take(stock.Objects.Count));
        Assert.Equal(stock.NativeActorObjects, program.NativeActorObjects.Take(stock.NativeActorCount));
        Assert.Equal(stock.NativeScriptPointers.Select(pointer => (pointer.Index, pointer.ObjectId, pointer.Script.Id)),
            program.NativeScriptPointers.Take(stock.NativeScriptPointers.Count).Select(pointer => (pointer.Index, pointer.ObjectId, pointer.Script.Id)));
        Assert.True(world.Events.Actors[11] is { Active: true, Visible: true, X: -34, Y: -324 });
        ActorState added = world.Events.Actors[pupil.ObjectId];
        Assert.True(added.Active && added.Visible && added.TalkEnabled);
        Assert.Equal((float)location.X, added.X);
        Assert.Equal(actor.Placement.Triangle, added.WalkmeshTriangle);
        Assert.InRange(added.RenderModelId, stockField.Models.Count, composed.Models.Count - 1);
        Assert.Equal(donor.Models[donorModel].Name, composed.Models[added.RenderModelId].Name);
        Assert.False(world.Events.Actors[visitor.ObjectId].Visible);
        Assert.False(world.Events.Actors[visitor.ObjectId].TalkEnabled);
        Assert.Equal(pupil.ObjectId, world.Events.SelectInteractionTarget());
        Assert.True(world.Apply(new(PlayerActionKind.Confirm)).Accepted);
        Advance(world, () => CurrentDialogue(world));
        Assert.Equal(1, Assert.Single(session.State.FieldScriptGlobals!, variable => variable.Package == firstPackage && variable.Name == "talked").Value);
        Assert.Equal(1, Assert.Single(session.State.FieldScriptGlobals!, variable => variable.Package == firstPackage && variable.Name == "requested").Value);
        Assert.DoesNotContain(session.State.FieldScriptGlobals!, variable => variable.Package == secondPackage && variable.Name == "talked");

        string save = Path.Combine(root, "active-conversation.ff8save");
        session.Save(save, compact: true);
        GameSession resumed = new(GameSession.Load(save));
        using GameWorld reopened = Open(resumed);
        reopened.EnsureField();
        Assert.True(CurrentDialogue(reopened));
        Assert.Equal(world.Events.Frame, reopened.Events.Frame);
        Assert.Equal(1, Assert.Single(resumed.State.FieldScriptGlobals!, variable => variable.Package == firstPackage && variable.Name == "talked").Value);
        Assert.True(reopened.Apply(new(PlayerActionKind.Confirm)).Accepted);
        Advance(reopened, () => !reopened.Events.IsDialogueOpen);
        Assert.True(reopened.Events.Actors[11] is { Active: true, Visible: true, X: -34, Y: -324 });

        bool CurrentDialogue(GameWorld opened) => opened.Events.CurrentDialogue is { } current && current.ObjectId == pupil.ObjectId && current.Text.Contains(dialogue, StringComparison.Ordinal) && opened.Events.CanReceiveDialogueInput(current);

        GameWorld Open(GameSession input, SceneEventState? scene = null, IReadOnlyList<int>? party = null)
        {
            return new(input, game, resources: resources.Resources, modelOverrides: resources, readSceneMods: () => resources.SceneMods)
            {
                EditorInitialScene = scene,
                EditorInitialParty = party
            };
        }

        void Install(string package, FieldScriptActor ownedActor, string text)
        {
            string directory = Path.Combine(mods, "Memoria", package);
            Directory.CreateDirectory(Path.Combine(directory, "field-scripts"));
            File.WriteAllText(Path.Combine(directory, "mod.json"), JsonSerializer.Serialize(new { id = package, name = package, package = "Memoria", description = new { en = "Adds a pupil to the training center corridor." } }));
            File.WriteAllText(Path.Combine(directory, "mod.ini"), "enabled = 1\n");
            FieldScriptPatch patch = new()
            {
                SchemaVersion = 1, FieldId = fieldId, FieldName = fieldName,
                Actors = [ownedActor, ownedActor with { Name = "courier", DisplayName = null, Visibility = new() { StoryMinimum = 500 },
                    Handlers = [new() { Name = "reply", Actions = [Push(1), new() { Write = new(FieldScriptVariableScope.Global, "requested") }] }] }],
                Variables = [new("open", FieldScriptVariableScope.Global, 1), new("talked", FieldScriptVariableScope.Global), new("requested", FieldScriptVariableScope.Global)],
                Dialogue = new() { ["greeting"] = new() { ["en"] = text } }
            };
            File.WriteAllText(Path.Combine(directory, "field-scripts", fieldName + ".json"), JsonSerializer.Serialize(patch, FieldScriptMods.JsonOptions));
        }
    }

    private static FieldScriptAction Push(int parameter) => new() { Opcode = "PSHN_L", Parameter = parameter };

    private static void Advance(GameWorld world, Func<bool> done)
    {
        for (int step = 0; step < 700 && !done(); step++)
        {
            world.EnsureField();
            world.Events.Step();
        }
        Assert.True(done(), $"Condition did not settle on field {world.Events.FieldId}, frame {world.Events.Frame}.");
    }
}
