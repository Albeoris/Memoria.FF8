using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private bool PrepareSkill(BattleUnit actor, BattleAttack attack, ref Command command)
    {
        switch (attack.Program)
        {
            case 18 when command.CommandId is 22 or 23 && command.Ability == 46:
                // The whole cast shares one roll. Its outcome also selects
                // the visual before any target's damage is calculated.
                command = command with { MeteorMiss = _random.Word() % 100 > actor.Level / 2 + actor.Spirit };
                break;
            case 25:
                bool players = (_random.Byte() & 1) != 0;
                int victim = RandomLivingTarget(players);
                if (victim == 0)
                {
                    return false;
                }
                command = command with { TargetMask = victim };
                break;
            case 38:
                int cost = attack.Power * actor.Level;
                if (cost > _progress.Gil)
                {
                    FollowMessage(20);
                    return false;
                }
                _progress.ChangeGil(-cost);
                break;
            case 51:
                command = command with { CurseElement = (byte)(1 << (_random.Byte() & 7)) };
                break;
            case 52:
                if (_progress.ItemCount(attack.Power) < Units.Count(unit => unit.IsPlayer && unit.Active && unit.Alive && unit.Targetable))
                {
                    FollowMessage(24);
                    return false;
                }
                break;
        }
        if (attack.Cursor == 11)
        {
            command = command with { TargetMask = RandomLivingTarget(false) };
            return command.TargetMask != 0;
        }
        return true;
    }

    private void Charge(Command command)
    {
        bool issued = false;
        foreach (BattleUnit unit in Units)
        {
            if (!unit.CanReact || !unit.Targetable || !unit.Has(BattleCondition.LowHp) || unit.Has(BattleCondition.Confuse | BattleCondition.Berserk | BattleCondition.Sleep))
            {
                continue;
            }

            int target = RandomLivingTarget(false);
            if (target == 0)
            {
                break;
            }
            QueueReaction(new Command(BattleActionKind.Attack, unit.Slot, target, 176, 52));
            issued = true;
        }

        if (!issued)
        {
            FollowMessage(26);
        }
        Record(command, 61, missed: !issued);
    }

    private int RandomLivingTarget(bool players)
    {
        BattleUnit[] targets = Units.Where(unit => unit.IsPlayer == players && unit.Active && unit.Alive && unit.Targetable).ToArray();
        return targets.Length == 0 ? 0 : targets[_random.Byte() % targets.Length].Mask;
    }

    private void FollowMessage(int id, string? value = null)
    {
        SetBattleText(Resources.Assets.BattleFollowText(id, value), Resources.Assets.BattleFollowPriority(id));
    }

    private int SpareChange(BattleUnit actor, BattleAttack attack)
    {
        int paid = attack.Power * actor.Level;
        int damage = paid * paid / 10 * actor.Spirit / (_progress.Gil + paid);
        if (_currentCommand is { CommandId: 29 })
        {
            damage /= Math.Max(1, Units.Count(IsEnemyTarget));
        }
        return Math.Min(9999, damage);
    }

    private int? Curse(BattleUnit target, int element)
    {
        if (element == 0)
        {
            return null;
        }
        BattleElementDefense defense = target.Elements;
        target.Elements = new BattleElementDefense((byte)(defense.Immune & ~element), (byte)(defense.Absorb & ~element), (byte)(defense.Half & ~element), (byte)(defense.Weak | element));
        FollowMessage(14, Resources.Assets.BattleElementName(BitOperations.Log2((uint)element)));
        return 0;
    }

    private int? AngelsSnack(BattleUnit target, int item)
    {
        if (_progress.ItemCount(item) == 0)
        {
            return null;
        }
        if (BattleItem(item) is not { Program: 73 } remedy)
        {
            throw new NotSupportedException($"Unsupported remedy for Angel’s Snack, item {item}.");
        }
        _progress.RemoveItem(item, 1);
        return CureStatus(target, remedy);
    }

    private int? CureStatus(BattleUnit target, ItemEffect remedy)
    {
        return RemoveStatuses(target, remedy.Status) == 0 ? null : 0;
    }

    private void Sacrifice(BattleUnit actor, Command command)
    {
        bool healed = false;
        if (actor.Alive && !actor.Has(BattleCondition.Petrify))
        {
            foreach (BattleUnit target in Units)
            {
                if ((target.Mask & command.TargetMask) != 0 && target != actor && target.Alive)
                {
                    target.Hp = target.MaxHp;
                    target.Mp = target.MaxMp;
                    target.UpdateHealth();
                    healed = true;
                }
            }
            if (healed)
            {
                actor.Hp = 0;
                actor.Mp = 0;
                actor.UpdateHealth();
            }
        }
        Record(command, 45, missed: !healed);
    }

    private int? Distract(BattleUnit actor, BattleUnit target)
    {
        if (target.Member is PartyMember member)
        {
            target.Row = member.Row;
        }
        else if (Resources.Scene.Flags.HasFlag(BattleSceneFlags.SpecialStart))
        {
            return null;
        }
        target.Heading = actor.Heading;
        return 0;
    }

    private static bool Edible(BattleUnit target)
    {
        return target.Monster != null && !target.Has(BattleCondition.EasyKill | BattleCondition.Petrify | BattleCondition.Death) && (target.Monster.Category & 1) == 0;
    }

    private static bool CanSwallow(BattleUnit target, BattleAttack attack)
    {
        if (attack.Power == 0)
        {
            throw new InvalidDataException("An eating ability needs a health divisor.");
        }
        return target.Hp <= target.MaxHp / attack.Power;
    }

    private int? Eat(BattleUnit actor, BattleUnit target, BattleAttack attack)
    {
        if (!Edible(target))
        {
            FollowMessage(29);
            return null;
        }
        if (!CanSwallow(target, attack))
        {
            FollowMessage(16);
            return 0;
        }

        int ability = target.Monster!.BlueMagicId;
        PartyMember member = actor.Member!;
        PartyAbility[] skills = _catalog.Learnable[member.MenuType];
        int index = ability == 0 ? -1 : Array.FindIndex(skills, row => row.Id == ability);
        if (index >= 0 && member.AbilityPoints[index] < skills[index].MaxAp)
        {
            member.AbilityPoints[index] = skills[index].MaxAp;
            if (!member.Abilities.Contains(ability))
            {
                member.Abilities = [.. member.Abilities, ability];
            }
            FollowMessage(17, Resources.Assets.AbilityNames[ability]);
        }
        else
        {
            FollowMessage(18);
        }
        target.Hp = 0;
        return 0;
    }

    private int? ReduceDefenses(BattleUnit target, BattleAttack attack)
    {
        if (attack.Rate == 0 || target.Level % attack.Rate != 0 || target.Has(BattleCondition.Petrify | BattleCondition.Death))
        {
            return null;
        }
        if (target.Defense > 0)
        {
            target.Defense = _random.Word() % target.Defense;
        }
        if (target.MagicDefense > 0)
        {
            target.MagicDefense = _random.Word() % target.MagicDefense;
        }
        return 0;
    }
}
