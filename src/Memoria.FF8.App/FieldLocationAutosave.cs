namespace Memoria.FF8;

/// <summary>Validates one location at a time and keeps only the newest waiting capture.</summary>
internal sealed class FieldLocationAutosave : IDisposable
{
    private sealed record Request(long Generation, Action<Func<Action, bool>> Write, IDisposable? Resources)
    {
        public bool ReportedFailure { get; set; }
    }

    private readonly object gate = new();
    private Request? pending;
    private Task? worker;
    private long generation;
    private bool closing;

    internal void Enqueue(Action<Func<Action, bool>> write, IDisposable? resources = null)
    {
        Request? replaced;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closing, this);
            replaced = pending;
            pending = new(generation, write, resources);
            worker ??= Task.Run(ProcessAsync);
        }
        Release(replaced);
    }

    internal void Reset()
    {
        Request? abandoned;
        lock (gate)
        {
            generation++;
            abandoned = pending;
            pending = null;
        }
        Release(abandoned);
    }

    private async Task ProcessAsync()
    {
        while (true)
        {
            Request request;
            lock (gate)
            {
                if (pending is null)
                {
                    worker = null;
                    return;
                }
                request = pending;
                pending = null;
            }

            try
            {
                request.Write(publish => TryPublish(request, publish));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                if (!request.ReportedFailure)
                {
                    Report(exception);
                    request.ReportedFailure = true;
                }
                if (ScheduleRetry(request))
                {
                    await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
                    continue;
                }
            }
            catch (Exception exception)
            {
                Report(exception);
            }

            Release(request);
        }
    }

    private bool ScheduleRetry(Request request)
    {
        lock (gate)
        {
            if (closing || request.Generation != generation || pending is not null)
            {
                return false;
            }
            pending = request;
            return true;
        }
    }

    private bool TryPublish(Request request, Action publish)
    {
        lock (gate)
        {
            if (request.Generation != generation)
            {
                return false;
            }
            publish();
            return true;
        }
    }

    private static void Release(Request? request)
    {
        try
        {
            request?.Resources?.Dispose();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Report(exception);
        }
    }

    private static void Report(Exception exception)
    {
        Console.Error.WriteLine($"Could not write the location autosave: {exception.Message}");
    }

    public void Dispose()
    {
        Task? running;
        lock (gate)
        {
            closing = true;
            running = worker;
        }
        running?.GetAwaiter().GetResult();
    }
}
