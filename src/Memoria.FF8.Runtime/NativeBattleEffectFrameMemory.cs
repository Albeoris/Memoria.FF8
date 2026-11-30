using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffectFrameMemory;

namespace Memoria.FF8.Runtime;

internal sealed class NativeBattleEffectFrameMemory<TFrame>(
    ushort effect,
    ImmutableArray<(uint Address, int Length)> ownedRanges,
    ImmutableArray<NativeBattleCureFamilyPool> fixedPools,
    Func<TFrame, ImmutableArray<NativeBattleEffectTaskPool>> getPools,
    Func<TFrame, ImmutableArray<NativeBattleEffectTaskPool>, TFrame> withPools,
    Func<TFrame, NativeBattleEffectMemory> getMemory,
    Func<TFrame, NativeBattleEffectMemory, TFrame> withMemory,
    Func<TFrame, NativeBattleFileStaging?> getStaging,
    Func<TFrame, NativeBattleFileStaging, TFrame> withStaging,
    Func<TFrame, uint, NativeBattleEffectArena> readBank,
    Func<TFrame, uint, NativeBattleEffectArena, TFrame> withBank,
    Func<TFrame, uint, int, NativeBattleEffectArena> readView,
    Func<TFrame, uint, NativeBattleEffectArena, int, TFrame> writeView)
{
    public NativeBattleEffectMemory GetMemory(TFrame frame) => getMemory(frame);
    public ImmutableArray<NativeBattleEffectTaskPool> GetPools(TFrame frame) => getPools(frame);
    public TFrame WithMemory(TFrame frame, NativeBattleEffectMemory memory) => withMemory(frame, memory);

    public NativeBattleModulePoolTask Read(TFrame frame, uint address)
    {
        foreach (NativeBattleEffectTaskPool pool in getPools(frame))
        {
            long offset = (long)address - pool.BankAddress;
            if (offset >= 0 && offset < (long)pool.Stride * pool.Slots.Length && offset % pool.Stride == 0)
            {
                return pool.Slots[(int)(offset / pool.Stride)];
            }
        }
        throw new InvalidDataException($"Effect{effect} task pointer leaves its physical banks.");
    }

    public TFrame Write(TFrame frame, uint address, NativeBattleModulePoolTask task)
    {
        ImmutableArray<NativeBattleEffectTaskPool> pools = getPools(frame);
        for (int index = 0; index < pools.Length; index++)
        {
            NativeBattleEffectTaskPool pool = pools[index];
            long offset = (long)address - pool.BankAddress;
            if (offset >= 0 && offset < (long)pool.Stride * pool.Slots.Length && offset % pool.Stride == 0)
            {
                int slot = (int)(offset / pool.Stride);
                return WithPool(frame, index, pool.WriteSlot(slot, task.UpdateHeader(task.Flags, task.State, pool.Slots[slot].Next, task.Callback)));
            }
        }
        throw new InvalidDataException($"Effect{effect} task write leaves its physical banks.");
    }

    public (TFrame Frame, uint Address) Append(TFrame frame, uint descriptor, uint callback)
    {
        ImmutableArray<NativeBattleEffectTaskPool> pools = getPools(frame);
        int index = Enumerable.Range(0, pools.Length).Single(index => pools[index].DescriptorAddress == descriptor);
        NativeBattleEffectTaskPool pool = pools[index];
        if (pool.Slots.All(task => (task.Flags & 1) != 0))
        {
            return (frame, 0);
        }
        (pool, int slot) = pool.Append(callback);
        return (WithPool(frame, index, pool), checked(pool.BankAddress + (uint)(slot * pool.Stride)));
    }

    public NativeBattleEffectArena ReadBytes(TFrame frame, uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        NativeBattleEffectArena result = NativeBattleEffectArena.Clear().MarkUnknown(0, length);
        int copied = 0;
        while (copied < length)
        {
            uint current = checked(address + (uint)copied);
            int count = RegionLength(frame, current, length - copied, out int poolIndex, out bool state, out bool common);
            NativeBattleEffectArena source;
            int offset;
            if (poolIndex >= 0)
            {
                NativeBattleEffectTaskPool pool = getPools(frame)[poolIndex];
                source = NativeBattleEffectTaskMemory.CaptureBank(pool);
                offset = checked((int)(current - pool.BankAddress));
            }
            else if (state)
            {
                uint? bank = InactiveBank(current, count);
                source = bank is uint bankAddress ? readBank(frame, bankAddress) : readView(frame, current, count);
                offset = bank is uint start ? checked((int)(current - start)) : 0;
            }
            else if (common)
            {
                source = getMemory(frame).Arena ?? throw new NotSupportedException($"Effect{effect} requires its current COMMON owner.");
                offset = checked((int)(current - CommonAddress));
            }
            else
            {
                source = NativeBattleTemporaryMemory.ReadView(RequireStaging(frame), current, count);
                offset = 0;
            }
            result = CopyBytes(source, offset, result, copied, count);
            copied += count;
        }
        return result;
    }

    public TFrame WriteBytes(TFrame frame, uint address, NativeBattleEffectArena source, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        int copied = 0;
        while (copied < length)
        {
            uint current = checked(address + (uint)copied);
            int count = RegionLength(frame, current, length - copied, out int poolIndex, out bool state, out bool common);
            NativeBattleEffectArena part = CopyBytes(source, copied, NativeBattleEffectArena.Clear().MarkUnknown(0, count), 0, count);
            if (poolIndex >= 0)
            {
                NativeBattleEffectTaskPool pool = getPools(frame)[poolIndex];
                frame = WithPool(frame, poolIndex, NativeBattleEffectTaskMemory.WriteBankSpan(pool, checked((int)(current - pool.BankAddress)), part, count));
            }
            else if (state)
            {
                uint? bank = InactiveBank(current, count);
                if (bank is uint bankAddress)
                {
                    NativeBattleEffectArena updated = CopyBytes(part, 0, readBank(frame, bankAddress), checked((int)(current - bankAddress)), count);
                    frame = withBank(frame, bankAddress, updated);
                }
                else
                {
                    frame = writeView(frame, current, part, count);
                }
            }
            else if (common)
            {
                NativeBattleEffectMemory memory = getMemory(frame);
                NativeBattleEffectArena arena = memory.Arena ?? throw new NotSupportedException($"Effect{effect} requires its current COMMON owner.");
                frame = withMemory(frame, memory with { Arena = CopyBytes(part, 0, arena, checked((int)(current - CommonAddress)), count) });
            }
            else
            {
                frame = withStaging(frame, NativeBattleTemporaryMemory.PublishView(RequireStaging(frame), current, part, count));
            }
            copied += count;
        }
        return frame;
    }

    private uint? InactiveBank(uint address, int length)
    {
        foreach (NativeBattleCureFamilyPool pool in fixedPools)
        {
            if (address >= pool.Bank && (ulong)address + (uint)length <= (ulong)pool.Bank + (uint)(pool.Stride * pool.Capacity))
            {
                return pool.Bank;
            }
        }
        return null;
    }

    private int RegionLength(TFrame frame, uint address, int length, out int poolIndex, out bool state, out bool common)
    {
        poolIndex = -1;
        state = false;
        common = false;
        ImmutableArray<NativeBattleEffectTaskPool> pools = getPools(frame);
        for (int index = 0; index < pools.Length; index++)
        {
            NativeBattleEffectTaskPool pool = pools[index];
            ulong end = (ulong)pool.BankAddress + (uint)(pool.Stride * pool.Slots.Length);
            if (address >= pool.BankAddress && address < end)
            {
                poolIndex = index;
                return Math.Min(length, checked((int)(end - address)));
            }
        }
        foreach ((uint start, int count) in ownedRanges.Concat(fixedPools.Select(pool => (pool.Bank, pool.Stride * pool.Capacity))))
        {
            ulong end = (ulong)start + (uint)count;
            if (address >= start && address < end)
            {
                state = true;
                return Math.Min(length, checked((int)(end - address)));
            }
        }
        if (address >= CommonAddress && (ulong)address < (ulong)CommonAddress + NativeBattleEffectArena.Length)
        {
            common = true;
            return Math.Min(length, checked((int)((ulong)CommonAddress + NativeBattleEffectArena.Length - address)));
        }
        return length;
    }

    public TFrame ClearDwords701200(TFrame frame, uint address, int count) => WriteBytes(frame, address, NativeBattleEffectArena.Clear().Write(0, new byte[checked(count * 4)]), checked(count * 4));
    public TFrame WriteCompletionByte(TFrame frame, uint address, byte value) => WriteBytes(frame, address, NativeBattleEffectArena.Clear().Write(0, [value]), 1);
    public NativeBattleFileStaging RequireStaging(TFrame frame) => getStaging(frame) ?? throw new NotSupportedException($"Effect{effect} requires its current temporary memory.");
    public (TFrame Frame, uint Address) Allocate(TFrame frame, int length)
    {
        NativeBattleTemporaryAllocation allocation = NativeBattleTemporaryMemory.Allocate5082B0(RequireStaging(frame), length);
        return (withStaging(frame, allocation.Staging), allocation.Address);
    }

    public TFrame Release(TFrame frame, int length) => withStaging(frame, NativeBattleTemporaryMemory.Release5082D0(RequireStaging(frame), length));
    public NativeBattleGeometryRegisterStep Registers(TFrame frame) => new(getMemory(frame).GeometryRegisters ?? throw new NotSupportedException($"Effect{effect} requires current geometry registers."), getMemory(frame).ScriptedColorRegisters ?? throw new NotSupportedException($"Effect{effect} requires current arithmetic registers."));
    public TFrame Publish(TFrame frame, NativeBattleGeometryRegisterStep step) => withMemory(frame, getMemory(frame) with { GeometryRegisters = step.Geometry, ScriptedColorRegisters = step.Colors });
    public TFrame LoadMatrix(TFrame frame, NativeBattlePackedMatrix32 matrix, bool rotation = true, bool translation = true)
    {
        matrix.Validate();
        NativeBattleGeometryRegisters geometry = getMemory(frame).GeometryRegisters ?? throw new NotSupportedException($"Effect{effect} requires current geometry registers.");
        geometry.Validate();
        for (int index = 0; index < 32; index++)
        {
            if ((rotation && index < 18 || translation && index >= 20) && !matrix.Known[index])
            {
                throw new NotSupportedException($"Effect{effect} requires the selected native matrix components.");
            }
        }
        if (rotation)
        {
            geometry = geometry with { Rotation20 = Enumerable.Range(0, 20).Select(index => matrix.Known[index] ? (byte?)matrix.Bytes[index] : null).ToImmutableArray() };
        }
        if (translation)
        {
            geometry = geometry with { Translation = [BinaryPrimitives.ReadInt32LittleEndian(matrix.Bytes.AsSpan().Slice(20)), BinaryPrimitives.ReadInt32LittleEndian(matrix.Bytes.AsSpan().Slice(24)), BinaryPrimitives.ReadInt32LittleEndian(matrix.Bytes.AsSpan().Slice(28))] };
        }
        return withMemory(frame, getMemory(frame) with { GeometryRegisters = geometry });
    }

    public TFrame WithPool(TFrame frame, int index, NativeBattleEffectTaskPool pool)
    {
        return withPools(frame, getPools(frame).SetItem(index, pool));
    }
}

internal static class NativeBattleEffectFrameMemory
{
    public const uint CommonAddress = 0x20DFAB8;

    public static NativeBattleEffectArena CopyBytes(NativeBattleEffectArena source, int sourceOffset, NativeBattleEffectArena destination, int destinationOffset, int count)
    {
        destination = NativeBattleEffectNodeContextMemory.Copy(source, sourceOffset, destination, destinationOffset, count);
        foreach ((int offset, NativeBattleResourcePointer? pointer) in source.EnumerateResourcePointers())
        {
            if (offset >= sourceOffset && offset + 4 <= sourceOffset + count)
            {
                destination = destination.WriteResourcePointer(destinationOffset + offset - sourceOffset, pointer);
            }
        }
        return destination;
    }

    public static NativeBattleVector Vector(NativeBattleEffectArena point, int offset = 0) => new(BinaryPrimitives.ReadInt16LittleEndian(point.Read(offset, 2)), BinaryPrimitives.ReadInt16LittleEndian(point.Read(offset + 2, 2)), BinaryPrimitives.ReadInt16LittleEndian(point.Read(offset + 4, 2)));
    public static NativeBattleEffectArena PointView(NativeBattleVector point) => PutPoint(NativeBattleEffectArena.Clear().MarkUnknown(0, 8), 0, point);
    public static NativeBattleEffectArena PutPoint(NativeBattleEffectArena target, int offset, NativeBattleVector point) => target.Write(offset, BitConverter.GetBytes(unchecked((short)point.X))).Write(offset + 2, BitConverter.GetBytes(unchecked((short)point.Y))).Write(offset + 4, BitConverter.GetBytes(unchecked((short)point.Z)));

    public static NativeBattleEffectArena PackedArena(NativeBattlePackedMatrix32 matrix)
    {
        NativeBattleEffectArena result = NativeBattleEffectArena.Clear().Write(0, matrix.Bytes.AsSpan());
        for (int index = 0; index < 32; index++)
        {
            if (!matrix.Known[index])
            {
                result = result.MarkUnknown(index, 1);
            }
        }
        return result;
    }

    public static NativeBattleEffectArena TaskView(NativeBattleModulePoolTask task, int offset, int length)
    {
        return task.BorrowPayloadArena(offset, length);
    }

    public static NativeBattleModulePoolTask CopyTask(ushort effect, NativeBattleModulePoolTask task, int offset, NativeBattleEffectArena source, int length)
    {
        (byte[] bytes, bool[] known) = source.ReadSnapshot(0, length);
        task = task.WriteBytes(offset, bytes);
        for (int index = 0; index < length; index++)
        {
            if (!known[index])
            {
                task = task.MarkPayloadUnknown(offset + index, 1);
            }
        }
        foreach ((int field, NativeBattleResourcePointer? pointer) in source.EnumerateResourcePointers())
        {
            if (field >= 0 && field + 4 <= length)
            {
                task = task.WriteResourcePointer(offset + field, pointer ?? throw new NotSupportedException($"Effect{effect} task copies require an observed resource pointer."));
            }
        }
        return task;
    }

    public static short Signed(NativeBattleModulePoolTask task, int offset) => unchecked((short)task.ReadWord(offset));
}
