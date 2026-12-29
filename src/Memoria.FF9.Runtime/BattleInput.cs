using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public readonly record struct BattleChoice(BattleActionKind Kind, int CommandId, int Ability, int Cost, int Count)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public BattleGuestCommand? Guest { get; init; }
}

public sealed partial class Ff9Battle
{
    private readonly List<BattleChoice> _choices = [];
    private readonly List<int> _readyOrder = new(4);
    private Command? _firstCast;
    private bool _group;
    private bool _aiming;
    private bool _commandPanel;
    private int? _returnChoice;

    public IReadOnlyList<BattleChoice> Choices => _choices;
    public int ChoiceIndex { get; private set; }
    public bool ChoosingTarget => _aiming;
    public bool SelectingCommand => !_aiming && (_commandPanel || _choices.Count == 0);
    private bool WaitingForInput => !Configuration.Settings.ActiveTime && ReadySlot.HasValue && !SelectingCommand;
    public int SelectedCommandRow => _returnChoice is int previous ? _choices[previous].CommandId : SelectedCommand;
    public bool CommandHasList => SelectedCommand is 14 or 15 || SelectedGuestCommand != null || _catalog.Commands[SelectedCommand].Abilities.Length > 0;
    public bool SecondCast => _firstCast.HasValue;
    public BattleUnit? MenuSwitchTarget => _choices.Count != 0 && !_aiming && !_firstCast.HasValue && (!_interactiveMenu || _commandPanel) && _readyOrder.Count > 1 ? Unit(_readyOrder[1]) : null;
    public bool GroupSelected => _group && CanGroup;
    public bool CanGroup => SelectedAction == BattleActionKind.Spell && SelectedAbility >= 0 && _abilities[SelectedAbility].Cursor is >= 3 and <= 5 && SelectedGuestCommand?.GroupUses?.Invoke() is not <= 0;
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
        _commandPanel = false;
        _interactiveMenu = false;
        ListStart = 0;
        _returnChoice = null;
        SelectedAction = BattleActionKind.Attack;
        SelectedTarget = -1;
    }

    private static bool ReadyForInput(BattleUnit actor)
    {
        return actor.IsPlayer && actor.CanAct && !actor.Queued && actor.Atb >= actor.MaxAtb && !actor.Has(BattleCondition.Confuse | BattleCondition.Berserk);
    }

    private void RemoveReady(BattleUnit actor)
    {
        if (ReadySlot == actor.Slot)
        {
            ResetSelection();
        }
        _readyOrder.Remove(actor.Slot);
    }

    private void SelectCommand(BattleUnit unit, int pressed, int direction, int vertical, int held, bool menu)
    {
        MenuInput input = new(pressed);
        if (menu && _choices.Count == 0)
        {
            OpenChoices(unit, commandPanel: true);
        }
        if (_choices.Count > 0)
        {
            if (menu && (pressed & Ff9Session.SelectButton) != 0)
            {
                HelpVisible = !HelpVisible;
                MenuSound(HelpVisible ? 682 : 101);
                return;
            }
            if ((pressed & Ff9Session.MenuButton) != 0 && MenuSwitchTarget is { } next)
            {
                _readyOrder.RemoveAt(0);
                _readyOrder.Add(unit.Slot);
                ResetSelection();
                OpenChoices(next, commandPanel: menu);
                if (menu)
                {
                    MenuSound(1044);
                }
                return;
            }
            UpdateChoices(unit, input, menu);
            return;
        }
        if ((pressed & Ff9Session.MenuButton) != 0)
        {
            OpenChoices(unit);
            return;
        }

        BattleActionKind previous = SelectedAction;
        SelectedAction = vertical switch
        {
            < 0 => BattleActionKind.Item,
            > 0 => BattleActionKind.Spell,
            _ => BattleActionKind.Attack
        };
        if (previous != SelectedAction && SelectedAction == BattleActionKind.Attack)
        {
            // Releasing the item or spell shortcut must not turn its allied
            // recipient into the default target of a regular weapon strike.
            SelectedTarget = -1;
        }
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

    private ReadOnlySpan<int> ActiveCommands(BattleUnit actor)
    {
        if (actor.Guest != null)
        {
            return [GuestMagic, 0];
        }
        return ActiveCommands(_catalog, actor.Member!, actor.Has(BattleCondition.Trance));
    }

    internal static ReadOnlySpan<int> ActiveCommands(PartyCatalog catalog, PartyMember member, bool trance)
    {
        int menu = member.MenuType;
        int[] commands = trance ? catalog.TranceMenus[menu] : catalog.Menus[menu];
        return commands.AsSpan(0, catalog.Menus[menu].Length);
    }

    public static bool DoubleCast(int commandId) => commandId is 21 or 23;

    private void OpenChoices(BattleUnit actor, bool commandPanel = false)
    {
        _commandPanel = commandPanel;
        _interactiveMenu = commandPanel;
        _tranceMenu = actor.Has(BattleCondition.Trance);
        _returnChoice = null;
        _choices.Clear();
        if (!_firstCast.HasValue)
        {
            _choices.Add(new BattleChoice(BattleActionKind.Attack, 1, _catalog.Commands[1].Ability, 0, 0));
            _choices.Add(new BattleChoice(BattleActionKind.Defend, 4, _catalog.Commands[4].Ability, 0, 0));
        }

        int reserved = _firstCast is { } first ? SpellCost(actor, _abilities[first.Ability]) : 0;
        foreach (BattleChoice choice in LearnedSpells(actor, showUnavailable: true, menu: commandPanel))
        {
            if (_firstCast is { } cast && (cast.CommandId != choice.CommandId || choice.Cost + reserved > actor.Mp))
            {
                continue;
            }
            _choices.Add(choice);
        }

        if (!_firstCast.HasValue)
        {
            ReadOnlySpan<int> commands = ActiveCommands(actor);
            AddWeaponChoices(_choices, _catalog, commands, actor.Supports(SupportAbility.Mug), AvailableItemCount, _progress.Inventory.Keys);
            if (commandPanel && commands.Contains(15) && !_choices.Any(choice => choice.Kind == BattleActionKind.Throw))
            {
                _choices.Add(new BattleChoice(BattleActionKind.Throw, 15, -1, 0, 0));
            }

            int beforeItems = _choices.Count;
            foreach (int id in _progress.Inventory.Keys)
            {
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
            if (commandPanel && beforeItems == _choices.Count)
            {
                _choices.Add(new BattleChoice(BattleActionKind.Item, 14, -1, 0, 0));
            }
            _choices.Add(new BattleChoice(BattleActionKind.Spell, 7, _catalog.Commands[7].Ability, 0, 0));
        }

        _aiming = false;
        _group = false;
        ChoiceIndex = 0;
        if (commandPanel && Configuration.Settings.CursorMemory)
        {
            RestoreCommandCursor(actor);
        }
        if (_choices.Count > 0)
        {
            SelectedAction = _choices[ChoiceIndex].Kind;
        }
    }

    private void UpdateChoices(BattleUnit actor, MenuInput input, bool menu)
    {
        if (input.Cancel || !menu && (input.Buttons & Ff9Session.MenuButton) != 0)
        {
            if (_aiming)
            {
                _aiming = false;
                _group = false;
            }
            else if (_firstCast.HasValue)
            {
                _firstCast = null;
                if (!menu)
                {
                    OpenChoices(actor);
                }
            }
            else if (menu)
            {
                if (_commandPanel)
                {
                    if (_returnChoice is not int row)
                    {
                        return;
                    }
                    ChoiceIndex = row;
                    _returnChoice = null;
                    SelectedAction = _choices[ChoiceIndex].Kind;
                }
                else
                {
                    RememberListCursor(actor);
                }
                _commandPanel = true;
            }
            else
            {
                ResetSelection();
            }
            if (menu)
            {
                MenuSound(101);
            }
            return;
        }

        if (!_aiming)
        {
            int previous = ChoiceIndex;
            if (_commandPanel)
            {
                MoveCommandRow(input);
            }
            else if (menu)
            {
                MoveInCommand(input);
            }
            else
            {
                ChoiceIndex = input.Horizontal == 0 ? input.Move(ChoiceIndex, _choices.Count) : MoveCommand(input.Horizontal);
            }
            if (menu && ChoiceIndex != previous)
            {
                MenuSound(103);
            }
            BattleChoice choice = _choices[ChoiceIndex];
            SelectedAction = choice.Kind;
            if (!input.Confirm)
            {
                return;
            }
            if (_commandPanel)
            {
                RememberCommandCursor(actor);
            }
            if (_commandPanel && CommandHasList)
            {
                _commandPanel = false;
                RestoreListCursor(actor);
                MenuSound(103);
                return;
            }
            if (choice.Kind == BattleActionKind.Defend || menu && choice.CommandId == 7)
            {
                if (menu)
                {
                    MenuSound(103);
                }
                QueueCommand(actor, new Command(choice.Kind, actor.Slot, actor.Mask, choice.Ability, choice.CommandId == 7 ? 7 : 0));
                return;
            }
            if (!Available(actor, choice))
            {
                if (menu)
                {
                    MenuSound(102);
                }
                if (choice.Guest != null)
                {
                    SetBattleText(choice.Guest.UnavailableReason ?? "Cannot cast this spell now.", 3);
                }
                return;
            }
            if (menu && !_commandPanel)
            {
                RememberListCursor(actor);
            }
            SelectedTarget = DefaultRecipient(actor, choice);
            UpdateTarget(0);
            _aiming = SelectedTarget >= 0;
            if (menu)
            {
                MenuSound(_aiming ? 103 : 102);
            }
            return;
        }

        int previousTarget = SelectedTarget;
        bool previousGroup = _group;
        if (menu)
        {
            MoveTarget(input);
        }
        else
        {
            UpdateTarget(input.Horizontal != 0 ? input.Horizontal : input.Vertical);
        }
        if (CanGroup && ((input.Buttons & Ff9Session.SpecialButton) != 0 || (input.Buttons & EscapeButtons) is 0x400 or 0x800 && !_escapeHeld))
        {
            _group = !_group;
        }
        if (menu && (_group != previousGroup || previousTarget != SelectedTarget))
        {
            MenuSound(103);
        }
        if (input.Confirm && SelectedTarget >= 0)
        {
            BattleChoice selected = _choices[ChoiceIndex];
            if (Available(actor, selected))
            {
                if (menu)
                {
                    MenuSound(103);
                }
                CommitTarget(actor, selected.Ability, selected.CommandId);
            }
            else
            {
                ResetSelection();
                OpenChoices(actor, commandPanel: menu);
                if (menu)
                {
                    MenuSound(102);
                }
            }
        }
    }

    public const int CommandRowCount = 4;

    public int CommandRow(int row)
    {
        return CommandAt(row switch
        {
            0 => 0,
            1 => 2,
            2 => 3,
            3 => 4,
            _ => throw new ArgumentOutOfRangeException(nameof(row))
        });
    }

    private void MoveCommandRow(MenuInput input)
    {
        if (input.Horizontal != 0)
        {
            int side = input.Horizontal < 0 ? 7 : 4;
            if (_returnChoice is int previous)
            {
                if (SelectedCommand != side)
                {
                    ChoiceIndex = previous;
                    _returnChoice = null;
                }
            }
            else
            {
                _returnChoice = ChoiceIndex;
                ChoiceIndex = _choices.FindIndex(choice => choice.CommandId == side);
            }
            return;
        }
        if (input.Vertical == 0)
        {
            return;
        }
        ChoiceIndex = _returnChoice ?? ChoiceIndex;
        _returnChoice = null;
        int row = 0;
        while (row < CommandRowCount && CommandRow(row) != SelectedCommand)
        {
            row++;
        }
        for (int step = 1; step <= CommandRowCount; step++)
        {
            int id = CommandRow((row + CommandRowCount + step * input.Vertical) % CommandRowCount);
            int index = _choices.FindIndex(choice => choice.CommandId == id);
            if (index >= 0 && CommandEnabled(id))
            {
                ChoiceIndex = index;
                return;
            }
        }
    }

    public int CommandAt(int index)
    {
        if (ReadySlot is not int slot || Unit(slot).Member == null)
        {
            return 0;
        }
        ReadOnlySpan<int> commands = ActiveCommands(Unit(slot));
        return index switch
        {
            0 => 1,
            1 => 4,
            2 or 3 => commands[index - 2] == 31 && SwordSource == null ? 0 : commands[index - 2],
            4 => 14,
            5 => 7,
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
    }

    public int SelectedCommand => _choices.Count > 0 ? _choices[ChoiceIndex].CommandId : SelectedAction switch
    {
        BattleActionKind.Item => 14,
        BattleActionKind.Spell when ReadySlot is int slot && SelectedAbility >= 0 => FindAbilityCommand(Unit(slot), SelectedAbility),
        _ => 1
    };

    private int MoveCommand(int direction)
    {
        int panel = 0;
        while (panel < 6 && CommandAt(panel) != SelectedCommand)
        {
            panel++;
        }
        for (int step = 1; step < 6; step++)
        {
            int id = CommandAt((panel + 6 + step * direction) % 6);
            int next = _choices.FindIndex(choice => choice.CommandId == id);
            if (next >= 0)
            {
                return next;
            }
        }
        return ChoiceIndex;
    }

    private int FindAbilityCommand(BattleUnit actor, int ability)
    {
        return LearnedSpells(actor).First(choice => choice.Ability == ability).CommandId;
    }

    private bool Available(BattleUnit actor, BattleChoice choice)
    {
        if (choice.Ability < 0 || !CommandEnabled(choice.CommandId))
        {
            return false;
        }
        if (choice.Guest != null)
        {
            return CanCastGuest(actor, choice.Guest);
        }
        if (choice.Kind is BattleActionKind.Item or BattleActionKind.Throw)
        {
            return AvailableItemCount(choice.Ability) > 0;
        }
        if (choice.Kind != BattleActionKind.Spell || choice.CommandId == 7)
        {
            return true;
        }
        int other = _firstCast is { } first ? SpellCost(actor, _abilities[first.Ability]) : 0;
        return choice.Cost + other <= actor.Mp && LearnedSpells(actor).Contains(choice);
    }

    private void UpdateTarget(int direction)
    {
        if (SelectedTarget < 0 || !IsSelectable(Unit(SelectedTarget)))
        {
            if (_interactiveMenu && _aiming && ReadySlot is int owner)
            {
                bool? ally = SelectedTarget < 0 ? null : Unit(SelectedTarget).IsPlayer;
                SelectedTarget = Units.FirstOrDefault(unit => unit.IsPlayer == ally && IsSelectable(unit))?.Slot ?? DefaultRecipient(Unit(owner), _choices[ChoiceIndex]);
            }
            else
            {
                SelectedTarget = SelectedAction == BattleActionKind.Attack
                    ? Units.FirstOrDefault(IsEnemyTarget)?.Slot ?? -1
                    : Units.FirstOrDefault(IsSelectable)?.Slot ?? -1;
            }
        }
        if (direction != 0)
        {
            int[] targets = Units.Where(IsSelectable).Select(candidate => candidate.Slot).ToArray();
            if (targets.Length != 0)
            {
                int index = Array.IndexOf(targets, SelectedTarget);
                SelectedTarget = index < 0 ? targets[0] : targets[(index + direction + targets.Length) % targets.Length];
            }
        }
    }

    private int TargetMask(int ability, bool group)
    {
        int mask = 1 << SelectedTarget;
        if (SelectedAction == BattleActionKind.Attack && ReadySlot is int slot && Unit(slot).Guest?.WeaponCommand?.Attack.Cursor == 8)
        {
            return Units.Where(IsEnemyTarget).Sum(target => target.Mask);
        }
        if (SelectedAction is not (BattleActionKind.Spell or BattleActionKind.Jump) || ability < 0)
        {
            return mask;
        }
        int cursor = _abilities[ability].Cursor;
        if (cursor is 6 or 7 or 8 or 11 or 12 || group && cursor is >= 3 and <= 5 && SelectedGuestCommand?.GroupUses?.Invoke() is not <= 0)
        {
            bool ally = Unit(SelectedTarget).IsPlayer;
            foreach (BattleUnit target in Units)
            {
                if ((cursor is 6 or 12 || target.IsPlayer == ally) && IsSelectable(target))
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
        if (SelectedAction == BattleActionKind.Spell && DoubleCast(command) && !_firstCast.HasValue)
        {
            if (_choices.Count > 0)
            {
                _firstCast = action;
                if (_interactiveMenu)
                {
                    _aiming = false;
                    _group = false;
                    return;
                }
                OpenChoices(actor);
                if (_choices.Count > 0)
                {
                    return;
                }
                _firstCast = null;
            }
            else if (actor.Mp >= SpellCost(actor, _abilities[ability]) * 2)
            {
                _firstCast = action;
            }
        }
        QueueCommand(actor, action);
    }

    private void QueueCommand(BattleUnit actor, Command action)
    {
        if (GuestCommand(action) is { Charge: { } source } ability)
        {
            if (!CanCastGuest(actor, ability))
            {
                return;
            }
            _charging = new PendingCharge(action, source);
        }
        if (_firstCast.HasValue)
        {
            _commands.Enqueue(_firstCast.Value);
        }
        _commands.Enqueue(action);
        PrepareOrder(actor);
    }

    public bool IsSelectable(BattleUnit candidate)
    {
        if (!candidate.Active || !candidate.Targetable)
        {
            return false;
        }
        if (SelectedAction == BattleActionKind.Attack)
        {
            return candidate.Alive && (ReadySlot is not int owner || Unit(owner).Guest?.WeaponCommand?.Attack.Cursor != 8 || !candidate.IsPlayer);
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
            BattleAttack attack = _abilities[spell];
            if (!candidate.Alive && !(candidate.IsPlayer && attack.TargetsDead))
            {
                return false;
            }
            if (_choices.Count == 0 && !_guestCommands.ContainsKey(spell))
            {
                return attack.Program == 10 || !candidate.IsPlayer;
            }
            return attack.Cursor switch
            {
                1 or 4 or 7 => candidate.IsPlayer,
                2 or 5 or 8 or 11 => !candidate.IsPlayer,
                13 => candidate.Slot == slot,
                _ => true
            };
        }
        return IsEnemyTarget(candidate);
    }

    private IEnumerable<BattleChoice> LearnedSpells(BattleUnit actor, bool showUnavailable = false, bool menu = false)
    {
        if (actor.Member is not PartyMember member)
        {
            yield break;
        }
        if (actor.Guest is { } guest)
        {
            int first = _firstSpell[member.Slot];
            for (int i = 0; i < guest.Spells.Count; i++)
            {
                BattleGuestCommand spell = guest.Spells[i];
                if (showUnavailable ? spell.Visible?.Invoke() != false : CanCastGuest(actor, spell))
                {
                    int cost = spell.CompletionHpCost?.Invoke(actor.MaxHp) ?? spell.Cost;
                    yield return new BattleChoice(BattleActionKind.Spell, GuestMagic, first + i, cost, spell.Stock?.Invoke() ?? 0) { Guest = spell };
                }
            }
            yield break;
        }
        bool magicBlocked = actor.Has(BattleCondition.Silence) || Resources.Scene.Flags.HasFlag(BattleSceneFlags.NoMagic);
        foreach (BattleChoice choice in LearnedSpells(_catalog, member, actor.Has(BattleCondition.Trance), _machine.Globals[18] != 0, j => (menu ? SwordSource : SwordPartner(actor))?.Member!.Abilities.Contains(Resources.Assets.SwordSpell(j)) == true, menu))
        {
            if (menu)
            {
                yield return choice;
                continue;
            }
            BattleAttack attack = _abilities[choice.Ability];
            if (choice.CommandId is 8 or 9 or 13 || choice.Cost <= actor.Mp && (choice.CommandId != 31 || actor.Mp >= attack.MpCost) && (!magicBlocked || (attack.Category & 2) == 0))
            {
                yield return choice;
            }
        }
    }

    internal static IEnumerable<BattleChoice> LearnedSpells(PartyCatalog catalog, PartyMember member, bool trance, bool highCost, Func<int, bool>? swordSpell, bool menu = false)
    {
        int[] commands = catalog.Menus[member.MenuType];
        int[] current = trance ? catalog.TranceMenus[member.MenuType] : commands;
        for (int i = 0; i < commands.Length; i++)
        {
            if (current[i] is 8 or 9 or 13)
            {
                yield return new BattleChoice(BattleActionKind.Spell, current[i], catalog.Commands[current[i]].Ability, 0, 0);
                continue;
            }

            int[] standard = catalog.Commands[commands[i]].Abilities;
            int[] abilities = catalog.Commands[current[i]].Abilities;
            for (int j = 0; j < abilities.Length; j++)
            {
                int ability = current[i] == 20 ? SummonVariant(member, abilities[j]) : abilities[j];
                BattleAttack attack = catalog.Abilities[ability];
                bool learned = !member.UsesAbilityPoints || (current[i] == 31 && attack.Program == 63
                    ? swordSpell?.Invoke(j) == true
                    : j < standard.Length && member.Abilities.Contains(standard[j]));
                if (menu && !learned)
                {
                    yield return new BattleChoice(BattleActionKind.Spell, current[i], -1, 0, 0);
                }
                else if (learned && (menu || attack.Cursor is not (9 or 10 or 14 or 15) && attack.Program is >= 9 and <= 41 or 43 or 45 or 46 or >= 49 and <= 54 or 57 or 59 or 60 or 61 or 63 or >= 66 and <= 68 or >= 84 and <= 87 or 103 or 108 or 109))
                {
                    int cost = RecoveryMagic.Cost(attack, highCost);
                    yield return new BattleChoice(BattleActionKind.Spell, current[i], ability, member.HasSupport(SupportAbility.HalfMp) ? cost / 2 : cost, 0);
                }
            }
        }
    }
}
