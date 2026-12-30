namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    public int StealCount { get; set; }

    public void RecordSuccessfulThefts(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        StealCount = (int)Math.Min(9999, (long)StealCount + count);
    }
}

public sealed partial class BattleUnit
{
    public IReadOnlyList<byte> StealItems => stealItems;
    private readonly byte[] stealItems = [];

    internal int TakeStealItem(int slot)
    {
        int item = stealItems[slot];
        stealItems[slot] = byte.MaxValue;
        return item;
    }
}

public sealed partial class Ff9Battle
{
    private int? Steal(BattleUnit thief, BattleUnit target, out int item)
    {
        item = byte.MaxValue;
        if (target.StealItems.All(item => item == byte.MaxValue))
        {
            FollowMessage(11);
            return null;
        }

        bool passed = thief.Supports(SupportAbility.Bandit) || _random.Word() % (thief.Level + thief.Spirit) >= _random.Word() % target.Level;
        int slot = passed ? ChooseStealSlot(target, thief.Supports(SupportAbility.MasterThief)) : -1;
        if (slot < 0 || target.StealItems[slot] == byte.MaxValue)
        {
            FollowMessage(10);
            return null;
        }

        item = target.TakeStealItem(slot);
        _progress.RecordSuccessfulThefts(1);
        _progress.AddItem(item, 1);
        FollowMessage(12, Resources.Assets.ItemNames[item]);

        int levels = thief.Level * target.Level;
        int? damage = null;
        if (thief.Supports(SupportAbility.Mug))
        {
            damage = _random.Word() % Math.Max(1, levels / 2);
        }
        if (thief.Supports(SupportAbility.StealGil))
        {
            _progress.ChangeGil(_random.Word() % (1 + levels / 4));
        }
        return damage;
    }

    private int ChooseStealSlot(BattleUnit target, bool masterThief)
    {
        // Only Master Thief skips an empty tier without using a random draw.
        for (int slot = 3; slot > 0; slot--)
        {
            if (masterThief && target.StealItems[slot] == byte.MaxValue)
            {
                continue;
            }

            int chance = slot switch
            {
                1 => 64,
                _ when masterThief => 32,
                2 => 16,
                _ => 1
            };
            if (_random.Byte() < chance)
            {
                return slot;
            }
        }
        return 0;
    }
}
