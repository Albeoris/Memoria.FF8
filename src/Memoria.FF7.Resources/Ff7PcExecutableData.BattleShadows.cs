using System.Buffers.Binary;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static float LoadBattleShadowGroundHeight(Ff7Installation installation, int locationId)
    {
        return LoadBattleGroundDepthEnabled(installation, locationId) ? -10 : -4;
    }

    public static bool LoadBattleGroundDepthEnabled(Ff7Installation installation, int locationId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(locationId);
        Ff7PcExecutableImage image = GetNativeImage(installation);
        byte[] initialization = image.ReadVirtual(0x5E352E, 14 * 7);
        uint selected = checked(0xC3F680u + (uint)locationId);
        bool enabled = false;
        for (int offset = 0; offset < initialization.Length; offset += 7)
        {
            if (initialization[offset] != 0xC6 || initialization[offset + 1] != 5 || initialization[offset + 6] != 1)
            {
                throw new InvalidDataException("FFVII battle ground initialization differs from its supported native profile.");
            }
            enabled |= BinaryPrimitives.ReadUInt32LittleEndian(initialization.AsSpan(offset + 2)) == selected;
        }
        return enabled;
    }
}
