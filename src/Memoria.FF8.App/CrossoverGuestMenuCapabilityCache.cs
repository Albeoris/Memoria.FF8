using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using MenuCapability = Memoria.FF8.CrossoverGuestHostActions.ReusableMenuCapability;

namespace Memoria.FF8;

/// <summary>Successful menu previews and immutable native effect inputs for a selected pair of installations.</summary>
internal sealed class CrossoverGuestMenuCapabilityCache
{
    private const int MenuCapacity = 2048;
    private const int EffectCapacity = 16;
    private readonly HashSet<MenuCapability> results = [];
    private readonly Queue<MenuCapability> publicationOrder = [];
    private readonly Dictionary<ushort, ImmutableArray<NativeBattleEffectBinding>> effectInputs = [];
    private readonly Dictionary<ushort, TaskCompletionSource<ImmutableArray<NativeBattleEffectBinding>>> effectLoads = [];
    private readonly Queue<ushort> effectOrder = [];

    public bool HasResults => results.Count != 0;
    public bool Contains(MenuCapability key) => results.Contains(key);

    public void Remember(MenuCapability key)
    {
        if (!results.Add(key))
        {
            return;
        }
        publicationOrder.Enqueue(key);
        if (publicationOrder.Count > MenuCapacity)
        {
            results.Remove(publicationOrder.Dequeue());
        }
    }

    internal ImmutableArray<NativeBattleEffectBinding> ReadEffectCatalog(GameAssets game, ushort effect)
    {
        return ReadEffectCatalog(effect, id => game.ReadNativeEffectCatalogForEffects([id]));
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
