using Memoria.FF8.Assets;

namespace Memoria.FF8;

/// <summary>Runs exact, isolated presentation probes without allowing host updates or drawing to wait on them.</summary>
internal sealed class CrossoverGuestCapabilityPreparation : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim available = new(0);
    private readonly LinkedList<Job> pending = [];
    private readonly HashSet<Job> running = [];
    private readonly Task[] workers;

    internal CrossoverGuestCapabilityPreparation(string installation)
    {
        int count = Math.Clamp(Environment.ProcessorCount / 4, 1, 3);
        workers = new Task[count];
        for (int index = 0; index < count; index++)
        {
            workers[index] = Task.Run(() => Run(installation, lifetime.Token));
        }
    }

    internal Task<string?> Enqueue(object key, CancellationToken round, Func<GameAssets, BattleAssets, CancellationToken, string?> probe, bool urgent = false)
    {
        Job job = new(key, round, probe) { Urgent = urgent };
        lock (pending)
        {
            if (urgent)
            {
                pending.AddFirst(job);
                InterruptBackgroundJob();
            }
            else
            {
                pending.AddLast(job);
            }
        }
        available.Release();
        return job.Result.Task;
    }

    internal void Prioritize(object key)
    {
        lock (pending)
        {
            Job? active = running.FirstOrDefault(job => Equals(job.Key, key));
            if (active is not null)
            {
                if (!active.Urgent && pending.Count != 0)
                {
                    available.Release();
                }
                active.Urgent = true;
                InterruptBackgroundJob();
                return;
            }
            for (LinkedListNode<Job>? node = pending.First; node is not null; node = node.Next)
            {
                if (Equals(node.Value.Key, key))
                {
                    node.Value.Urgent = true;
                    pending.Remove(node);
                    pending.AddFirst(node);
                    InterruptBackgroundJob();
                    break;
                }
            }
        }
    }

    private void InterruptBackgroundJob()
    {
        Job? interrupted = running.FirstOrDefault(job => !job.Urgent && job.Attempt?.IsCancellationRequested == false);
        interrupted?.Attempt?.Cancel();
    }

    private async Task Run(string installation, CancellationToken stop)
    {
        GameAssets? game = null;
        BattleAssets? battle = null;
        try
        {
            while (true)
            {
                await available.WaitAsync(stop).ConfigureAwait(false);
                Job? job;
                lock (pending)
                {
                    LinkedListNode<Job>? next = pending.First;
                    if (next is { Value.Urgent: false } && running.Count != 0)
                    {
                        next = null;
                    }
                    job = next?.Value;
                    if (next is not null && job is not null)
                    {
                        pending.Remove(next);
                        job.Attempt = CancellationTokenSource.CreateLinkedTokenSource(stop, job.Round);
                        running.Add(job);
                    }
                }
                if (job is null)
                {
                    continue;
                }
                bool interrupted = false;
                try
                {
                    job.Attempt!.Token.ThrowIfCancellationRequested();
                    game ??= new(installation);
                    battle ??= new(installation);
                    job.Result.TrySetResult(job.Probe(game, battle, job.Attempt.Token));
                }
                catch (OperationCanceledException) when (job.Attempt!.IsCancellationRequested)
                {
                    interrupted = true;
                }
                catch (Exception error)
                {
                    job.Result.TrySetException(error);
                }
                finally
                {
                    lock (pending)
                    {
                        running.Remove(job);
                        if (interrupted)
                        {
                            if (!job.Round.IsCancellationRequested && !stop.IsCancellationRequested)
                            {
                                pending.AddLast(job);
                            }
                            else
                            {
                                job.Result.TrySetCanceled(job.Attempt!.Token);
                            }
                        }
                        job.Attempt!.Dispose();
                        job.Attempt = null;
                        if (pending.Count != 0)
                        {
                            available.Release();
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        finally
        {
            battle?.Dispose();
            game?.Dispose();
        }
    }

    internal void Retire(CancellationToken round)
    {
        lock (pending)
        {
            for (LinkedListNode<Job>? node = pending.First; node is not null;)
            {
                LinkedListNode<Job>? next = node.Next;
                if (node.Value.Round == round)
                {
                    node.Value.Result.TrySetCanceled(round);
                    pending.Remove(node);
                }
                node = next;
            }
        }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        lock (pending)
        {
            foreach (Job job in pending)
            {
                job.Result.TrySetCanceled(lifetime.Token);
            }
            pending.Clear();
        }
        _ = Task.WhenAll(workers).ContinueWith(_ =>
        {
            lifetime.Dispose();
            available.Dispose();
        }, TaskScheduler.Default);
    }

    private sealed class Job(object key, CancellationToken round, Func<GameAssets, BattleAssets, CancellationToken, string?> probe)
    {
        public object Key { get; } = key;
        public CancellationToken Round { get; } = round;
        public Func<GameAssets, BattleAssets, CancellationToken, string?> Probe { get; } = probe;
        public TaskCompletionSource<string?> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationTokenSource? Attempt { get; set; }
        public bool Urgent { get; set; }
    }
}
