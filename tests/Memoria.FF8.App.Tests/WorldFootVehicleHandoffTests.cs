using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class WorldFootVehicleHandoffTests
{
    private static void Dismount(GameSession session, GameWorld world)
    {
        world.EnsureField();
        Assert.Equal((byte)32, session.State.World!.NativeCarRuntime!.EntityType);
        Assert.Equal((byte)6, session.State.World.NativeCarRuntime.FootEntityType);
        Assert.True(world.Apply(new(PlayerActionKind.Wait, Frames: 24)).Accepted);
        for (int attempt = 0; attempt < 100 && world.CurrentDialogue is not null; attempt++)
        {
            Assert.True(world.Apply(new(PlayerActionKind.WorldButtons, 0x40)).Accepted);
            Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);
        }
        Assert.Null(world.CurrentDialogue);
        Assert.True(world.Apply(new(PlayerActionKind.Wait, Frames: 24)).Accepted);
        Assert.True(world.Apply(new(PlayerActionKind.WorldButtons, 0x40)).Accepted);
        Assert.Null(session.State.World.NativeCarRuntime);
        Assert.Equal((byte)6, session.State.World.NativeFootRuntime!.EntityType);
    }

    public enum BattleEntry
    {
        Random,
        MagicalLamp,
        WorldEvent
    }

    [Theory]
    [InlineData(BattleEntry.Random)]
    [InlineData(BattleEntry.MagicalLamp)]
    [InlineData(BattleEntry.WorldEvent)]
    public void SelectedFootSurvivesWorldBattleDepartureReturnAndMovement(BattleEntry entry)
    {
        GameState source = GameSession.Load(TestResources.FixturePath("world-car-selected-foot"));
        if (entry == BattleEntry.MagicalLamp)
        {
            source = source with { Economy = source.Economy!.AddItem(168, 1, out _) };
        }
        else if (entry == BattleEntry.Random)
        {
            // The party already knows Enc-None on Diablos.
            source = source with { CharacterVitals = source.CharacterVitals!.SetGuardianForcePassiveAbilityEnabled(5, 81, false) };
        }
        GameSession session = new(source);
        using GameWorld world = new(session, TestResources.GameDirectory);
        Dismount(session, world);
        world.ApplyBattleInput(new(BattleInputKind.ConfigurePlaythrough, FullCombat: true));
        if (entry == BattleEntry.MagicalLamp)
        {
            PlayerActionResult result = world.Apply(new(PlayerActionKind.UseFieldItem, 168, Quantity: 0));
            Assert.True(result.Accepted, result.Detail);
            Assert.NotNull(world.Events.PendingMenuBattle);
        }
        else if (entry == BattleEntry.WorldEvent)
        {
            // Exercise the FF2B command boundary without requiring a particular quest state.
            NativeWorldSalaryState callback = NativeWorldSalaryState.Begin(session.State);
            NativeWorldSalaryState staged = world.WorldScene!.StageWorldEventBattle(session.State.World!, callback, 532);
            Assert.Equal((ushort)532, staged.RandomEncounters!.Pending!.Formation);
            session.SetRandomEncounters(staged.RandomEncounters);
        }
        else
        {
            world.ApplyBattleInput(new(BattleInputKind.ConfigureEncounters, RandomEncounters: true));
            for (int tick = 0; tick < 1200 && !world.HasPendingBattle; tick++)
            {
                int direction = tick / 8 % 4;
                PlayerActionResult result = world.Apply(new(PlayerActionKind.Move, Horizontal: direction is 0 or 1 ? 1 : -1, Vertical: direction is 1 or 2 ? 1 : -1));
                Assert.True(result.Accepted, result.Detail);
            }
            Assert.NotNull(session.State.RandomEncounters!.Pending);
        }
        WorldState departure = session.State.World!;
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, NativeSeed: 0));
        NativeSavedWorldFootReturn receipt = Assert.IsType<NativeSavedWorldFootReturn>(session.State.SavedWorld!.FootReturn);
        Assert.Equal(3, receipt.WorldMode);
        Assert.Equal((byte)6, receipt.EntityType105);
        Assert.Equal(departure.Frame, receipt.SourceWorldFrame);
        ExpandedBattleInstalledEntry.CompleteDebugVictory(world);
        world.ApplyBattleInput(new(BattleInputKind.Return));
        Assert.False(world.HasPendingBattle);
        WorldState returned = session.State.World!;
        Assert.Equal(receipt, returned.NativeFootRuntime!.BattleReload);
        Assert.Equal((byte)6, returned.NativeFootRuntime.EntityType);
        Assert.Equal((departure.X, departure.Z, departure.BodyYaw), (returned.X, returned.Z, returned.BodyYaw));
        Assert.Equal((byte)6, world.Events.Scene.WorldMusicLoad!.BattleEntityType);
        string snapshot = Path.GetTempFileName();
        try
        {
            session.Save(snapshot, compact: true);
            GameSession restored = new(GameSession.Load(snapshot));
            using GameWorld replay = new(restored, TestResources.GameDirectory);
            replay.EnsureField();
            Assert.Equal((byte)6, replay.Events.Scene.WorldMusicLoad!.BattleEntityType);
            Assert.True(replay.Apply(new(PlayerActionKind.Wait, Frames: 24)).Accepted);
            Assert.True(replay.Apply(new(PlayerActionKind.Move, Horizontal: 1)).Accepted);
            Assert.NotEqual((returned.X, returned.Z), (restored.State.World!.X, restored.State.World.Z));
        }
        finally
        {
            File.Delete(snapshot);
        }
    }

    [Fact]
    public void SelectedFootIdentitySurvivesCarDismountSnapshotsAndReboarding()
    {
        GameSession session = new(GameSession.Load(TestResources.FixturePath("world-car-selected-foot")));
        using GameWorld world = new(session, TestResources.GameDirectory);
        Dismount(session, world);
        Assert.NotEmpty(world.WorldScene!.Render(320, 224));

        string directory = Path.Combine(Path.GetTempPath(), "Memoria.FF8-selected-foot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string snapshot = Path.Combine(directory, "foot.ff8");
            session.Save(snapshot, compact: true);
            GameSession restored = new(GameSession.Load(snapshot));
            using GameWorld replay = new(restored, TestResources.GameDirectory);
            replay.EnsureField();
            Assert.Equal((byte)6, restored.State.World!.NativeFootRuntime!.EntityType);
            Assert.NotEmpty(replay.WorldScene!.Render(320, 224));
            Assert.True(replay.Apply(new(PlayerActionKind.Wait, Frames: 200)).Accepted);
            (int X, int Z) beforeMove = (restored.State.World.X, restored.State.World.Z);
            Assert.True(replay.Apply(new(PlayerActionKind.Move, Horizontal: 1)).Accepted);
            Assert.NotEqual(beforeMove, (restored.State.World.X, restored.State.World.Z));
            Assert.True(replay.Apply(new(PlayerActionKind.WorldButtons, 0x40)).Accepted);
            Assert.Equal((byte)32, restored.State.World.NativeCarRuntime!.EntityType);
            Assert.Equal((byte)6, restored.State.World.NativeCarRuntime.FootEntityType);
            Assert.True(replay.Apply(new(PlayerActionKind.WorldButtons, 2)).Accepted);
            Assert.Equal((byte)1, restored.State.World.NativeCarRuntime.AnimationVariant);
            Assert.NotEmpty(replay.WorldScene.Render(320, 224));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
