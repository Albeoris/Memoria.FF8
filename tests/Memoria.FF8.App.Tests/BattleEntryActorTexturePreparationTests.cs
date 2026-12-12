using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleEntryActorTexturePreparationTests
{
    [Fact]
    public async Task MountedEntryPreparesTheSelectedActorPixelsWithoutAdvancingBattle()
    {
        string directory = TestResources.GameDirectory;
        using InstalledBattleResourceFixture mounted = new(directory);
        Assert.SkipUnless(mounted.HasInstalledDemaster, "Select installed Demaster resources.");
        using GameAssets game = new(directory, resources: mounted.Host.Resources, modelOverrides: mounted.Host);
        GameSession session = GameWorld.CreateColdProcess(directory);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: mounted.Host.Resources, sharedAssets: game, modelOverrides: mounted.Host);
        DiagnosticBattlePreparation fixture = new([new(0, true)], [new(0, 0, [], [0]) { Commands = [new(1, 22)] }], true) { CombatParty = [0, 3, 255] };
        BattleSession battle = world.StartDiagnosticBattle(new(62, 0, 0, 0, 0) { Fixture = fixture, BattleMusic = 5, PrimaryMusicChannel = -1 });
        BattleScenePresentation scene = new(world.BattleResources, battle.ReadDefinition());
        try
        {
            List<PixelImage> pending = [];
            IReadOnlyList<PixelImage> images = scene.PrepareEntryTextures(12, filtering: false, useGpu: true, out _, pending.Add);
            long? callbacks = battle.NativeHostCallbacks;
            Assert.NotEmpty(images);
#if !MEMORIA_DX12
            Assert.NotEmpty(pending);
#endif
            using DeferredBattleTexturePreparation preparation = new(pending);
            await preparation.Completion.WaitAsync(TestContext.Current.CancellationToken);
            Assert.True(preparation.Poll());
            Assert.Equal(callbacks, battle.NativeHostCallbacks);
            Assert.All(pending, image => Assert.True(image.HasExposedPixels));
        }
        finally
        {
            scene.ReleaseBattleContent();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Category", "GameplayRegression")]
    public async Task UnsupportedEncodedActorTexturesPreparePixelsOnTheWorkerAndPreserveAlpha(bool opaque)
    {
        (PixelImage authored, PixelImage decoded) = GpuBlockTextureFixture.CreateBc7Fixture(opaque);
        Assert.False(authored.HasExposedPixels);
        Assert.NotNull(Bc7TextureLevel.Find(authored));
        await Task.Run(() => BattleScenePresentation.PrepareEntryTextureFallback(authored, canUploadEncoded: false), TestContext.Current.CancellationToken);
        Assert.True(authored.HasExposedPixels);
        Assert.Null(Bc7TextureLevel.Find(authored));
        Assert.Equal(decoded.Pixels, authored.Pixels);
        Rgba32[] retained = authored.Pixels;
        BattleScenePresentation.PrepareEntryTextureFallback(authored, canUploadEncoded: false);
        Assert.Same(retained, authored.Pixels);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void SupportedEncodedActorTexturesKeepTheirOriginalBlocksAndPixelsLazy()
    {
        var (authored, _) = GpuBlockTextureFixture.CreateBc7Fixture(false);
        Bc7TextureLevel source = Assert.IsType<Bc7TextureLevel>(Bc7TextureLevel.Find(authored));
        BattleScenePresentation.PrepareEntryTextureFallback(authored, canUploadEncoded: true);
        Assert.False(authored.HasExposedPixels);
        Assert.Same(source, Bc7TextureLevel.Find(authored));
    }
}
