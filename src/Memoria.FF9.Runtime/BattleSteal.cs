namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    public int StealCount { get; set; }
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
    private int? Steal(BattleUnit thief, BattleUnit target, out bool success)
    {
        success = false;
        _messageDuration = 60;
        if (target.StealItems.All(item => item == byte.MaxValue))
        {
            BattleMessage = Resources.Assets.BattleFollowText(11);
            return null;
        }

        bool passed = thief.Supports(SupportAbility.Bandit) || _random.Word() % (thief.Level + thief.Spirit) >= _random.Word() % target.Level;
        int slot = passed ? ChooseStealSlot(target, thief.Supports(SupportAbility.MasterThief)) : -1;
        if (slot < 0 || target.StealItems[slot] == byte.MaxValue)
        {
            BattleMessage = Resources.Assets.BattleFollowText(10);
            return null;
        }

        success = true;
        int item = target.TakeStealItem(slot);
        _progress.StealCount = Math.Min(9999, _progress.StealCount + 1);
        _progress.AddItem(item, 1);
        BattleMessage = Resources.Assets.BattleFollowText(12, Resources.Assets.ItemNames[item]);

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
