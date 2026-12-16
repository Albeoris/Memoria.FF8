namespace Memoria.FF8.Runtime;

internal static class NativeBattleGlobalRange
{
    internal static bool Contains(ReadOnlySpan<(uint Address, int Length)> ranges, uint address, int length)
    {
        if (length < 0)
        {
            return false;
        }
        ulong end = (ulong)address + (uint)length;
        foreach ((uint start, int size) in ranges)
        {
            if (address >= start && end <= (ulong)start + (uint)size)
            {
                return true;
            }
        }
        return false;
    }
}
