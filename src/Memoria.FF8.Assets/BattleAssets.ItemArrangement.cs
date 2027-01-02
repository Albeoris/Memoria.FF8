using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class BattleAssets
{
    public static ImmutableArray<byte> ReadExtendedBattleItemIds(ReadOnlySpan<byte> kernel)
    {
        const int rowSize = 24;
        const int firstExtra = NativeEconomy.ItemSlotCount + 1;
        const int original = NativeShopDefinitionReader.FirstFieldItemId;
        ReadOnlySpan<byte> rows = NativeKernelDirectory.ReadRecords(kernel, NativeKernelDirectory.Read(kernel), 7, rowSize, original, original + byte.MaxValue - firstExtra);
        var ids = ImmutableArray.CreateBuilder<byte>();
        for (int index = original; index < rows.Length / rowSize; index++)
        {
            if (IsDefinedBattleItem(rows.Slice(index * rowSize, rowSize)))
            {
                ids.Add(checked((byte)(firstExtra + index - original)));
            }
        }
        return ids.ToImmutable();
    }

    internal static bool IsDefinedBattleItem(ReadOnlySpan<byte> record) => record[4..].IndexOfAnyExcept((byte)0) >= 0;
}
