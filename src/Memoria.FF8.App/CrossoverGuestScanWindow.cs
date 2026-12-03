using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal enum CrossoverGuestScanPhase
{
    Pending,
    Opened,
    Dismissed
}

internal sealed record CrossoverGuestScanWindow(Ff7TargetScan Target, CrossoverGuestScanPhase Phase = CrossoverGuestScanPhase.Pending, double Yaw = 0, double Pitch = 0, double IdleDelay = 0)
{
    internal static double ManualRotationDelay => NativeBattleScanViewer.ManualRotationTimeout / BattlePresentationTiming.CallbacksPerSecond;

    internal void Validate(Ff7BattleSession host)
    {
        if (Target is null || Target.Tick < 0 || Target.Tick > host.Tick || Target.Slot is < 4 or > 9 || Target.MaximumHp == 0 || Target.Hp > Target.MaximumHp ||
            Target.ElementResistances.IsDefault || Target.ElementResistances.Length != 9 || !Enum.IsDefined(Phase) ||
            !double.IsFinite(Yaw) || Math.Abs(Yaw) >= Math.Tau || !double.IsFinite(Pitch) || Math.Abs(Pitch) >= Math.Tau ||
            !double.IsFinite(IdleDelay) || IdleDelay < 0 || IdleDelay > ManualRotationDelay ||
            Phase == CrossoverGuestScanPhase.Pending && (Yaw != 0 || Pitch != 0 || IdleDelay != 0) ||
            !host.Actors.Any(actor => actor.Actor.Slot == Target.Slot && actor.Identity == Target.EnemyId))
        {
            throw new InvalidDataException("A saved guest Scan window requires its observed enemy and valid viewer state.");
        }
    }
}
