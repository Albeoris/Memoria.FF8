using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect54Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect54Controller
{
    private const uint CommonAddress = 0x20DFAB8;

    public static short Word54(NativeBattleEffectArena source, int offset) => BinaryPrimitives.ReadInt16LittleEndian(source.Read(offset, 2));
    public static uint Dword54(NativeBattleEffectArena source, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(source.Read(offset, 4));

    public static NativeBattleModulePoolTask Read(NativeBattleEffect54Frame frame, uint address)
    {
        return NativeBattleEffectTaskMemory.ResolvePhysicalTaskSlot(frame.Effect.Pools, address, 54).Task;
    }

    public static NativeBattleEffect54Frame Write(NativeBattleEffect54Frame frame, uint address, NativeBattleModulePoolTask task)
    {
        NativeBattleEffectTaskSlot slot = NativeBattleEffectTaskMemory.ResolvePhysicalTaskSlot(frame.Effect.Pools, address, 54, writing: true);
        return WithPool(frame, slot.PoolIndex, slot.WritePreservingLink(task));
    }

    public static (NativeBattleEffect54Frame Frame, uint Address) AppendHierarchy(NativeBattleEffect54Frame frame, int poolIndex, uint callback, int length, uint parent, NativeBattleEffect54Inputs inputs)
    {
        NativeBattleEffectHierarchyAppend appended = new NativeBattleEffectHierarchy(frame.Effect.Pools).Append8DC540(poolIndex, callback, length, parent, (pointer, header, contact) => NativeBattleCureController.SelectActors(Parameters(frame), inputs.ReadPackets(frame), pointer, header, contact));
        if (appended.Address == 0)
        {
            throw new InvalidDataException("Effect54 exhausted a mandatory hierarchy allocation.");
        }
        return (frame with { Effect = frame.Effect with { Pools = appended.Hierarchy.Pools } }, appended.Address);
    }

    public static NativeBattleEffectArena ReadBytes(NativeBattleEffect54Frame frame, uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (Contains(NativeBattleEffectNodeContextMemory.Address, 180, address, length))
        {
            return CopyBytes(NativeBattleEffectNodeContextMemory.Capture(frame.Memory), checked((int)(address - NativeBattleEffectNodeContextMemory.Address)), NativeBattleEffectArena.Clear().MarkUnknown(0, length), 0, length);
        }
        if (Contains(0x2793E58, 32, address, length))
        {
            return CopyBytes(PackedArena(frame.Memory.SharedEffectView2793E58 ?? throw new NotSupportedException("Effect54 requires its current shared view.")), checked((int)(address - 0x2793E58)), NativeBattleEffectArena.Clear().MarkUnknown(0, length), 0, length);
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
                source = frame.Memory.Arena ?? throw new NotSupportedException("Effect54 requires its current COMMON owner.");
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

    public static NativeBattleEffect54Frame WriteBytes(NativeBattleEffect54Frame frame, uint address, NativeBattleEffectArena source, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (Contains(NativeBattleEffectNodeContextMemory.Address, 180, address, length))
        {
            return frame with { Memory = NativeBattleEffectNodeContextMemory.Publish(frame.Memory, CopyBytes(source, 0, NativeBattleEffectNodeContextMemory.Capture(frame.Memory), checked((int)(address - NativeBattleEffectNodeContextMemory.Address)), length)) };
        }
        if (Contains(0x2793E58, 32, address, length))
        {
            NativeBattleEffectArena view = frame.Memory.SharedEffectView2793E58 is { } prior ? PackedArena(prior) : NativeBattleEffectArena.Clear().MarkUnknown(0, 32);
            view = CopyBytes(source, 0, view, checked((int)(address - 0x2793E58)), length);
            return frame with { Memory = frame.Memory with { SharedEffectView2793E58 = Packed(view) } };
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
                frame = frame with { Memory = frame.Memory with { Arena = CopyBytes(part, 0, frame.Memory.Arena ?? throw new NotSupportedException("Effect54 requires its current COMMON owner."), region.Offset, count) } };
            }
            else
            {
                frame = frame with { Staging = NativeBattleTemporaryMemory.PublishView(RequireStaging(frame), current, part, count) };
            }
            copied += count;
        }
        return frame;
    }

    public static NativeBattleEffectArena CopyBytes(NativeBattleEffectArena source, int sourceOffset, NativeBattleEffectArena destination, int destinationOffset, int count) => destination.CopyResourceSnapshot(source, sourceOffset, destinationOffset, count);

    internal static BattleExecutionReference.NodeContext ReadRecipientContext(NativeBattleEffect54Frame frame, uint context) => NativeBattleEffectNodeContext.Read(Read(frame, checked(context - 0x34)));

    internal static int ReadRecipientPosition(NativeBattleEffect54Frame frame, uint address) => ReadBytes(frame, address, 1).ReadExecutionReference<BattleExecutionReference.TraversalPosition>(0, 1).Value;

    internal static NativeBattleEffect54Frame WriteRecipientPosition(NativeBattleEffect54Frame frame, uint address, int target)
    {
        var position = new BattleExecutionReference.TraversalPosition(target);
        NativeBattleEffectArena data = NativeBattleEffectArena.Clear().WriteExecutionReference(0, 1, position, position.EncodeOriginalByte());
        return WriteBytes(frame, address, data, 1);
    }

    public static NativeBattleVector Vector(NativeBattleEffectArena point, int offset = 0) => new(BinaryPrimitives.ReadInt16LittleEndian(point.Read(offset, 2)), BinaryPrimitives.ReadInt16LittleEndian(point.Read(offset + 2, 2)), BinaryPrimitives.ReadInt16LittleEndian(point.Read(offset + 4, 2)));
    public static NativeBattleEffectArena PointView(NativeBattleVector point) => PutPoint(NativeBattleEffectArena.Clear().MarkUnknown(0, 8), 0, point);
    public static NativeBattleEffectArena PutPoint(NativeBattleEffectArena target, int offset, NativeBattleVector point) => target.Write(offset, BitConverter.GetBytes(unchecked((short)point.X))).Write(offset + 2, BitConverter.GetBytes(unchecked((short)point.Y))).Write(offset + 4, BitConverter.GetBytes(unchecked((short)point.Z)));

    public static NativeBattleEffect54Frame ClearDwords701200(NativeBattleEffect54Frame frame, uint address, int count) => WriteBytes(frame, address, NativeBattleEffectArena.Clear().Write(0, new byte[checked(count * 4)]), checked(count * 4));
    public static NativeBattleEffect54Frame WriteCompletionByte(NativeBattleEffect54Frame frame, uint address, byte value) => WriteBytes(frame, address, NativeBattleEffectArena.Clear().Write(0, [value]), 1);
    public static NativeBattleFileStaging RequireStaging(NativeBattleEffect54Frame frame) => frame.Staging ?? throw new NotSupportedException("Effect54 requires its current temporary memory.");
    public static (NativeBattleEffect54Frame Frame, uint Address) Allocate(NativeBattleEffect54Frame frame, int length)
    {
        NativeBattleTemporaryAllocation allocation = NativeBattleTemporaryMemory.Allocate5082B0(RequireStaging(frame), length);
        return (frame with { Staging = allocation.Staging }, allocation.Address);
    }
    public static NativeBattleEffect54Frame Release(NativeBattleEffect54Frame frame, int length) => frame with { Staging = NativeBattleTemporaryMemory.Release5082D0(RequireStaging(frame), length) };
    public static NativeBattleEffectArena Context(NativeBattleEffect54Frame frame, uint address, int length) => ReadBytes(frame, address, length);
    public static NativeBattleEffect54Frame PublishContext(NativeBattleEffect54Frame frame, uint address, NativeBattleEffectArena context, int length) => WriteBytes(frame, address, context, length);
    public static NativeBattleGeometryRegisterStep Registers(NativeBattleEffect54Frame frame) => new(frame.Memory.GeometryRegisters ?? throw new NotSupportedException("Effect54 requires current geometry registers."), frame.Memory.ScriptedColorRegisters ?? throw new NotSupportedException("Effect54 requires current arithmetic registers."));
    public static NativeBattleEffect54Frame Publish(NativeBattleEffect54Frame frame, NativeBattleGeometryRegisterStep step) => frame with { Memory = frame.Memory with { GeometryRegisters = step.Geometry, ScriptedColorRegisters = step.Colors } };
    public static NativeBattleEffect54Frame LoadMatrix(NativeBattleEffect54Frame frame, NativeBattlePackedMatrix32 matrix, bool rotation = true, bool translation = true)
    {
        return frame with { Memory = NativeBattleGeometry.LoadStrictPackedMatrix(frame.Memory, matrix, rotation, translation, 54) };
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
        return NativeBattleEffectTaskMemory.CopyPayloadWithResourcePointers(54, task, offset, source, length);
    }
    public static short Signed(NativeBattleModulePoolTask task, int offset) => unchecked((short)task.ReadWord(offset));
    public static NativeBattlePackedMatrix32 Packed(NativeBattleEffectArena arena, int offset = 0)
    {
        (byte[] bytes, bool[] known) = arena.ReadSnapshot(offset, 32);
        return new(bytes.ToImmutableArray(), known.ToImmutableArray());
    }
    public static NativeBattleEffect54Frame ClearBytes(NativeBattleEffect54Frame frame, uint address, int length) => WriteBytes(frame, address, NativeBattleEffectArena.Clear().Write(0, new byte[length]), length);
    public static NativeBattleEffectParameters Parameters(NativeBattleEffect54Frame frame) => frame.Effect.Parameters ?? throw new NotSupportedException("Effect54 requires its current action parameters.");
    public static NativeBattleEffectArena Source(NativeBattleEffect54Frame frame, NativeBattleEffect54Resources resources, uint address, int length) => NativeBattleEffectArena.Clear().Write(0, resources.ReadResource(RequireStaging(frame), address, length));
    private static bool Contains(uint start, int extent, uint address, int length) => length >= 0 && address >= start && (ulong)address + (uint)length <= (ulong)start + (uint)extent;
    private static NativeBattleEffect54Frame WithPool(NativeBattleEffect54Frame frame, int index, NativeBattleEffectTaskPool pool) => frame with { Effect = frame.Effect with { Pools = frame.Effect.Pools.SetItem(index, pool) } };
}
