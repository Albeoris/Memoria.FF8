namespace Memoria.FF8.Runtime;

/// <summary>FF8_EN CRT thread random DWORD:560565 initializes1 and55CBD2 advances it.</summary>
public sealed record NativeCrtRandomState(uint Seed)
{
    public static NativeCrtRandomState FromColdProcess()
    {
        return new(1);
    }

    public NativeCrtRandomState Draw(out ushort value)
    {
        uint seed = Advance(Seed);
        value = (ushort)((seed >> 16) & 0x7FFF);
        return new(seed);
    }

    private static uint Advance(uint seed) => unchecked(214013 * seed + 2531011);

    // Bits 16..23 supply the first roll. The second depends only on those bits and the lower word.
    internal static void CountFollowingBytes(byte maximumFirst, Span<int> counts)
    {
        Span<int> offsets = stackalloc int[256];
        offsets.Clear();
        for (uint low = 0; low <= ushort.MaxValue; low++)
        {
            offsets[unchecked((byte)(Advance(low) >> 16))]++;
        }
        for (uint first = 0; first <= maximumFirst; first++)
        {
            uint shift = unchecked(Advance(first << 16) - Advance(0)) >> 16;
            for (int offset = 0; offset < offsets.Length; offset++)
            {
                counts[unchecked((byte)(shift + offset))] += offsets[offset];
            }
        }
    }

    internal NativeCrtRandomState DrawLowByte(out byte value)
    {
        NativeCrtRandomState next = Draw(out ushort result);
        value = unchecked((byte)result);
        return next;
    }
}
