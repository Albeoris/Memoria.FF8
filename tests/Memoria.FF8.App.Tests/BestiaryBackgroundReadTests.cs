using Memoria.FF8.GameUi;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class BestiaryBackgroundReadTests
{
    [Fact]
    public void AFinishedReadIsTakenOnce()
    {
        BestiaryBackgroundRead<string> read = new();
        TaskCompletionSource<string> pending = new();
        read.Start(_ => pending.Task);
        Assert.True(read.IsRunning);
        Assert.False(read.TryTake(out _, out _));

        pending.SetResult("enemies");
        Assert.True(read.TryTake(out string? result, out Exception? error));
        Assert.Equal("enemies", result);
        Assert.Null(error);
        Assert.False(read.IsRunning);
        Assert.False(read.TryTake(out _, out _));
    }

    [Fact]
    public void AnInvalidatedReadIsCancelledAndItsResultIsNeverTaken()
    {
        BestiaryBackgroundRead<string> read = new();
        TaskCompletionSource<string> stale = new();
        CancellationToken staleToken = default;
        read.Start(token =>
        {
            staleToken = token;
            return stale.Task;
        });

        read.Invalidate();
        Assert.True(staleToken.IsCancellationRequested);
        Assert.False(read.IsRunning);

        TaskCompletionSource<string> fresh = new();
        read.Start(_ => fresh.Task);
        // The old read finishing late must not count as the new one.
        stale.SetResult("before the mod change");
        Assert.False(read.TryTake(out _, out _));
        fresh.SetResult("after the mod change");
        Assert.True(read.TryTake(out string? result, out _));
        Assert.Equal("after the mod change", result);
    }

    [Fact]
    public void ASecondStartWhileReadingDoesNotStartAnotherRead()
    {
        BestiaryBackgroundRead<string> read = new();
        int started = 0;
        TaskCompletionSource<string> pending = new();
        read.Start(_ =>
        {
            started++;
            return pending.Task;
        });
        read.Start(_ =>
        {
            started++;
            return Task.FromResult("second");
        });
        Assert.Equal(1, started);
    }

    [Fact]
    public void AFailedReadReportsWhy()
    {
        BestiaryBackgroundRead<string> read = new();
        read.Start(_ => Task.FromException<string>(new IOException("battle files unavailable")));
        Assert.True(read.TryTake(out string? result, out Exception? error));
        Assert.Null(result);
        Assert.Equal("battle files unavailable", Assert.IsType<IOException>(error).Message);
    }
}
