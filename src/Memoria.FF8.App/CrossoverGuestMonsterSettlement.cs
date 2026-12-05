using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class CrossoverGuestMonsterSettlement
{
    internal static NativeCharacterVitals ApplyMealGrowth(NativeCharacterVitals vitals, int row, BattleNativeDevourEffect effect, GameplayTuning tuning)
    {
        if (effect.Effect != 30 || effect.HitPointBonus == 0 && effect.StatFlags == 0)
        {
            return vitals;
        }
        NativeCharacterVital[] records = vitals.Records.ToArray();
        BattleNativeCharacterGrowth growth = NativeBattleMonsterActionRules.ApplyDevourGrowth(records[row].Growth, effect, tuning.PermanentStatIncrement, tuning.LevelBasedStatBonuses);
        records[row] = records[row].WithBonusSources(growth.Sources);
        return vitals with { Records = records };
    }

    internal static NativeCharacterVitals ApplyMealGrowth(NativeCharacterVitals vitals, IReadOnlyList<Ff7GuestMonsterDefeat> defeats, IReadOnlyList<Ff7BattleGuestVitalsBinding> guests, Func<BattleNativeDevourEffect[]> readEffects, GameplayTuning tuning)
    {
        BattleNativeDevourEffect[]? effects = null;
        foreach (Ff7GuestMonsterDefeat defeat in defeats)
        {
            if (defeat.DevourEffect is byte index)
            {
                effects ??= readEffects();
                if (index >= effects.Length || effects[index].Effect is not (30 or 31))
                {
                    throw new InvalidDataException("A saved Devour reward has no supported native meal effect.");
                }
                int row = guests.Single(guest => guest.HostSlot == defeat.SourceSlot).OriginRow;
                vitals = ApplyMealGrowth(vitals, row, effects[index], tuning);
            }
        }
        return vitals;
    }

    internal static NativeCardInventory ReceiveCards(NativeCardInventory cards, IReadOnlyList<Ff7GuestMonsterDefeat> defeats, IReadOnlyList<Ff7MonsterCardReward>? dropped, out Ff7MonsterCardReward[] received)
    {
        List<Ff7MonsterCardReward> rewards = [];
        foreach (Ff7GuestMonsterDefeat defeat in defeats.Where(defeat => defeat.Card is not null))
        {
            if (!Receive(new(defeat.EnemyId, defeat.Card!)))
            {
                throw new InvalidDataException("A captured card exceeds the suspended inventory's capacity.");
            }
        }
        foreach (Ff7MonsterCardReward reward in dropped ?? [])
        {
            Receive(reward);
        }
        received = rewards.ToArray();
        return cards;

        bool Receive(Ff7MonsterCardReward reward)
        {
            Ff7EnemyCollectibleCard card = reward.Card;
            CrossoverCardDefinition definition = new(card.Name, card.Level, card.Top, card.Right, card.Bottom, card.Left, Enum.Parse<TripleTriadElement>(card.Element, ignoreCase: true), new(card.Recipe.World == "ff7", card.Recipe.ItemId, card.Recipe.Cards, card.Recipe.Quantity));
            cards = cards.AcquireCrossoverCard(new(reward.EnemyId), definition, out int result);
            if (result == 0)
            {
                rewards.Add(reward);
            }
            return result == 0;
        }
    }
}
