namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    internal readonly record struct MenuCursor(int Row, int Side, int FirstAbility, int SecondAbility, int Item);

    private readonly MenuCursor[] _menuCursors = new MenuCursor[4];
    private bool _interactiveMenu;
    private bool _tranceMenu;

    private const int AutoAttackButton = 0x200;
    public bool AutoAttack { get; private set; }
    public bool HelpVisible { get; private set; }
    public bool HudHidden { get; private set; }
    public int ListStart { get; private set; }
    public bool TranceMenu => ReadySlot is int slot && Unit(slot).Has(BattleCondition.Trance);
    public int TargetCursor => !_aiming ? 0 : SelectedAction switch
    {
        BattleActionKind.Item when BattleItem(SelectedAbility) is { } item => (int)(item.Command & 15),
        BattleActionKind.Throw => _abilities[_catalog.Commands[15].Ability].Cursor,
        BattleActionKind.Attack when ReadySlot is int owner && Unit(owner).Guest?.WeaponCommand is { } weapon => weapon.Attack.Cursor,
        _ => _abilities[SelectedAbility].Cursor
    };
    public int TargetDisplay => !_aiming ? 0 : SelectedAction switch
    {
        BattleActionKind.Item when BattleItem(SelectedAbility) is { } item => (int)(item.Command >> 5 & 7),
        BattleActionKind.Spell or BattleActionKind.Steal or BattleActionKind.Jump => _abilities[SelectedAbility].SubWindow,
        _ => 0
    };

    public bool CommandEnabled(int id)
    {
        return id > 0 && (id != 31 || ReadySlot is int slot && SwordPartner(Unit(slot)) != null);
    }

    public bool ChoiceAvailable(BattleChoice choice)
    {
        return ReadySlot is int slot && Available(Unit(slot), choice);
    }

    private void RefreshMenu(BattleUnit actor)
    {
        if (_choices.Count == 0)
        {
            OpenChoices(actor, commandPanel: true);
            return;
        }
        if (_tranceMenu != actor.Has(BattleCondition.Trance) || !CommandEnabled(SelectedCommandRow))
        {
            bool cancel = !SelectingCommand;
            ResetSelection();
            OpenChoices(actor, commandPanel: true);
            if (cancel)
            {
                MenuSound(101);
            }
            return;
        }
        if (_aiming && !Available(actor, _choices[ChoiceIndex]))
        {
            _aiming = false;
            _group = false;
            MenuSound(101);
        }
        if (!_aiming && !_commandPanel && SelectedCommand is 14 or 15 && InventoryChanged())
        {
            int command = SelectedCommand;
            int row = ChoiceIndex - FirstChoice(command);
            OpenChoices(actor, commandPanel: true);
            _commandPanel = false;
            SelectListRow(command, row);
        }
    }

    private bool InventoryChanged()
    {
        int command = SelectedCommand;
        int index = FirstChoice(command);
        int first = index;
        foreach (int id in _progress.Inventory.Keys)
        {
            if (command == 14 ? BattleItem(id) == null : (uint)id >= _catalog.Weapons.Length || (_catalog.Weapons[id].Category & 4) == 0)
            {
                continue;
            }
            int count = AvailableItemCount(id);
            if (count == 0)
            {
                continue;
            }
            if (index >= _choices.Count || _choices[index].CommandId != command || _choices[index].Ability != id || _choices[index].Count != count)
            {
                return true;
            }
            index++;
        }
        if (index == first)
        {
            return _choices[first].Ability >= 0;
        }
        return index < _choices.Count && _choices[index].CommandId == command;
    }

    private void RememberCommandCursor(BattleUnit actor)
    {
        int row = 0;
        while (row < CommandRowCount && CommandRow(row) != SelectedCommandRow)
        {
            row++;
        }
        int side = _returnChoice.HasValue ? SelectedCommand : 0;
        _menuCursors[actor.Slot] = _menuCursors[actor.Slot] with { Row = row < CommandRowCount ? row : 0, Side = side };
    }

    private void RestoreCommandCursor(BattleUnit actor)
    {
        MenuCursor memory = _menuCursors[actor.Slot];
        int command = CommandRow(memory.Row);
        int index = FirstChoice(command);
        if (index >= 0 && CommandEnabled(command))
        {
            ChoiceIndex = index;
        }
        if (memory.Side != 0)
        {
            _returnChoice = ChoiceIndex;
            ChoiceIndex = FirstChoice(memory.Side);
        }
    }

    private int FirstChoice(int command) => _choices.FindIndex(choice => choice.CommandId == command);

    private void RememberListCursor(BattleUnit actor)
    {
        int row = ChoiceIndex - FirstChoice(SelectedCommand);
        MenuCursor cursor = _menuCursors[actor.Slot];
        _menuCursors[actor.Slot] = SelectedCommand switch
        {
            14 or 15 => cursor with { Item = row },
            _ when SelectedCommand == CommandAt(2) => cursor with { FirstAbility = row },
            _ => cursor with { SecondAbility = row }
        };
    }

    private void RestoreListCursor(BattleUnit actor)
    {
        MenuCursor cursor = _menuCursors[actor.Slot];
        int row = SelectedCommand switch
        {
            14 or 15 => cursor.Item,
            _ when SelectedCommand == CommandAt(2) => cursor.FirstAbility,
            _ => cursor.SecondAbility
        };
        SelectListRow(SelectedCommand, Configuration.Settings.CursorMemory ? row : 0);
    }

    private void SelectListRow(int command, int row)
    {
        int first = FirstChoice(command);
        int last = _choices.FindLastIndex(choice => choice.CommandId == command);
        ChoiceIndex = first + Math.Min(row, last - first);
        SelectedAction = _choices[ChoiceIndex].Kind;
        ListStart = Math.Max(0, ChoiceIndex - first - VisibleRows + 1);
    }

    private int VisibleRows => (SelectedCommand is 14 or 15 ? Resources.Assets.BattleItems : Resources.Assets.BattleAbilities).VisibleRows;

    private void MoveInCommand(MenuInput input)
    {
        int shoulder = input.Buttons & EscapeButtons;
        bool page = !_escapeHeld && shoulder is 0x400 or 0x800;
        if (!page && input.Vertical == 0)
        {
            return;
        }
        int command = SelectedCommand;
        int first = FirstChoice(command);
        int count = _choices.FindLastIndex(choice => choice.CommandId == command) - first + 1;
        int row = ChoiceIndex - first;
        int rows = VisibleRows;
        if (page)
        {
            int targetPage = (row + (shoulder == 0x400 ? -rows : rows)) / rows;
            SelectListRow(command, Math.Clamp((targetPage + 1) * rows - 1, 0, count - 1));
            return;
        }
        row = input.Move(row, count);
        ChoiceIndex = first + row;
        ListStart = Math.Clamp(ListStart, Math.Max(0, row - rows + 1), row);
    }

    private int DefaultRecipient(BattleUnit actor, BattleChoice choice)
    {
        bool allies = false;
        bool preferDead = false;
        if (choice.Kind == BattleActionKind.Item && BattleItem(choice.Ability) is { } item)
        {
            allies = (item.Command & 16) != 0;
            preferDead = TargetsDead(item);
        }
        else if (choice.Kind == BattleActionKind.Spell)
        {
            allies = _abilities[choice.Ability].DefaultCursor;
            preferDead = _abilities[choice.Ability].DefaultDead;
        }
        if (preferDead && Units.FirstOrDefault(unit => unit.IsPlayer == allies && !unit.Alive && IsSelectable(unit)) is { } fallen)
        {
            return fallen.Slot;
        }
        if (_interactiveMenu && allies && IsSelectable(actor))
        {
            return actor.Slot;
        }
        return Units.FirstOrDefault(unit => unit.IsPlayer == allies && unit.Alive && IsSelectable(unit))?.Slot ?? -1;
    }

    private void MoveTarget(MenuInput input)
    {
        UpdateTarget(0);
        if (SelectedTarget < 0 || input.Horizontal == 0 && input.Vertical == 0)
        {
            return;
        }
        bool ally = Unit(SelectedTarget).IsPlayer;
        if (GroupSelected)
        {
            if (_abilities[SelectedAbility].Cursor == 3 && input.Horizontal != 0 && (input.Horizontal > 0) != ally)
            {
                SelectedTarget = Units.FirstOrDefault(unit => unit.IsPlayer != ally && IsSelectable(unit))?.Slot ?? SelectedTarget;
            }
            return;
        }
        if (TargetCursor is >= 6 and <= 12)
        {
            return;
        }
        BattleUnit[] column = Units.Where(unit => unit.IsPlayer == ally && IsSelectable(unit)).ToArray();
        int row = Array.FindIndex(column, unit => unit.Slot == SelectedTarget);
        if (input.Horizontal != 0)
        {
            BattleUnit[] opposite = Units.Where(unit => unit.IsPlayer != ally && IsSelectable(unit)).ToArray();
            if (opposite.Length != 0)
            {
                SelectedTarget = opposite[Math.Min(row, opposite.Length - 1)].Slot;
            }
        }
        else
        {
            SelectedTarget = column[input.Move(row, column.Length)].Slot;
        }
    }
}
