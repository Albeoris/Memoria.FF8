using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using Albeoris.Games.FF8.MngrpBin.Abstractions;

namespace Albeoris.Games.FF8.MngrpBin.Internal;

/// <summary>Resolves nested table and text pointers within their complete parent group.</summary>
internal static class MngrpStringTableGroupCodec
{
    private sealed record OriginalLayout(Byte[] Body, Byte[] State);
    private static readonly ConditionalWeakTable<MngrpStringTableGroupSection, OriginalLayout> OriginalLayouts = new();

    public static MngrpStringTableGroupSection Read(Int32 slotIndex, ReadOnlySpan<Byte> body, Encoding encoding, IReadOnlyDictionary<Int32, MngrpNestedStringTableDescriptor> layouts)
    {
        if (body.Length < 2)
        {
            throw new InvalidDataException("A string table group has no complete count word.");
        }
        UInt16 count = BinaryPrimitives.ReadUInt16LittleEndian(body);
        Int32 headerLength = 2 + count * 2;
        if (headerLength > body.Length)
        {
            throw new InvalidDataException($"A string table group declares {count} tables but is only {body.Length} bytes long.");
        }
        Int32[] offsets = new Int32[count];
        for (Int32 index = 0; index < count; index++)
        {
            offsets[index] = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(2 + index * 2, 2));
            if (offsets[index] != 0 && (offsets[index] < headerLength || offsets[index] >= body.Length))
            {
                throw new InvalidDataException($"Nested table {index} has offset {offsets[index]} outside its parent resource.");
            }
        }
        Int32[] physicalOffsets = offsets.Where(offset => offset != 0).Distinct().Order().ToArray();
        Int32 bodyLength = body.Length;
        Dictionary<Int32, Int32> ends = physicalOffsets.Select((offset, index) => (offset, end: index + 1 < physicalOffsets.Length ? physicalOffsets[index + 1] : bodyLength)).ToDictionary(item => item.offset, item => item.end);
        MngrpStringTableGroupSection section = new(slotIndex);
        section.LeadingBytes = physicalOffsets.Length > 0 ? body[headerLength..physicalOffsets[0]].ToArray() : MngrpFormat.TrimTrailingZeros(body[headerLength..]).ToArray();
        for (Int32 index = 0; index < offsets.Length; index++)
        {
            Int32 offset = offsets[index];
            if (offset == 0)
            {
                section.Tables.Add(null);
                continue;
            }
            Int32 length = ends[offset] - offset;
            MngrpNestedStringTableDescriptor? layout = layouts.GetValueOrDefault(index);
            if (layout is not null)
            {
                Int32 preceding = Array.BinarySearch(physicalOffsets, offset) - 1;
                if (preceding < 0 || !HasOverlappingString(body, physicalOffsets[preceding], offset, layout))
                {
                    layout = null;
                }
            }
            section.Tables.Add(MngrpStringTableCodec.Read(body[offset..], encoding, trimLastEntry: ends[offset] == body.Length, storageLength: length, nativeEntryCount: layout?.NativeEntryCount, reservedLeadingEntries: layout?.ReservedLeadingEntries ?? 0));
        }
        OriginalLayouts.Add(section, new OriginalLayout(body.ToArray(), State(section, encoding)));
        return section;
    }

    private static Boolean HasOverlappingString(ReadOnlySpan<Byte> group, Int32 previousOffset, Int32 offset, MngrpNestedStringTableDescriptor layout)
    {
        // A preceding table can own a string crossing into storage occupied by
        // the next table's count and vacant leading ordinal pointers.
        Int32 precedingLength = offset - previousOffset;
        Int32 reservedEnd = offset + 2 + 2 * layout.ReservedLeadingEntries;
        if (precedingLength < 2 || reservedEnd >= group.Length || offset > group.Length - (2 + 2 * layout.NativeEntryCount))
        {
            return false;
        }
        ReadOnlySpan<Byte> preceding = group.Slice(previousOffset, precedingLength);
        Int32 headerLength = 2 + 2 * BinaryPrimitives.ReadUInt16LittleEndian(preceding);
        if (headerLength > preceding.Length)
        {
            return false;
        }
        for (Int32 pointer = 2; pointer < headerLength; pointer += 2)
        {
            Int32 title = BinaryPrimitives.ReadUInt16LittleEndian(preceding[pointer..]);
            if (title < headerLength || title >= precedingLength)
            {
                continue;
            }
            Int32 start = previousOffset + title;
            Int32 terminator = group[start..(reservedEnd + 1)].IndexOf((Byte)0);
            if (terminator >= offset - start)
            {
                return true;
            }
        }
        return false;
    }

    public static void Write(MngrpStringTableGroupSection section, Encoding encoding, MngrpByteWriter writer)
    {
        if (OriginalLayouts.TryGetValue(section, out OriginalLayout? original) && State(section, encoding).AsSpan().SequenceEqual(original.State))
        {
            writer.WriteBytes(original.Body);
            return;
        }
        List<MngrpStringTable?> tables = section.Tables;
        Byte[][] serializedTables = new Byte[tables.Count][];
        for (Int32 index = 0; index < tables.Count; index++)
        {
            if (tables[index] is not MngrpStringTable table)
            {
                serializedTables[index] = [];
                continue;
            }
            MngrpByteWriter tableWriter = new();
            // Rebuild all parent-relative text references when any table changes.
            MngrpStringTableCodec.Write(table, encoding, tableWriter, preserveLayout: false);
            serializedTables[index] = tableWriter.ToArray();
        }
        writer.WriteUInt16(MngrpFormat.ToUInt16(tables.Count, "nested table count"));
        Int32 position = 2 + tables.Count * 2 + section.LeadingBytes.Length;
        for (Int32 index = 0; index < tables.Count; index++)
        {
            if (tables[index] is null)
            {
                writer.WriteUInt16(0);
                continue;
            }
            writer.WriteUInt16(MngrpFormat.ToUInt16(position, "nested table offset"));
            position += serializedTables[index].Length;
        }
        writer.WriteBytes(section.LeadingBytes);
        foreach (Byte[] serializedTable in serializedTables)
        {
            writer.WriteBytes(serializedTable);
        }
    }

    private static Byte[] State(MngrpStringTableGroupSection section, Encoding encoding)
    {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream, Encoding.UTF8, true);
        writer.Write(section.Tables.Count);
        writer.Write(section.LeadingBytes.Length);
        writer.Write(section.LeadingBytes);
        foreach (MngrpStringTable? table in section.Tables)
        {
            writer.Write(table is not null);
            if (table is not null)
            {
                Byte[] state = MngrpStringTableCodec.State(table, encoding);
                writer.Write(state.Length);
                writer.Write(state);
            }
        }
        return stream.ToArray();
    }
}
