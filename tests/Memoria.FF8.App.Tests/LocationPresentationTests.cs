using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class LocationPresentationTests
{
    [Fact]
    public void OriginalPlaceNamesUsePersistentFieldWordAndCurrentWorldCoordinates()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed area and world resources are required.");
        using GameAssets assets = new(directory);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        GameState field = new() { Scene = SceneKind.Field, FieldId = 618, FieldName = "fhpanel1", EventState = JsonSerializer.SerializeToElement(new { Scene = new { PlaceId = 148 } }) };
        Assert.Equal("FH- Sun Panel", LiveMenuData.Build(field, catalog: catalog).Location);
        Assert.Equal("FH- Sun Panel", LiveMenuData.Build(field with { FieldId = 619, FieldName = "another_file" }, catalog: catalog).Location);
        Assert.Equal("Deling City- Gateway", LiveMenuData.Build(field, catalog: catalog, placeId: 132).Location);
        GameState world = field with { Scene = SceneKind.WorldMap, World = new WorldState { X = 12875, Z = -26746 } };
        Assert.Equal(1, catalog.LocationId(world, 148));
        Assert.Equal("Balamb- Alcauld Plains", LiveMenuData.Build(world, catalog: catalog, placeId: 148).Location);
        Assert.Equal("Unavailable", LiveMenuData.Build(new GameState(), catalog: catalog).Location);
        Assert.Null(catalog.PlaceName(-1));
        Assert.Null(catalog.PlaceName(65535));
    }

    [Fact]
    public void OnlyAnExecutedWorldDepartureSeedsTheNextFieldsPlace()
    {
        NativeWorldControlState controls = NativeWorldControlState.CreateNewGame();
        NativeWorldTransitionRequest request = new(1, 100, 1, NativeWorldTransitionOrigin.Script, new WorldTransition(0, 0, 0), controls, controls, controls);
        var sceneJson = JsonSerializer.SerializeToNode(new SceneEventState())!;
        sceneJson["WorldTransitionRequest"] = JsonSerializer.SerializeToNode(request);
        SceneEventState departedWorld = sceneJson.Deserialize<SceneEventState>()!;
        WorldState departure = new() { X = 12875, Z = -26746 };
        GameState arrival = new() { Scene = SceneKind.Field, FieldId = 106, FieldArrival = new(106, 0, 0, 0, 0), FieldLoadContext = NativeFieldLoadContext.FromWorldReturn(106), DepartingWorldState = departure };
        Assert.Same(departure, GameWorld.GetWorldPlaceArrival(new SceneEventState(), arrival));
        Assert.Same(departure, GameWorld.GetWorldPlaceArrival(departedWorld, arrival with { FieldLoadContext = null }));
        Assert.Null(GameWorld.GetWorldPlaceArrival(new SceneEventState(), arrival with { FieldLoadContext = null }));
        Assert.Null(GameWorld.GetWorldPlaceArrival(departedWorld, arrival with { FieldLoadContext = NativeFieldLoadContext.FromFieldRequest(106) }));
        Assert.Null(GameWorld.GetWorldPlaceArrival(departedWorld, arrival with { FieldLoadContext = NativeFieldLoadContext.FromWorldReturn(107) }));
        Assert.Null(GameWorld.GetWorldPlaceArrival(departedWorld, arrival with { FieldArrival = null }));
        Assert.Null(GameWorld.GetWorldPlaceArrival(departedWorld, arrival with { DepartingWorldState = null }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ColdWorldSaveSeedsOriginalPlaceOnItsNextFieldArrival(bool priorNativeRail)
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed field and world resources are required.");
        using GameAssets assets = new(directory);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: true);
        GameplaySaveProgression progress = document.Progression!;
        GameplaySaveWorldData savedWorld = progress.World!;
        if (priorNativeRail)
        {
            savedWorld = savedWorld with { UnresolvedEntry = new([.. Enumerable.Repeat(new NativeSavedWorldPose(0, 0, 0, 0), 8)], 0, 0, 22, 255, 255, 0, 2) };
        }
        document = document with
        {
            Resume = document.Resume with { World = new(30240, -29393, -691, 165, 0) { AnimationVariant = 0 } },
            Progression = progress with { World = savedWorld, Story = progress.Story with { WorldEntry = NativeWorldEntryMemory.CreateNewGame().WriteBytes(256, 2, 17).Bytes } }
        };
        GameSession session = new(GameplaySaveSessionLoader.Restore(document, directory, sharedAssets: assets));
        using GameWorld world = new(session, directory, sharedAssets: assets);
        world.EnsureField();
        Assert.Equal(priorNativeRail ? 2 : 0, session.State.World!.NativeFootRuntime!.MapDisplayMode);
        Assert.Null(session.State.SavedWorld!.UnsupportedEntry);
        Assert.Equal(321, world.Events.Scene.PlaceId);
        Assert.Null(world.Events.Scene.WorldTransitionRequest);
        Assert.Null(session.State.DepartingWorldState);

        PlayerActionResult result = world.Apply(new(PlayerActionKind.Wait, Frames: 32));
        Assert.Equal(PlayerTriggerKind.FieldTransition, result.Trigger.Kind);
        Assert.Equal(136, result.Trigger.FieldId);
        Assert.Equal(NativeFieldLoadOrigin.WorldReturn, session.State.FieldLoadContext!.Origin);
        Assert.Equal(1, session.State.SavedWorld!.FootReturn!.MapLocationId);
        Assert.Null(world.Events.Scene.WorldTransitionRequest);
        Assert.True(world.EnsureField());
        Assert.Equal(1, world.Events.Scene.PlaceId);
    }

    [Fact]
    public void WindowTitleKeepsSceneIdentityAndSpeedWithCompactWorldCoordinates()
    {
        GameState field = new() { Scene = SceneKind.Field, FieldId = 618, FieldName = "fhpanel1" };
        string title = LocationWindowTitle.Format(field, null, null, 461, 3);
        Assert.Contains("Field 618:fhpanel1", title);
        Assert.Contains("F461", title);
        Assert.Contains("618:actual_archive_name", LocationWindowTitle.Format(field with { FieldName = "field_618" }, null, null, 461, 1, fieldName: "actual_archive_name"));
        Assert.EndsWith(" | x3", title);
        GameState world = field with { Scene = SceneKind.WorldMap, World = new WorldState { X = 12875, Z = -26746, NativeHeight = -303, Frame = 1641 }, WorldArrival = new WorldTransition(0, 0, -1) };
        title = LocationWindowTitle.Format(world, null, null, 461, 1, 1);
        Assert.Contains("World S", title);
        Assert.Contains("P1 XYZ(12875,-303,-26746)", title);
        Assert.Contains("F1641", title);
        Assert.DoesNotContain("fhpanel1", title);
    }
}
