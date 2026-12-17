using System.Numerics;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class GatewayFieldPreparationTests
{
    [Fact]
    public void Scripted_door_prepares_its_own_destination_and_preserves_a_checkpoint_between_rooms()
    {
        string directory = TestResources.GameDirectory;
        string profile = Environment.GetEnvironmentVariable("MEMORIA_FF8_PRELOAD_MODS_DIRECTORY") ?? TestResources.ArtifactDirectory;
        using GameResourceHost host = new(directory, TestResources.ArtifactDirectory, watch: false, resourceLanguage: "en", modLocations: new(profile, [profile], profile, profile));
        using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host)
        {
            PrepareGatewayBackgroundAtlas = true,
            AllocateSoftwareFieldFramebuffer = false,
            DeferFieldDepartureCapture = true
        };
        world.EnsureField();
        if (session.State.RandomEncounters is { } encounters)
        {
            session.SetRandomEncounters(encounters with { Enabled = false });
        }
        session.SetWorldEntryMemory(session.WorldEntryMemory!.WriteBytes(256, 2, 438));
        session.RequestField(new FieldTransition(795, -961, 1325, 45, 0));
        world.EnsureField();
        FieldAssets original = world.Field!;
        // Inspect the INF neighbor while the current room is pinned. With large
        // replacement textures the two rooms exceed the cold field budget together.
        assets.LoadField(797);
        world.Apply(new(PlayerActionKind.Wait, Frames: 6));
        Assert.DoesNotContain(world.Events.InfGateways, gateway => gateway.Destination.FieldId == 965);
        Assert.Equal(965, world.Events.Actors[14].PreparedFieldId);
        Assert.NotEqual(965, world.Events.Scene.PreparedField);
        using (GameWorld resumed = new(new GameSession(session.PrepareSnapshot()), directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host))
        {
            Assert.True(resumed.EnsureField());
            Assert.Equal(965, resumed.Events.Actors[14].PreparedFieldId);
            Assert.True(resumed.Apply(new(PlayerActionKind.Wait)).Accepted);
            Assert.Null(resumed.Events.LastFault);
        }
        int captures = 0;
        world.Events.PreparingCheckpoint += () => captures++;
        for (int step = 0; step < 32; step++)
        {
            Assert.True(world.Apply(new(PlayerActionKind.Move, Horizontal: step < 14 ? -1 : 0, Vertical: -1)).Accepted);
        }
        Assert.True(SpinWait.SpinUntil(() =>
        {
            world.EnsureField();
            return world.PreparedGatewayField?.Id == 965;
        }, TimeSpan.FromSeconds(20)));
        FieldAssets prepared = world.PreparedGatewayField!;
        Assert.NotNull(world.PreparedGatewayAtlas);
        for (int step = 0; step < 12 && session.State.FieldId == 795; step++)
        {
            Assert.True(world.Apply(new(PlayerActionKind.Move, Vertical: -1)).Accepted);
        }
        Assert.Equal(new FieldTransition(965, 281, 2468, 7, 128, 46), session.State.FieldArrival);
        Assert.Equal(0, captures);
        Assert.Null(session.State.DepartingFieldState);
        GameState checkpoint = session.PrepareSnapshot();
        Assert.Equal(1, captures);
        Assert.Equal(795, checkpoint.DepartingFieldState!.Value.GetProperty("FieldId").GetInt32());
        Assert.True(checkpoint.DepartingFieldState.Value.GetProperty("TransitionRequested").GetBoolean());
        Assert.Null(session.State.DepartingFieldState);
        Assert.True(world.EnsureField());
        Assert.Same(prepared.Jsm, world.Field!.Jsm);
        Assert.Equal(1, captures);
        Assert.Null(world.PreparedGatewayField);
        using (GameWorld restored = new(new GameSession(checkpoint), directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host))
        {
            Assert.True(restored.EnsureField());
            for (int callback = 0; callback < 2; callback++)
            {
                PlayerAction action = new(PlayerActionKind.Wait);
                Assert.Equal(world.Apply(action), restored.Apply(action));
            }
            Assert.Equal(965, world.Events.FieldId);
            Assert.Equal(2, world.Events.Frame);
            Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
        }

        world.Apply(new(PlayerActionKind.Wait, Frames: 3));
        for (int step = 0; step < 32 && session.State.FieldId == 965; step++)
        {
            if (world.Events.IsUserControlEnabled)
            {
                world.Apply(new(PlayerActionKind.Move, Vertical: 1));
            }
            else
            {
                world.Events.Step();
            }
        }
        Assert.Equal(795, session.State.FieldId);
        Assert.True(world.EnsureField());
        Assert.Same(original.Jsm, world.Field!.Jsm);
        world.Apply(new(PlayerActionKind.Wait, Frames: 6));
        for (int step = 0; step < 32 && session.State.FieldId == 795; step++)
        {
            world.Apply(new(PlayerActionKind.Move, Horizontal: step < 12 ? -1 : 0, Vertical: -1));
        }
        Assert.Equal(965, session.State.FieldId);
        Assert.True(world.EnsureField());
        Assert.Same(prepared.Jsm, world.Field!.Jsm);
        Assert.True(world.Apply(new(PlayerActionKind.Wait, Frames: 2)).Accepted);
        Assert.Equal(2, world.Events.Frame);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void PredictionUsesNearestEligibleGatewayInThreeDimensions()
    {
        InfGateway upper = Gateway(140, 25, 800);
        InfGateway lower = Gateway(141, 200, 0);
        InfGateway other = Gateway(142, 450, 0);
        InfGateway world = Gateway(1, -100, 0);
        InfGateway sameField = Gateway(139, -270, 0);
        InfGateway disabled = Gateway(143, 0, 0) with { Destination = new(143, 0, 0, 0xFFFF, 0) };
        InfGateway sentinel = Gateway(0x7FFF, 0, 0);
        InfGateway[] gateways = [upper, lower, other, world, sameField, disabled, sentinel];

        Assert.Equal(lower.Destination.FieldId, GameWorld.SelectNearbyGateway(139, new Vector3(150, 0, 0), gateways, []));
        Assert.Equal(upper.Destination.FieldId, GameWorld.SelectNearbyGateway(139, new Vector3(30, 0, 790), gateways, []));
        Assert.Null(GameWorld.SelectNearbyGateway(139, new Vector3(-120, 0, 0), gateways, []));
        Assert.Null(GameWorld.SelectNearbyGateway(139, new Vector3(-250, 0, 0), gateways, []));
        Assert.Null(GameWorld.SelectNearbyGateway(139, new Vector3(-3000, 0, 0), gateways, []));

        static InfGateway Gateway(int destination, float x, float z)
        {
            return new(new(x, -100, z), new(x, 100, z), new FieldTransition(destination, 0, 0, 0, 0));
        }
    }
}
