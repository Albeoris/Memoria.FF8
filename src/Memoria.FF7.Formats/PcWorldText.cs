using System.Buffers.Binary;

namespace Memoria.FF7.Formats;

public static class PcWorldText
{
    public static IReadOnlyList<ReadOnlyMemory<byte>> Read(byte[] data, bool japaneseText)
    {
        if (data.Length < 2)
        {
            throw new InvalidDataException("FFVII world text table is truncated.");
        }
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data);
        if (count > (data.Length - 2) / 2)
        {
            throw new InvalidDataException("FFVII world text count exceeds its table.");
        }
        ReadOnlyMemory<byte>[] texts = new ReadOnlyMemory<byte>[count];
        for (int i = 0; i < count; i++)
        {
            int offset = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(2 + i * 2));
            if (offset < 2 + count * 2 || offset >= data.Length)
            {
                throw new InvalidDataException("FFVII world text offset is outside its string data.");
            }
            int length = FieldText.FindTerminatedLength(data.AsSpan(offset), japaneseText);
            texts[i] = data.AsMemory(offset, length + 1);
        }
        return texts;
    }
}
