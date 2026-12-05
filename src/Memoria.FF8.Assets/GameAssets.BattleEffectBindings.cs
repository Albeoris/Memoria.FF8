using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class GameAssets
{
    private const int BattleEffectBindingCapacity = 16;
    private readonly object battleEffectBindingGate = new();
    private readonly Dictionary<ushort, LinkedListNode<NativeBattleEffectBinding>> battleEffectBindings = [];
    private readonly LinkedList<NativeBattleEffectBinding> battleEffectBindingOrder = [];
    private long battleEffectBindingGeneration = -1;

    /// <summary>Resolve immutable original action inputs without materializing the same action on every cast.</summary>
    public NativeBattleEffectBinding ReadBattleEffectBinding(ushort effect)
    {
        lock (battleEffectBindingGate)
        {
            long generation = resources.CatalogGeneration;
            if (battleEffectBindingGeneration != generation)
            {
                battleEffectBindings.Clear();
                battleEffectBindingOrder.Clear();
                battleEffectBindingGeneration = generation;
            }
            if (battleEffectBindings.TryGetValue(effect, out LinkedListNode<NativeBattleEffectBinding>? existing))
            {
                battleEffectBindingOrder.Remove(existing);
                battleEffectBindingOrder.AddLast(existing);
                return existing.Value;
            }
            NativeBattleEffectBinding binding = ReadNativeEffectCatalogForEffects([effect])[effect - 1];
            if (resources.CatalogGeneration == generation)
            {
                if (battleEffectBindings.Count == BattleEffectBindingCapacity)
                {
                    battleEffectBindings.Remove(battleEffectBindingOrder.First!.Value.Effect);
                    battleEffectBindingOrder.RemoveFirst();
                }
                battleEffectBindings.Add(effect, battleEffectBindingOrder.AddLast(binding));
            }
            return binding;
        }
    }
}
