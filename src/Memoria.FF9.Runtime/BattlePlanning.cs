using System.Globalization;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private int? _requestedGem;
    private string? _observedMessage;

    public FieldInput AutoPlayInput(bool allowTent = true)
    {
        ObserveAutoPlayMessage();
        if ((_previousButtons & Ff9Session.ConfirmButton) != 0)
        {
            return default;
        }

        if (Message != null)
        {
            return new FieldInput(Ff9Session.ConfirmButton);
        }
        if (_interactiveMenu)
        {
            // Return from a restored player menu before planning over executable orders.
            return PressMenu(Ff9Session.CancelButton);
        }

        return ReadySlot is int slot ? PlanCommand(Unit(slot), allowTent) : default;
    }

    internal void ObserveAutoPlayMessage()
    {
        if (_requestedGem.HasValue || !Resources.Scene.Flags.HasFlag(BattleSceneFlags.NoVictoryPose))
        {
            return;
        }
        string? message = BattleTitle ? null : BattleMessage;
        if (_observedMessage == message)
        {
            return;
        }
        _observedMessage = message;
        if (message == null || _currentCommand is not { Kind: BattleActionKind.EnemyCommand } command || Resources.Scene.Attacks[command.Ability].Program != 64)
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

    // An order entered while a spell is playing can start behind a
    // pending Heat sweep. The same risk applies to Defend and Flee.
    internal bool HeatPending(BattleUnit actor)
    {
        if (CurrentTiming is { Kind: BattleActionKind.EnemyCommand or BattleActionKind.Counter } hit &&
            hit.Impact >= Frame && (hit.TargetMask & actor.Mask) != 0 && InflictsHeat(hit.Ability))
        {
            return true;
        }
        return _commands.Any(command => command.Kind == BattleActionKind.EnemyCommand && (command.TargetMask & actor.Mask) != 0 &&
            (command.TargetMask & (command.TargetMask - 1)) != 0 && !CommandBlocked(command) && InflictsHeat(command.Ability));

        bool InflictsHeat(int attack)
        {
            return (_catalog.AddedStatuses[Resources.Scene.Attacks[attack].AddedStatus] & (uint)BattleCondition.Heat) != 0;
        }
    }

    // In Wait mode the ability list stops both the status clock and queued
    // orders. Return to the command panel before waiting for a turn or a hit.
    private FieldInput WaitForBattle() => WaitingForInput ? PressMenu(Ff9Session.CancelButton) : default;

    internal FieldInput? RetreatRevival(BattleUnit runner)
    {
        // A confused ally can attack the last runner. Keep a second escape
        // candidate available while the shoulders are held.
        if (Units.Count(unit => unit != runner && unit.IsPlayer && unit.CanEscape && !unit.Has(BattleCondition.Confuse | BattleCondition.Heat)) > 1 || FindItem(72) < 0)
        {
            return null;
        }
        BattleUnit? fallen = Units.FirstOrDefault(unit => unit.IsPlayer && unit.Active && unit.EnteredAlive && !unit.Alive && unit.Targetable &&
            !unit.Has(BattleCondition.Zombie | BattleCondition.Petrify | BattleCondition.AutoLife) && !RestorativePending(unit));
        return fallen == null ? null : Aim(fallen.Slot, -1);
    }

    private FieldInput PlanCommand(BattleUnit actor, bool allowTent)
    {
        // A command dispatched under Heat kills its user. Use the same
        // next-character key as the manual menu while the timer runs down.
        if (actor.Has(BattleCondition.Heat))
        {
            if (_aiming || _firstCast.HasValue)
            {
                return PressMenu(Ff9Session.CancelButton);
            }
            return _readyOrder.Any(slot => !Unit(slot).Has(BattleCondition.Heat)) ? PressMenu(Ff9Session.MenuButton) : WaitForBattle();
        }

        if (HeatPending(actor))
        {
            return WaitForBattle();
        }

        // Against Heat, queueing the healer before another enemy turn can
        // kill the caster or leave the party locked into the wrong recovery.
        bool enemyTurn = CurrentTiming is { Kind: BattleActionKind.EnemyCommand } swing && swing.Impact >= Frame ||
            _commands.Any(command => command.Kind == BattleActionKind.EnemyCommand && Unit(command.Slot).CanAct);
        if (enemyTurn && Resources.Scene.Attacks.Any(attack => (_catalog.AddedStatuses[attack.AddedStatus] & (uint)BattleCondition.Heat) != 0) &&
            LearnedSpells(actor).Any(choice => _abilities[choice.Ability].Program == 10))
        {
            return WaitForBattle();
        }

        // A hit in progress can unlock a stronger command or change the only
        // surviving party member's need for a potion before the next turn.
        if (CurrentTiming is { Kind: BattleActionKind.EnemyCommand or BattleActionKind.Counter } incoming && incoming.Impact >= Frame && (incoming.TargetMask & actor.Mask) != 0)
        {
            bool nearTrance = actor.GaugeEnabled && !actor.Has(BattleCondition.Trance) && actor.Trance + actor.Spirit > byte.MaxValue;
            bool canHeal = actor.Hp * 2 > actor.MaxHp && FindItem(69) >= 0 && !Units.Any(unit => unit.IsPlayer && unit != actor && unit.CanAct);
            BattleAttack threat = Resources.Scene.Attacks[incoming.Ability];
            // Meteor and unavoidable physical sweeps can leave the entire
            // party unable to act before an already queued order can start.
            bool sweep = threat.Program is 18 or 100 && (incoming.TargetMask & (incoming.TargetMask - 1)) != 0;
            if (nearTrance || canHeal || sweep || threat.Program == 93)
            {
                return WaitForBattle();
            }
        }

        // A counter can cancel the only queued heal. Let it resolve before
        // spending the injured character's turn on an attack.
        if (actor.Has(BattleCondition.LowHp) && CurrentTiming is { Kind: BattleActionKind.Counter } response && response.Impact >= Frame &&
            _commands.Any(command => command.Kind == BattleActionKind.Item && (command.TargetMask & actor.Mask) != 0 && (response.TargetMask & Unit(command.Slot).Mask) != 0))
        {
            return WaitForBattle();
        }
        BattleUnit? enemy = PreferredEnemy();
        if (enemy != null && _requestedGem is int gem && !_actions.Any(action => action.Kind == BattleActionKind.EnemyCommand && action.Program != 64))
        {
            if (RestorativePending(enemy) || _actions.LastOrDefault()?.Kind == BattleActionKind.Item)
            {
                return WaitForBattle();
            }
            if (CanUseBattleItem(gem, enemy))
            {
                return ChooseItem(gem, enemy);
            }
        }
        if (enemy != null && PlanStatusRecovery(actor) is FieldInput recovery)
        {
            return recovery;
        }
        if (enemy != null && ActiveCommands(actor).ContainsAny(8, 9) && Edible(enemy) &&
            enemy.Monster!.BlueMagicId != 0 && !actor.Member!.Abilities.Contains(enemy.Monster.BlueMagicId))
        {
            foreach (BattleChoice skill in LearnedSpells(actor))
            {
                BattleAttack attack = _abilities[skill.Ability];
                if (attack.Program != 65)
                {
                    continue;
                }
                if (CanSwallow(enemy, attack))
                {
                    return ChooseFromMenu(skill.Kind, skill.Ability, enemy);
                }
                // A party attack in progress may bring a monster within
                // reach of Eat. Recheck its actual HP after the impact.
                if (enemy.Hp - PendingHits(enemy) <= enemy.MaxHp / attack.Power)
                {
                    return WaitForBattle();
                }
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
        if (enemy != null && IsUndead(enemy) && enemy.Hp > 9 && !RestorativePending(enemy) &&
            enemy.Hp > PendingHits(enemy) + ExpectedDamage(actor, enemy, null) && FindItem(72) is >= 0 and var feather)
        {
            // Phoenix Down reduces an undead target to single-digit HP.
            // Keep the remaining party available for a finishing blow.
            return ChooseItem(feather, enemy);
        }
        if (allowTent && enemy != null && OpeningTent(enemy) is FieldInput opening)
        {
            return opening;
        }
        if (enemy != null && PrepareForSweep(enemy) is FieldInput restock)
        {
            return restock;
        }
        if (enemy != null && PlanMagicRecovery(actor, enemy) is FieldInput magicRecovery)
        {
            return magicRecovery;
        }
        if (enemy != null && PlanThrow(actor, enemy) is FieldInput projectile)
        {
            return projectile;
        }
        // Auto-Potion may not be enough to survive the next sweep. Wait for
        // the reaction before deciding how much more healing is needed.
        bool alone = !Units.Any(unit => unit.IsPlayer && unit != actor && unit.Active && unit.Alive);
        bool autoRecovery = alone && actor.Supports(SupportAbility.AutoPotion) &&
            _actions.LastOrDefault(action => action.Kind == BattleActionKind.EnemyCommand) is { Program: 100 } lastHit && (lastHit.TargetMask & actor.Mask) != 0;
        if (autoRecovery && RestorativePending(actor) && actor.Hp * 2 <= actor.MaxHp)
        {
            return WaitForBattle();
        }
        // The last actor cannot rely on someone else to heal or revive.
        // A potion may be insufficient after a devastating party-wide hit
        // or a command that leaves a single hit point.
        if (actor.Hp * 2 <= actor.MaxHp && !actor.Has(BattleCondition.Zombie | BattleCondition.Petrify) &&
            alone && !RestorativePending(actor) && (FindItem(69) < 0 || autoRecovery || _actions.LastOrDefault() is { Program: 18 or 22 or 25 or 27 or 100, Kind: BattleActionKind.EnemyCommand }))
        {
            int elixir = FindItem(71);
            if (elixir >= 0)
            {
                return ChooseItem(elixir, actor);
            }
        }
        bool shareCounter = actor.Has(BattleCondition.Trouble) && enemy != null &&
            _actions.Any(action => action.Kind == BattleActionKind.Counter && action.Slot == enemy.Slot && SpreadsTroubleDamage(action.Program)) &&
            Units.Any(CanTakeOverAttack);
        bool switchAttacker = shareCounter && _readyOrder.Any(slot => CanTakeOverAttack(Unit(slot)));
        if (switchAttacker && MenuSwitchTarget != null)
        {
            return PressMenu(Ff9Session.MenuButton);
        }
        if (_choices.Count > 0)
        {
            return PressMenu(Ff9Session.CancelButton);
        }
        int spell = FindSpell(actor, enemy);
        // A staged encounter can restore all damage until reinforcements
        // arrive. Keep the remaining trance turns for the vulnerable phase.
        if (actor.Has(BattleCondition.Trance) && enemy != null && enemy.Hp == enemy.MaxHp && enemy.LastImpact is { Damage: > 0 } && WaitingForReinforcements())
        {
            return WaitForBattle();
        }
        if (enemy != null && spell >= 0 && !actor.Has(BattleCondition.Trance) && !enemy.Has(BattleCondition.Vanish) &&
            ReserveMagic(actor, enemy, spell))
        {
            spell = -1;
        }
        bool exploitsWeakness = enemy != null && ExploitsWeakness(spell, enemy);
        bool tranceSkill = actor.Has(BattleCondition.Trance) && spell >= 0 && _abilities[spell].Program is 9 or 19;
        bool canDelegate = (exploitsWeakness || tranceSkill) && Units.Any(unit => unit != actor && unit.IsPlayer && unit.CanAct && unit.Targetable);
        // Once revivals are being spent on the same fight, a finishing
        // blow can prevent the next knockout. Keep a second actor free
        // for support when a lethal attack is already on its way.
        if (enemy != null && !actor.Has(BattleCondition.Blind) && !enemy.Has(BattleCondition.Vanish) &&
            _actions.Any(action => action.Kind == BattleActionKind.Item && action.Program == 72) &&
            (!Units.Any(unit => unit != enemy && IsEnemyTarget(unit)) || !Units.Any(unit => unit != actor && unit.IsPlayer && unit.CanAct)) &&
            PendingHits(enemy) < enemy.Hp)
        {
            if (ExpectedDamage(actor, enemy, null) >= enemy.Hp)
            {
                return Aim(enemy.Slot, 0);
            }
            if (spell >= 0 && _abilities[spell] is { Program: 9 or 19 or 63 or 85 } attack && ExpectedDamage(actor, enemy, attack, spell) >= enemy.Hp)
            {
                return Aim(enemy.Slot, 1);
            }
        }
        // Every ordinary command spends trance. Let an available ally handle
        // restoratives while the stronger skill can still be selected.
        if (enemy != null && tranceSkill && canDelegate)
        {
            return Aim(enemy.Slot, 1);
        }
        bool healingSpell = spell >= 0 && _abilities[spell].Program == 10;
        if (healingSpell && HealingTargets(actor) is { } healing)
        {
            return Aim(healing.Patient.Slot, 1, healing.Group);
        }

        if (!canDelegate && FindItem(72) >= 0)
        {
            // An ally knocked out in the preceding encounter can still be
            // the party's best attacker in a drawn-out consecutive battle.
            bool prolonged = enemy != null && enemy.Monster!.MaxHp > Units.Where(unit => unit.IsPlayer && unit.Active).Sum(unit => unit.MaxHp);
            BattleUnit? fallen = Units.Where(unit => unit.IsPlayer && (unit.EnteredAlive || prolonged) && unit.Active && unit.Targetable && !unit.Alive &&
                !unit.Has(BattleCondition.Zombie | BattleCondition.Petrify | BattleCondition.AutoLife) && !RestorativePending(unit))
                .OrderByDescending(unit => enemy != null && ExploitsWeakness(unit, enemy)).ThenByDescending(unit => unit.Strength).FirstOrDefault();
            // A caster can finish a short encounter. In a long fight let
            // another party member restore the team while the caster attacks.
            bool casterReady = enemy != null && Units.Any(unit => unit.IsPlayer && unit.CanAct && ExploitsWeakness(unit, enemy));
            // If an immediate sweep has repeatedly knocked the revived ally
            // out before their turn, use one of the survivor's turns to attack.
            bool retry = fallen != null && alone && FailedRevivals(actor, fallen);
            if (fallen != null && (prolonged || !casterReady) && !retry)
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

            // A second potion on the same ally loses much of its healing to
            // the next proportional hit. Recover from critical HP first.
            bool reduced = enemy != null && _actions.Any(action => action.Slot == enemy.Slot && action.Program is 91 or 93 && !action.Miss);
            BattleUnit? injured = Units.Where(unit => unit.IsPlayer && unit.Active && unit.Alive && unit.Targetable && !IsUndead(unit) &&
                (reduced ? unit.Has(BattleCondition.LowHp) : unit.Hp * 2 <= unit.MaxHp) && !RestorativePending(unit))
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
        if (spell >= 0 && !healingSpell && (_abilities[spell].Program is 19 or 63 || tranceSkill || exploitsWeakness || ExpectedDamage(actor, enemy, _abilities[spell], spell) > ExpectedDamage(actor, enemy, null)))
        {
            return Aim(enemy.Slot, 1);
        }

        if (actor.Has(BattleCondition.Blind) && !RestorativePending(actor) && FindItem(73, (uint)BattleCondition.Blind) >= 0)
        {
            return Aim(actor.Slot, -1);
        }

        // A counter on a troubled attacker spreads damage to the rest of the party.
        // Let unaffected allies attack while this character stays ready to heal.
        if (shareCounter)
        {
            return switchAttacker ? PressMenu(Ff9Session.MenuButton) : default;
        }

        // A counter immediately after a party-wide HP reduction can wipe out
        // the party. Once both moves have been seen, keep half of the party
        // out of the attack queue so healing can begin before more counters.
        int strikes = _commands.Count(command => command.Kind == BattleActionKind.Attack);
        if (strikes > 0 && strikes * 2 >= Units.Count(unit => unit.IsPlayer && unit.EnteredAlive) &&
            _actions.Any(action => action.Kind == BattleActionKind.Counter) &&
            _actions.Any(action => action.Program == 93 && action.Slot == enemy.Slot))
        {
            return default;
        }

        return actor.HealsWithWeapon && !IsUndead(enemy) ? PressMenu(Ff9Session.CancelButton) : Aim(enemy.Slot, 0);
    }

    private static bool CanTakeOverAttack(BattleUnit unit)
    {
        return unit.IsPlayer && unit.CanAct && !unit.HealsWithWeapon && !unit.Has(BattleCondition.Trouble | BattleCondition.Heat | BattleCondition.Confuse | BattleCondition.Berserk);
    }

    // Keep at least one ally healthy enough to survive a repeat of an observed
    // physical sweep, or a last hit from a monster with a death script.
    private FieldInput? PrepareForSweep(BattleUnit enemy)
    {
        int elixir = FindItem(71);
        if (elixir < 0 || Units.Any(unit => unit.IsPlayer && unit.Active && unit.Has(BattleCondition.AutoLife)))
        {
            return null;
        }
        BattleAttack? sweep = null;
        int ability = -1;
        for (int i = 0; i < Resources.Scene.Attacks.Count; i++)
        {
            BattleAttack attack = Resources.Scene.Attacks[i];
            if (attack is { Program: 100, Element: 0, Cursor: 7 } && (sweep == null || attack.Power > sweep.Power))
            {
                sweep = attack;
                ability = i;
            }
        }
        if (sweep == null)
        {
            return null;
        }
        bool observed = _actions.Any(action => action.Slot == enemy.Slot && action.Kind == BattleActionKind.EnemyCommand && action.Ability == ability && action.Program == sweep.Program);
        if (!observed && ((enemy.Monster!.Flags & 1) == 0 || enemy.Hp > 2 * Units.Where(unit => unit.IsPlayer && unit.CanAct).Sum(unit => ExpectedDamage(unit, enemy, null)) + PendingHits(enemy)))
        {
            return null;
        }
        BattleUnit? survivor = null;
        int margin = 0;
        foreach (BattleUnit unit in Units)
        {
            if (!unit.IsPlayer || !unit.CanFight || !CanUseBattleItem(elixir, unit) || IsUndead(unit))
            {
                continue;
            }
            int strength = PhysicalStrength(enemy, unit, sweep.Program, enemy.Strength + PhysicalSpread(enemy, sweep.Program));
            int defense = unit.Supports(SupportAbility.GambleDefense) ? 0 : unit.Defense;
            int damage = PhysicalAmount(RowStrength(enemy, unit, strength, shortRange: true), sweep.Power, defense);
            if (unit.Hp > damage)
            {
                return null;
            }
            if (unit.MaxHp - damage > margin)
            {
                margin = unit.MaxHp - damage;
                survivor = unit;
            }
        }
        if (survivor == null || RestorativePending(survivor))
        {
            return null;
        }
        // An item order is redirected when its intended recipient dies.
        // Wait for earlier enemy commands against that ally to resolve.
        if (CurrentTiming is { Kind: BattleActionKind.EnemyCommand } hit && hit.Impact >= Frame && (hit.TargetMask & survivor.Mask) != 0 ||
            _commands.Any(command => command.Kind == BattleActionKind.EnemyCommand && (command.TargetMask & survivor.Mask) != 0))
        {
            return default(FieldInput);
        }
        return ChooseItem(elixir, survivor);
    }

    private bool WaitingForReinforcements() => Units.Any(unit => unit.IsPlayer && !unit.Active && unit.Alive && !unit.Expelled);

    private bool FailedRevivals(BattleUnit actor, BattleUnit fallen)
    {
        int count = 0;
        for (int i = _actions.Count - 1; i >= 0; i--)
        {
            BattleAction action = _actions[i];
            if (action.Slot == fallen.Slot)
            {
                return false;
            }
            if (action.Slot != actor.Slot || action.Kind == BattleActionKind.Item && action.Program == 69)
            {
                continue;
            }
            if (action.Kind != BattleActionKind.Item || action.Program != 72 || action.TargetMask != fallen.Mask)
            {
                break;
            }
            count++;
            if (count >= 2)
            {
                return true;
            }
        }
        return false;
    }

    private bool ReserveMagic(BattleUnit actor, BattleUnit enemy, int spell)
    {
        BattleAttack ability = _abilities[spell];
        if (ability.Program is not (9 or 63))
        {
            return false;
        }
        // With no MP recovery left, preserve a reserve for the next encounter
        // when there is only one weaker opponent and another attacker.
        if (ability.Program == 9 && actor.Mp - SpellCost(actor, ability) < actor.MaxMp / 2 &&
            FindItem(70) < 0 && FindItem(71) < 0 && !Units.Any(unit => !unit.IsPlayer && unit != enemy) &&
            Units.Any(unit => unit.IsPlayer && unit != actor && unit.CanAct && unit.Strength > actor.Strength) &&
            enemy.MaxHp < Units.Where(unit => unit.IsPlayer && unit.CanAct).Sum(unit => unit.MaxHp))
        {
            return true;
        }
        return ability.Element != 0 && ExpectedDamage(actor, enemy, ability, spell) < enemy.Hp && RepeatedElementHurtsParty(enemy, ability.Element);
    }

    private bool RepeatedElementHurtsParty(BattleUnit enemy, int element)
    {
        // A retaliation can be queued behind other actions. Look for an earlier
        // strike of the same element against this enemy before changing tactics.
        bool used = false;
        foreach (BattleAction action in _actions)
        {
            if (action.Kind == BattleActionKind.Spell && action.Program is 9 or 63 && (action.TargetMask & enemy.Mask) != 0 &&
                (_abilities[action.Ability].Element & element) != 0)
            {
                used = true;
            }
            if (used && action.Kind == BattleActionKind.Counter && action.Slot == enemy.Slot && action.Damage > 0 &&
                System.Numerics.BitOperations.PopCount((uint)action.TargetMask & 15) > 1 && (Resources.Scene.Attacks[action.Ability].Element & element) != 0)
            {
                return true;
            }
        }
        return false;
    }

    private FieldInput? PlanThrow(BattleUnit actor, BattleUnit enemy)
    {
        if (!ActiveCommands(actor).Contains(15) || actor.Has(BattleCondition.LowHp) || actor.HealsWithWeapon && !IsUndead(enemy) ||
            enemy.MaxHp <= Units.Where(unit => unit.IsPlayer && unit.Active).Sum(unit => unit.MaxHp))
        {
            return null;
        }
        // Conserve equippable weapons. A dedicated projectile can overcome
        // high defence and benefits from the bonus against flying targets.
        int melee = ExpectedDamage(actor, enemy, null);
        int needed = enemy.Hp - PendingHits(enemy);
        int best = -1;
        int damage = melee;
        for (int id = 0; id < _catalog.Weapons.Length; id++)
        {
            ItemWeapon weapon = _catalog.Weapons[id];
            if ((weapon.Category & 4) == 0 || _catalog.Items[id].EquipMask != 0 || AvailableItemCount(id) == 0)
            {
                continue;
            }
            int amount = Math.Min(needed, ThrowDamage(actor, enemy, weapon, 0));
            if (amount > damage)
            {
                best = id;
                damage = amount;
            }
        }
        return best >= 0 ? ChooseFromMenu(BattleActionKind.Throw, best, enemy) : null;
    }

    private FieldInput? PlanMagicRecovery(BattleUnit actor, BattleUnit enemy)
    {
        if (_firstCast.HasValue)
        {
            return null;
        }
        int ether = FindItem(70);
        int item = ether >= 0 ? ether : FindItem(71);
        if (item < 0)
        {
            return null;
        }
        // If a mage has run out of MP, a weaker attacker can spend its turn
        // on the item. Save the Ether if attacking twice is just as effective
        // or if the attacks already in flight can finish the job.
        foreach (BattleUnit mage in Units)
        {
            if (!mage.IsPlayer || !mage.CanAct || !mage.Targetable || mage.Mp >= mage.MaxMp ||
                mage.Has(BattleCondition.Silence | BattleCondition.Zombie) || RestorativePending(mage, magic: true))
            {
                continue;
            }
            // Save Elixirs for casters who need both HP and MP.
            if (ether < 0 && (mage.Hp * 2 > mage.MaxHp || RestorativePending(mage)))
            {
                continue;
            }
            BattleAction? last = _actions.LastOrDefault(action => action.Slot == mage.Slot && action.Kind == BattleActionKind.Spell &&
                action.Program == 9 && action.TargetMask == enemy.Mask && action.Damage > 0);
            if (last == null)
            {
                continue;
            }
            BattleAttack spell = _abilities[last.Ability];
            int cost = SpellCost(mage, spell);
            int restored = ether >= 0 ? Math.Min(mage.MaxMp, mage.Mp + BattleItem(ether)!.Power * 15) : mage.MaxMp;
            if (cost <= mage.Mp || restored < cost)
            {
                continue;
            }
            int attack = ExpectedDamage(actor, enemy, null);
            int damage = ExpectedDamage(mage, enemy, spell, last.Ability);
            if (damage > 2 * attack && enemy.Hp > PendingHits(enemy) + attack)
            {
                return ChooseItem(item, mage);
            }
        }
        return null;
    }

    private int PendingHits(BattleUnit enemy)
    {
        int damage = _commands.Sum(Estimate);
        if (CurrentTiming is { } timing && timing.Impact >= Frame && _currentCommand is Command command)
        {
            damage += Estimate(command);
        }
        return damage;

        int Estimate(Command order)
        {
            if (order.TargetMask != enemy.Mask || !Unit(order.Slot).IsPlayer)
            {
                return 0;
            }
            BattleUnit actor = Unit(order.Slot);
            // A queued order is lost if the incoming hit knocks out its caster.
            // Keep a finishing attack available until a critical ally survives the impact.
            if (actor.Has(BattleCondition.LowHp) && CurrentTiming is { Kind: BattleActionKind.EnemyCommand or BattleActionKind.Counter } incoming && incoming.Impact >= Frame && (incoming.TargetMask & actor.Mask) != 0)
            {
                return 0;
            }
            if (order.Kind == BattleActionKind.Attack)
            {
                return ExpectedDamage(actor, enemy, null);
            }
            return order.Kind == BattleActionKind.Spell && _abilities[order.Ability] is { Program: 9 or 19 or 63 or 85 } spell
                ? ExpectedDamage(actor, enemy, spell, order.Ability) : 0;
        }
    }

    private bool ExploitsWeakness(BattleUnit actor, BattleUnit enemy)
    {
        return ExploitsWeakness(FindSpell(actor, enemy), enemy);
    }

    private bool ExploitsWeakness(int spell, BattleUnit enemy)
    {
        if (spell < 0)
        {
            return false;
        }
        BattleAttack ability = _abilities[spell];
        return (enemy.Elements.Weak & ability.Element) != 0 && (ability.Program != 9 || ability.Power > enemy.MagicDefense);
    }

    private FieldInput? PlanStatusRecovery(BattleUnit actor)
    {
        const uint incapacitating = (uint)(BattleCondition.Stop | BattleCondition.Venom);
        foreach (BattleUnit patient in Units)
        {
            if (!patient.IsPlayer || !patient.Active || !patient.Targetable || RestorativePending(patient) ||
                _firstCast is { } first && (first.TargetMask & patient.Mask) != 0)
            {
                continue;
            }

            // A Phoenix Down is cheap, but only grants a few HP. If the
            // recipient keeps falling before their turn, try the greater
            // recovery from Life before spending another feather.
            bool revive = !patient.Alive && !patient.Has(BattleCondition.Zombie | BattleCondition.Petrify | BattleCondition.AutoLife) &&
                (FindItem(72) < 0 || FailedRevivals(actor, patient));
            uint curable = incapacitating;
            if (patient.Strength > patient.Magic && !patient.HealsWithWeapon)
            {
                // Mini reduces a weapon hit to one damage multiplier. Keep
                // remedies for the party members who rely on those hits.
                curable |= (uint)BattleCondition.Mini;
            }
            uint ailments = patient.Status & ~patient.PermanentStatuses & (revive ? (uint)BattleCondition.Death : curable);
            if (ailments == 0 || !patient.Alive && !revive)
            {
                continue;
            }

            IEnumerable<BattleChoice> spells = _firstCast.HasValue ? _choices : LearnedSpells(actor);
            if (revive)
            {
                spells = spells.OrderByDescending(choice => _abilities[choice.Ability].Power);
            }
            foreach (BattleChoice choice in spells)
            {
                BattleAttack spell = _abilities[choice.Ability];
                uint statuses = choice.Guest is { } guest ? (uint)guest.Statuses : _catalog.AddedStatuses[spell.AddedStatus];
                if (spell.Program == (revive ? 13 : 12) && (statuses & ailments) != 0 && (actor.Supports(SupportAbility.ReflectNull) || !Reflects(patient, spell)))
                {
                    return ChooseFromMenu(BattleActionKind.Spell, choice.Ability, patient);
                }
            }
            if (_firstCast.HasValue || revive)
            {
                continue;
            }

            int start = _catalog.Items.Length - _catalog.ItemEffects.Length;
            for (int i = 0; i < _catalog.ItemEffects.Length; i++)
            {
                ItemEffect remedy = _catalog.ItemEffects[i];
                if (remedy.Program == 73 && (remedy.Status & ailments) != 0 && CanUseBattleItem(start + i, patient))
                {
                    return ChooseItem(start + i, patient);
                }
            }
        }
        return PlanSecondWhiteSpell(actor);
    }

    private FieldInput? PlanSecondWhiteSpell(BattleUnit actor)
    {
        if (_firstCast is not { CommandId: 21 } cast || _abilities[cast.Ability].Program is not (12 or 13))
        {
            return null;
        }

        // Double White can have enough MP for a cure after the first
        // spell, but too little to repeat the selected status spell.
        foreach (BattleChoice choice in _choices)
        {
            BattleAttack spell = _abilities[choice.Ability];
            if (spell.Program != 10)
            {
                continue;
            }
            BattleUnit? ally = Units.Where(unit => unit.IsPlayer && unit.Active && unit.Targetable && unit.Alive &&
                !unit.Has(BattleCondition.Zombie | BattleCondition.Petrify) && (actor.Supports(SupportAbility.ReflectNull) || !Reflects(unit, spell)))
                .OrderBy(unit => (double)unit.Hp / unit.MaxHp).FirstOrDefault();
            if (ally != null)
            {
                return ChooseFromMenu(BattleActionKind.Spell, choice.Ability, ally);
            }
        }

        // Double White requires a second selection if the list is not empty.
        // A support spell on the caster is preferable to repeating Life.
        foreach (BattleChoice choice in _choices.OrderBy(option => option.Cost))
        {
            BattleAttack spell = _abilities[choice.Ability];
            if (spell.Program == 103 && spell.DefaultCursor && (actor.Supports(SupportAbility.ReflectNull) || !Reflects(actor, spell)))
            {
                return ChooseFromMenu(BattleActionKind.Spell, choice.Ability, actor);
            }
        }
        if (_choices.Any(choice => choice.Ability == cast.Ability) && Units.FirstOrDefault(unit => (cast.TargetMask & unit.Mask) != 0 && unit.Active && unit.Targetable) is { } original)
        {
            return ChooseFromMenu(BattleActionKind.Spell, cast.Ability, original);
        }
        return null;
    }

    private FieldInput? OpeningTent(BattleUnit enemy)
    {
        // Blind and Silence cannot interrupt guaranteed hits, fixed HP or
        // status rolls that have no magical command flag.
        if (Resources.Scene.Attacks.All(attack => (attack.Category & 2) == 0 && attack.Program is 11 or 25 or 64 or 100 or 107))
        {
            return null;
        }
        // A Tent heals its target. Try it before damage against a strong lone opponent.
        // Silence alone is worth the cost if it can interrupt a Float and expulsion combo.
        bool canExpel = Resources.Scene.Attacks.Any(attack => attack.Program == 106);
        bool castsFloat = canExpel && Resources.Scene.Attacks.Any(attack => attack.Program == 11 && (attack.Category & 2) != 0 && (_catalog.AddedStatuses[attack.AddedStatus] & (uint)BattleCondition.Float) != 0);
        BattleCondition ailments = castsFloat ? BattleCondition.Silence : BattleCondition.Blind | BattleCondition.Silence;
        if (enemy.Hp != enemy.MaxHp || enemy.Has(ailments) || (enemy.ImmuneStatuses & (uint)ailments) != 0 ||
            Units.Any(unit => unit != enemy && IsEnemyTarget(unit)) || enemy.Monster!.MaxHp <= Units.Where(unit => unit.IsPlayer).Sum(unit => unit.MaxHp))
        {
            return null;
        }
        // Keep the other actors free to retry a failed status roll while
        // a second attempt can still be made without undoing any damage.
        int tent = FindItem(76);
        if (RestorativePending(enemy))
        {
            return tent >= 0 ? new FieldInput() : null;
        }
        if (tent < 0)
        {
            return null;
        }
        return ChooseItem(tent, enemy);
    }

    private FieldInput ChooseItem(int item, BattleUnit target) => ChooseFromMenu(BattleActionKind.Item, item, target);

    private FieldInput ChooseFromMenu(BattleActionKind kind, int ability, BattleUnit target)
    {
        if (_choices.Count == 0)
        {
            return PressMenu(Ff9Session.MenuButton);
        }
        int index = _choices.FindIndex(choice => choice.Kind == kind && choice.Ability == ability);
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

    private bool RestorativePending(BattleUnit unit, bool magic = false)
    {
        if (CurrentTiming is { } item && IsRestorative(item.Kind, item.Ability, item.Slot) && item.Impact >= Frame && (item.TargetMask & unit.Mask) != 0)
        {
            return true;
        }

        // A petrified healer keeps the item reservation, but cannot take
        // their turn until an ally cures them.
        return _commands.Any(command => IsRestorative(command.Kind, command.Ability, command.Slot) && (command.TargetMask & unit.Mask) != 0 && !CommandBlocked(command));

        bool IsRestorative(BattleActionKind kind, int ability, int slot)
        {
            // A group spell's target mask includes fallen party members.
            // Only a revival can restore one of them to the turn order.
            if (!unit.Alive)
            {
                return !magic && (kind == BattleActionKind.Item && BattleItem(ability)?.Program == 72 ||
                    kind == BattleActionKind.Spell && _abilities[ability].Program is 13 or 49);
            }
            if (kind == BattleActionKind.Item)
            {
                int? program = BattleItem(ability)?.Program;
                return magic ? program is 70 or 71 : program != 70;
            }
            return !magic && (kind == BattleActionKind.Spell && _abilities[ability].Program is 10 or 12 or 13 or 49 ||
                kind == BattleActionKind.Attack && Unit(slot).HealsWithWeapon && unit.IsPlayer && !IsUndead(unit));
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
            int potion = FindItem(69, patient: target);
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

    private int FindItem(int program, uint status = 0, BattleUnit? patient = null)
    {
        int first = _catalog.Items.Length - _catalog.ItemEffects.Length;
        int fallback = -1;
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
                // In the restorative shortcut, prefer a stronger potion
                // when the weaker one would require two or more turns.
                if (patient is { IsPlayer: true } && ReadySlot is int slot && patient.MaxHp - patient.Hp >= 2 * ItemRecovery(Unit(slot), item))
                {
                    fallback = id;
                    continue;
                }
                return id;
            }
        }

        return fallback;
    }

    internal const BattleCondition SwordCasterBlocked = BattleCondition.Mini;
    internal const BattleCondition SwordPartnerBlocked = BattleCondition.Petrify | BattleCondition.Venom | BattleCondition.Silence | BattleCondition.Death | BattleCondition.Confuse | BattleCondition.Berserk | BattleCondition.Stop | BattleCondition.Sleep | BattleCondition.Heat | BattleCondition.Freeze | BattleCondition.Mini;

    internal static bool IsSwordSource(PartyMember? member) => member?.SerialId == 2;

    private BattleUnit? SwordSource => Units.FirstOrDefault(unit => unit.Active && unit.Guest == null && IsSwordSource(unit.Member));

    private BattleUnit? SwordPartner(BattleUnit actor)
    {
        return !actor.Has(SwordCasterBlocked) && SwordSource is { Alive: true } partner && !partner.Has(SwordPartnerBlocked) ? partner : null;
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

    private (BattleUnit Patient, bool Group, int Missing)? HealingTargets(BattleUnit actor)
    {
        BattleUnit[] allies = Units.Where(unit => unit.IsPlayer && unit.Active && unit.Alive && unit.Targetable).ToArray();
        BattleCondition avoid = BattleCondition.Petrify | BattleCondition.Zombie;
        if (!actor.Supports(SupportAbility.ReflectNull))
        {
            avoid |= BattleCondition.Reflect;
        }
        BattleUnit[] hurt = allies.Where(unit => unit.Hp < unit.MaxHp && !unit.Has(avoid) && !RestorativePending(unit)).OrderBy(unit => (double)unit.Hp / unit.MaxHp).ToArray();
        if (hurt.Length == 0 || hurt.Length == 1 && hurt[0].Hp * 3 > hurt[0].MaxHp * 2)
        {
            return null;
        }
        bool split = hurt.Length > 1 && !allies.Any(unit => unit.Has(avoid));
        int missing = split ? hurt.Max(unit => unit.MaxHp - unit.Hp) : hurt[0].MaxHp - hurt[0].Hp;
        return (hurt[0], split, missing);
    }

    private int FindSpell(BattleUnit actor, BattleUnit? enemy = null)
    {
        enemy ??= PreferredEnemy();
        int best = -1;
        int damage = 0;
        int cure = -1;
        int restored = 0;
        (BattleUnit Patient, bool Group, int Missing)? healing = null;
        foreach (BattleChoice choice in LearnedSpells(actor))
        {
            BattleAttack ability = _abilities[choice.Ability];
            if (ability.Program == 10)
            {
                if (cure < 0)
                {
                    healing = HealingTargets(actor);
                }
                int hp = RecoveryMagic.Heal(ability.Power, actor.Magic, actor.Supports(SupportAbility.Concentrate), healing?.Group == true, actor.Has(BattleCondition.Mini));
                int useful = Math.Min(healing?.Missing ?? 0, hp);
                if (cure < 0 || useful > restored || useful == restored && choice.Cost < SpellCost(actor, _abilities[cure]))
                {
                    cure = choice.Ability;
                    restored = useful;
                }
                continue;
            }
            if (enemy == null || ability.Program is not (9 or 19 or 63 or 85))
            {
                continue;
            }

            // A summon hits the entire opposing side. Avoid healing another
            // monster or hurting a captive to exploit one enemy's weakness.
            if (ability.Program == 85 && ((enemy.Elements.Weak & ability.Element) == 0 ||
                Units.Any(unit => IsEnemyTarget(unit) && (unit.AttachedTo.HasValue || (unit.Elements.Absorb & ability.Element) != 0))))
            {
                continue;
            }

            // Compare only damage still needed to defeat this target. When
            // both spells finish it, keep the extra MP for the next turn.
            int amount = ExpectedDamage(actor, enemy, ability, choice.Ability);
            // In a reversed arena only a basic weapon strike benefits from
            // low attack power. Sword Magic still adds the unmodified value.
            bool reverseSword = ability.Program == 63 && Resources.Scene.Flags.HasFlag(BattleSceneFlags.ReverseAttack);
            if ((ability.Program == 85 || reverseSword) && amount <= ExpectedDamage(actor, enemy, null))
            {
                continue;
            }
            if (amount > damage || amount == damage && best >= 0 && choice.Cost < SpellCost(actor, _abilities[best]))
            {
                damage = amount;
                best = choice.Ability;
            }
        }
        return healing.HasValue || best < 0 ? cure : best;
    }

    // Base output before variance or critical rolls. Planning is read-only
    // and must not consume any numbers from the battle random stream.
    private int ExpectedDamage(BattleUnit actor, BattleUnit enemy, BattleAttack? ability, int abilityId = -1)
    {
        if (ability != null && !actor.Supports(SupportAbility.ReflectNull) && Reflects(enemy, ability))
        {
            return 0;
        }
        ItemWeapon weapon = actor.Weapon!;
        bool magic = ability?.Program is 9 or 85;
        int multiplier = magic ? actor.Magic : actor.Strength;
        int defense = magic ? enemy.MagicDefense : enemy.Defense;
        int power = ability?.Program switch
        {
            9 => ability.Power,
            85 => ability.Power + SummonBonus(actor, abilityId),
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
            if (enemy.Heading == 180)
            {
                // A regular strike faces the opponent before its damage is evaluated.
                multiplier += multiplier / 2;
            }
            PhysicalStrike strike = PrepareStrike(actor, enemy, multiplier, defense, weapon.Program == 6 ? 0 : weapon.Element, (weapon.Category & 3) == 1, actor.Guest?.WeaponElementPercent);
            return Math.Clamp(strike.Amount(power, false), 0, Math.Min(enemy.Hp, NativeDamageLimit));
        }
        if (ability.Program == 19)
        {
            multiplier = PhysicalStatusMultiplier(actor, enemy, multiplier);
            PhysicalStrike strike = PrepareStrike(actor, enemy, multiplier, defense, weapon.Element, false, null, ability.Element);
            return Math.Clamp(strike.Amount(power, false), 0, Math.Min(enemy.Hp, NativeDamageLimit));
        }
        bool absorbed = false;
        bool hits = MagicElementResponse(actor, enemy, ability.Element, ref multiplier, ref defense, ref absorbed) == BattleImpactSymbol.None;
        if (!hits || absorbed)
        {
            return 0;
        }
        int amount = Math.Max(1, multiplier) * Math.Max(1, power - defense);
        if (ability.Program == 85 && !FullSummon(actor, abilityId))
        {
            amount = amount * 2 / 3;
        }
        return Math.Min(Math.Min(enemy.Hp, 9999), amount);
    }
}
