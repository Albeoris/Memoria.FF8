namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayCaptureQueueTests
{
    [Fact]
    public async Task ABlockedWriteLeavesPollingResponsiveAndReceiptsArriveInOrder()
    {
        AutoPlayCaptureQueue queue = new();
        using ManualResetEventSlim release = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<int> receipts = [];
        queue.Enqueue(() =>
        {
            started.SetResult();
            Assert.True(release.Wait(TimeSpan.FromSeconds(5)));
        }, error =>
        {
            Assert.Null(error);
            receipts.Add(1);
        });
        queue.Enqueue(() => Assert.Equal([1], receipts), error =>
        {
            Assert.Null(error);
            receipts.Add(2);
        });

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        try
        {
            queue.Poll();
            Assert.Empty(receipts);
            Assert.Equal(2, queue.Count);
        }
        finally
        {
            release.Set();
        }

        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(5));
        while (queue.Count != 0)
        {
            await Task.Delay(10, deadline.Token);
            queue.Poll();
        }
        Assert.Equal([1, 2], receipts);
    }
}
