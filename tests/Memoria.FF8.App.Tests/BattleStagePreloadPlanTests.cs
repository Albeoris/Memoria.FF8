#if MEMORIA_DX12
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class BattleStagePreloadPlanTests
{
    private const int FourMiB = 4 * 1024 * 1024;
    private const int MaximumImages = 64;
    private const long MaximumBytes = 256L * 1024 * 1024;

    [Fact]
    public void CompleteOpeningCycleIsRequiredOnceInAuthoredOrder()
    {
        PixelImage[] frames = Frames(2048, 16);
        PixelImage stillPage = Frames(2048, 1)[0];
        TextureAnimation animation = new([frames[0], frames[1], frames[1], .. frames.Skip(2)], 100);

        var plan = BattleScenePresentation.PlanEntryStageTextures([Page(frames[0], animation), Page(stillPage)], MaximumImages, MaximumBytes);

        Assert.Equal([frames[0], stillPage, .. frames.Skip(1)], plan.Images);
        Assert.Equal(17L * FourMiB, plan.Bytes);
        Assert.Empty(plan.DeferredAnimations);
        Assert.Equal(frames[1], animation.At(TimeSpan.FromMilliseconds(100)));
        Assert.All(plan.Images, image => Assert.False(image.HasExposedPixels));
    }

    [Theory]
    [InlineData(3, MaximumBytes)]
    [InlineData(MaximumImages, 3L * FourMiB)]
    public void OversizeCycleDoesNotConsumeSpaceForACompleteCycle(int maximumImages, long maximumBytes)
    {
        PixelImage[] large = Frames(2048, 6);
        PixelImage[] small = Frames(2048, 2);
        TextureAnimation deferred = new(large, 100);

        var plan = BattleScenePresentation.PlanEntryStageTextures([Page(large[0], deferred), Page(small[0], new(small, 100))], maximumImages, maximumBytes);

        Assert.Equal([large[0], small[0], small[1]], plan.Images);
        Assert.Equal(3L * FourMiB, plan.Bytes);
        Assert.Same(deferred, Assert.Single(plan.DeferredAnimations));
    }

    [Fact]
    public void RequiredAnimatedFramesCanUseSlicedBlockTransfers()
    {
        PixelImage[] frames = Frames(4096, 2);

        var plan = BattleScenePresentation.PlanEntryStageTextures([Page(frames[0], new(frames, 100))], MaximumImages, MaximumBytes);

        Assert.False(GpuTriangleRenderer.CanPreloadDx12BlockTexture(frames[1]));
        Assert.True(GpuTriangleRenderer.CanPreloadDx12BlockTexture(frames[1], allowMultipleTransfers: true));
        Assert.Equal(frames, plan.Images);
        Assert.Equal(8L * FourMiB, plan.Bytes);
        Assert.Empty(plan.DeferredAnimations);
    }

    private static NativeBattleTextureReplacement Page(PixelImage image, TextureAnimation? animation = null)
    {
        return new(0, 0, 0, 0, 256, 256, image, 64, [], []) { SourceOwner = "battle/arena", Animation = animation };
    }

    private static PixelImage[] Frames(int size, int count)
    {
        byte[] blocks = new byte[size * size];
        return Enumerable.Range(0, count).Select(_ => new Bc7TextureLevel(blocks, size, size, size * 4, blocks.Length, new object(), 0).CreateDeferredImage()).ToArray();
    }
}
#endif
