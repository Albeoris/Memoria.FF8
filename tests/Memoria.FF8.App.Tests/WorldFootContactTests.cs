using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class WorldFootContactTests
{
    [Theory]
    [InlineData(290)]
    [InlineData(344)]
    [InlineData(345)]
    [InlineData(347)]
    [InlineData(348)]
    [InlineData(391)]
    [InlineData(392)]
    [InlineData(481)]
    public void ConfirmOnFootAfterWorldEntryContinuesAfterRestore(ushort story)
    {
        GameSession session = CreateSession(story);
        using WorldMapScene scene = new(session, TestResources.GameDirectory);
        Assert.Equal(33, scene.Apply(new(PlayerActionKind.Wait, Frames: 33)).FramesAdvanced);
        Assert.True(scene.Apply(new(PlayerActionKind.Move, Horizontal: -1, Vertical: 1)).Accepted);
        NativeFootWorldRuntimeState foot = scene.State.NativeFootRuntime!;
        Assert.Equal(-1, foot.PrimaryContact);
        Assert.Equal(-1, foot.BroadContact);
        // Earlier saves omitted both results. The first movement query must republish them.
        WorldState prior = scene.State with { NativeFootRuntime = foot with { PrimaryContact = null, BroadContact = null, HasCactuarContactSlot = false } };
        GameSession restored = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State with { World = prior }))!);
        using WorldMapScene reloaded = new(restored, TestResources.GameDirectory);
        PlayerAction confirm = new(PlayerActionKind.Confirm);
        Assert.True(scene.Apply(confirm).Accepted);
        Assert.True(reloaded.Apply(confirm).Accepted);
        Assert.Equal(35, scene.State.Frame);
        Assert.Empty(scene.State.EventUi!.Windows);
        Assert.Equal(-1, scene.State.NativeFootRuntime!.BroadContact);
        Assert.Equal(JsonSerializer.Serialize(scene.State), JsonSerializer.Serialize(reloaded.State));
    }

    [Theory]
    [InlineData(300, 50, true, true)]
    [InlineData(300, 250, false, true)]
    [InlineData(300, 600, false, false)]
    [InlineData(345, 50, true, true)]
    [InlineData(345, 250, false, true)]
    [InlineData(345, 600, false, false)]
    [InlineData(455, 50, true, true)]
    [InlineData(455, 250, false, true)]
    [InlineData(455, 600, false, false)]
    public void FootQueriesPublishTheSameIndexToCollisionAndEventSelection(ushort story, int offsetX, bool hard, bool broad)
    {
        GameSession session = CreateSession(story);
        using WorldMapScene scene = new(session, TestResources.GameDirectory);
        using WorldAssets assets = new(TestResources.GameDirectory);
        Assert.Equal(25, scene.Apply(new(PlayerActionKind.Wait, Frames: 25)).FramesAdvanced);
        WorldState initial = scene.State;
        NativeFootWorldRuntimeState foot = initial.NativeFootRuntime!;
        NativeTrainWorldAllocation allocation = foot.NormalObjects!.Allocation;
        NativeTrainWorldObject target = allocation.Objects.First(item => item.ShapeId == 75);
        int index = allocation.Objects.IndexOf(target);
        int x = target.Pose.X + offsetX;
        int z = target.Pose.RawZ;
        WorldGroundSelection ground = assets.LookupNativeGround(x, z, WorldTerrainSelection.Replacements(initial.ReplacementMask), [])!;
        Assert.NotNull(ground);
        NativeWorldGroundCacheState cache = NativeWorldGroundCacheState.CreateFresh(ground.Identity) with { Alternatives = [new(0, [], ground.Identity, ground.Identity) { FailedSelections = 0 }] };
        int height = NativeWorldTerrain.ResolveHeight(foot.EntityType, -(int)ground.Ground.Height, ground.Ground.Triangle.GroundType, target.Pose.Height).Height;
        session.SetWorldState(initial with { X = x, Z = z, NativeHeight = height, BodyYaw = 2048, CameraTargetX = x, CameraTargetZ = z, CameraTargetNativeHeight = height - 256, GroundType = ground.Ground.Triangle.GroundType, NativeFootRuntime = foot with { GroundCache = cache, GroundYaw = 0 } });
        Assert.True(scene.Apply(new(PlayerActionKind.Confirm)).Accepted);
        NativeFootWorldRuntimeState accepted = scene.State.NativeFootRuntime!;
        Assert.Equal(hard ? index : -1, accepted.PrimaryContact);
        Assert.Equal(broad ? index : -1, accepted.BroadContact);
        foreach (ushort opcode in new ushort[] { 0xFF1A, 0xFF1B, 0xFF1C, 0xFF1D })
        {
            Assert.Equal(opcode <= 0xFF1B ? hard : broad, scene.EvaluateWorldEventPredicate(scene.State, 0, session.State.SavedWorld!, opcode, 75));
            Assert.False(scene.EvaluateWorldEventPredicate(scene.State, 0, session.State.SavedWorld!, opcode, 95));
        }
        if (broad)
        {
            NativeWorldMessage message = Assert.Single(scene.State.EventUi!.Windows);
            Assert.Equal(11, message.WindowId);
            Assert.Equal(story < 392 ? 15 : 16, message.MessageId);
            Assert.True(session.State.SavedWorld!.WorldEventFlags116!.Matches(318));
        }
        else
        {
            Assert.Empty(scene.State.EventUi!.Windows);
        }
    }

    [Theory]
    [InlineData(290)]
    [InlineData(345)]
    [InlineData(348)]
    [InlineData(392)]
    public void EveryFootAllocationChecksAllContactIndicesAndItsRailTail(ushort story)
    {
        GameSession session = CreateSession(story);
        using WorldMapScene scene = new(session, TestResources.GameDirectory);
        Assert.True(scene.Apply(new(PlayerActionKind.Wait)).Accepted);
        NativeFootWorldRuntimeState foot = scene.State.NativeFootRuntime!;
        NativeTrainWorldAllocation allocation = foot.NormalObjects!.Allocation;
        Assert.True(foot.HasFootRails);
        if (story >= 392)
        {
            Assert.Equal(320 * 224 * 4, scene.Render(320, 224).Length);
        }
        Assert.True(foot.HasCactuarContactSlot);
        Assert.Equal(allocation.Objects.Length + 1, foot.FootObjectCount);
        Assert.Throws<InvalidDataException>(() => (foot with { PrimaryContact = null }).Validate());
        Assert.Throws<InvalidDataException>(() => (foot with { PrimaryContact = -1, BroadContact = foot.FootObjectCount + 1 }).Validate());
        Assert.Throws<InvalidDataException>(() => (foot with { PrimaryContact = -1, BroadContact = allocation.Objects.Length }).Validate());
        foreach (ushort opcode in new ushort[] { 0xFF1A, 0xFF1B, 0xFF1C, 0xFF1D })
        {
            for (int index = 0; index < allocation.Objects.Length; index++)
            {
                NativeTrainWorldObject target = allocation.Objects[index];
                int yaw = NativeWorldScriptedPathMath.NativeAngle(-(target.Position.Z + scene.State.Z), target.Position.X - scene.State.X);
                WorldState facing = scene.State with { BodyYaw = (yaw + 4096) % 4096, NativeFootRuntime = foot with { PrimaryContact = index, BroadContact = index } };
                bool excluded = index == allocation.ControlledObjectIndex && opcode is 0xFF1B or 0xFF1D;
                Assert.Equal(!excluded, scene.EvaluateWorldEventPredicate(facing, 0, session.State.SavedWorld!, opcode, target.ShapeId));
                Assert.False(scene.EvaluateWorldEventPredicate(facing, 0, session.State.SavedWorld!, opcode, 92));
            }
            NativeFootWorldRuntimeState rail = foot with { PrimaryContact = foot.FootObjectCount, BroadContact = foot.FootObjectCount };
            rail.Validate();
            WorldState onRail = scene.State with { NativeFootRuntime = rail };
            Assert.False(scene.EvaluateWorldEventPredicate(onRail, 0, session.State.SavedWorld!, opcode, 75));
            Assert.False(scene.EvaluateWorldEventPredicate(onRail, 0, session.State.SavedWorld!, opcode, 92));
        }
    }

    private static GameSession CreateSession(ushort story)
    {
        GameSession initialized = GameSession.CreateColdProcess();
        initialized.StartNewGame();
        using GameWorld initialization = new(initialized, TestResources.GameDirectory);
        // The second allocation can open the controls tutorial before the first interaction.
        initialized.Restore(initialized.State with { SavedWorld = initialized.State.SavedWorld! with { WorldEventFlags116 = NativeWorldEventFlags.CreateNewGame().WithOperand(261) } });
        WorldTransition packet = story >= 392 ? new(61, 6, -1) : new(6, 0, -1);
        return new(initialized.State with { Scene = SceneKind.WorldMap, FieldId = 713, WorldArrival = packet, WorldConfiguration = NativeWorldConfiguration.FromFieldPacket(packet, 713), WorldEntryMemory = initialized.State.WorldEntryMemory!.WriteBytes(256, 2, story) });
    }
}
