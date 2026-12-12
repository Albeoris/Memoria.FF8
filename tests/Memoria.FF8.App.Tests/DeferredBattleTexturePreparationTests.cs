using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.App.Tests;

public sealed class DeferredBattleTexturePreparationTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public async Task PreparationKeepsTheExistingImageAndDecodedByteBudgets()
    {
        int reads = 0;
        PixelImage[] images = Enumerable.Range(0, 65).Select(_ => PixelImage.FromDeferredPixels(1, 1, () =>
        {
            Interlocked.Increment(ref reads);
            return [new Rgba32(1, 2, 3, 4)];
        })).ToArray();
        using DeferredBattleTexturePreparation preparation = new(images);
        await preparation.Completion.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(64, reads);
        Assert.False(images[^1].HasExposedPixels);
        PixelImage oversized = PixelImage.FromDeferredPixels(8192, 8192, () => throw new InvalidOperationException("Oversized texture was prepared."));
        using DeferredBattleTexturePreparation budget = new([images[0], oversized]);
        await budget.Completion.WaitAsync(TestContext.Current.CancellationToken);
        Assert.True(budget.Poll());
        Assert.False(oversized.HasExposedPixels);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public async Task PollingStaysResponsiveAndCancellationDoesNotPrepareTheReplacedScenesRemainingImages()
    {
        using ManualResetEventSlim entered = new();
        using ManualResetEventSlim release = new();
        int laterReads = 0;
        PixelImage first = PixelImage.FromDeferredPixels(1, 1, () =>
        {
            entered.Set();
            release.Wait(TestContext.Current.CancellationToken);
            return [new Rgba32(1, 2, 3, 4)];
        });
        PixelImage later = PixelImage.FromDeferredPixels(1, 1, () =>
        {
            Interlocked.Increment(ref laterReads);
            return [new Rgba32(5, 6, 7, 8)];
        });
        using DeferredBattleTexturePreparation retired = new([first, later]);
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            for (int frame = 0; frame < 1000; frame++)
            {
                Assert.False(retired.Poll());
            }
            retired.Dispose();
            using DeferredBattleTexturePreparation replacement = new([]);
            Assert.True(replacement.Poll());
        }
        finally
        {
            release.Set();
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => retired.Completion.WaitAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, laterReads);
        Assert.False(later.HasExposedPixels);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public async Task CurrentWorkerFailuresPropagateWhenTheHostPolls()
    {
        PixelImage image = PixelImage.FromDeferredPixels(1, 1, () => throw new InvalidDataException("Invalid selected texture."));
        using DeferredBattleTexturePreparation preparation = new([image]);
        await Assert.ThrowsAsync<InvalidDataException>(() => preparation.Completion.WaitAsync(TestContext.Current.CancellationToken));
        Assert.Throws<InvalidDataException>(() => preparation.Poll());
    }
}
