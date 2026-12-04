using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class WorldVehicleParticleHandoffTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LiveFootSplashContinuesAcrossVehicleReboarding(bool ragnarok)
    {
        string gameDirectory = TestResources.GameDirectory;
        GameSession session = ragnarok ? NativeRagnarokFootTests.Fixture(3600) : WorldGardenCameraSceneTests.Fixture();
        using WorldMapScene scene = new(session, gameDirectory);
        if (ragnarok)
        {
            NativeRagnarokFootTests.Land(scene);
            Assert.True(scene.Apply(new(PlayerActionKind.Wait)).Accepted);
        }
        else
        {
            Assert.True(scene.Apply(new(PlayerActionKind.Wait, Frames: 24)).Accepted);
            Assert.True(scene.Apply(new(PlayerActionKind.WorldButtons, 0x40)).Accepted);
            Assert.True(scene.Apply(new(PlayerActionKind.Wait, Frames: 31)).Accepted);
        }
        Assert.NotNull(scene.State.NativeFootRuntime);
        int vehicleIndex = ragnarok ? scene.State.NativeRagnarokRuntime!.Allocation.RagnarokIndex : scene.State.NativeGardenRuntime!.Allocation.Garden64Index;
        int? BroadContact() => ragnarok ? scene.State.NativeRagnarokRuntime!.BroadContact : scene.State.NativeGardenRuntime!.BroadContact;
        for (int callback = 0; callback < 48 && BroadContact() != vehicleIndex; callback++)
        {
            Assert.True(scene.Apply(new(PlayerActionKind.Move, Vertical: 1)).Accepted);
        }
        Assert.Equal(vehicleIndex, BroadContact());
        Assert.True(scene.Apply(new(PlayerActionKind.Wait)).Accepted);

        NativeWorldForestTables tables = new(gameDirectory);
        WorldState before = scene.State;
        NativeFootWorldRuntimeState foot = before.NativeFootRuntime!;
        // Simulate a live splash from the preceding foot callback at either parked vehicle.
        NativeWorldForestState forest = foot.Forest!.EmitWaterSplash(30, 1, 304, 8, new(before.X, before.NativeHeight, -before.Z), tables.Random, tables.AllEffects);
        NativeWorldForestParticle splash = forest.Particles.First(particle => particle.Type == 2 && particle.Age == 0);
        session.SetWorldState(before with
        {
            NativeFootRuntime = foot with { Forest = forest },
            NativeGardenRuntime = before.NativeGardenRuntime is { } garden ? garden with { Forest = forest } : null,
            NativeRagnarokRuntime = before.NativeRagnarokRuntime is { } ship ? ship with { Forest = forest } : null
        });

        Assert.True(scene.Apply(new(PlayerActionKind.Confirm)).Accepted);
        Assert.Null(scene.State.NativeFootRuntime);
        NativeWorldForestState VehicleForest() => (ragnarok ? scene.State.NativeRagnarokRuntime?.Forest : scene.State.NativeGardenRuntime?.Forest)!;
        NativeWorldForestParticle boarded = Assert.Single(VehicleForest().Particles, particle => particle.Slot == splash.Slot);
        Assert.Equal(splash.Type, boarded.Type);
        Assert.Equal(splash.Age + 1, boarded.Age);
        Assert.True(boarded.Visible);

        Assert.True(scene.Apply(new(PlayerActionKind.Wait)).Accepted);
        NativeWorldForestParticle advanced = Assert.Single(VehicleForest().Particles, particle => particle.Slot == splash.Slot);
        Assert.Equal(boarded.Type, advanced.Type);
        Assert.Equal(boarded.Age + 1, advanced.Age);
        Assert.True(advanced.Visible);
        Assert.Equal(boarded.X + boarded.VelocityX, advanced.X);
        Assert.Equal(boarded.NativeY + boarded.VelocityY, advanced.NativeY);
        Assert.Equal(boarded.GraphicsZ + boarded.VelocityZ, advanced.GraphicsZ);
    }
}
