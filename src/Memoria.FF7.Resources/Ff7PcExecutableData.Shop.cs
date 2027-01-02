using System.Buffers.Binary;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    internal static (byte[] Definitions, uint[] Prices, byte[] MateriaClasses, ushort[] ItemNameRanks) LoadShopData(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        byte[] definitions = image.ReadVirtual(0x923418, 80 * 84);
        byte[] encodedPrices = image.ReadVirtual(0x924E58, (384 + 96) * 4);
        uint[] prices = new uint[480];
        for (int index = 0; index < prices.Length; index++)
        {
            prices[index] = BinaryPrimitives.ReadUInt32LittleEndian(encodedPrices.AsSpan(index * 4));
        }
        ushort[] itemNameRanks = new ushort[320];
        byte[] encodedRanks = image.ReadVirtual(0x921548, itemNameRanks.Length * 2);
        for (int id = 0; id < itemNameRanks.Length; id++)
        {
            itemNameRanks[id] = BinaryPrimitives.ReadUInt16LittleEndian(encodedRanks.AsSpan(id * 2));
        }
        byte[] indices = image.ReadVirtual(0x91ABF8, 16);
        byte[] classes = image.ReadVirtual(0x91ABF0, indices.Max() + 1);
        return (definitions, prices, indices.Select(index => classes[index]).ToArray(), itemNameRanks);
    }
}
