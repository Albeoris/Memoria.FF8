namespace Memoria.FF8.GameUi;

/// <summary>
/// Runs one background read at a time and hands its result back on the game thread, but only when nothing
/// invalidated it after it started. An invalidated read is cancelled and its result is never taken.
/// </summary>
internal sealed class BestiaryBackgroundRead<T> where T : class
{
    private Task<T>? running;
    private CancellationTokenSource? cancellation;

    public bool IsRunning => running is not null;

    public void Start(Func<CancellationToken, Task<T>> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (running is not null)
        {
            return;
        }
        cancellation = new();
        running = read(cancellation.Token);
    }

    /// <summary>Drops the running read, if any: it is cancelled and whatever it later returns is ignored.</summary>
    public void Invalidate()
    {
        cancellation?.Cancel();
        cancellation = null;
        running = null;
    }

    /// <summary>
    /// True once the current read has finished. The result is null when the read failed; <paramref name="error"/>
    /// then says why.
    /// </summary>
    public bool TryTake(out T? result, out Exception? error)
    {
        result = null;
        error = null;
        if (running is not { IsCompleted: true } done)
        {
            return false;
        }
        running = null;
        cancellation = null;
        if (done.IsCompletedSuccessfully)
        {
            result = done.Result;
        }
        else
        {
            error = done.Exception?.GetBaseException() ?? new OperationCanceledException();
        }
        return true;
    }
}
