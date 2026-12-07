using System.Buffers.Binary;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

internal static class NativeKernelDirectory
{
    public const int MagicRecordSize = 60;

    public static int[] Read(ReadOnlySpan<byte> kernel)
    {
        const int sectionCount = 56;
        const int headerSize = 4 + sectionCount * 4;
        if (kernel.Length < headerSize || BinaryPrimitives.ReadInt32LittleEndian(kernel) != sectionCount)
        {
            throw new InvalidDataException("Native kernel resources require a complete fifty-six-section directory.");
        }
        int[] sections = new int[sectionCount + 1];
        int previous = headerSize;
        for (int index = 0; index < sectionCount; index++)
        {
            int offset = BinaryPrimitives.ReadInt32LittleEndian(kernel[(4 + index * 4)..]);
            if (offset < previous || offset > kernel.Length)
            {
                throw new InvalidDataException("Native kernel section offsets must remain ordered within their resource.");
            }
            sections[index] = offset;
            previous = offset;
        }
        sections[sectionCount] = kernel.Length;
        return sections;
    }

    public static ReadOnlySpan<byte> ReadRecords(ReadOnlySpan<byte> kernel, int[] sections, int index, int recordSize, int minimumCount, int maximumCount)
    {
        int length = sections[index + 1] - sections[index];
        int count = length / recordSize;
        if (length % recordSize != 0 || count < minimumCount || count > maximumCount)
        {
            throw new InvalidDataException($"Native kernel section {index} requires {minimumCount}–{maximumCount} complete {recordSize}-byte records.");
        }
        return kernel.Slice(sections[index], length);
    }

    public static ReadOnlySpan<byte> ReadMagic(ReadOnlySpan<byte> kernel, int[] sections)
    {
        return ReadRecords(kernel, sections, 1, MagicRecordSize, NativeMagicStock.OriginalKernelRecordCount, NativeMagicStock.MaximumKernelRecordCount);
    }

    public static NativeAbilityLayout ReadAbilityLayout(ReadOnlySpan<byte> kernel, int[] sections)
    {
        int[] counts = new int[7];
        for (int group = 0; group < counts.Length; group++)
        {
            counts[group] = ReadRecords(kernel, sections, group + 11, 8, 0, NativeAbilityLayout.MaximumCount).Length / 8;
        }
        NativeAbilityLayout layout = new(counts[0], counts[1], counts[2], counts[3], counts[4], counts[5], counts[6]);
        layout.Validate();
        return layout;
    }
}
