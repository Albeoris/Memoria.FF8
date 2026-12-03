namespace Memoria.FF8;

/// <summary>Serializes capture I/O without letting worker threads read the live controller.</summary>
internal sealed class AutoPlayCaptureQueue
{
    private const int MaximumOperations = 8;
    private readonly Queue<Operation> queued = new();
    private (Operation Work, Task Write)? active;

    private sealed record Operation(Action Write, Action<Exception?> Complete, Action? Cancel);

    internal int Count => queued.Count + (active is null ? 0 : 1);

    internal void Enqueue(Action write, Action<Exception?> complete, Action? cancel = null)
    {
        if (Count >= MaximumOperations)
        {
            throw new InvalidOperationException("The automatic play capture queue exceeded its bounded operation limit.");
        }
        queued.Enqueue(new(write, complete, cancel));
        StartNext();
    }

    internal void Poll()
    {
        while (active is { } current && current.Write.IsCompleted)
        {
            active = null;
            Exception? error = current.Write.IsFaulted ? current.Write.Exception!.GetBaseException() : null;
            current.Work.Complete(error);
            StartNext();
        }
    }

    private void StartNext()
    {
        if (active is null && queued.TryDequeue(out Operation? next))
        {
            active = (next, Task.Run(next.Write));
        }
    }

    internal void Close(IDisposable? writerLease, Task? audit = null)
    {
        // The last in-flight commit still owns the lease. Unstarted requests were never
        // acknowledged and their old durable checkpoint remains the recovery source.
        while (queued.TryDequeue(out Operation? waiting))
        {
            waiting.Cancel?.Invoke();
        }
        active?.Work.Cancel?.Invoke();
        Task? outstanding = active?.Write;
        active = null;
        if (audit is not null)
        {
            outstanding = outstanding is null ? audit : Task.WhenAll(outstanding, audit);
        }
        if (outstanding is null)
        {
            writerLease?.Dispose();
            return;
        }
        _ = outstanding.ContinueWith(completed =>
        {
            _ = completed.Exception;
            writerLease?.Dispose();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
