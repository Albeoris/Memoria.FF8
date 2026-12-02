using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>Enemy categories projected from the selected monster information row.</summary>
[Flags]
public enum NativeEnemyType
{
    None = 0,
    Demon = 1,
    Beast = 2,
    Dragon = 4,
    Mechanical = 8,
    Humanoid = 16
}

internal static class NativeEnemyTypeProjection
{
    private static readonly ImmutableArray<(NativeEnemyType Type, int Label)> ScanLabels =
        [(NativeEnemyType.Demon, 0x59), (NativeEnemyType.Beast, 0x58), (NativeEnemyType.Dragon, 0x5F), (NativeEnemyType.Mechanical, 0x7C), (NativeEnemyType.Humanoid, 0x7B)];

    public static NativeEnemyType Read(byte informationFlags)
    {
        NativeEnemyType type = NativeEnemyType.None;
        if ((informationFlags & 0x10) != 0)
        {
            type |= NativeEnemyType.Demon;
        }
        if ((informationFlags & 0x08) != 0)
        {
            type |= NativeEnemyType.Dragon;
        }
        else if ((informationFlags & 0x20) != 0)
        {
            type |= NativeEnemyType.Beast;
        }
        if ((informationFlags & 0x80) != 0)
        {
            type |= NativeEnemyType.Mechanical;
        }
        if ((informationFlags & 0x40) != 0)
        {
            type |= NativeEnemyType.Humanoid;
        }
        return type;
    }

    public static uint RemoveReassignedStartupStatuses(uint statuses, byte informationFlags)
    {
        // These three DAT bits no longer produce innate Reflect, Protect or Shell.
        uint reassigned = (uint)(((informationFlags & 0x20) << 2) | (informationFlags & 0x40) | ((informationFlags & 0x80) >> 2));
        return statuses & ~reassigned;
    }

    public static int? ScanLabel(byte informationFlags, bool suffix)
    {
        NativeEnemyType value = Read(informationFlags);
        int? label = null;
        foreach ((NativeEnemyType type, int textId) in ScanLabels)
        {
            if ((value & type) == 0)
            {
                continue;
            }
            label = textId;
            if (!suffix)
            {
                break;
            }
        }
        return label;
    }
}
