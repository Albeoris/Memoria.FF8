using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect312Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect312Controller
{
    private const uint CommonAddress = 0x20DFAB8;

    public static NativeBattleModulePoolTask Read(NativeBattleEffect312Frame frame, uint address)
    {
        return NativeBattleEffectTaskMemory.ResolvePhysicalTaskSlot(frame.Effect.Pools, address, 312).Task;
    }

    public static NativeBattleEffect312Frame Write(NativeBattleEffect312Frame frame, uint address, NativeBattleModulePoolTask task)
    {
        NativeBattleEffectTaskSlot slot = NativeBattleEffectTaskMemory.ResolvePhysicalTaskSlot(frame.Effect.Pools, address, 312, writing: true);
        return WithPool(frame, slot.PoolIndex, slot.WritePreservingLink(task));
    }

    public static (NativeBattleEffect312Frame Frame, uint Address) TrySpawn(NativeBattleEffect312Frame frame, uint descriptor, uint callback)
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

    public static NativeBattleEffectArena ReadBytes(NativeBattleEffect312Frame frame, uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        foreach (NativeBattleEffectTaskPool pool in frame.Effect.Pools)
        {
            if (address >= pool.DescriptorAddress && (ulong)address + (uint)length <= (ulong)pool.DescriptorAddress + 8)
            {
                NativeBattleEffectArena queue = NativeBattleEffectArena.Clear().Write(0, BitConverter.GetBytes(pool.Head is int head ? checked(pool.BankAddress + (uint)(head * pool.Stride)) : 0u)).Write(4, BitConverter.GetBytes(pool.Tail is int tail ? checked(pool.BankAddress + (uint)(tail * pool.Stride)) : 0u));
                return CopyBytes(queue, checked((int)(address - pool.DescriptorAddress)), NativeBattleEffectArena.Clear(), 0, length);
            }
        }
        foreach (NativeBattleCureFamilyPool shape in Pools)
        {
            if (address >= shape.Descriptor && (ulong)address + (uint)length <= (ulong)shape.Descriptor + 8)
            {
                return CopyBytes(frame.State.ReadQueue(shape.Descriptor), checked((int)(address - shape.Descriptor)), NativeBattleEffectArena.Clear().MarkUnknown(0, length), 0, length);
            }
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
                source = frame.Memory.Arena ?? throw new NotSupportedException("Effect312 requires its current COMMON owner.");
            }
            else
            {
                source = frame.ReadPhysical is not null && (current >= 0x1D90000 && current < 0x1DA0000 || current >= 0x1D280C4 && current < 0x1D29900) ? frame.ReadPhysical(current, count) : NativeBattleTemporaryMemory.ReadView(RequireStaging(frame), current, count);
            }
            result = CopyBytes(source, region.Offset, result, copied, count);
            copied += count;
        }
        return result;
    }

    public static NativeBattleEffect312Frame WriteBytes(NativeBattleEffect312Frame frame, uint address, NativeBattleEffectArena source, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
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
                frame = frame with { Memory = frame.Memory with { Arena = CopyBytes(part, 0, frame.Memory.Arena ?? throw new NotSupportedException("Effect312 requires its current COMMON owner."), region.Offset, count) } };
            }
            else
            {
                frame = frame with { Staging = NativeBattleTemporaryMemory.PublishView(RequireStaging(frame), current, part, count) };
            }
            copied += count;
        }
        return frame;
    }

    public static void RequirePacketCapacity(NativeBattleEffect312Frame frame, NativeBattleGfGeometryBatch batch, int cursorAdvanceAfterBatch = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cursorAdvanceAfterBatch);
        int span = Math.Max(checked(batch.AllocationBytes + cursorAdvanceAfterBatch), batch.Attempts.Select(attempt => checked(attempt.ByteOffsetRelative + attempt.PacketLength)).DefaultIfEmpty(0).Max());
        RequirePacketCapacity(frame, span);
    }

    public static void RequirePacketCapacity(NativeBattleEffect312Frame frame, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        NativeBattleEffectTaskPool root = frame.Effect.Pools.Single(pool => pool.DescriptorAddress == RootDescriptor);
        NativeBattleModulePoolTask pump = root.Slots.Single(task => task.Callback == RootCallback && (task.Flags & 1) != 0);
        uint bank = checked(frame.State.ReadDword(ArenaGlobal) + ((pump.ReadByte(12) & 1) == 0 ? 0u : 0xC000u));
        uint cursor = frame.State.ReadDword(CursorGlobal);
        if (cursor < bank || (ulong)cursor + (uint)length > (ulong)bank + 0xC000)
        {
            throw new InvalidDataException("Effect312 packets exceed their selected physical bank.");
        }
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

    public static NativeBattleEffect312Frame ClearDwords701200(NativeBattleEffect312Frame frame, uint address, int count) => WriteBytes(frame, address, NativeBattleEffectArena.Clear().Write(0, new byte[checked(count * 4)]), checked(count * 4));
    public static NativeBattleEffect312Frame WriteCompletionByte(NativeBattleEffect312Frame frame, uint address, byte value) => WriteBytes(frame, address, NativeBattleEffectArena.Clear().Write(0, [value]), 1);
    public static NativeBattleFileStaging RequireStaging(NativeBattleEffect312Frame frame) => frame.Staging ?? throw new NotSupportedException("Effect312 requires its current temporary memory.");
    public static (NativeBattleEffect312Frame Frame, uint Address) Allocate(NativeBattleEffect312Frame frame, int length)
    {
        NativeBattleTemporaryAllocation allocation = NativeBattleTemporaryMemory.Allocate5082B0(RequireStaging(frame), length);
        return (frame with { Staging = allocation.Staging }, allocation.Address);
    }
    public static NativeBattleEffect312Frame Release(NativeBattleEffect312Frame frame, int length) => frame with { Staging = NativeBattleTemporaryMemory.Release5082D0(RequireStaging(frame), length) };
    public static NativeBattleEffectArena Context(NativeBattleEffect312Frame frame, uint address, int length) => ReadBytes(frame, address, length);
    public static NativeBattleEffect312Frame PublishContext(NativeBattleEffect312Frame frame, uint address, NativeBattleEffectArena context, int length) => WriteBytes(frame, address, context, length);
    public static NativeBattleGeometryRegisterStep Registers(NativeBattleEffect312Frame frame) => new(frame.Memory.GeometryRegisters ?? throw new NotSupportedException("Effect312 requires current geometry registers."), frame.Memory.ScriptedColorRegisters ?? throw new NotSupportedException("Effect312 requires current arithmetic registers."));
    public static NativeBattleEffect312Frame Publish(NativeBattleEffect312Frame frame, NativeBattleGeometryRegisterStep step) => frame with { Memory = frame.Memory with { GeometryRegisters = step.Geometry, ScriptedColorRegisters = step.Colors } };
    public static NativeBattleEffect312Frame LoadMatrix(NativeBattleEffect312Frame frame, NativeBattlePackedMatrix32 matrix, bool rotation = true, bool translation = true)
    {
        return frame with { Memory = NativeBattleGeometry.LoadStrictPackedMatrix(frame.Memory, matrix, rotation, translation, 312) };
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
        return NativeBattleEffectTaskMemory.CopyPayloadWithResourcePointers(312, task, offset, source, length);
    }
    public static short Signed(NativeBattleModulePoolTask task, int offset) => unchecked((short)task.ReadWord(offset));
    private static NativeBattleEffect312Frame WithPool(NativeBattleEffect312Frame frame, int index, NativeBattleEffectTaskPool pool) => frame with { Effect = frame.Effect with { Pools = frame.Effect.Pools.SetItem(index, pool) } };
}
