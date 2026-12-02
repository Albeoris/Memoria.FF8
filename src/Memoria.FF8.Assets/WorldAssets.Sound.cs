using System.Buffers.Binary;

namespace Memoria.FF8.Assets;

public sealed partial class WorldAssets
{
    public (uint Id, uint Operation, uint Pan, uint Volume) ReadWorldDrawPointSound(bool acquire)
    {
        return ReadWorldDirectSound(acquire ? 11 : 10);
    }

    public (uint Id, uint Mask, uint Pan, uint Volume) ReadWorldFootstepSound(int slot)
    {
        if (slot is not (0 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }
        return ReadWorldDirectSound(slot);
    }

    private (uint Id, uint Mask, uint Pan, uint Volume) ReadWorldDirectSound(int slot)
    {
        ReadOnlySpan<byte> entry = NativeWorldMemory.Read(0xC75F18u + (uint)slot * 20, 18);
        if (BinaryPrimitives.ReadUInt32LittleEndian(entry) != 0)
        {
            throw new InvalidDataException("World sound slot requires a direct effect selector.");
        }
        return (BinaryPrimitives.ReadUInt16LittleEndian(entry[16..]), BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]), BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]), BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]));
    }
}
