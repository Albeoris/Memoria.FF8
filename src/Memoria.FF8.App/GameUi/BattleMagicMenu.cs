using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal enum BattleMagicSection
{
    GroupAttack,
    SingleAttack,
    Buffs,
    Recovery,
    Debuffs,
    Other
}

internal static class BattleMagicMenu
{
    internal static string Caption(BattleMagicSection section, Func<string, string, string> systemText) => section switch
    {
        BattleMagicSection.GroupAttack => systemText("battle.ui.magic.section.group.attack", "Multi-target attack"),
        BattleMagicSection.SingleAttack => systemText("battle.ui.magic.section.single.attack", "Single-target attack"),
        BattleMagicSection.Buffs => systemText("battle.ui.magic.section.buffs", "Buffs"),
        BattleMagicSection.Recovery => systemText("battle.ui.magic.section.recovery", "Recovery"),
        BattleMagicSection.Debuffs => systemText("battle.ui.magic.section.debuffs", "Debuffs"),
        _ => systemText("battle.ui.magic.section.other", "Other")
    };

    internal static BattleMagicSection Classify(BattleActionDefinition action)
    {
        if (action.Effect == BattleActionEffect.RemoveStatus || action.NativeAction is { Power: 0, AttackType: 3 or 4 or 21 or 32 })
        {
            return action.Allies ? BattleMagicSection.Recovery : BattleMagicSection.Debuffs;
        }
        if (action.Effect is BattleActionEffect.Heal or BattleActionEffect.FullHeal or BattleActionEffect.Revive || action.NativeAction?.AttackType is 3 or 4 or 5 or 6 or 21 or 25 or 32)
        {
            return BattleMagicSection.Recovery;
        }
        if (action.Effect == BattleActionEffect.Damage || action.NativeAction is { Power: > 0, AttackType: 1 or 7 or 8 or 9 or 10 or 11 or 15 or 18 or 20 or 22 or 26 or 27 or 28 or 29 or 33 or 34 or 35 or 36 })
        {
            bool randomGroup = action.NativeAction is { HitCount: > 1, TargetFlags: byte flags } && (flags & 2) != 0;
            return action.AllTargets || randomGroup ? BattleMagicSection.GroupAttack : BattleMagicSection.SingleAttack;
        }
        if (action.Effect == BattleActionEffect.Status)
        {
            return action.Allies ? BattleMagicSection.Buffs : BattleMagicSection.Debuffs;
        }
        return BattleMagicSection.Other;
    }

    internal static int AdjacentSection(int current, int count, int direction)
    {
        int next = current + Math.Sign(direction);
        return (uint)next < (uint)count ? next : current;
    }

    internal static int MoveChoice(int index, int count, int horizontal, int vertical)
    {
        if (count == 0)
        {
            return -1;
        }
        BattleDrawLayout grid = BattleDrawLayout.Calculate(count);
        return horizontal != 0 ? grid.MoveHorizontal(index, Math.Sign(horizontal)) : vertical != 0 ? grid.MoveVertical(index, Math.Sign(vertical)) : index;
    }

    internal static int CycleCastCount(IReadOnlyList<int> choices, int current, int direction)
    {
        List<int> counts = choices.ToList();
        return counts.Count == 0 ? 1 : counts[(Math.Max(0, counts.IndexOf(current)) + Math.Sign(direction) + counts.Count) % counts.Count];
    }

    internal static int ResolveCastCount(IReadOnlyList<int> choices, int current, bool selected)
    {
        return selected && choices.Contains(current) ? current : choices.LastOrDefault(1);
    }
}

internal static class BattleMenuInteraction
{
    internal static BattleWaitInteraction Read(bool targeting, bool actionList, bool castCount = false, bool slotSearch = false)
    {
        return targeting ? BattleWaitInteraction.Target : slotSearch ? BattleWaitInteraction.SlotSearch :
            actionList ? castCount ? BattleWaitInteraction.MagicCastCount : BattleWaitInteraction.ActionList : BattleWaitInteraction.Commands;
    }
}
