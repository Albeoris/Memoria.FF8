using System.Buffers.Binary;
using System.Globalization;
using Albeoris.Games.FF8.TextEncoding;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

internal static class NativeTripleTriadClockText
{
    internal const int RowCount = 29;
    private const int ClockLabel = 26;
    private const int IncrementUnit = 27;

    internal static string? Format(StaticTextResource? table, TripleTriadClockSetup clock)
    {
        if (table is null)
        {
            return null;
        }
        Validate(table);
        string label = table.Texts[ClockLabel];
        if (label.StartsWith("{Line}", StringComparison.Ordinal))
        {
            label = label[6..];
        }
        if (label.Length == 0)
        {
            return null;
        }
        string initial = clock.InitialSeconds.ToString(CultureInfo.InvariantCulture);
        return clock.IncrementSeconds == 0 ? label + initial : label + initial + " +" + clock.IncrementSeconds.ToString(CultureInfo.InvariantCulture) + table.Texts[IncrementUnit];
    }

    internal static int[] FindOtherChangedRows(StaticTextResource table, ResourceService resources)
    {
        Validate(table);
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(resources);
        uint pointer = BinaryPrimitives.ReadUInt32LittleEndian(memory.Read(0xB96968, 4));
        byte[] source = memory.Read(pointer, 1024);
        FF8Encoding encoding = FF8Encoding.CreateEuropean(FF8TextLanguages.Parse(resources.Source.Language));
        if (BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(2)) != RowCount * 4)
        {
            throw new InvalidDataException("The selected game has a different native Triple Triad text table.");
        }
        List<int> changed = [];
        for (int index = 0; index < RowCount; index++)
        {
            if (index is ClockLabel or IncrementUnit)
            {
                continue;
            }
            int offset = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(2 + 4 * index));
            int end = offset >= RowCount * 4 && offset < source.Length ? Array.IndexOf(source, (byte)0, offset) : -1;
            if (end < 0)
            {
                throw new InvalidDataException("A native Triple Triad text row leaves its original bank.");
            }
            if (table.Texts[index] != encoding.GetString(source, offset, end - offset))
            {
                changed.Add(index);
            }
        }
        return changed.ToArray();
    }

    private static void Validate(StaticTextResource table)
    {
        if (table.Key != StaticTextResource.CardTexts || table.Texts.IsDefault || table.Texts.Length != RowCount)
        {
            throw new InvalidDataException("Triple Triad clock text requires its 29-row native table.");
        }
    }
}
