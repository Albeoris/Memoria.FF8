using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions : IFf7BattleGuestContactReactions
{
    public bool CanCounter(ushort savedStatuses, uint battleStatuses, bool physical)
    {
        return NativeBattlePlayerReactionRules.CanReact(savedStatuses, battleStatuses) &&
            NativeBattlePlayerReactionRules.CanCounter(kit.StatusPassives, enemy: true, physical);
    }

    public ushort SelectAutoPotion(ushort savedStatuses, uint battleStatuses, int hitPoints, int maximumHp)
    {
        if (!HasOriginItems || encounter.Items?.PendingFor(ActorSlot, autoPotion: true) is not null ||
            !NativeBattlePlayerReactionRules.CanReact(savedStatuses, battleStatuses) || !NativeBattlePlayerReactionRules.CanAutoPotion(kit.StatusPassives, damagedByOther: true) || !NativeBattlePlayerReactionRules.HasAutoPotionCriticalHp(hitPoints, maximumHp, encounter.InclusiveLowHitPointThreshold))
        {
            return 0;
        }
        int item = NativeBattlePlayerReactionRules.SelectAutoPotionItem(maximumHp - hitPoints, id => OriginItemCount((ushort)id) != 0 &&
            FindItemAction((ushort)id) is { } original && OriginItemUnsupportedReason(original) is null && ItemOriginStatusUnsupportedReason(original, ActorSlot) is null, encounter.AutoPotionHighMissingHpItems is { } preferred ? preferred : null);
        return (ushort)item;
    }
}
