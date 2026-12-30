using System.Numerics;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    /// <summary>Inventory still available to the menu after orders for other party members.</summary>
    public int AvailableItemCount(int id)
    {
        int count = _progress.ItemCount(id);
        foreach (Command command in _commands)
        {
            count -= Reserved(command, id);
        }
        if (Performance is { ItemSpent: false } && _currentCommand is Command current)
        {
            count -= Reserved(current, id);
        }
        return Math.Max(0, count);
    }

    private int Reserved(Command command, int item)
    {
        if (command.Kind is BattleActionKind.Item or BattleActionKind.Throw)
        {
            return command.Ability == item ? 1 : 0;
        }
        if (command.CommandId == 24 && _catalog.Abilities[command.Ability] is { Program: 52 } snack && snack.Power == item)
        {
            return BitOperations.PopCount((uint)command.TargetMask);
        }
        return 0;
    }

    public bool CanUseBattleItem(int id, BattleUnit target)
    {
        return BattleItem(id) is ItemEffect item && AvailableItemCount(id) > 0 && target.Active && target.Targetable &&
            (target.Alive || target.IsPlayer && TargetsDead(item));
    }

    private ItemEffect? BattleItem(int id)
    {
        int index = id - (_catalog.Items.Length - _catalog.ItemEffects.Length);
        if ((uint)index >= _catalog.ItemEffects.Length || (_catalog.Items[id].Type & 4) == 0)
        {
            return null;
        }
        ItemEffect item = _catalog.ItemEffects[index];
        return item.Program is 62 or >= 69 and <= 77 ? item : null;
    }

    private static bool TargetsDead(ItemEffect item) => (item.Command & (1u << 29)) != 0;

    private bool SpendItem(Command command)
    {
        BattlePerformance action = Performance ?? throw new InvalidOperationException("An item requires an active command.");
        BattleUnit target = Unit(BitOperations.TrailingZeroCount((uint)command.TargetMask));
        if (action.ItemSpent || !target.Active || !target.Targetable || _progress.ItemCount(command.Ability) == 0)
        {
            return false;
        }
        _currentCommand = command;
        _progress.RemoveItem(command.Ability, 1);
        action.ItemSpent = true;
        return true;
    }

    private static int ItemRecovery(BattleUnit actor, ItemEffect item)
    {
        return Math.Min(9999, (actor.Supports(SupportAbility.Chemist) ? 30 : 15) * item.Power);
    }

    private void UseItem(Command command)
    {
        ItemEffect item = BattleItem(command.Ability) ?? throw new InvalidDataException($"Unsupported battle item {command.Ability}.");
        if (!SpendItem(command))
        {
            return;
        }
        BattleUnit target = Unit(BitOperations.TrailingZeroCount((uint)command.TargetMask));
        int previousHp = target.Hp;
        int previousMp = target.Mp;
        int? displayHp = null;
        int? displayMp = null;
        bool undead = IsUndead(target);
        bool miss = false;
        switch (item.Program)
        {
            case 69:
            case 70:
                miss = !target.Alive;
                if (!miss)
                {
                    int amount = target.Has(BattleCondition.Petrify) ? 0 : ItemRecovery(Unit(command.Slot), item);
                    int damage = undead ? amount : -amount;
                    if (item.Program == 69)
                    {
                        displayHp = FinalHpDamage(Unit(command.Slot), command.CommandId, damage);
                        ApplyHpDamage(target, displayHp.Value);
                    }
                    else
                    {
                        ApplyMpDamage(target, damage);
                        displayMp = damage;
                    }
                }
                break;
            case 71:
                miss = target.Has(BattleCondition.Death | BattleCondition.Petrify);
                if (!miss)
                {
                    target.Hp = undead ? 0 : target.MaxHp;
                    target.Mp = undead ? 0 : target.MaxMp;
                    displayMp = previousMp - target.Mp;
                }
                break;
            case 72:
                if (target.Has(BattleCondition.Petrify) || undead && !target.Alive)
                {
                    miss = true;
                }
                else if (undead)
                {
                    target.Hp = _random.Byte() % 10;
                }
                else if (target.IsPlayer && !target.Alive)
                {
                    target.Hp = 1 + _random.Byte() % 10;
                    RemoveStatuses(target, item.Status & ~(uint)BattleCondition.Death);
                }
                else
                {
                    miss = true;
                }
                break;
            case 74:
            case 75:
            case 77:
                miss = !target.Alive || item.Program == 77 && target.Has(BattleCondition.Petrify);
                if (!miss)
                {
                    // Consumption precedes calculation. Gem recovery and pepper damage
                    // use the stock at the moment this particular item was spent.
                    int amount = item.Program == 77 ? 9999 : item.Power * (_progress.ItemCount(command.Ability) + 1);
                    if (target.Has(BattleCondition.Petrify))
                    {
                        amount = 0;
                    }
                    displayHp = FinalHpDamage(Unit(command.Slot), command.CommandId, item.Program == 74 ? -amount : amount);
                    ApplyHpDamage(target, displayHp.Value);
                }
                break;
            case 76:
                if (_random.Word() % 100 > item.Rate)
                {
                    FollowMessage(13);
                    AlterStatus(target, item.Status);
                }
                if (!target.Alive)
                {
                    miss = true;
                    break;
                }
                int health = target.Has(BattleCondition.Petrify) ? 0 : target.MaxHp / 2;
                int mana = target.Has(BattleCondition.Petrify) ? 0 : target.MaxMp / 2;
                target.Hp = Math.Min(target.MaxHp, target.Hp + health);
                target.Mp = Math.Min(target.MaxMp, target.Mp + mana);
                displayHp = -health;
                displayMp = -mana;
                break;
            case 62 when (target.Monster?.Category & 32) > 0:
                miss = target.Has(BattleCondition.Death | BattleCondition.Petrify);
                if (!miss)
                {
                    target.Hp = 0;
                }
                break;
            case 62:
            case 73:
                miss = !CureStatus(target, item).HasValue;
                break;
        }

        bool hitMotion = displayHp > 0 && target.CanPlayHitMotion(Unit(command.Slot));
        target.UpdateHealth();
        if (!miss)
        {
            RestoreAssistedVitals(target);
        }
        int hp = displayHp ?? previousHp - target.Hp;
        if (displayHp > 0 && command.Slot != target.Slot)
        {
            target.FaceOpponent();
        }
        bool direct = item.Program is 71 or 72 || item.Program == 62 && previousHp != target.Hp;
        target.ShowImpact(Frame, miss ? null : hp, false, 0, displayMp, directHp: direct, showZeroHp: displayHp == 0, hitMotion: hitMotion);
        NotifyEnemy(Unit(command.Slot), target, command);

        Record(command, item.Program, hp, miss);
    }
}
