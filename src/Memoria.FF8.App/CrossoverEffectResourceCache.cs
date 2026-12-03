using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Immutable native effect inputs for the selected resources.</summary>
internal sealed class CrossoverEffectResourceCache(string? diskDirectory = null) : IDisposable
{
    private const int EffectCapacity = 16;
    private readonly NativeBattleEffectPlanCache? originalPlan = diskDirectory is null ? null : new(diskDirectory);
    private readonly Dictionary<ushort, ImmutableArray<NativeBattleEffectBinding>> effectInputs = [];
    private readonly Dictionary<ushort, TaskCompletionSource<ImmutableArray<NativeBattleEffectBinding>>> effectLoads = [];
    private readonly Queue<ushort> effectOrder = [];
    private CancellationTokenSource? preparationLifetime;
    private Task<NativeBattleColdPresentationTemplate?>? coldPreparation;

    internal void PrepareColdTemplate(string installation, Func<IResourceSource>? openReader)
    {
        if (coldPreparation is not null)
        {
            return;
        }
        preparationLifetime = new();
        CancellationToken stop = preparationLifetime.Token;
        coldPreparation = Task.Run<NativeBattleColdPresentationTemplate?>(() =>
        {
            try
            {
                stop.ThrowIfCancellationRequested();
                using IResourceSource reader = openReader?.Invoke() ?? GameDataSourceFactory.Open(installation);
                NativeBattleRetainedMemory retained = NativeBattleRetainedMemoryReader.ReadColdProcess(GameDataResources.ReadNativeMemory(new ResourceService(reader)));
                stop.ThrowIfCancellationRequested();
                return NativeBattleColdPresentationTemplate.Prepare(retained);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            {
                // The selected action can still use its own reader and the original error reporting.
                return null;
            }
        }, stop);
    }

    internal NativeBattleColdPresentationTemplate? ReadColdTemplate(GameAssets game)
    {
        if (coldPreparation?.IsCompletedSuccessfully == true && coldPreparation.Result is { } template && template.ExecutableHash == game.NativeExecutableHash)
        {
            return template;
        }
        return null;
    }

    public void Dispose()
    {
        preparationLifetime?.Cancel();
        preparationLifetime?.Dispose();
        preparationLifetime = null;
    }

    internal ImmutableArray<NativeBattleEffectBinding> ReadEffectCatalog(GameAssets game, ushort effect)
    {
        return ReadEffectCatalog(effect, id => game.ReadNativeEffectCatalogForEffects([id], originalPlan));
    }

    internal ImmutableArray<NativeBattleEffectBinding> ReadEffectCatalog(ushort effect, Func<ushort, ImmutableArray<NativeBattleEffectBinding>> read)
    {
        TaskCompletionSource<ImmutableArray<NativeBattleEffectBinding>>? load;
        bool ownsLoad;
        lock (effectInputs)
        {
            if (effectInputs.TryGetValue(effect, out ImmutableArray<NativeBattleEffectBinding> existing))
            {
                return existing;
            }
            ownsLoad = !effectLoads.TryGetValue(effect, out load);
            if (load is null)
            {
                load = new(TaskCreationOptions.RunContinuationsAsynchronously);
                effectLoads.Add(effect, load);
            }
        }

        if (ownsLoad)
        {
            // The first caller owns the archive reader. Only callers for this ID wait for it.
            try
            {
                ImmutableArray<NativeBattleEffectBinding> loaded = read(effect);
                lock (effectInputs)
                {
                    effectInputs.Add(effect, loaded);
                    effectOrder.Enqueue(effect);
                    if (effectOrder.Count > EffectCapacity)
                    {
                        effectInputs.Remove(effectOrder.Dequeue());
                    }
                    load.SetResult(loaded);
                    effectLoads.Remove(effect);
                }
            }
            catch (Exception error)
            {
                lock (effectInputs)
                {
                    load.SetException(error);
                    effectLoads.Remove(effect);
                }
            }
        }
        return load.Task.GetAwaiter().GetResult();
    }
}
