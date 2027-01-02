namespace Memoria.Battle;

internal static class NativeBattleTargetReplacement
{
    internal static ushort FindShiftedMask(ushort selected, ushort eligibleSide)
    {
        // Original target replacement probes all selected slots forward before any backward probe.
        for (int shift = 1; shift <= 8; shift++)
        {
            ushort shifted = unchecked((ushort)(selected << shift));
            if ((shifted & eligibleSide) != 0)
            {
                return shifted;
            }
        }
        for (int shift = 1; shift <= 8; shift++)
        {
            ushort shifted = (ushort)(selected >> shift);
            if ((shifted & eligibleSide) != 0)
            {
                return shifted;
            }
        }
        return 0;
    }
}
