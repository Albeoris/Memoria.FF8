namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    internal BattleGuestCommand? PerformingGuestCommand => _currentCommand is { } command ? GuestCommand(command) : null;

    internal int? GuestChargeFrame(int slot) => _charging is { } charge && charge.Order.Slot == slot ? charge.Elapsed : null;
}
