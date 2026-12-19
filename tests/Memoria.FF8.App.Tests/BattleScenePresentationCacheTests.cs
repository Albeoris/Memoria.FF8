using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class BattleScenePresentationCacheTests
{
    [Fact]
    public void Held_battle_frame_reuses_gpu_target_until_presentation_settings_change()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        GameSession session = GameWorld.CreateColdProcess(directory);
        session.StartNewGame();
        session.SetCharacterVitals(game.ReadNewGameCharacterVitals().AcquireGuardianForce(0).RebuildParty().Rest());
        using GameWorld world = new(session, directory, sharedAssets: game);
        BattleSession battle = world.StartDiagnosticBattle(new(48, 0, 0x80, 0, 0) { BattleMusic = 5, PrimaryMusicChannel = -1 });
        for (int callback = 0; callback < 1024 && !battle.NativeEntryReady; callback++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        NativeBattlePreparedPresentation prepared = Assert.IsType<NativeBattlePreparedPresentation>(battle.PreparedPresentation);

        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        BattleScenePresentation scene = new(world.BattleResources, battle.ReadDefinition());

        scene.ColorGrade = new() { LinearTint = new Vector3(0.8f, 0.9f, 1) };
        AssertRendersThenReusesHeldFrame();
        scene.SceneSun = new(-Vector3.UnitY, 0.5f);
        AssertRendersThenReusesHeldFrame();
        scene.FighterSunShare = 0.25f;
        AssertRendersThenReusesHeldFrame();
        var unfiltered = GpuTestDevice.Read(gpu.Target!);
        scene.TextureFiltering = true;
        AssertRendersThenReusesHeldFrame();
        Assert.False(unfiltered.SequenceEqual(GpuTestDevice.Read(gpu.Target!)), "Filtering should change eligible pixels in the held battle frame.");
        scene.TextureFiltering = false;
        AssertRendersThenReusesHeldFrame();
        Assert.Equal(unfiltered, GpuTestDevice.Read(gpu.Target!));

        byte[] held = scene.Render(battle, 320, 240);
        long cpuStart = GC.GetAllocatedBytesForCurrentThread();
        byte[] replayed = scene.Render(battle, 320, 240);
        long cpuBytes = GC.GetAllocatedBytesForCurrentThread() - cpuStart;
        Assert.Same(held, replayed);
        Assert.Equal(0, cpuBytes);

        scene.SmoothCompatibleMotion = true;
        scene.Render(battle, 320, 240, gpu, 0);
        for (int step = 0; step < 16 && scene.PresentedNextNativeCallback is null; step++)
        {
            battle.Tick();
            scene.Render(battle, 320, 240, gpu, 0.5f);
        }
        Assert.NotNull(scene.PresentedNextNativeCallback);
        Assert.Equal(0.5f, scene.PresentedInterpolationAlpha);
        long version = gpu.PresentationVersion;
        long sampleStart = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 32; index++)
        {
            scene.Render(battle, 320, 240, gpu, 0.5f);
        }
        long sampleBytes = GC.GetAllocatedBytesForCurrentThread() - sampleStart;
        Assert.Equal(0, sampleBytes);
        Assert.Equal(version, gpu.PresentationVersion);
        scene.Render(battle, 320, 240, gpu, 0.75f);
        Assert.Equal(version + 1, gpu.PresentationVersion);
        Assert.Equal(0.75f, scene.PresentedInterpolationAlpha);

        void AssertRendersThenReusesHeldFrame()
        {
            long previousVersion = gpu.PresentationVersion;
            scene.Render(battle, 320, 240, gpu);
            Assert.Equal(previousVersion + 1, gpu.PresentationVersion);
            var target = gpu.Target;

            scene.Render(battle, 320, 240, gpu);
            Assert.Equal(previousVersion + 1, gpu.PresentationVersion);
            Assert.Same(target, gpu.Target);
            Assert.Same(prepared, scene.PresentedNativeFrame);
            Assert.Same(prepared, battle.PreparedPresentation);

            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 32; index++)
            {
                scene.Render(battle, 320, 240, gpu, 0);
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert.Equal(previousVersion + 1, gpu.PresentationVersion);
            Assert.Equal(0, bytes);
        }
    }
}
