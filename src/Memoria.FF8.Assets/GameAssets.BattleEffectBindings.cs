using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class GameAssets
{
    private BattleEffectBindingCache? battleEffectBindingCache;

    private BattleEffectBindingCache EffectBindings => LazyInitializer.EnsureInitialized(ref battleEffectBindingCache, () =>
        new(() => resources.CatalogGeneration, effect => ReadNativeEffectCatalogForEffects([effect])[effect - 1]));

    /// <summary>Resolve immutable action inputs on the same publication as their selected native catalog.</summary>
    public NativeBattleEffectBinding ReadBattleEffectBinding(ushort effect)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return EffectBindings.Read(effect);
    }

    internal void PrepareBattleEffectBindings(IEnumerable<ushort> orderedEffects)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        EffectBindings.Prepare(orderedEffects);
    }

    internal void PrioritizeBattleEffectBinding(ushort effect) => EffectBindings.Prioritize(effect);

    internal (long Hits, long Misses, int ResidentCount) ObserveBattleEffectBindings() => EffectBindings.Observation;

    internal void CancelSpeculativeBattleEffectBindings() => battleEffectBindingCache?.CancelSpeculation();
}

internal sealed class BattleEffectBindingCache(Func<long> readGeneration, Func<ushort, NativeBattleEffectBinding> load) : IDisposable
{
    private const int Capacity = 16;

    private sealed record Request(ushort Effect, long Generation)
    {
        internal TaskCompletionSource<NativeBattleEffectBinding> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly object gate = new();
    private readonly Dictionary<ushort, LinkedListNode<NativeBattleEffectBinding>> ready = [];
    private readonly LinkedList<NativeBattleEffectBinding> recent = [];
    private readonly Dictionary<ushort, Request> pending = [];
    private readonly LinkedList<Request> prioritized = [];
    private readonly Queue<ushort> candidates = [];
    private Task? worker;
    private bool disposed;
    private long generation = -1;
    private long hits;
    private long misses;

    internal (long Hits, long Misses, int ResidentCount) Observation
    {
        get
        {
            lock (gate)
            {
                return (hits, misses, ready.Count);
            }
        }
    }

    internal void Prepare(IEnumerable<ushort> orderedEffects)
    {
        ushort[] effects = orderedEffects.Distinct().ToArray();
        lock (gate)
        {
            RequireCurrentPublication();
            candidates.Clear();
            foreach (ushort effect in effects)
            {
                ValidateEffect(effect);
                candidates.Enqueue(effect);
            }
            HashSet<ushort> firstChoices = effects.Take(Capacity).ToHashSet();
            int needed = firstChoices.Count(effect => !ready.ContainsKey(effect));
            for (LinkedListNode<NativeBattleEffectBinding>? node = recent.First; node is not null && ready.Count + needed > Capacity;)
            {
                LinkedListNode<NativeBattleEffectBinding>? next = node.Next;
                if (!firstChoices.Contains(node.Value.Effect))
                {
                    ready.Remove(node.Value.Effect);
                    recent.Remove(node);
                }
                node = next;
            }
            if (ready.Count < Capacity && candidates.Count > 0)
            {
                StartWorker();
            }
        }
    }

    internal void Prioritize(ushort effect)
    {
        ValidateEffect(effect);
        lock (gate)
        {
            if (disposed)
            {
                return;
            }
            RequireCurrentPublication();
            if (!ready.ContainsKey(effect) && !pending.ContainsKey(effect))
            {
                _ = EnqueueRequired(effect, immediate: false);
            }
        }
    }

    internal void CancelSpeculation()
    {
        lock (gate)
        {
            candidates.Clear();
        }
    }

    internal NativeBattleEffectBinding Read(ushort effect)
    {
        ValidateEffect(effect);
        while (true)
        {
            Request request;
            lock (gate)
            {
                RequireCurrentPublication();
                if (ready.TryGetValue(effect, out LinkedListNode<NativeBattleEffectBinding>? existing))
                {
                    recent.Remove(existing);
                    recent.AddLast(existing);
                    hits++;
                    return existing.Value;
                }
                misses++;
                if (!pending.TryGetValue(effect, out Request? existingRequest))
                {
                    request = EnqueueRequired(effect, immediate: true);
                }
                else
                {
                    request = existingRequest;
                    if (prioritized.Remove(request))
                    {
                        prioritized.AddFirst(request);
                    }
                }
            }
            try
            {
                NativeBattleEffectBinding binding = request.Completion.Task.GetAwaiter().GetResult();
                if (readGeneration() == request.Generation)
                {
                    return binding;
                }
            }
            catch (OperationCanceledException) when (readGeneration() != request.Generation)
            {
                // A stale request cannot publish into the new catalog.
            }
        }
    }

    private Request EnqueueRequired(ushort effect, bool immediate)
    {
        Request request = new(effect, generation);
        pending.Add(effect, request);
        if (immediate)
        {
            prioritized.AddFirst(request);
        }
        else
        {
            prioritized.AddLast(request);
        }
        StartWorker();
        return request;
    }

    private void StartWorker()
    {
        worker ??= Task.Run(ProcessRequests);
    }

    private void ProcessRequests()
    {
        while (true)
        {
            Request? request;
            lock (gate)
            {
                request = disposed ? null : SelectRequest();
                if (request is null)
                {
                    worker = null;
                    return;
                }
            }
            NativeBattleEffectBinding? binding = null;
            Exception? failure = null;
            try
            {
                binding = load(request.Effect);
                if (binding.Effect != request.Effect)
                {
                    throw new InvalidDataException("A prepared native binding identifies a different effect.");
                }
            }
            catch (Exception error)
            {
                failure = error;
            }
            lock (gate)
            {
                if (disposed || generation != request.Generation || readGeneration() != request.Generation)
                {
                    request.Completion.TrySetCanceled();
                    continue;
                }
                pending.Remove(request.Effect);
                if (failure is not null)
                {
                    request.Completion.SetException(failure);
                    // An actual consumer still receives its resource error through this task.
                    _ = request.Completion.Task.Exception;
                    continue;
                }
                if (recent.Count == Capacity)
                {
                    ready.Remove(recent.First!.Value.Effect);
                    recent.RemoveFirst();
                }
                ready.Add(request.Effect, recent.AddLast(binding!));
                request.Completion.SetResult(binding!);
            }
        }
    }

    private Request? SelectRequest()
    {
        RequireCurrentPublication();
        if (prioritized.First is { } first)
        {
            prioritized.RemoveFirst();
            return first.Value;
        }
        while (ready.Count < Capacity && candidates.TryDequeue(out ushort effect))
        {
            if (!ready.ContainsKey(effect) && !pending.ContainsKey(effect))
            {
                Request request = new(effect, generation);
                pending.Add(effect, request);
                return request;
            }
        }
        return null;
    }

    private void RequireCurrentPublication()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        long current = readGeneration();
        if (generation != current)
        {
            CancelPendingRequests();
            ready.Clear();
            recent.Clear();
            generation = current;
        }
    }

    private void CancelPendingRequests()
    {
        foreach (Request request in pending.Values)
        {
            request.Completion.TrySetCanceled();
        }
        pending.Clear();
        prioritized.Clear();
        candidates.Clear();
    }

    private static void ValidateEffect(ushort effect)
    {
        if (effect is < 1 or > 400)
        {
            throw new ArgumentOutOfRangeException(nameof(effect));
        }
    }

    public void Dispose()
    {
        Task? pendingWorker;
        lock (gate)
        {
            disposed = true;
            CancelPendingRequests();
            ready.Clear();
            recent.Clear();
            pendingWorker = worker;
        }
        pendingWorker?.GetAwaiter().GetResult();
    }
}
