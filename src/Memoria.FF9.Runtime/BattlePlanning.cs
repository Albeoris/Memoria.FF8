using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private FieldInput PlanCommand(BattleUnit actor)
    {
        if (FindPotion() >= 0)
        {
            // A captured character belongs to the enemy formation. Its AI
            // reports the displayed HP separately from the monster's raw HP.
            BattleUnit? captive = Units.FirstOrDefault(unit => unit.AttachedTo.HasValue && IsEnemyTarget(unit) && unit.Hp < unit.MaxHp);
            if (captive != null && MessageValues.TryGetValue(0, out int hp) && MessageValues.TryGetValue(1, out int maximum) && hp > 0 && hp * 2 <= maximum)
            {
                return Aim(captive.Slot, -1);
            }

            BattleUnit? injured = Units.Where(unit => unit.IsPlayer && unit.Active && unit.Alive && unit.Targetable && unit.Hp * 5 < unit.MaxHp * 2)
                .OrderBy(unit => (double)unit.Hp / unit.MaxHp).FirstOrDefault();
            if (injured != null)
            {
                return Aim(injured.Slot, -1);
            }
        }

        BattleUnit? enemy = Units.Where(unit => IsEnemyTarget(unit) && !unit.AttachedTo.HasValue).OrderBy(unit => unit.Hidden).ThenBy(unit => unit.Hp).FirstOrDefault();
        if (enemy == null)
        {
            return default;
        }

        int spell = FindSpell(actor);
        if (spell >= 0 && (_catalog.Abilities[spell].Program == 19 || (enemy.Elements.Weak & _catalog.Abilities[spell].Element) != 0))
        {
            return Aim(enemy.Slot, 1);
        }

        return Aim(enemy.Slot, 0);
    }

    private FieldInput Aim(int target, int vertical)
    {
        return target == SelectedTarget
            ? new FieldInput(Ff9Session.ConfirmButton, 0, vertical)
            : new FieldInput(0, _previousX == 0 ? 1 : 0, vertical);
    }

    private int FindPotion()
    {
        int first = _catalog.Items.Length - _catalog.ItemEffects.Length;
        for (int i = 0; i < _catalog.ItemEffects.Length; i++)
        {
            if (_catalog.ItemEffects[i] is { Program: 69, Power: > 0, Status: 0 } && _progress.ItemCount(first + i) > 0)
            {
                return first + i;
            }
        }

        return -1;
    }

    private int FindSpell(BattleUnit actor)
    {
        if (actor.Member is not PartyMember member || actor.Has(BattleCondition.Silence))
        {
            return -1;
        }

        int[] commands = _catalog.Menus[member.MenuType];
        int[] current = actor.Has(BattleCondition.Trance) ? _catalog.TranceMenus[member.MenuType] : commands;
        for (int i = 0; i < commands.Length; i++)
        {
            int[] standard = _catalog.Commands[commands[i]].Abilities;
            int[] available = _catalog.Commands[current[i]].Abilities;
            for (int j = 0; j < Math.Min(standard.Length, available.Length); j++)
            {
                int ability = available[j];
                if (member.Abilities.Contains(standard[j]) && _catalog.Abilities[ability].Program is 9 or 19 && _catalog.Abilities[ability].MpCost <= actor.Mp)
                {
                    return ability;
                }
            }
        }

        return -1;
    }
}
