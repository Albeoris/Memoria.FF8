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

internal sealed class BattleEffectBindingCache(Func<long> readGeneration, Func<ushort, NativeBattleEffectBinding> load, long maximumPayloadBytes = 32L * 1024 * 1024) : IDisposable
{
    private const int MaximumRecentCommands = 16;

    private sealed record Request(ushort Effect, long Generation)
    {
        internal TaskCompletionSource<NativeBattleEffectBinding> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Required { get; set; }
    }

    private sealed record ResidentBinding(NativeBattleEffectBinding Binding, long PayloadBytes);

    private readonly object gate = new();
    private readonly Dictionary<ushort, LinkedListNode<ResidentBinding>> ready = [];
    private readonly LinkedList<ResidentBinding> recent = [];
    private readonly Dictionary<ushort, Request> pending = [];
    private readonly LinkedList<Request> prioritized = [];
    private readonly Queue<ushort> candidates = [];
    private readonly HashSet<ushort> forecast = [];
    private Task? worker;
    private bool disposed;
    private long generation = -1;
    private long hits;
    private long misses;
    private long residentPayloadBytes;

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
            forecast.Clear();
            foreach (ushort effect in effects)
            {
                ValidateEffect(effect);
                candidates.Enqueue(effect);
                forecast.Add(effect);
            }
            TrimRecentCommands();
            if (candidates.Count > 0)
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
            forecast.Clear();
            TrimRecentCommands();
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
                if (ready.TryGetValue(effect, out LinkedListNode<ResidentBinding>? existing))
                {
                    recent.Remove(existing);
                    recent.AddLast(existing);
                    hits++;
                    return existing.Value.Binding;
                }
                misses++;
                if (!pending.TryGetValue(effect, out Request? existingRequest))
                {
                    request = EnqueueRequired(effect, immediate: true);
                }
                else
                {
                    request = existingRequest;
                    request.Required = true;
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
        Request request = new(effect, generation) { Required = true };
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
            long payloadBytes = 0;
            try
            {
                binding = load(request.Effect);
                if (binding.Effect != request.Effect)
                {
                    throw new InvalidDataException("A prepared native binding identifies a different effect.");
                }
                payloadBytes = GetPayloadBytes(binding);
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
                Remember(binding!, payloadBytes, request.Required);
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
        while (candidates.TryDequeue(out ushort effect))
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

    private void Remember(NativeBattleEffectBinding binding, long bytes, bool required)
    {
        if (bytes > maximumPayloadBytes)
        {
            return;
        }
        while (residentPayloadBytes > maximumPayloadBytes - bytes)
        {
            LinkedListNode<ResidentBinding>? oldest = recent.First;
            while (oldest is not null && forecast.Contains(oldest.Value.Binding.Effect))
            {
                oldest = oldest.Next;
            }
            if (oldest is null && !required)
            {
                return;
            }
            Remove(oldest ?? recent.First!);
        }
        residentPayloadBytes += bytes;
        ready.Add(binding.Effect, recent.AddLast(new ResidentBinding(binding, bytes)));
        TrimRecentCommands();
    }

    private void TrimRecentCommands()
    {
        int kept = 0;
        for (LinkedListNode<ResidentBinding>? node = recent.Last; node is not null;)
        {
            LinkedListNode<ResidentBinding>? previous = node.Previous;
            if (!forecast.Contains(node.Value.Binding.Effect) && ++kept > MaximumRecentCommands)
            {
                Remove(node);
            }
            node = previous;
        }
    }

    private void Remove(LinkedListNode<ResidentBinding> node)
    {
        ready.Remove(node.Value.Binding.Effect);
        recent.Remove(node);
        residentPayloadBytes -= node.Value.PayloadBytes;
    }

    private static long GetPayloadBytes(NativeBattleEffectBinding binding)
    {
        // The native readers own their shared decoded resources. Charge the archive and
        // presentation payloads held by prepared bindings, including aliases conservatively.
        long bytes = binding.InitializerAsset?.Data.Length ?? 0;
        if (binding.InitializerAssets is { IsDefaultOrEmpty: false } initializers)
        {
            foreach (NativeBattleEffectInitializerAsset asset in initializers)
            {
                bytes += asset.Data.Length;
            }
        }
        if (binding.PresentationVariant is { } variant)
        {
            bytes += (long)(variant.Texture?.Data.Length ?? 0) + (variant.Camera?.Data.Length ?? 0);
            if (!variant.TextureRoutes.IsDefaultOrEmpty)
            {
                foreach (NativeBattleEffectTextureRoute route in variant.TextureRoutes)
                {
                    bytes += route.Asset.Data.Length;
                }
            }
        }
        return bytes;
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
            residentPayloadBytes = 0;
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
        forecast.Clear();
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
            residentPayloadBytes = 0;
            pendingWorker = worker;
        }
        pendingWorker?.GetAwaiter().GetResult();
    }
}
