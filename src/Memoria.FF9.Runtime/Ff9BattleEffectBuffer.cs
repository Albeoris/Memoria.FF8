using System.Runtime.InteropServices;

namespace Memoria.FF9.Runtime;

/// <summary>Checks the full ABI span before a managed copy. A primitive walk may reuse one mapped region until the next render update.</summary>
internal struct Ff9BattleEffectBuffer
{
    private nuint start;
    private nuint end;

    public void Read(nint address, int bytes)
    {
        nuint first = (nuint)address;
        if (first < start || first >= end || (nuint)bytes > end - first)
        {
            this = Require(address, bytes);
        }
    }

    public static Ff9BattleEffectBuffer Require(nint address, int bytes, bool write = false)
    {
        nuint first = (nuint)address;
        if (first == 0 || bytes <= 0 || first > nuint.MaxValue - (nuint)bytes)
        {
            throw new InvalidDataException("Invalid native battle effect buffer.");
        }
        nuint limit = first + (nuint)bytes;
        if (!OperatingSystem.IsWindows())
        {
            // The installed plug-in is Windows-only. Other platforms use caller-owned test buffers.
            return new Ff9BattleEffectBuffer { start = first, end = limit };
        }

        nuint current = first;
        nuint origin = first;
        while (current < limit)
        {
            if (VirtualQuery((nint)current, out Region region, (nuint)Marshal.SizeOf<Region>()) == 0 ||
                region.State != 0x1000 || (region.Protection & 0x100) != 0 ||
                !Accessible(region.Protection & 0xff, write) || region.Base > current ||
                region.Bytes > nuint.MaxValue - region.Base || region.Base + region.Bytes <= current)
            {
                throw new InvalidDataException($"The native battle effect buffer does not permit a {(write ? "write" : "read")} of {bytes} bytes.");
            }
            if (current == first)
            {
                origin = region.Base;
            }
            current = region.Base + region.Bytes;
        }
        return new Ff9BattleEffectBuffer { start = origin, end = current };
    }

    private static bool Accessible(uint protection, bool write)
    {
        // Read/write and copy-on-write data, or read-only data and executable pages with read access.
        return protection is 0x04 or 0x08 || !write && protection is 0x02 or 0x20 or 0x40 or 0x80;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Region
    {
        internal nuint Base;
        internal nuint Allocation;
        internal uint AllocationProtection;
        internal nuint Bytes;
        internal uint State;
        internal uint Protection;
        internal uint Type;
    }

    [DllImport("kernel32")]
    private static extern nuint VirtualQuery(nint address, out Region region, nuint length);
}
