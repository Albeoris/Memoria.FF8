using System.Collections.Immutable;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;

namespace Memoria.FF8;

internal readonly record struct CrossoverMenuChoice(Ff7BattleCommand Command, ushort Argument)
{
    internal static CrossoverMenuChoice FromNative(byte command, ushort action, ushort ability) => command switch
    {
        4 => new(Ff7BattleCommand.Item, action),
        249 => new(Ff7BattleCommand.Limit, 0),
        _ => new(Ff7BattleCommand.Magic, ability)
    };
}

internal readonly record struct CrossoverMenuProbe(int Owner, CrossoverMenuChoice Choice, ushort Targets, ImmutableArray<CrossoverMenuChoice> Aliases = default)
{
    internal bool Includes(CrossoverMenuChoice choice) => choice == Choice || !Aliases.IsDefaultOrEmpty && Aliases.Contains(choice);
    internal bool Includes(CrossoverMenuProbe other) => Includes(other.Choice) || !other.Aliases.IsDefaultOrEmpty && other.Aliases.Any(Includes);
}

internal readonly record struct CrossoverMenuInterest(int Owner, ImmutableHashSet<CrossoverMenuChoice>? Options, CrossoverMenuChoice? Choice, ushort Targets)
{
    internal bool Includes(CrossoverMenuProbe probe)
    {
        if (probe.Owner != Owner)
        {
            return false;
        }
        if (Choice is { } selected)
        {
            return probe.Includes(selected) && (Targets & probe.Targets) != 0;
        }
        return Options is { } options && (options.Contains(probe.Choice) || !probe.Aliases.IsDefaultOrEmpty && probe.Aliases.Any(options.Contains));
    }
}

/// <summary>Runs exact, isolated presentation probes without allowing host updates or drawing to wait on them.</summary>
internal sealed class CrossoverGuestCapabilityPreparation : IDisposable
{
    private const int OpeningProbeLimit = 2;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim available = new(0, 1);
    private readonly LinkedList<Job> pending = [];
    private readonly HashSet<Job> running = [];
    private readonly Task[] workers;
    private CrossoverMenuInterest? interest;
    private bool openingWarmup;
    private bool parallelOpening;
    private int openingProbesStarted;

    internal CrossoverGuestCapabilityPreparation(string installation, Func<IResourceSource>? openSource = null)
    {
        int count = Math.Clamp(Environment.ProcessorCount / 4, 1, 3);
        workers = new Task[count];
        for (int index = 0; index < count; index++)
        {
            workers[index] = Task.Run(() => Run(installation, openSource, lifetime.Token));
        }
    }

    internal Task<string?> Enqueue(object key, CancellationToken round, Func<GameAssets, BattleAssets, CancellationToken, string?> probe, bool urgent = false, CrossoverMenuProbe? menu = null)
    {
        Job job = new(key, round, probe, menu) { Urgent = urgent };
        lock (pending)
        {
            if (urgent)
            {
                pending.AddFirst(job);
                InterruptBackgroundJob(job);
            }
            else
            {
                pending.AddLast(job);
            }
            WakeWorker();
        }
        return job.Result.Task;
    }

    internal void Prioritize(object key)
    {
        lock (pending)
        {
            Job? active = running.FirstOrDefault(job => Equals(job.Key, key));
            if (active is not null)
            {
                active.Urgent = true;
                InterruptBackgroundJob(active);
                WakeWorker();
                return;
            }
            for (LinkedListNode<Job>? node = pending.First; node is not null; node = node.Next)
            {
                if (Equals(node.Value.Key, key))
                {
                    node.Value.Urgent = true;
                    pending.Remove(node);
                    pending.AddFirst(node);
                    InterruptBackgroundJob(node.Value);
                    WakeWorker();
                    break;
                }
            }
        }
    }

    internal void SetInterest(CrossoverMenuInterest? current)
    {
        lock (pending)
        {
            if (interest == current)
            {
                return;
            }
            interest = current;
            foreach (Job job in pending)
            {
                if (!Allows(job))
                {
                    job.Urgent = false;
                }
            }
            foreach (Job job in running)
            {
                if (!Allows(job))
                {
                    job.Urgent = false;
                    job.Attempt?.Cancel();
                }
            }
            WakeWorker();
        }
    }

    internal void SetOpeningWarmup(bool active, bool intro)
    {
        lock (pending)
        {
            if (openingWarmup != active || parallelOpening != intro)
            {
                openingWarmup = active;
                parallelOpening = intro;
                WakeWorker();
            }
        }
    }

    private bool Allows(Job job) => job.Menu is not { } menu || interest is not { } scope || scope.Includes(menu);

    // All publications take the queue lock. One signal is sufficient because a worker
    // taking an eligible job wakes another worker for any remaining eligible work.
    private void WakeWorker()
    {
        if (pending.Count != 0 && available.CurrentCount == 0)
        {
            available.Release();
        }
    }

    private void InterruptBackgroundJob(Job selected)
    {
        if (selected.Menu is { } requested)
        {
            foreach (Job job in pending)
            {
                if (OtherChoice(job, requested))
                {
                    job.Urgent = false;
                }
            }
            foreach (Job job in running)
            {
                if (OtherChoice(job, requested))
                {
                    job.Urgent = false;
                }
            }
        }
        foreach (Job job in running)
        {
            if (!job.Urgent)
            {
                job.Attempt?.Cancel();
            }
        }

        static bool OtherChoice(Job job, CrossoverMenuProbe selected) =>
            job.Menu is { } menu && (menu.Owner != selected.Owner || !menu.Includes(selected));
    }

    private async Task Run(string installation, Func<IResourceSource>? openSource, CancellationToken stop)
    {
        IResourceSource? source = null;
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
                    int speculativeLimit = parallelOpening && interest is null ? OpeningProbeLimit : 1;
                    bool canSpeculate = (!openingWarmup || openingProbesStarted < OpeningProbeLimit) && running.Count < speculativeLimit && !running.Any(job => job.Urgent);
                    while (next is not null && (!Allows(next.Value) || !next.Value.Urgent && !canSpeculate))
                    {
                        next = next.Next;
                    }
                    job = next?.Value;
                    if (next is not null && job is not null)
                    {
                        pending.Remove(next);
                        if (openingWarmup && !job.Urgent)
                        {
                            openingProbesStarted++;
                        }
                        job.Attempt = CancellationTokenSource.CreateLinkedTokenSource(stop, job.Round);
                        running.Add(job);
                        WakeWorker();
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
                    source ??= openSource?.Invoke() ?? GameDataSourceFactory.Open(installation);
                    game ??= new(installation, resources: new(source));
                    battle ??= new(installation, resources: new(source));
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
                                if (job.Urgent)
                                {
                                    pending.AddFirst(job);
                                }
                                else
                                {
                                    pending.AddLast(job);
                                }
                            }
                            else
                            {
                                job.Result.TrySetCanceled(job.Attempt!.Token);
                            }
                        }
                        job.Attempt!.Dispose();
                        job.Attempt = null;
                        WakeWorker();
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
            source?.Dispose();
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

    private sealed class Job(object key, CancellationToken round, Func<GameAssets, BattleAssets, CancellationToken, string?> probe, CrossoverMenuProbe? menu)
    {
        public object Key { get; } = key;
        public CrossoverMenuProbe? Menu { get; } = menu;
        public CancellationToken Round { get; } = round;
        public Func<GameAssets, BattleAssets, CancellationToken, string?> Probe { get; } = probe;
        public TaskCompletionSource<string?> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationTokenSource? Attempt { get; set; }
        public bool Urgent { get; set; }
    }
}
