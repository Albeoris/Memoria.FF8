using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect320Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect320Controller
{
    private const uint CommonAddress = 0x20DFAB8;

    public static NativeBattleModulePoolTask Read(NativeBattleEffect320Frame frame, uint address)
    {
        return NativeBattleEffectTaskMemory.ResolvePhysicalTaskSlot(frame.Effect.Pools, address, 320).Task;
    }

    public static NativeBattleEffect320Frame Write(NativeBattleEffect320Frame frame, uint address, NativeBattleModulePoolTask task)
    {
        NativeBattleEffectTaskSlot slot = NativeBattleEffectTaskMemory.ResolvePhysicalTaskSlot(frame.Effect.Pools, address, 320, writing: true);
        return WithPool(frame, slot.PoolIndex, slot.WritePreservingLink(task));
    }

    public static (NativeBattleEffect320Frame Frame, uint Address) Append(NativeBattleEffect320Frame frame, uint descriptor, uint callback)
    {
        int index = Enumerable.Range(0, frame.Effect.Pools.Length).Single(index => frame.Effect.Pools[index].DescriptorAddress == descriptor);
        NativeBattleEffectTaskPool pool = frame.Effect.Pools[index];
        if (pool.Slots.All(task => (task.Flags & 1) != 0))
        {
            return (frame, 0);
        }
        (pool, int slot) = pool.Append(callback);
        return (WithPool(frame, index, pool), checked(pool.BankAddress + (uint)(slot * pool.Stride)));
    }

    public static NativeBattleEffectArena ReadBytes(NativeBattleEffect320Frame frame, uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        foreach (NativeBattleCureFamilyPool shape in CommonPools)
        {
            if (address < shape.Descriptor || (ulong)address + (uint)length > (ulong)shape.Descriptor + 8)
            {
                continue;
            }
            NativeBattleEffectArena queue;
            NativeBattleEffectTaskPool? pool = frame.Effect.Pools.SingleOrDefault(pool => pool.DescriptorAddress == shape.Descriptor);
            if (pool is not null)
            {
                queue = NativeBattleEffectArena.Clear().Write(0, BitConverter.GetBytes(pool.Head is int head ? pool.BankAddress + (uint)(head * pool.Stride) : 0u)).Write(4, BitConverter.GetBytes(pool.Tail is int tail ? pool.BankAddress + (uint)(tail * pool.Stride) : 0u));
            }
            else
            {
                queue = frame.State.ReadCommonQueue(shape.Descriptor);
            }
            return CopyBytes(queue, (int)(address - shape.Descriptor), NativeBattleEffectArena.Clear(), 0, length);
        }
        NativeBattleEffectArena result = NativeBattleEffectArena.Clear().MarkUnknown(0, length);
        int copied = 0;
        while (copied < length)
        {
            uint current = checked(address + (uint)copied);
            NativeBattleEffectRegion region = NativeBattleEffectTaskMemory.ResolveStateFirstRegion(frame.Effect.Pools, OwnedRanges, Pools, current, length - copied);
            int count = region.Length;
            NativeBattleEffectArena source;
            if (region.Owner == NativeBattleEffectRegionOwner.ActiveBank)
            {
                NativeBattleEffectTaskPool pool = frame.Effect.Pools[region.PoolIndex];
                source = NativeBattleEffectTaskMemory.CaptureBank(pool);
            }
            else if (region.Owner is NativeBattleEffectRegionOwner.FixedBank or NativeBattleEffectRegionOwner.State)
            {
                uint? bank = region.Owner == NativeBattleEffectRegionOwner.FixedBank ? region.BankAddress : null;
                source = bank is uint bankAddress ? frame.State.ReadBank(bankAddress) : frame.State.ReadView(current, count);
            }
            else if (region.Owner == NativeBattleEffectRegionOwner.Common)
            {
                source = frame.Memory.Arena ?? throw new NotSupportedException("Effect320 requires its current COMMON owner.");
            }
            else
            {
                source = NativeBattleTemporaryMemory.ReadView(RequireStaging(frame), current, count);
            }
            result = CopyBytes(source, region.Offset, result, copied, count);
            copied += count;
        }
        return result;
    }

    public static NativeBattleEffect320Frame WriteBytes(NativeBattleEffect320Frame frame, uint address, NativeBattleEffectArena source, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        foreach (NativeBattleCureFamilyPool shape in CommonPools)
        {
            if (address >= shape.Descriptor && (ulong)address + (uint)length <= (ulong)shape.Descriptor + 8)
            {
                return frame with { State = frame.State.WriteView(address, source, length) };
            }
        }
        int copied = 0;
        while (copied < length)
        {
            uint current = checked(address + (uint)copied);
            NativeBattleEffectRegion region = NativeBattleEffectTaskMemory.ResolveStateFirstRegion(frame.Effect.Pools, OwnedRanges, Pools, current, length - copied);
            int count = region.Length;
            NativeBattleEffectArena part = CopyBytes(source, copied, NativeBattleEffectArena.Clear().MarkUnknown(0, count), 0, count);
            if (region.Owner == NativeBattleEffectRegionOwner.ActiveBank)
            {
                NativeBattleEffectTaskPool pool = frame.Effect.Pools[region.PoolIndex];
                frame = WithPool(frame, region.PoolIndex, NativeBattleEffectTaskMemory.WriteBankSpan(pool, region.Offset, part, count));
            }
            else if (region.Owner is NativeBattleEffectRegionOwner.FixedBank or NativeBattleEffectRegionOwner.State)
            {
                uint? bank = region.Owner == NativeBattleEffectRegionOwner.FixedBank ? region.BankAddress : null;
                frame = bank is uint bankAddress ? frame with { State = frame.State with { FixedBanks = frame.State.FixedBanks.SetItem(bankAddress, CopyBytes(part, 0, frame.State.ReadBank(bankAddress), region.Offset, count)) } } : frame with { State = frame.State.WriteView(current, part, count) };
            }
            else if (region.Owner == NativeBattleEffectRegionOwner.Common)
            {
                frame = frame with { Memory = frame.Memory with { Arena = CopyBytes(part, 0, frame.Memory.Arena ?? throw new NotSupportedException("Effect320 requires its current COMMON owner."), region.Offset, count) } };
            }
            else
            {
                frame = frame with { Staging = NativeBattleTemporaryMemory.PublishView(RequireStaging(frame), current, part, count) };
            }
            copied += count;
        }
        return frame;
    }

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

    public static NativeBattleVector Vector(NativeBattleEffectArena point, int offset = 0)
    {
        return new(BinaryPrimitives.ReadInt16LittleEndian(point.Read(offset, 2)), BinaryPrimitives.ReadInt16LittleEndian(point.Read(offset + 2, 2)), BinaryPrimitives.ReadInt16LittleEndian(point.Read(offset + 4, 2)));
    }

    public static NativeBattleEffectArena PointView(NativeBattleVector point)
    {
        return PutPoint(NativeBattleEffectArena.Clear().MarkUnknown(0, 8), 0, point);
    }

    public static NativeBattleEffectArena PutPoint(NativeBattleEffectArena target, int offset, NativeBattleVector point)
    {
        return target.Write(offset, BitConverter.GetBytes(unchecked((short)point.X))).Write(offset + 2, BitConverter.GetBytes(unchecked((short)point.Y))).Write(offset + 4, BitConverter.GetBytes(unchecked((short)point.Z)));
    }


    public static NativeBattleEffect320Frame ClearDwords701200(NativeBattleEffect320Frame frame, uint address, int count)
    {
        return WriteBytes(frame, address, NativeBattleEffectArena.Clear().Write(0, new byte[checked(count * 4)]), checked(count * 4));
    }

    public static NativeBattleEffect320Frame WriteCompletionByte(NativeBattleEffect320Frame frame, uint address, byte value)
    {
        return WriteBytes(frame, address, NativeBattleEffectArena.Clear().Write(0, [value]), 1);
    }

    public static NativeBattleFileStaging RequireStaging(NativeBattleEffect320Frame frame)
    {
        return frame.Staging ?? throw new NotSupportedException("Effect320 requires its current temporary memory.");
    }

    public static (NativeBattleEffect320Frame Frame, uint Address) Allocate(NativeBattleEffect320Frame frame, int length)
    {
        NativeBattleTemporaryAllocation allocation = NativeBattleTemporaryMemory.Allocate5082B0(RequireStaging(frame), length);
        return (frame with { Staging = allocation.Staging }, allocation.Address);
    }
    public static NativeBattleEffect320Frame Release(NativeBattleEffect320Frame frame, int length)
    {
        return frame with { Staging = NativeBattleTemporaryMemory.Release5082D0(RequireStaging(frame), length) };
    }

    public static NativeBattleEffectArena Context(NativeBattleEffect320Frame frame, uint address, int length)
    {
        return ReadBytes(frame, address, length);
    }

    public static NativeBattleEffect320Frame PublishContext(NativeBattleEffect320Frame frame, uint address, NativeBattleEffectArena context, int length)
    {
        return WriteBytes(frame, address, context, length);
    }

    public static NativeBattleGeometryRegisterStep Registers(NativeBattleEffect320Frame frame)
    {
        return new(frame.Memory.GeometryRegisters ?? throw new NotSupportedException("Effect320 requires current geometry registers."), frame.Memory.ScriptedColorRegisters ?? throw new NotSupportedException("Effect320 requires current arithmetic registers."));
    }

    public static NativeBattleEffect320Frame Publish(NativeBattleEffect320Frame frame, NativeBattleGeometryRegisterStep step)
    {
        return frame with { Memory = frame.Memory with { GeometryRegisters = step.Geometry, ScriptedColorRegisters = step.Colors } };
    }

    public static NativeBattleEffect320Frame LoadMatrix(NativeBattleEffect320Frame frame, NativeBattlePackedMatrix32 matrix, bool rotation = true, bool translation = true)
    {
        return frame with { Memory = NativeBattleGeometry.LoadStrictPackedMatrix(frame.Memory, matrix, rotation, translation, 320) };
    }
    public static NativeBattleEffectArena PackedArena(NativeBattlePackedMatrix32 matrix)
    {
        return NativeBattleEffectFrameMemory.PackedArena(matrix);
    }
    public static NativeBattleEffectArena TaskView(NativeBattleModulePoolTask task, int offset, int length)
    {
        return task.BorrowPayloadArena(offset, length);
    }
    public static NativeBattleModulePoolTask CopyTask(NativeBattleModulePoolTask task, int offset, NativeBattleEffectArena source, int length)
    {
        return NativeBattleEffectTaskMemory.CopyPayloadWithResourcePointers(320, task, offset, source, length);
    }
    public static short Signed(NativeBattleModulePoolTask task, int offset)
    {
        return unchecked((short)task.ReadWord(offset));
    }

    private static NativeBattleEffect320Frame WithPool(NativeBattleEffect320Frame frame, int index, NativeBattleEffectTaskPool pool)
    {
        return frame with { Effect = frame.Effect with { Pools = frame.Effect.Pools.SetItem(index, pool) } };
    }

}
