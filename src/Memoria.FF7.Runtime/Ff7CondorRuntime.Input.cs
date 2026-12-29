using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7CondorRuntime
{
    private Ff7CondorFrame CreateFrame()
    {
        int[] hover = Hover().ToArray();
        return new(Phase, Funds, Array.AsReadOnly(Units(20)), MenuSelection, state.TextY, state.Alpha, state.MapY, CanAcknowledge)
        {
            Tick = state.Tick,
            Attack = state.Attack,
            NextEnemy = state.NextEnemy,
            WaveSize = wave.Count,
            Allies = Array.AsReadOnly(Units(0)),
            Projectiles = Array.AsReadOnly(projectiles.ToArray()),
            Speed = state.Speed,
            CursorX = state.CursorX,
            CursorY = state.CursorY,
            MapX = state.MapX,
            DeploymentLine = DeploymentLine(),
            SelectedSlot = state.SelectedSlot,
            HoverSlot = hover.FirstOrDefault(-1),
            HoverCount = hover.Length,
            Buying = state.Buying,
            CanPlace = CanPlace(),
            CanTarget = hover.Length > 0 || CursorCell() >= 0,
            Menu = Menu,
            Choices = Array.AsReadOnly(Choices())
        };
    }

    private int[] Roster()
    {
        return state.RecruitFlags switch
        {
            0 => [1, 2, 3, 4, 12, 13, 5, 7],
            1 => [1, 2, 3, 4, 12, 13, 5, 7, 8],
            2 => [1, 2, 3, 4, 12, 13, 5, 6, 7],
            _ => [1, 2, 3, 4, 12, 13, 5, 6, 7, 8]
        };
    }

    private Ff7CondorChoice[] Choices()
    {
        if (Menu == Ff7CondorMenu.Recruit)
        {
            return Roster().Select(type => new Ff7CondorChoice(type, Type(type).Price, Funds >= Type(type).Price, Ff7CondorCommand.None)).ToArray();
        }
        if (Menu == Ff7CondorMenu.SelectUnit)
        {
            return Hover().Select(slot => new Ff7CondorChoice(slots[slot]!.Type, 0, state.SelectingTarget || slot < 20, Ff7CondorCommand.None) { Slot = slot }).ToArray();
        }
        if (Menu != Ff7CondorMenu.Commands)
        {
            return [];
        }
        Ff7CondorUnitState unit = slots[state.SelectedSlot]!;
        Ff7CondorChoice Choice(Ff7CondorCommand command, bool enabled = true) => new(unit.Type, 0, enabled, command) { Slot = unit.Slot };
        return Type(unit.Type).Behavior switch
        {
            3 or 4 => [Choice(Ff7CondorCommand.Rotate), Choice(Ff7CondorCommand.Remove)],
            6 => [Choice(Ff7CondorCommand.Move), Choice(Ff7CondorCommand.Stop, !unit.MinePlaced)],
            _ => [Choice(Ff7CondorCommand.Move)]
        };
    }

    private IEnumerable<int> Hover()
    {
        return slots.OfType<Ff7CondorUnitState>().Where(unit => unit.Hp > 0 && Math.Abs(unit.X - state.CursorX) < 13 && unit.Y - state.CursorY is > -10 and < 14)
            .OrderBy(unit => Math.Min(Math.Abs(unit.X - state.CursorX), Math.Abs(unit.Y - state.CursorY))).Select(unit => unit.Slot);
    }

    private int DeploymentLine()
    {
        if (Phase != Ff7CondorPhase.Combat)
        {
            return 672;
        }
        int limit = 480;
        for (int slot = 0; slot < 20; slot++)
        {
            if (slots[slot] is { Hp: > 0 } unit)
            {
                limit = Math.Max(limit, unit.Y + Type(unit.Type).Reach);
            }
        }
        return Math.Min(928, limit);
    }

    private int CursorCell() => Ff7CondorUnit.FindCell(terrain, (short)state.CursorX, (short)state.CursorY, -1);

    private bool CanPlace()
    {
        if (state.CursorY >= DeploymentLine() || Array.IndexOf(slots, null, 0, 20) < 0 || CursorCell() < 0)
        {
            return false;
        }
        return !Occupied(state.CursorX, state.CursorY);
    }

    private bool Occupied(int x, int y)
    {
        // The placement query uses an exclusive upper slot of 39, unlike the contact scan.
        for (int index = 0; index < 39; index++)
        {
            if (slots[index] is { } unit && Math.Abs(unit.X - x) <= (Type(unit.Type).Width + 28) / 2 && unit.Y - y >= -22 && unit.Y - y <= Type(unit.Type).Height)
            {
                return true;
            }
        }
        return false;
    }

    private void HandleInput(ushort held, ushort pressed)
    {
        if (Menu == Ff7CondorMenu.Pause)
        {
            int pan = (held & 0x80) != 0 ? 8 : 4;
            int x = Math.Clamp(state.MapX + Horizontal(held) * pan, 0, 192);
            int y = Math.Clamp(state.MapY + Vertical(held) * pan, 0, 804);
            state = state with { MapX = x, MapY = y, CursorX = x + state.PausedX, CursorY = y + state.PausedY };
            if ((pressed & 0x800) != 0)
            {
                CloseMenu();
            }
            return;
        }
        if (Menu == Ff7CondorMenu.Overview)
        {
            if ((pressed & 0x100) != 0)
            {
                CloseMenu();
            }
            return;
        }
        if (Menu == Ff7CondorMenu.Recruit)
        {
            Recruit(held, pressed);
            return;
        }
        if (Menu == Ff7CondorMenu.Rotate)
        {
            Rotate(held, pressed);
            return;
        }
        if (Menu is Ff7CondorMenu.Commands or Ff7CondorMenu.SelectUnit)
        {
            Choose(pressed);
            return;
        }
        if (Menu == Ff7CondorMenu.Target && (pressed & 0x40) != 0)
        {
            state = state with { Menu = Ff7CondorMenu.Commands, MenuSelection = 0, SelectingTarget = false };
            CenterOn(slots[state.SelectedSlot]!);
            return;
        }
        if (Menu == Ff7CondorMenu.None && Phase == Ff7CondorPhase.Combat)
        {
            if ((pressed & 0x900) != 0)
            {
                state = state with { Menu = (pressed & 0x800) != 0 ? Ff7CondorMenu.Pause : Ff7CondorMenu.Overview, PausedX = state.CursorX - state.MapX, PausedY = state.CursorY - state.MapY };
                return;
            }
            if ((pressed & 15) != 0)
            {
                state = state with { Speed = Math.Clamp(state.Speed + ((pressed & 10) != 0 ? 1 : -1), 1, 4) };
            }
        }
        if (Phase == Ff7CondorPhase.Deployment && (pressed & 0x40) != 0)
        {
            state = state with { Phase = Ff7CondorPhase.StartConfirmation, MenuSelection = 16, HeldFrames = 0 };
            return;
        }
        MoveCursor(held);
        if ((pressed & 0x20) == 0)
        {
            return;
        }
        int[] hovered = Hover().ToArray();
        if (hovered.Length > 1)
        {
            state = state with { Menu = Ff7CondorMenu.SelectUnit, MenuSelection = 0, SelectingTarget = Menu == Ff7CondorMenu.Target };
            return;
        }
        int slot = hovered.FirstOrDefault(-1);
        if (Menu == Ff7CondorMenu.Target || slot >= 0)
        {
            SelectUnit(slot, Menu == Ff7CondorMenu.Target);
        }
        else if (CanPlace())
        {
            state = state with { Menu = Ff7CondorMenu.Recruit, MenuSelection = 0, RecruitAngle = 0, RecruitTurn = 0 };
            // The preview constructs every recruit and the three matchup models.
            for (int model = 0; model < Roster().Length + 3; model++)
            {
                RollTint();
            }
        }
    }

    private void CloseMenu()
    {
        state = state with { Menu = Ff7CondorMenu.None, MenuSelection = 0, SelectedSlot = -1, Buying = false, SelectingTarget = false, HeldFrames = 0 };
    }

    private static int Horizontal(int input) => ((input & 0x2000) != 0 ? 1 : 0) - ((input & 0x8000) != 0 ? 1 : 0);
    private static int Vertical(int input) => ((input & 0x4000) != 0 ? 1 : 0) - ((input & 0x1000) != 0 ? 1 : 0);

    private void MoveCursor(ushort held)
    {
        if ((held & 0xF000) == 0)
        {
            if (state.HeldFrames != 0)
            {
                state = state with { HeldFrames = 0 };
            }
            return;
        }
        int count = state.HeldFrames;
        int distance = 0;
        for (int pass = 0; pass < ((held & 0x80) != 0 ? 2 : 1); pass++)
        {
            count = Math.Min(16, count + 1);
            distance += count <= 2 ? 1 : count == 3 ? 2 : 4;
        }
        int x = Math.Clamp(state.CursorX + distance * Horizontal(held), 0, 512);
        int y = Math.Clamp(state.CursorY + distance * Vertical(held), 0, 1008);
        state = state with { CursorX = x, CursorY = y, HeldFrames = count, MapX = Scroll(state.MapX, state.CursorX, x, 160, 192), MapY = Scroll(state.MapY, state.CursorY, y, 104, 804) };
    }

    private static int Scroll(int origin, int previous, int current, int center, int maximum)
    {
        int position = current - center;
        return Math.Clamp(current > previous ? Math.Max(origin, position) : Math.Min(origin, position), 0, maximum);
    }

    private void CenterOn(Ff7CondorUnitState unit)
    {
        state = state with { CursorX = unit.X, CursorY = unit.Y, MapX = Math.Clamp(unit.X - 160, 0, 192), MapY = Math.Clamp(unit.Y - 104, 0, 804), HeldFrames = 0 };
    }

    private void Recruit(ushort held, ushort pressed)
    {
        int[] roster = Roster();
        if ((pressed & 0x40) != 0)
        {
            CloseMenu();
            return;
        }
        if ((pressed & 0x20) == 0)
        {
            TurnRoster(held, roster.Length);
            return;
        }

        // Confirm commits the displayed offer before another step of the rotating list.
        byte id = (byte)roster[state.MenuSelection];
        Ff7CondorUnitType type = Type(id);
        if (Funds < type.Price || !CanPlace())
        {
            return;
        }
        int slot = Array.IndexOf(slots, null, 0, 20);
        ushort tint = RollTint();
        slots[slot] = new(slot, id, (short)state.CursorX, (short)state.CursorY, 0, 0, 0, 0, 0, 0, 0, 0, (ushort)(type.Interval + slot + 1), type.Interval, CursorCell(), 0, tint)
        {
            Hp = type.Hp,
            MaxHp = type.Hp,
            Delay = type.Delay
        };
        state = state with { Funds = Funds - (uint)type.Price, Spent = checked(state.Spent + (uint)type.Price) };
        if (type.Behavior is 3 or 4)
        {
            state = state with { Menu = Ff7CondorMenu.Rotate, SelectedSlot = slot, Buying = true, SavedDirection = 0 };
        }
        else
        {
            CloseMenu();
        }
    }

    private void TurnRoster(ushort held, int count)
    {
        int step = 4096 / count;
        int angle = state.RecruitAngle;
        int turn = state.RecruitTurn;
        if (Horizontal(held) != 0)
        {
            turn = Horizontal(held) * 48;
        }
        else if (turn != 0 && ((angle + turn) / step != angle / step || angle + turn < 0))
        {
            angle = turn > 0 ? step * (angle / step + 1) : step * (angle / step);
            turn = 0;
        }
        angle = (angle + turn) & 4095;
        int choice = angle / step % count;
        state = state with { RecruitAngle = angle, RecruitTurn = turn, MenuSelection = choice };
    }

    private void Rotate(ushort held, ushort pressed)
    {
        int slot = state.SelectedSlot;
        Ff7CondorUnitState unit = slots[slot]!;
        int angle = (unit.Direction + 512 & 4095) - 512;
        int direction = Math.Clamp(angle - Horizontal(held) * 32, -512, 512);
        slots[slot] = unit with { Direction = direction & 4095 };
        if ((pressed & 0x40) != 0)
        {
            if (state.Buying)
            {
                ReleaseSlot(slot);
                state = state with { Funds = checked(Funds + (uint)Type(unit.Type).Price), Spent = checked(state.Spent - (uint)Type(unit.Type).Price) };
            }
            else
            {
                slots[slot] = unit with { Direction = state.SavedDirection };
            }
            CloseMenu();
        }
        else if ((pressed & 0x20) != 0)
        {
            CloseMenu();
        }
    }

    private void Choose(ushort pressed)
    {
        if ((pressed & 0x40) != 0)
        {
            if (state.SelectingTarget)
            {
                state = state with { Menu = Ff7CondorMenu.Target, SelectingTarget = false };
            }
            else
            {
                CloseMenu();
            }
            return;
        }
        Ff7CondorChoice[] choices = Choices();
        int shift = Menu == Ff7CondorMenu.Commands ? Vertical(pressed) : Horizontal(pressed);
        int index = (MenuSelection + shift + choices.Length) % choices.Length;
        state = state with { MenuSelection = index };
        Ff7CondorChoice choice = choices[index];
        if (!choice.Available || (pressed & 0x20) == 0)
        {
            return;
        }
        if (Menu == Ff7CondorMenu.SelectUnit)
        {
            SelectUnit(choice.Slot, state.SelectingTarget);
            return;
        }
        Ff7CondorUnitState unit = slots[state.SelectedSlot]!;
        switch (choice.Command)
        {
            case Ff7CondorCommand.Move:
                state = state with { Menu = Ff7CondorMenu.Target };
                break;
            case Ff7CondorCommand.Remove:
                ReleaseSlot(unit.Slot);
                CloseMenu();
                break;
            case Ff7CondorCommand.Rotate:
                state = state with { Menu = Ff7CondorMenu.Rotate, SavedDirection = unit.Direction };
                break;
            case Ff7CondorCommand.Stop:
                slots[unit.Slot] = Stop(unit) with { State = 10 };
                CloseMenu();
                break;
        }
    }

    private void SelectUnit(int slot, bool target)
    {
        if (!target)
        {
            if (Phase == Ff7CondorPhase.Combat && slot is >= 0 and < 20)
            {
                state = state with { Menu = Ff7CondorMenu.Commands, SelectedSlot = slot, MenuSelection = 0 };
                CenterOn(slots[slot]!);
            }
            else
            {
                CloseMenu();
            }
            return;
        }
        if (slot < 0 && CursorCell() < 0)
        {
            state = state with { Menu = Ff7CondorMenu.Target, SelectingTarget = false };
            return;
        }
        Ff7CondorUnitState source = slots[state.SelectedSlot]!;
        Ff7CondorUnitState? destination = slot < 0 ? null : slots[slot];
        int order = slot >= 20 ? 3 : source.Type == 12 && slot >= 0 ? 5 : 1;
        slots[source.Slot] = slot == source.Slot ? Stop(source) : Aim(Stop(source), destination?.X ?? (short)state.CursorX, destination?.Y ?? (short)state.CursorY) with { State = order, TargetSlot = order == 1 ? -1 : slot };
        CloseMenu();
        CenterOn(source);
    }
}
