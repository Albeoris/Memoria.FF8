using System.Globalization;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private int? _requestedGem;

    private void ReadGemRequest(string message)
    {
        if (_requestedGem.HasValue || !Resources.Scene.Flags.HasFlag(BattleSceneFlags.NoVictoryPose))
        {
            return;
        }

        // Match a spoken request against the names in the same language as
        // the item menu. Follow-up requests may omit the name of the gem.
        string question = FieldMessages.PlainText(message);
        int start = _catalog.Items.Length - _catalog.ItemEffects.Length;
        for (int item = start; item < _catalog.Items.Length; item++)
        {
            if (BattleItem(item)?.Program != 74)
            {
                continue;
            }
            string name = Resources.Assets.ItemNames[item];
            if (name.Length != 0 && (Mentions(name) || Resources.Assets.Language == "IT" && name.EndsWith('o') && Mentions(name[..^1] + "i")))
            {
                _requestedGem = item;
                return;
            }
        }

        bool Mentions(string name)
        {
            // Ellipses can break a word in the middle of spoken dialogue.
            // A suffix of another word (e.g. "ore" in "more") is not a request.
            const CompareOptions comparison = CompareOptions.IgnoreCase | CompareOptions.IgnoreSymbols | CompareOptions.IgnoreNonSpace;
            int index = CultureInfo.InvariantCulture.CompareInfo.IndexOf(question, name, comparison);
            return index == 0 || index > 0 && !char.IsAsciiLetter(question[index - 1]);
        }
    }

    private FieldInput PlanCommand(BattleUnit actor)
    {
        // A hit in progress can unlock a stronger command or change the only
        // surviving party member's need for a potion before the next turn.
        if (CurrentTiming is { Kind: BattleActionKind.EnemyCommand or BattleActionKind.Counter } incoming && incoming.Impact >= Frame && (incoming.TargetMask & actor.Mask) != 0)
        {
            bool nearTrance = actor.GaugeEnabled && !actor.Has(BattleCondition.Trance) && actor.Trance + actor.Spirit > byte.MaxValue;
            bool canHeal = actor.Hp * 2 > actor.MaxHp && FindItem(69) >= 0 && !Units.Any(unit => unit.IsPlayer && unit != actor && unit.CanAct);
            if (nearTrance || canHeal || Resources.Scene.Attacks[incoming.Ability].Program == 93)
            {
                return default;
            }
        }

        BattleUnit? enemy = PreferredEnemy();
        if (enemy != null && _requestedGem is int gem && !_actions.Any(action => action.Kind == BattleActionKind.EnemyCommand && action.Program != 64))
        {
            if (RestorativePending(enemy) || _actions.LastOrDefault()?.Kind == BattleActionKind.Item)
            {
                return default;
            }
            if (CanUseBattleItem(gem, enemy))
            {
                return ChooseItem(gem, enemy);
            }
        }
        if (enemy != null && FindItem(62) >= 0)
        {
            BattleUnit? stone = Units.Where(unit => unit.IsPlayer && unit.Targetable && unit.Active && unit.Alive &&
                unit.Has(BattleCondition.Petrify) && (unit.PermanentStatuses & (uint)BattleCondition.Petrify) == 0 && !RestorativePending(unit))
                .OrderByDescending(unit => ExpectedDamage(unit, enemy, null)).FirstOrDefault();
            if (stone != null && ExpectedDamage(actor, enemy, null) < enemy.Hp)
            {
                return Aim(stone.Slot, -1);
            }
        }
        if (enemy != null && OpeningTent(enemy) is FieldInput opening)
        {
            return opening;
        }
        // In solo combat the final actor cannot rely on another healer or a revival.
        // Keep the full restore for the last third of HP after potions run out.
        if (actor.Hp * 3 <= actor.MaxHp && !actor.Has(BattleCondition.Zombie | BattleCondition.Petrify) &&
            !Units.Any(unit => unit.IsPlayer && unit != actor && unit.Active && unit.EnteredAlive) &&
            !RestorativePending(actor) && FindItem(69) < 0)
        {
            int elixir = FindItem(71);
            if (elixir >= 0)
            {
                return ChooseItem(elixir, actor);
            }
        }
        if (_choices.Count > 0)
        {
            return PressMenu(Ff9Session.CancelButton);
        }
        int spell = FindSpell(actor, enemy);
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
            BattleCondition avoid = BattleCondition.Petrify | BattleCondition.Zombie;
            if (!actor.Supports(SupportAbility.ReflectNull))
            {
                avoid |= BattleCondition.Reflect;
            }
            BattleUnit[] hurt = allies.Where(unit => unit.Hp < unit.MaxHp && !unit.Has(avoid) && !RestorativePending(unit)).OrderBy(unit => (double)unit.Hp / unit.MaxHp).ToArray();
            if (hurt.Length > 0 && (hurt.Length > 1 || hurt[0].Hp * 3 <= hurt[0].MaxHp * 2))
            {
                bool split = hurt.Length > 1 && !allies.Any(unit => unit.Has(avoid));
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

        if (actor.HealsWithWeapon && !tranceSkill)
        {
            BattleUnit? wounded = Units.Where(unit => unit.IsPlayer && unit.Active && unit.Alive && unit.Targetable && unit.Hp * 2 <= unit.MaxHp &&
                !unit.Has(BattleCondition.Zombie | BattleCondition.Petrify | BattleCondition.Vanish | BattleCondition.Freeze) && !RestorativePending(unit))
                .OrderBy(unit => (double)unit.Hp / unit.MaxHp).FirstOrDefault();
            if (wounded != null)
            {
                return Aim(wounded.Slot, 0);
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

        // Wait for a defensive counter to wear off. A high defense at
        // initialization may instead require a hit to change stance.
        if (enemy.Defense == byte.MaxValue && enemy.MagicDefense == byte.MaxValue &&
            _actions.LastOrDefault(action => action.Slot == enemy.Slot) is { Kind: BattleActionKind.Counter } last && last.TargetMask == enemy.Mask ||
            CurrentTiming is { Kind: BattleActionKind.Counter } stance && stance.Slot == enemy.Slot && stance.TargetMask == enemy.Mask ||
            _commands.Any(command => command.Kind == BattleActionKind.Counter && command.Slot == enemy.Slot && command.TargetMask == enemy.Mask))
        {
            return default;
        }
        if (spell >= 0 && !healingSpell && (_catalog.Abilities[spell].Program is 19 or 63 || tranceSkill || exploitsWeakness || ExpectedDamage(actor, enemy, _catalog.Abilities[spell]) > ExpectedDamage(actor, enemy, null)))
        {
            return Aim(enemy.Slot, 1);
        }

        if (actor.Has(BattleCondition.Blind) && !RestorativePending(actor) && FindItem(73, (uint)BattleCondition.Blind) >= 0)
        {
            return Aim(actor.Slot, -1);
        }

        return actor.HealsWithWeapon && !IsUndead(enemy) ? PressMenu(Ff9Session.CancelButton) : Aim(enemy.Slot, 0);
    }

    private bool ExploitsWeakness(BattleUnit actor, BattleUnit enemy)
    {
        int spell = FindSpell(actor, enemy);
        return spell >= 0 && (enemy.Elements.Weak & _catalog.Abilities[spell].Element) != 0;
    }

    private FieldInput? OpeningTent(BattleUnit enemy)
    {
        // A tent heals its target. Risk the status roll only before damage
        // against a stronger lone opponent vulnerable to both ailments.
        const BattleCondition ailments = BattleCondition.Blind | BattleCondition.Silence;
        if (enemy.Hp != enemy.MaxHp || enemy.Has(ailments) || (enemy.ImmuneStatuses & (uint)ailments) != 0 ||
            Units.Any(unit => unit != enemy && IsEnemyTarget(unit)) || enemy.Monster!.MaxHp <= Units.Where(unit => unit.IsPlayer).Sum(unit => unit.MaxHp))
        {
            return null;
        }
        // A foe that can reduce HP to single digits can finish the party
        // with a single counter. Wait to see if the first attempt worked
        // and retry while it is still safe to heal the opponent.
        bool risk = Resources.Scene.Attacks.Any(attack => attack.Program == 93);
        if (RestorativePending(enemy))
        {
            return risk ? new FieldInput() : null;
        }
        int tent = FindItem(76);
        if (tent < 0 || !risk && _actions.Any(action => action.Program == 76))
        {
            return null;
        }
        return ChooseItem(tent, enemy);
    }

    private FieldInput ChooseItem(int item, BattleUnit target)
    {
        if (_choices.Count == 0)
        {
            return PressMenu(Ff9Session.MenuButton);
        }
        int index = _choices.FindIndex(choice => choice.Kind == BattleActionKind.Item && choice.Ability == item);
        if (index < 0 || _aiming && ChoiceIndex != index)
        {
            return PressMenu(Ff9Session.CancelButton);
        }
        if (_aiming)
        {
            BattleUnit[] targets = Units.Where(IsSelectable).ToArray();
            return MoveTo(Array.IndexOf(targets, Unit(SelectedTarget)), Array.IndexOf(targets, target), targets.Length);
        }
        return MoveTo(ChoiceIndex, index, _choices.Count);

        FieldInput MoveTo(int cursor, int destination, int count)
        {
            if (destination < 0)
            {
                return PressMenu(Ff9Session.CancelButton);
            }
            int steps = (destination - cursor + count) % count;
            return PressMenu(steps == 0 ? Ff9Session.ConfirmButton : steps * 2 > count ? 0x10 : 0x40);
        }
    }

    private FieldInput PressMenu(int button) => (_previousButtons & button) == 0 ? new FieldInput(button) : default;

    private FieldInput Aim(int target, int vertical, bool group = false)
    {
        return target == SelectedTarget
            ? new FieldInput(Ff9Session.ConfirmButton | (group ? Ff9Session.SpecialButton : 0), 0, vertical)
            : new FieldInput(0, _previousX == 0 ? 1 : 0, vertical);
    }

    private bool RestorativePending(BattleUnit unit)
    {
        if (CurrentTiming is { } item && IsRestorative(item.Kind, item.Ability, item.Slot) && item.Impact >= Frame && (item.TargetMask & unit.Mask) != 0)
        {
            return true;
        }

        return _commands.Any(command => IsRestorative(command.Kind, command.Ability, command.Slot) && (command.TargetMask & unit.Mask) != 0);

        bool IsRestorative(BattleActionKind kind, int ability, int slot)
        {
            return kind == BattleActionKind.Item || kind == BattleActionKind.Spell && _catalog.Abilities[ability].Program == 10 ||
                kind == BattleActionKind.Attack && Unit(slot).HealsWithWeapon && unit.IsPlayer && !IsUndead(unit);
        }
    }

    private int FindRestorative(BattleUnit target)
    {
        if (target.Alive)
        {
            if (target.IsPlayer && target.Has(BattleCondition.Petrify))
            {
                return FindItem(62);
            }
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
            if (AvailableItemCount(id) > 0)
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

    private BattleUnit? PreferredEnemy()
    {
        // Interrupt help between two enemies by striking the recipient
        // while the transfer is visible, before it can take its next turn.
        if (CurrentTiming is { Kind: BattleActionKind.EnemyCommand or BattleActionKind.Counter } support && Resources.Scene.Attacks[support.Ability].Program == 64)
        {
            BattleUnit? recipient = Units.FirstOrDefault(unit => unit.Slot != support.Slot && unit.Mask == support.TargetMask && IsEnemyTarget(unit));
            if (recipient != null)
            {
                return recipient;
            }
        }
        return Units.Where(unit => IsEnemyTarget(unit) && !unit.AttachedTo.HasValue).OrderBy(unit => unit.Hidden).ThenBy(unit => unit.Hp).FirstOrDefault();
    }

    private int FindSpell(BattleUnit actor, BattleUnit? enemy = null)
    {
        enemy ??= PreferredEnemy();
        int best = -1;
        int damage = 0;
        foreach (BattleChoice choice in LearnedSpells(actor))
        {
            BattleAttack ability = _catalog.Abilities[choice.Ability];
            if (ability.Program == 10)
            {
                return choice.Ability;
            }
            if (enemy == null || ability.Program is not (9 or 19 or 63))
            {
                continue;
            }

            // Compare only damage still needed to defeat this target. When
            // both spells finish it, keep the extra MP for the next turn.
            int amount = ExpectedDamage(actor, enemy, ability);
            if (amount > damage || amount == damage && best >= 0 && choice.Cost < SpellCost(actor, _catalog.Abilities[best]))
            {
                damage = amount;
                best = choice.Ability;
            }
        }
        return best;
    }

    // Base output before variance or critical rolls. Planning is read-only
    // and must not consume any numbers from the battle random stream.
    private int ExpectedDamage(BattleUnit actor, BattleUnit enemy, BattleAttack? ability)
    {
        if (ability != null && !actor.Supports(SupportAbility.ReflectNull) && Reflects(enemy, ability))
        {
            return 0;
        }
        ItemWeapon weapon = actor.Weapon!;
        bool magic = ability?.Program == 9;
        int multiplier = magic ? actor.Magic : actor.Strength;
        int defense = magic ? enemy.MagicDefense : enemy.Defense;
        int power = ability?.Program switch
        {
            9 => ability.Power,
            19 => weapon.Power * ability.Power / 10,
            63 => weapon.Power + ability.Power,
            _ => WeaponPower(actor, weapon.Power)
        };
        if (magic && enemy.Has(BattleCondition.Shell))
        {
            multiplier /= 2;
        }
        if (ability == null)
        {
            if (CannotReach(actor) || (weapon.Program == 6 ? IsUndead(enemy) : actor.HealsWithWeapon && !IsUndead(enemy)))
            {
                return 0;
            }
            multiplier = actor.WeaponPowerMultiplier(enemy, multiplier);
        }
        if (ability == null && enemy.Heading == 180)
        {
            // A regular strike faces the opponent before its damage is evaluated.
            multiplier += multiplier / 2;
        }
        if (ability == null && (weapon.Category & 3) == 1 && !actor.Supports(SupportAbility.LongReach) && Math.Abs(actor.Row - enemy.Row) > 1)
        {
            multiplier /= 2;
        }
        int element = ability?.Program is 9 or 63 ? ability.Element : weapon.Element;
        bool absorbed = false;
        bool hits = ability?.Program is 9 or 63
            ? ApplyMagicElement(actor, enemy, element, ref multiplier, ref defense, ref absorbed) == BattleImpactSymbol.None
            : ApplyElement(actor, enemy, element, ref multiplier, ref defense, ref absorbed);
        if (!hits || absorbed)
        {
            return 0;
        }
        return Math.Min(enemy.Hp, Math.Max(1, multiplier) * Math.Max(1, power - defense));
    }
}
