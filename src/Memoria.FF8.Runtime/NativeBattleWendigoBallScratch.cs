using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

internal static class NativeBattleWendigoBallScratch
{
    internal const int RowLength = 20;

    internal static int OwnedLength(uint address, uint descriptor, ImmutableArray<NativeBattleEffectTaskPool> pools)
    {
        if (descriptor <= address || pools.IsDefault)
        {
            throw new InvalidDataException("Native ball vertex workspace requires its following descriptor and current module pool owners.");
        }
        uint end = descriptor;
        foreach (NativeBattleEffectTaskPool pool in pools)
        {
            if (pool.DescriptorAddress >= address && pool.DescriptorAddress < end)
            {
                end = pool.DescriptorAddress;
            }
            if (pool.BankAddress >= address && pool.BankAddress < end)
            {
                end = pool.BankAddress;
            }
        }
        if (end == address)
        {
            throw new InvalidDataException("Native ball vertex workspace aliases a retained pool owner.");
        }
        return checked((int)(end - address));
    }

    internal static NativeBattleEffectArena PublishVertex(NativeBattleEffectArena module, int offset, int nativeLength, int vertex, NativeBattleVector point, NativeBattleModuleProjectedVertex projected)
    {
        if (offset < 0 || nativeLength < 0 || offset > module.LogicalLength || nativeLength > module.LogicalLength - offset || vertex < 0)
        {
            throw new InvalidDataException("Native ball drawing requires its bounded native vertex workspace prefix.");
        }
        int row = checked(vertex * RowLength);
        int available = nativeLength - row;
        if (available <= 0)
        {
            return module;
        }
        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteInt16LittleEndian(bytes, point.X);
        BinaryPrimitives.WriteInt16LittleEndian(bytes[2..], point.Y);
        BinaryPrimitives.WriteInt16LittleEndian(bytes[4..], point.Z);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[8..], projected.Screen);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[12..], projected.Depth);
        // Packets consume the full projected mesh independently. Only the original workspace prefix
        // is physical module state; larger selected models must not overwrite its adjacent descriptor.
        module = module.Write(checked(offset + row), bytes[..Math.Min(6, available)]);
        if (available > 6)
        {
            // 45E3E0 writes XYZ only; the copied heap WORD at +6 has no initialized producer.
            module = module.MarkUnknown(checked(offset + row + 6), Math.Min(2, available - 6));
        }
        if (available > 8)
        {
            module = module.Write(checked(offset + row + 8), bytes.Slice(8, Math.Min(8, available - 8)));
        }
        return module;
    }
}
