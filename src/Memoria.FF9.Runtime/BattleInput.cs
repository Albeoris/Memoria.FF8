using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public readonly record struct BattleChoice(BattleActionKind Kind, int CommandId, int Ability, int Cost, int Count);

public sealed partial class Ff9Battle
{
    private readonly List<BattleChoice> _choices = [];
    private Command? _firstCast;
    private bool _group;
    private bool _aiming;

    public IReadOnlyList<BattleChoice> Choices => _choices;
    public int ChoiceIndex { get; private set; }
    public bool ChoosingTarget => _aiming;
    public bool SecondCast => _firstCast.HasValue;
    public bool CanGroup => SelectedAction == BattleActionKind.Spell && SelectedAbility >= 0 && _catalog.Abilities[SelectedAbility].Cursor is >= 3 and <= 5;
    public int SelectedMask => SelectedTarget < 0 || _choices.Count != 0 && !_aiming ? 0 : TargetMask(SelectedAbility, _group);

    public int SelectedAbility
    {
        get
        {
            if (_choices.Count > 0)
            {
                return _choices[ChoiceIndex].Ability;
            }
            if (ReadySlot is not int slot || SelectedTarget < 0)
            {
                return -1;
            }
            return SelectedAction switch
            {
                BattleActionKind.Item => FindRestorative(Unit(SelectedTarget)),
                BattleActionKind.Spell => FindSpell(Unit(slot)),
                BattleActionKind.Attack => _catalog.Commands[1].Ability,
                _ => -1
            };
        }
    }

    private void ResetSelection()
    {
        _choices.Clear();
        ChoiceIndex = 0;
        _firstCast = null;
        _group = false;
        _aiming = false;
        SelectedAction = BattleActionKind.Attack;
        SelectedTarget = -1;
    }

    private void SelectCommand(BattleUnit unit, int pressed, int direction, int vertical, int held)
    {
        MenuInput input = new(pressed);
        if (_choices.Count > 0)
        {
            UpdateChoices(unit, input);
            return;
        }
        if ((pressed & Ff9Session.MenuButton) != 0)
        {
            OpenChoices(unit);
            return;
        }

        SelectedAction = vertical switch
        {
            < 0 => BattleActionKind.Item,
            > 0 => BattleActionKind.Spell,
            _ => BattleActionKind.Attack
        };
        _group = (held & Ff9Session.SpecialButton) != 0;
        UpdateTarget(direction != _previousX ? direction : 0);
        if (input.Cancel)
        {
            QueueCommand(unit, new Command(BattleActionKind.Defend, unit.Slot, unit.Mask, _catalog.Commands[4].Ability));
        }
        else if (input.Confirm && SelectedTarget >= 0 && SelectedAbility >= 0)
        {
            int command = SelectedAction == BattleActionKind.Spell ? FindAbilityCommand(unit, SelectedAbility) : 0;
            CommitTarget(unit, SelectedAbility, command);
        }
    }

    private void OpenChoices(BattleUnit actor)
    {
        _choices.Clear();
        if (!_firstCast.HasValue)
        {
            _choices.Add(new BattleChoice(BattleActionKind.Attack, 1, _catalog.Commands[1].Ability, 0, 0));
            _choices.Add(new BattleChoice(BattleActionKind.Defend, 4, _catalog.Commands[4].Ability, 0, 0));
        }

        int reserved = _firstCast is { } first ? actor.SpellCost(_catalog.Abilities[first.Ability]) : 0;
        foreach (BattleChoice choice in LearnedSpells(actor))
        {
            if (_firstCast is { } cast && (cast.CommandId != choice.CommandId || choice.Cost + reserved > actor.Mp))
            {
                continue;
            }
            _choices.Add(choice);
        }

        if (!_firstCast.HasValue)
        {
            PartyMember member = actor.Member!;
            int[] commands = actor.Has(BattleCondition.Trance) ? _catalog.TranceMenus[member.MenuType] : _catalog.Menus[member.MenuType];
            ReadOnlySpan<int> active = commands.AsSpan(0, _catalog.Menus[member.MenuType].Length);
            if (active.Contains(3) || active.Contains(12))
            {
                int command = active.Contains(12) ? 12 : 3;
                _choices.Add(new BattleChoice(BattleActionKind.Jump, command, _catalog.Commands[command].Ability, 0, 0));
            }
            if (active.Contains(2))
            {
                int ability = actor.Supports(SupportAbility.Mug) ? 181 : _catalog.Commands[2].Ability;
                _choices.Add(new BattleChoice(BattleActionKind.Steal, 2, ability, 0, 0));
            }

            if (active.Contains(15))
            {
                for (int id = 0; id < _catalog.Weapons.Length; id++)
                {
                    if ((_catalog.Weapons[id].Category & 4) == 0)
                    {
                        continue;
                    }
                    int count = AvailableItemCount(id);
                    if (count > 0)
                    {
                        _choices.Add(new BattleChoice(BattleActionKind.Throw, 15, id, 0, count));
                    }
                }
            }

            int start = _catalog.Items.Length - _catalog.ItemEffects.Length;
            for (int i = 0; i < _catalog.ItemEffects.Length; i++)
            {
                int id = start + i;
                if (BattleItem(id) == null)
                {
                    continue;
                }
                int count = AvailableItemCount(id);
                if (count > 0)
                {
                    _choices.Add(new BattleChoice(BattleActionKind.Item, 14, id, 0, count));
                }
            }
        }

        _aiming = false;
        _group = false;
        ChoiceIndex = 0;
        if (_choices.Count > 0)
        {
            SelectedAction = _choices[0].Kind;
        }
    }

    private void UpdateChoices(BattleUnit actor, MenuInput input)
    {
        if (input.Cancel || (input.Buttons & Ff9Session.MenuButton) != 0)
        {
            if (_aiming)
            {
                _aiming = false;
                _group = false;
            }
            else if (_firstCast.HasValue)
            {
                _firstCast = null;
                OpenChoices(actor);
            }
            else
            {
                ResetSelection();
            }
            return;
        }

        if (!_aiming)
        {
            ChoiceIndex = input.Move(ChoiceIndex, _choices.Count);
            BattleChoice choice = _choices[ChoiceIndex];
            SelectedAction = choice.Kind;
            if (!input.Confirm)
            {
                return;
            }
            if (choice.Kind == BattleActionKind.Defend)
            {
                QueueCommand(actor, new Command(choice.Kind, actor.Slot, actor.Mask, choice.Ability));
                return;
            }
            if (!Available(actor, choice))
            {
                return;
            }
            bool allies = choice.Kind == BattleActionKind.Item || choice.Kind == BattleActionKind.Spell && _catalog.Abilities[choice.Ability].DefaultCursor;
            bool preferDead = choice.Kind switch
            {
                BattleActionKind.Item => BattleItem(choice.Ability) is { } item && (item.Command & (1u << 31)) != 0,
                BattleActionKind.Spell => _catalog.Abilities[choice.Ability].DefaultDead,
                _ => false
            };
            SelectedTarget = Units.FirstOrDefault(unit => unit.IsPlayer == allies && unit.Alive != preferDead && IsSelectable(unit))?.Slot ?? -1;
            UpdateTarget(0);
            _aiming = SelectedTarget >= 0;
            return;
        }

        UpdateTarget(input.Horizontal != 0 ? input.Horizontal : input.Vertical);
        if (CanGroup && (input.Buttons & Ff9Session.SpecialButton) != 0)
        {
            _group = !_group;
        }
        if (input.Confirm && SelectedTarget >= 0)
        {
            BattleChoice selected = _choices[ChoiceIndex];
            if (Available(actor, selected))
            {
                CommitTarget(actor, selected.Ability, selected.CommandId);
            }
            else
            {
                ResetSelection();
                OpenChoices(actor);
            }
        }
    }

    private bool Available(BattleUnit actor, BattleChoice choice)
    {
        if (choice.Kind is BattleActionKind.Item or BattleActionKind.Throw)
        {
            return AvailableItemCount(choice.Ability) > 0;
        }
        if (choice.Kind != BattleActionKind.Spell)
        {
            return true;
        }
        int other = _firstCast is { } first ? actor.SpellCost(_catalog.Abilities[first.Ability]) : 0;
        return choice.Cost + other <= actor.Mp && LearnedSpells(actor).Contains(choice);
    }

    private void UpdateTarget(int direction)
    {
        if (SelectedTarget < 0 || !IsSelectable(Unit(SelectedTarget)))
        {
            SelectedTarget = Units.FirstOrDefault(IsSelectable)?.Slot ?? -1;
        }
        if (direction != 0 && SelectedTarget >= 0)
        {
            int[] targets = Units.Where(IsSelectable).Select(candidate => candidate.Slot).ToArray();
            int index = Array.IndexOf(targets, SelectedTarget);
            SelectedTarget = targets[(index + direction + targets.Length) % targets.Length];
        }
    }

    private int TargetMask(int ability, bool group)
    {
        int mask = 1 << SelectedTarget;
        if (SelectedAction is not (BattleActionKind.Spell or BattleActionKind.Jump) || ability < 0)
        {
            return mask;
        }
        int cursor = _catalog.Abilities[ability].Cursor;
        if (cursor is 6 or 7 or 8 or 12 || group && cursor is >= 3 and <= 5)
        {
            bool ally = Unit(SelectedTarget).IsPlayer;
            foreach (BattleUnit target in Units)
            {
                if ((cursor == 12 || target.IsPlayer == ally) && IsSelectable(target))
                {
                    mask |= target.Mask;
                }
            }
        }
        return mask;
    }

    private void CommitTarget(BattleUnit actor, int ability, int command)
    {
        Command action = new(SelectedAction, actor.Slot, TargetMask(ability, _group), ability, command);
        if (SelectedAction == BattleActionKind.Spell && command is 21 or 23 && !_firstCast.HasValue)
        {
            if (_choices.Count > 0)
            {
                _firstCast = action;
                OpenChoices(actor);
                if (_choices.Count > 0)
                {
                    return;
                }
                _firstCast = null;
            }
            else if (actor.Mp >= actor.SpellCost(_catalog.Abilities[ability]) * 2)
            {
                _firstCast = action;
            }
        }
        QueueCommand(actor, action);
    }

    private void QueueCommand(BattleUnit actor, Command action)
    {
        if (_firstCast.HasValue)
        {
            _commands.Enqueue(_firstCast.Value);
        }
        _commands.Enqueue(action);
        actor.Status &= ~(uint)BattleCondition.Defend;
        actor.Queued = true;
        ReadySlot = null;
        ResetSelection();
    }

    private bool IsSelectable(BattleUnit candidate)
    {
        if (!candidate.Active || !candidate.Targetable)
        {
            return false;
        }
        if (SelectedAction == BattleActionKind.Item)
        {
            return _choices.Count == 0 ? FindRestorative(candidate) >= 0 : CanUseBattleItem(SelectedAbility, candidate);
        }
        if (SelectedAction == BattleActionKind.Spell && ReadySlot is int slot)
        {
            int spell = _choices.Count == 0 ? FindSpell(Unit(slot)) : SelectedAbility;
            if (spell < 0)
            {
                return false;
            }
            BattleAttack attack = _catalog.Abilities[spell];
            if (!candidate.Alive && !(candidate.IsPlayer && attack.TargetsDead))
            {
                return false;
            }
            if (_choices.Count == 0)
            {
                return attack.Program == 10 || !candidate.IsPlayer;
            }
            return attack.Cursor switch
            {
                1 or 4 or 7 => candidate.IsPlayer,
                2 or 5 or 8 => !candidate.IsPlayer,
                13 => candidate.Slot == slot,
                _ => true
            };
        }
        return IsEnemyTarget(candidate);
    }

    private IEnumerable<BattleChoice> LearnedSpells(BattleUnit actor)
    {
        if (actor.Member is not PartyMember member)
        {
            yield break;
        }
        int[] commands = _catalog.Menus[member.MenuType];
        int[] current = actor.Has(BattleCondition.Trance) ? _catalog.TranceMenus[member.MenuType] : commands;
        for (int i = 0; i < commands.Length; i++)
        {
            int[] standard = _catalog.Commands[commands[i]].Abilities;
            int[] abilities = _catalog.Commands[current[i]].Abilities;
            for (int j = 0; j < Math.Min(standard.Length, abilities.Length); j++)
            {
                int ability = current[i] == 20 ? SummonVariant(member, abilities[j]) : abilities[j];
                BattleAttack attack = _catalog.Abilities[ability];
                if (actor.SpellCost(attack) > actor.Mp || actor.Has(BattleCondition.Silence) && (attack.Category & 2) != 0)
                {
                    continue;
                }
                bool learned = current[i] == 31 && attack.Program == 63
                    ? SwordPartner(actor)?.Member!.Abilities.Contains(Resources.Assets.SwordSpell(j)) == true
                    : member.Abilities.Contains(standard[j]);
                if (learned && attack.Cursor is not (9 or 10 or 11 or 14 or 15) && attack.Program is >= 9 and <= 41 or 43 or 45 or 46 or >= 49 and <= 54 or 59 or 60 or 63 or >= 66 and <= 68 or >= 84 and <= 87 or 103 or 108 or 109)
                {
                    yield return new BattleChoice(BattleActionKind.Spell, current[i], ability, actor.SpellCost(attack), 0);
                }
            }
        }
    }
}
