using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using InputFrame = Memoria.FF8.Runtime.InputFrame;

namespace Memoria.FF8;

/// <summary>Ending input is sampled even though the completed campaign no longer ticks.</summary>
internal sealed class Ff9Blackjack(Ff9Resources resources)
{
    private readonly Ff9GameInput controls = new();
    private readonly FixedStepClock clock = new();
    private int previous;
    private int matched;
    private long chips = BlackjackTable.InitialChips;
    private double repeat;
    private int heldBet;
    private int[]? sequence;

    internal BlackjackTable? Table { get; private set; }
    internal int BetIndex { get; private set; } = 1;
    internal BlackjackMove Move { get; private set; }

    internal bool Update(InputFrame input, ushort buttons, bool pause, TimeSpan elapsed)
    {
        controls.Sample(input, buttons);
        int down = controls.Take().Buttons;
        int pressed = down & ~previous;
        previous = down;
        if (Table == null)
        {
            if (pressed == 0 && !pause)
            {
                return false;
            }
            sequence ??= resources.EndingControls.Select(Button).ToArray();
            if (matched < sequence.Length && pressed != 0)
            {
                matched = pressed == sequence[matched] ? matched + 1 : 0;
            }
            if (!pause)
            {
                return matched != 0;
            }
            bool ready = matched == sequence.Length;
            matched = 0;
            if (ready)
            {
                Table = new BlackjackTable(chips);
                clock.Reset();
                heldBet = 0;
                BetIndex = 1;
                Move = BlackjackMove.Stand;
            }
            return ready;
        }

        BlackjackTable game = Table;
        if ((pressed & Ff9Session.CancelButton) == 0)
        {
            if (game.Phase == BlackjackPhase.Wager)
            {
                Bet(game, input.MenuHorizontal, down, pressed, elapsed);
            }
            else if (game.Phase == BlackjackPhase.Player)
            {
                SelectMove(game, input.MenuHorizontal, input.MenuVertical, pressed);
            }
            clock.Accumulate(elapsed);
            while (clock.TryStep(60))
            {
                game.Tick();
            }
            if (game.Phase != BlackjackPhase.Finished)
            {
                return true;
            }
        }
        chips = game.Chips;
        Table = null;
        return true;
    }

    private void Bet(BlackjackTable game, int horizontal, int down, int pressed, TimeSpan elapsed)
    {
        BetIndex = Math.Clamp(BetIndex + Math.Sign(horizontal), 0, 2);
        if (BetIndex == 1 && (pressed & Ff9Session.ConfirmButton) != 0)
        {
            game.Deal();
            heldBet = 0;
            Move = BlackjackMove.Stand;
            return;
        }
        int change = (down & 0x400) != 0 ? -1 : (down & 0x800) != 0 ? 1 : (down & Ff9Session.ConfirmButton) != 0 ? BetIndex - 1 : 0;
        if (change != 0 && heldBet != change)
        {
            game.AdjustWager(change);
            repeat = 0.276;
        }
        else if (change != 0)
        {
            repeat -= elapsed.TotalSeconds;
            if (repeat <= 0)
            {
                game.AdjustWager(change);
                repeat = 0.115;
            }
        }
        heldBet = change;
    }

    private void SelectMove(BlackjackTable game, int horizontal, int vertical, int pressed)
    {
        int column = Math.Clamp((int)Move % 2 + Math.Sign(horizontal), 0, 1);
        int row = Math.Clamp((int)Move / 2 + Math.Sign(vertical), 0, 1);
        Move = (BlackjackMove)(row * 2 + column);
        if (Move == BlackjackMove.Split && !game.CanSplit || Move == BlackjackMove.Double && !game.CanDouble)
        {
            Move = game.CanDouble ? BlackjackMove.Double : (BlackjackMove)column;
        }
        if ((pressed & Ff9Session.ConfirmButton) != 0)
        {
            game.Play(Move);
            Move = BlackjackMove.Stand;
        }
    }

    private static int Button(string name) => name switch
    {
        "Confirm" => Ff9Session.ConfirmButton,
        "Cancel" => Ff9Session.CancelButton,
        "Menu" => Ff9Session.MenuButton,
        "Special" => Ff9Session.SpecialButton,
        "Select" => Ff9Session.SelectButton,
        "Up" => 0x10,
        "Right" => 0x20,
        "Down" => 0x40,
        "Left" => 0x80,
        "LeftTrigger" => 0x100,
        "RightTrigger" => 0x200,
        "LeftBumper" => 0x400,
        "RightBumper" => 0x800,
        _ => throw new InvalidDataException($"Unsupported ending input '{name}'.")
    };
}
