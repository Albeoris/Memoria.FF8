using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

internal static class NativeBattleEffectStaticFronts
{
    public static byte[] Read(ImmutableDictionary<uint, ImmutableArray<byte>> fronts, uint address, int length, string context)
    {
        foreach ((uint start, ImmutableArray<byte> bytes) in fronts)
        {
            if (length >= 0 && address >= start && (ulong)address + (uint)length <= (ulong)start + (uint)bytes.Length)
            {
                return bytes.AsSpan(checked((int)(address - start)), length).ToArray();
            }
        }
        throw new NotSupportedException($"{context} static range 0x{address:X8}/{length} is unsupported.");
    }
}
