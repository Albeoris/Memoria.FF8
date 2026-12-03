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
        lock (effectInputs)
        {
            if (effectInputs.TryGetValue(effect, out ImmutableArray<NativeBattleEffectBinding> existing))
            {
                return existing;
            }
        }

        // Separate archive readers may materialize different effects in parallel.
        ImmutableArray<NativeBattleEffectBinding> loaded = game.ReadNativeEffectCatalogForEffects([effect]);
        lock (effectInputs)
        {
            if (!effectInputs.TryAdd(effect, loaded))
            {
                return effectInputs[effect];
            }
            effectOrder.Enqueue(effect);
            if (effectOrder.Count > EffectCapacity)
            {
                effectInputs.Remove(effectOrder.Dequeue());
            }
            return loaded;
        }
    }
}
