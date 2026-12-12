using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8;

/// <summary>Owns selected image bytes only; no scene, resource handles or graphics device cross the worker boundary.</summary>
internal sealed class DeferredBattleTexturePreparation : IDisposable
{
    private const int MaximumImages = 64;
    private const long MaximumDecodedBytes = 256L * 1024 * 1024;
    private readonly CancellationTokenSource cancellation = new();
    private int disposed;
    internal Task Completion { get; }

    internal DeferredBattleTexturePreparation(IReadOnlyCollection<PixelImage> images)
    {
        List<PixelImage> candidates = [];
        long bytes = 0;
        foreach (PixelImage image in images.Distinct<PixelImage>(ReferenceEqualityComparer.Instance))
        {
            long imageBytes = (long)image.Width * image.Height * 4;
            if (candidates.Count == MaximumImages || imageBytes > MaximumDecodedBytes - bytes)
            {
                continue;
            }
            candidates.Add(image);
            bytes += imageBytes;
        }
        PixelImage[] selected = candidates.ToArray();
        if (selected.Length == 0)
        {
            Completion = Task.CompletedTask;
            return;
        }
        CancellationToken token = cancellation.Token;
        Completion = Task.Run(() =>
        {
            foreach (PixelImage image in selected)
            {
                token.ThrowIfCancellationRequested();
                _ = image.Pixels;
            }
            token.ThrowIfCancellationRequested();
        }, token);
    }

    internal bool Poll()
    {
        if (!Completion.IsCompleted)
        {
            return false;
        }
        Completion.GetAwaiter().GetResult();
        return true;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }
        cancellation.Cancel();
        cancellation.Dispose();
        _ = Completion.ContinueWith(task => _ = task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
