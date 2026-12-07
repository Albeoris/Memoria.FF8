using System.Collections.Immutable;
using Memoria.FF8.Runtime;
using Albeoris.Games.FF8.MngrpBin.Abstractions;

namespace Memoria.FF8.Assets;

public static class NativeMagicMenuTables
{
    public static MngrpStringTable ReadSortText(MngrpStringTableGroupSection group, ImmutableArray<ImmutableArray<byte>> orders)
    {
        MngrpStringTable text = group.Tables.ElementAtOrDefault(8) ?? throw new InvalidDataException("Missing Magic rearrangement text.");
        for (int row = 0; row < orders.Length; row++)
        {
            int ordinal = 30 + 2 * row;
            if (!orders[row].IsEmpty && (ordinal + 1 >= text.Entries.Count || string.IsNullOrEmpty(text[ordinal]) || string.IsNullOrEmpty(text[ordinal + 1])))
            {
                throw new InvalidDataException($"Magic rearrangement row {row} has no selected label or description.");
            }
        }
        return text;
    }

    public static ImmutableArray<ImmutableArray<byte>> ReadSortOrders(ReadOnlySpan<byte> bytes)
    {
        const int rowSize = 64;
        const int rowCount = 7;
        if (bytes.Length != rowSize * rowCount)
        {
            throw new InvalidDataException("Magic sort data requires seven 64-byte rows.");
        }
        ImmutableArray<ImmutableArray<byte>>.Builder orders = ImmutableArray.CreateBuilder<ImmutableArray<byte>>(rowCount);
        for (int row = 0; row < rowCount; row++)
        {
            ReadOnlySpan<byte> record = bytes.Slice(row * rowSize, rowSize);
            int terminator = record.IndexOf((byte)0);
            ReadOnlySpan<byte> entries = terminator < 0 ? record : record[..terminator];
            ulong seen = 0;
            foreach (byte spell in entries)
            {
                if (spell > NativeMagicStock.MaximumSpellId || (seen & (1UL << spell)) != 0)
                {
                    throw new InvalidDataException($"Magic sort row {row} has an invalid or repeated spell ID ({spell}).");
                }
                seen |= 1UL << spell;
            }
            orders.Add(ImmutableArray.Create(entries));
        }
        return orders.MoveToImmutable();
    }

    public static ImmutableArray<byte> ReadFieldCastFlags(ReadOnlySpan<byte> bytes)
    {
        const int rowSize = 4;
        int rowCount = bytes.Length / rowSize;
        if (bytes.Length % rowSize != 0 || rowCount is < NativeMagicStock.OriginalKernelRecordCount or > NativeMagicStock.MaximumSpellId + 1)
        {
            throw new InvalidDataException("Field spell data requires 57–64 complete four-byte rows.");
        }
        ImmutableArray<byte>.Builder flags = ImmutableArray.CreateBuilder<byte>(rowCount);
        for (int spell = 0; spell < rowCount; spell++)
        {
            flags.Add((byte)(bytes[spell * rowSize] & 1));
        }
        return flags.MoveToImmutable();
    }
}
