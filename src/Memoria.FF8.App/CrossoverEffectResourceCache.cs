using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Immutable native effect inputs for the selected resources.</summary>
internal sealed class CrossoverEffectResourceCache(string? diskDirectory = null)
{
    private const int EffectCapacity = 16;
    private readonly NativeBattleEffectPlanCache? originalPlan = diskDirectory is null ? null : new(diskDirectory);
    private readonly Dictionary<ushort, ImmutableArray<NativeBattleEffectBinding>> effectInputs = [];
    private readonly Dictionary<ushort, TaskCompletionSource<ImmutableArray<NativeBattleEffectBinding>>> effectLoads = [];
    private readonly Queue<ushort> effectOrder = [];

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
