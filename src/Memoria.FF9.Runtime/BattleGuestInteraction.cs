namespace Memoria.FF9.Runtime;

/// <summary>One input window between a paid command and its first impact.</summary>
public interface IBattleGuestInteraction
{
    string Name { get; }
    string Value { get; }
    bool AcceptsInput { get; }
    bool Warning { get; }
    bool RequiresMenu => false;
    bool Advance(int held, int pressed);
    BattleGuestCommand Resolve(BattleGuestCommand command) => command;
}

/// <summary>Source selection can yield a different action, including its own target policy and follow-ups.</summary>
public interface IBattleGuestSelectionWindow : IBattleGuestInteraction
{
    BattleGuestCommand? Selected { get; }
}

public interface IBattleGuestChoice : IBattleGuestSelectionWindow
{
    bool CanCycle { get; }
}

public interface IBattleGuestSeries : IBattleGuestSelectionWindow
{
    bool Resume(BattleGuestSelection context);
    void AdvanceDuringContact(int held, int pressed)
    {
    }
}

public sealed partial class Ff9Battle
{
    private sealed record InteractionWindow(IBattleGuestInteraction Input, Command Order, int Program, BattleReflection? Reflection);

    private InteractionWindow? _interaction;
    public IBattleGuestInteraction? Interaction => _interaction?.Input;
    public IBattleGuestSeries? ActiveSeries => Interaction as IBattleGuestSeries ?? _guestCast?.Series;

    private void StartContact(Command command, BattleUnit actor, int program, BattleReflection? reflection, bool first)
    {
        if (first && _guestCast?.Current.BeginInteraction?.Invoke() is { } input)
        {
            _interaction = new InteractionWindow(input, command, program, reflection);
            return;
        }
        StartPerformance(command, actor, program, reflection);
    }

    private bool TickGuestInteraction(FieldInput input)
    {
        if (_interaction is not { } window)
        {
            if (Performance != null && _guestCast?.Series is { } series)
            {
                series.AdvanceDuringContact(input.Buttons, input.Buttons & ~_previousButtons);
            }
            return false;
        }
        int pressed = input.Buttons & ~_previousButtons;
        _previousButtons = input.Buttons;
        _previousX = Math.Sign(input.X);
        _progress.TickTimer(Ff9Session.FieldTicksPerBattleTick);
        if (window.Input.Advance(input.Buttons, pressed))
        {
            _interaction = null;
            GuestCast cast = _guestCast ?? throw new InvalidOperationException("The selected command must own its input window.");
            if (window.Input is IBattleGuestSelectionWindow choice)
            {
                if (choice.Selected is { } selected)
                {
                    _currentCommand = window.Order;
                    cast.Series = choice as IBattleGuestSeries;
                    cast.Next = _ => selected;
                    if (ContinueGuestCast())
                    {
                        return true;
                    }
                }
                bool executed = cast.Series != null;
                if (executed && _guestCast != null)
                {
                    cast.Command.Completed?.Invoke();
                }
                _guestCast = null;
                _currentCommand = null;
                FinishWithoutPerformance(window.Order, Unit(window.Order.Slot), executed);
                return true;
            }
            cast.Current = window.Input.Resolve(cast.Current);
            cast.Next = cast.Current.NextContact;
            StartPerformance(window.Order, Unit(window.Order.Slot), window.Program, window.Reflection);
        }
        return true;
    }
}
