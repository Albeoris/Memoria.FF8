using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private FieldInput PlanCommand(BattleUnit actor)
    {
        // A hit in progress can unlock a stronger command or change the only
        // surviving party member's need for a potion before the next turn.
        if (CurrentTiming is { Kind: BattleActionKind.EnemyCommand or BattleActionKind.Counter } incoming && incoming.Impact >= Frame && (incoming.TargetMask & actor.Mask) != 0)
        {
            bool nearTrance = actor.GaugeEnabled && !actor.Has(BattleCondition.Trance) && actor.Trance + actor.Spirit > byte.MaxValue;
            bool canHeal = actor.Hp * 2 > actor.MaxHp && FindItem(69) >= 0 && !Units.Any(unit => unit.IsPlayer && unit != actor && unit.CanAct);
            if (nearTrance || canHeal)
            {
                return default;
            }
        }

        BattleUnit? enemy = Units.Where(unit => IsEnemyTarget(unit) && !unit.AttachedTo.HasValue).OrderBy(unit => unit.Hidden).ThenBy(unit => unit.Hp).FirstOrDefault();
        int spell = FindSpell(actor);
        bool exploitsWeakness = enemy != null && spell >= 0 && (enemy.Elements.Weak & _catalog.Abilities[spell].Element) != 0;
        bool tranceSkill = actor.Has(BattleCondition.Trance) && spell >= 0 && _catalog.Abilities[spell].Program is 9 or 19;
        bool canDelegate = (exploitsWeakness || tranceSkill) && Units.Any(unit => unit != actor && unit.IsPlayer && unit.CanAct && unit.Targetable);
        // Every ordinary command spends trance. Let an available ally handle
        // restoratives while the stronger skill can still be selected.
        if (enemy != null && tranceSkill && canDelegate)
        {
            return Aim(enemy.Slot, 1);
        }
        bool healingSpell = spell >= 0 && _catalog.Abilities[spell].Program == 10;
        if (healingSpell)
        {
            BattleUnit[] allies = Units.Where(unit => unit.IsPlayer && unit.Active && unit.Alive && unit.Targetable).ToArray();
            BattleUnit[] hurt = allies.Where(unit => unit.Hp < unit.MaxHp && !unit.Has(BattleCondition.Petrify | BattleCondition.Zombie | BattleCondition.Reflect) && !RestorativePending(unit)).OrderBy(unit => (double)unit.Hp / unit.MaxHp).ToArray();
            if (hurt.Length > 0 && (hurt.Length > 1 || hurt[0].Hp * 3 <= hurt[0].MaxHp * 2))
            {
                bool split = hurt.Length > 1 && !allies.Any(unit => unit.Has(BattleCondition.Zombie | BattleCondition.Reflect));
                return Aim(hurt[0].Slot, 1, split);
            }
        }

        if (!canDelegate && FindItem(72) >= 0)
        {
            BattleUnit? fallen = Units.Where(unit => unit.EnteredAlive && unit.Active && unit.Targetable && !unit.Alive && !unit.Has(BattleCondition.Zombie | BattleCondition.Petrify) && !RestorativePending(unit))
                .OrderByDescending(unit => enemy != null && ExploitsWeakness(unit, enemy)).ThenByDescending(unit => unit.Strength).FirstOrDefault();
            // Once a caster can exploit a weakness again, focus the remaining turns on damage.
            bool casterReady = enemy != null && Units.Any(unit => unit.IsPlayer && unit.CanAct && ExploitsWeakness(unit, enemy));
            if (fallen != null && !casterReady)
            {
                return Aim(fallen.Slot, -1);
            }
        }

        if (FindItem(69) >= 0)
        {
            // A captured character belongs to the enemy formation. Its AI
            // reports the displayed HP separately from the monster's raw HP.
            // Allow two more drains of the observed size while queued actions finish.
            BattleUnit? captive = Units.FirstOrDefault(unit => unit.AttachedTo.HasValue && IsEnemyTarget(unit) && unit.Hp < unit.MaxHp && !RestorativePending(unit));
            if (captive != null && MessageValues.TryGetValue(0, out int hp) && MessageValues.TryGetValue(1, out int maximum) && hp > 0 && hp <= 2 * (maximum - hp))
            {
                return Aim(captive.Slot, -1);
            }

            BattleUnit? injured = Units.Where(unit => unit.IsPlayer && unit.Active && unit.Alive && unit.Targetable && unit.Hp * 2 <= unit.MaxHp && !RestorativePending(unit))
                .OrderBy(unit => (double)unit.Hp / unit.MaxHp).FirstOrDefault();
            if (injured != null && (!canDelegate || actor == injured))
            {
                return Aim(injured.Slot, -1);
            }
        }

        if (enemy == null)
        {
            return default;
        }

        if (spell >= 0 && (_catalog.Abilities[spell].Program is 19 or 63 || tranceSkill || exploitsWeakness))
        {
            return Aim(enemy.Slot, 1);
        }

        if (actor.Has(BattleCondition.Blind) && !RestorativePending(actor) && FindItem(73, (uint)BattleCondition.Blind) >= 0)
        {
            return Aim(actor.Slot, -1);
        }

        return Aim(enemy.Slot, 0);
    }

    private bool ExploitsWeakness(BattleUnit actor, BattleUnit enemy)
    {
        int spell = FindSpell(actor);
        return spell >= 0 && (enemy.Elements.Weak & _catalog.Abilities[spell].Element) != 0;
    }

    private FieldInput Aim(int target, int vertical, bool group = false)
    {
        return target == SelectedTarget
            ? new FieldInput(Ff9Session.ConfirmButton | (group ? Ff9Session.SpecialButton : 0), 0, vertical)
            : new FieldInput(0, _previousX == 0 ? 1 : 0, vertical);
    }

    private bool RestorativePending(BattleUnit unit)
    {
        if (CurrentTiming is { } item && IsRestorative(item.Kind, item.Ability) && item.Impact >= Frame && (item.TargetMask & unit.Mask) != 0)
        {
            return true;
        }

        return _commands.Any(command => IsRestorative(command.Kind, command.Ability) && (command.TargetMask & unit.Mask) != 0);

        bool IsRestorative(BattleActionKind kind, int ability)
        {
            return kind == BattleActionKind.Item || kind == BattleActionKind.Spell && _catalog.Abilities[ability].Program == 10;
        }
    }

    private int FindRestorative(BattleUnit target)
    {
        if (target.Alive)
        {
            int potion = FindItem(69);
            if (target.IsPlayer && target.Has(BattleCondition.Blind) && (potion < 0 || target.Hp * 2 > target.MaxHp))
            {
                int cure = FindItem(73, (uint)BattleCondition.Blind);
                if (cure >= 0)
                {
                    return cure;
                }
            }
            return potion;
        }
        return target.IsPlayer && !target.Has(BattleCondition.Zombie | BattleCondition.Petrify) ? FindItem(72) : -1;
    }

    private int FindItem(int program, uint status = 0)
    {
        int first = _catalog.Items.Length - _catalog.ItemEffects.Length;
        for (int i = 0; i < _catalog.ItemEffects.Length; i++)
        {
            int id = first + i;
            ItemEffect item = _catalog.ItemEffects[i];
            if (item.Program != program || program == 69 && item is not { Power: > 0, Status: 0 } || status != 0 && item.Status != status)
            {
                continue;
            }
            int reserved = _commands.Count(command => command.Kind == BattleActionKind.Item && command.Ability == id);
            if (CurrentTiming is { Kind: BattleActionKind.Item } pending && pending.Ability == id && pending.Impact >= Frame)
            {
                reserved++;
            }
            if (_progress.ItemCount(id) > reserved)
            {
                return first + i;
            }
        }

        return -1;
    }

    private BattleUnit? SwordPartner(BattleUnit actor)
    {
        const BattleCondition blocked = BattleCondition.Petrify | BattleCondition.Venom | BattleCondition.Silence | BattleCondition.Death | BattleCondition.Confuse | BattleCondition.Berserk | BattleCondition.Stop | BattleCondition.Sleep | BattleCondition.Heat | BattleCondition.Freeze | BattleCondition.Mini;
        return actor.Has(blocked) ? null : Units.FirstOrDefault(unit => unit.Active && unit.Member?.SerialId == 2 && !unit.Has(blocked));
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
                BattleAttack attack = _catalog.Abilities[ability];
                if (attack.MpCost > actor.Mp)
                {
                    continue;
                }

                if (current[i] == 31 && attack.Program == 63)
                {
                    if (SwordPartner(actor)?.Member!.Abilities.Contains(Resources.Assets.SwordSpell(j)) == true)
                    {
                        return ability;
                    }
                    continue;
                }

                if (member.Abilities.Contains(standard[j]) && attack.Program is 9 or 10 or 19)
                {
                    return ability;
                }
            }
        }

        return -1;
    }
}
