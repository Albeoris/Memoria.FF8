using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>The eight native AI local DWORDs in each of the seven physical battle rows.</summary>
public sealed record NativeBattleAiLocalMemory([property: JsonRequired] ImmutableArray<ImmutableArray<uint?>> Rows)
{
    public const int WordCount = 8;

    public static NativeBattleAiLocalMemory FromColdLoader(Func<uint, int, byte[]> read)
    {
        return new(Enumerable.Range(0, NativeBattleSlots.Count).Select(slot =>
        {
            byte[] row = read(checked(0x1D27B34u + (uint)slot * 208), WordCount * sizeof(uint));
            return Enumerable.Range(0, WordCount).Select(index => (uint?)BinaryPrimitives.ReadUInt32LittleEndian(row.AsSpan(index * sizeof(uint)))).ToImmutableArray();
        }).ToImmutableArray());
    }

    internal static NativeBattleAiLocalMemory Unknown()
    {
        return new(Enumerable.Range(0, NativeBattleSlots.Count).Select(slot => ImmutableArray.CreateRange(new uint?[WordCount])).ToImmutableArray());
    }

    public void Validate()
    {
        if (Rows.IsDefault || Rows.Length != NativeBattleSlots.Count || Rows.Any(row => row.IsDefault || row.Length != WordCount))
        {
            throw new InvalidDataException("Native AI locals require seven physical rows of eight DWORDs.");
        }
    }

    internal NativeBattleAiLocalMemory Observe(int slot, ImmutableArray<uint?> row)
    {
        return this with { Rows = Rows.SetItem(slot, row) };
    }
}
