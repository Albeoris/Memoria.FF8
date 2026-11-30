using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect287Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect287Controller
{
    private const uint CommonAddress = 0x20DFAB8;

    public static NativeBattleModulePoolTask Read(NativeBattleEffect287Frame frame, uint address)
    {
        return NativeBattleEffectTaskMemory.ResolvePhysicalTaskSlot(frame.Effect.Pools, address, 287).Task;
    }

    public static NativeBattleEffect287Frame Write(NativeBattleEffect287Frame frame, uint address, NativeBattleModulePoolTask task)
    {
        NativeBattleEffectTaskSlot slot = NativeBattleEffectTaskMemory.ResolvePhysicalTaskSlot(frame.Effect.Pools, address, 287, writing: true);
        return WithPool(frame, slot.PoolIndex, slot.WritePreservingLink(task));
    }

    public static (NativeBattleEffect287Frame Frame, uint Address) Append(NativeBattleEffect287Frame frame, uint descriptor, uint callback)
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

    public static NativeBattleEffectArena ReadBytes(NativeBattleEffect287Frame frame, uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (address >= MeshQueueAddress && (ulong)address + (uint)length <= MeshQueueAddress + 8UL)
        {
            return CopyBytes(MeshQueue(frame), checked((int)(address - MeshQueueAddress)), NativeBattleEffectArena.Clear(), 0, length);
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
                source = frame.Memory.Arena ?? throw new NotSupportedException("Effect287 requires its current COMMON owner.");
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

    public static NativeBattleEffect287Frame WriteBytes(NativeBattleEffect287Frame frame, uint address, NativeBattleEffectArena source, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (address >= MeshQueueAddress && (ulong)address + (uint)length <= MeshQueueAddress + 8UL)
        {
            if (PoolIndex(frame, MeshDescriptor) >= 0)
            {
                throw new NotSupportedException("Effect287 active mesh queue writes require their native unlink operation.");
            }
            return frame with { State = frame.State.WriteView(address, source, length) };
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
                frame = frame with { Memory = frame.Memory with { Arena = CopyBytes(part, 0, frame.Memory.Arena ?? throw new NotSupportedException("Effect287 requires its current COMMON owner."), region.Offset, count) } };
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

    public static NativeBattleVector Vector(NativeBattleEffectArena point, int offset = 0) => new(BinaryPrimitives.ReadInt16LittleEndian(point.Read(offset, 2)), BinaryPrimitives.ReadInt16LittleEndian(point.Read(offset + 2, 2)), BinaryPrimitives.ReadInt16LittleEndian(point.Read(offset + 4, 2)));
    public static NativeBattleEffectArena PointView(NativeBattleVector point) => PutPoint(NativeBattleEffectArena.Clear().MarkUnknown(0, 8), 0, point);
    public static NativeBattleEffectArena PutPoint(NativeBattleEffectArena target, int offset, NativeBattleVector point) => target.Write(offset, BitConverter.GetBytes(unchecked((short)point.X))).Write(offset + 2, BitConverter.GetBytes(unchecked((short)point.Y))).Write(offset + 4, BitConverter.GetBytes(unchecked((short)point.Z)));

    public static NativeBattleEffect287Frame ClearDwords701200(NativeBattleEffect287Frame frame, uint address, int count) => WriteBytes(frame, address, NativeBattleEffectArena.Clear().Write(0, new byte[checked(count * 4)]), checked(count * 4));
    public static NativeBattleEffect287Frame WriteCompletionByte(NativeBattleEffect287Frame frame, uint address, byte value) => WriteBytes(frame, address, NativeBattleEffectArena.Clear().Write(0, [value]), 1);
    public static NativeBattleFileStaging RequireStaging(NativeBattleEffect287Frame frame) => frame.Staging ?? throw new NotSupportedException("Effect287 requires its current temporary memory.");
    public static (NativeBattleEffect287Frame Frame, uint Address) Allocate(NativeBattleEffect287Frame frame, int length)
    {
        NativeBattleTemporaryAllocation allocation = NativeBattleTemporaryMemory.Allocate5082B0(RequireStaging(frame), length);
        return (frame with { Staging = allocation.Staging }, allocation.Address);
    }
    public static NativeBattleEffect287Frame Release(NativeBattleEffect287Frame frame, int length) => frame with { Staging = NativeBattleTemporaryMemory.Release5082D0(RequireStaging(frame), length) };
    public static NativeBattleEffectArena Context(NativeBattleEffect287Frame frame, uint address, int length) => ReadBytes(frame, address, length);
    public static NativeBattleEffect287Frame PublishContext(NativeBattleEffect287Frame frame, uint address, NativeBattleEffectArena context, int length) => WriteBytes(frame, address, context, length);
    public static NativeBattleGeometryRegisterStep Registers(NativeBattleEffect287Frame frame) => new(frame.Memory.GeometryRegisters ?? throw new NotSupportedException("Effect287 requires current geometry registers."), frame.Memory.ScriptedColorRegisters ?? throw new NotSupportedException("Effect287 requires current arithmetic registers."));
    public static NativeBattleEffect287Frame Publish(NativeBattleEffect287Frame frame, NativeBattleGeometryRegisterStep step) => frame with { Memory = frame.Memory with { GeometryRegisters = step.Geometry, ScriptedColorRegisters = step.Colors } };
    public static NativeBattleEffect287Frame LoadMatrix(NativeBattleEffect287Frame frame, NativeBattlePackedMatrix32 matrix, bool rotation = true, bool translation = true)
    {
        return frame with { Memory = NativeBattleGeometry.LoadStrictPackedMatrix(frame.Memory, matrix, rotation, translation, 287) };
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
        return NativeBattleEffectTaskMemory.CopyPayloadWithResourcePointers(287, task, offset, source, length);
    }
    public static short Signed(NativeBattleModulePoolTask task, int offset) => unchecked((short)task.ReadWord(offset));
    private static NativeBattleEffect287Frame WithPool(NativeBattleEffect287Frame frame, int index, NativeBattleEffectTaskPool pool) => frame with { Effect = frame.Effect with { Pools = frame.Effect.Pools.SetItem(index, pool) } };
}
