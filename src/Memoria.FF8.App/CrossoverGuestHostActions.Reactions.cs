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

    public Ff7BattleAutoPotionItem? SelectAutoPotion(ushort savedStatuses, uint battleStatuses, int hitPoints, int maximumHp, Func<int, Ff7BattleAutoPotionItem?> selectHostItem)
    {
        if (encounter.Items?.PendingFor(ActorSlot, autoPotion: true) is not null ||
            !NativeBattlePlayerReactionRules.CanReact(savedStatuses, battleStatuses) || !NativeBattlePlayerReactionRules.CanAutoPotion(kit.StatusPassives, damagedByOther: true) || !NativeBattlePlayerReactionRules.HasAutoPotionCriticalHp(hitPoints, maximumHp, encounter.InclusiveLowHitPointThreshold))
        {
            return null;
        }
        Ff7BattleAutoPotionItem? selected = null;
        NativeBattlePlayerReactionRules.SelectAutoPotionItem(maximumHp - hitPoints, id =>
        {
            ushort item = checked((ushort)id);
            if (HasOriginItems && OriginItemCount(item) != 0 && FindItemAction(item) is { } original &&
                OriginItemUnsupportedReason(original) is null && ItemOriginStatusUnsupportedReason(original, ActorSlot) is null)
            {
                selected = new(item);
            }
            else
            {
                selected = selectHostItem(id);
            }
            return selected.HasValue;
        }, encounter.AutoPotionHighMissingHpItems is { } preferred ? preferred : null);
        return selected;
    }
}
