using System.Buffers.Binary;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffectPacketArena
{
    /// <summary>Apply ordered native stores and links, including rejected attempts and nonsequential E1/draw packet insertion.</summary>
    public static NativeBattleEffectPacketWrite Append(NativeBattleEffectMemory memory, int cursor, NativeBattleLogicalOrdering ordering, NativeBattleGfGeometryBatch batch, ushort flags20 = 0, int? moduleDraw = null)
    {
        return Append(memory, cursor, ordering, batch, flags20, moduleDraw, NativeBattleEffectArena.Length);
    }

    internal static NativeBattleEffectPacketWrite Append(NativeBattleEffectMemory memory, int cursor, NativeBattleLogicalOrdering ordering, NativeBattleGfGeometryBatch batch, ushort flags20, int? moduleDraw, int capacity, int? orderingBucket = null)
    {
        using NativeBattleEffectArenaWriter arena = new(memory.Arena ?? throw new NotSupportedException("Native effect packet attempts require their actual571870 arena bytes."));
        using NativeBattleLogicalOrdering.Builder links = new(ordering);
        AppendAttempts(arena, links, cursor, batch, flags20, moduleDraw, capacity: capacity, orderingBucket: orderingBucket);
        return new(memory with { Arena = arena.Freeze() }, checked(cursor + batch.AllocationBytes), links.ToImmutable());
    }

    public static NativeBattleEffectPacketWrite AppendPrivate(NativeBattleEffectMemory memory, int cursor, NativeBattleLogicalOrdering ordering, NativeBattleGfGeometryBatch batch, uint orderingAddress, ushort flags20 = 0, int? moduleDraw = null)
    {
        NativeBattleEffectArena source = memory.Arena ?? throw new NotSupportedException("Native private packets require their actual effect arena.");
        using NativeBattleEffectArenaTransaction? owned = source.Transaction is null ? new(source) : null;
        NativeBattleEffectArena view = owned?.View ?? source;
        using NativeBattleEffectArenaWriter arena = new(view);
        using NativeBattleLogicalOrdering.Builder links = new(ordering);
        AppendAttempts(arena, links, cursor, batch, flags20, moduleDraw, orderingAddress);
        return new(memory with { Arena = owned?.Freeze() ?? view }, checked(cursor + batch.AllocationBytes), links.ToImmutable());
    }

    internal static void AppendAttempts(NativeBattleEffectArenaWriter arena, NativeBattleLogicalOrdering.Builder links, int cursor, NativeBattleGfGeometryBatch batch, ushort flags20 = 0, int? moduleDraw = null, uint? privateOrderingAddress = null, string bank = "20DFAB8", int capacity = NativeBattleEffectArena.Length, int? orderingBucket = null)
    {
        using NativeBattlePhaseTiming.DetailScope timing = NativeBattlePhaseTiming.MeasureDetail(NativeBattleTimedDetail.EffectPacketAppend);
        if (batch.Attempts.IsDefault || batch.AllocationBytes < 0 || (batch.AllocationBytes & 3) != 0 || cursor < 0 || cursor > capacity - batch.AllocationBytes)
        {
            throw new InvalidDataException($"Native effect packet allocation of 0x{batch.AllocationBytes:X} bytes at 0x{cursor:X} is invalid for its 0x{capacity:X}-byte arena or has uninitialized stores.");
        }
        int acceptedEnd = 0;
        foreach (NativeBattleGfGeometryAttempt attempt in batch.Attempts)
        {
            if (attempt is null || attempt.Data.IsDefaultOrEmpty || attempt.WriteMask.IsDefault || attempt.WriteMask.Length != attempt.Data.Length || attempt.ByteOffsetRelative < 0 || (attempt.ByteOffsetRelative & 3) != 0 || (attempt.PacketLength & 3) != 0)
            {
                throw new InvalidDataException("Native effect packet attempt lacks its actual bounded stores or link address.");
            }
            int address = checked(cursor + attempt.ByteOffsetRelative);
            if (address > capacity - attempt.PacketLength)
            {
                throw new InvalidDataException("Native effect packet stores leave their selected arena extent.");
            }
            for (int offset = 0; offset < attempt.PacketLength;)
            {
                NativeBattleGfPacketByteState state = attempt.WriteMask[offset];
                int end = offset + 1;
                while (end < attempt.PacketLength && attempt.WriteMask[end] == state)
                {
                    end++;
                }
                if (state != NativeBattleGfPacketByteState.Untouched)
                {
                    links.InvalidatePacketRange(bank, 0, checked(address + offset), end - offset);
                }
                arena = state switch
                {
                    NativeBattleGfPacketByteState.Known => arena.Write(checked(address + offset), attempt.Data.AsSpan().Slice(offset, end - offset)),
                    NativeBattleGfPacketByteState.Unknown => arena.MarkUnknown(checked(address + offset), end - offset),
                    NativeBattleGfPacketByteState.Untouched => arena,
                    _ => throw new InvalidDataException("Native effect packet attempt has an unknown byte-write state.")
                };
                offset = end;
            }
            if (attempt.Primitive is { } primitive)
            {
                int end = checked(attempt.ByteOffsetRelative + attempt.PacketLength);
                //8DD260's first extended E1 occupies12 allocation bytes but only two logical command DWORDs; its final four bytes are untouched padding.
                if (primitive.Words.IsDefaultOrEmpty || primitive.Words.Length < 1 + (primitive.Words[0] >> 24) || primitive.Words.Length * 4 > attempt.PacketLength || end > batch.AllocationBytes)
                {
                    throw new InvalidDataException("Native linked effect packet leaves its accepted allocation.");
                }
                acceptedEnd = Math.Max(acceptedEnd, end);
                bool linked = links.ProxyCount < NativeBattlePrimitiveOrdering.ProxyCapacity;
                int bucket = orderingBucket ?? primitive.Bucket;
                int? rootOffset = null;
                uint proxyAddress = 0x1C48828u + (uint)(24 * links.ProxyCount);
                if (privateOrderingAddress is uint orderingBase)
                {
                    if (linked)
                    {
                        uint root = unchecked(orderingBase + (uint)(4 * bucket));
                        rootOffset = NativeBattleWaterExecutionFields.ArenaOffset(root, 4);
                        uint previous = BinaryPrimitives.ReadUInt32LittleEndian(arena.ReadCurrent(rootOffset.Value, 4));
                        links.PrependAddressed(previous, new(bank, 0, address), primitive.Words, flags20, primitive.VertexPayload4, moduleDraw, primitive.PilotGeometry, primitive.ScreenCoverage, primitive.SceneCapture, modelTextureOwner: primitive.ModelTextureOwner);
                    }
                }
                else
                {
                    links.Prepend(bucket, new(bank, 0, address), primitive.Words, flags20, primitive.VertexPayload4, moduleDraw, pilotGeometry: primitive.PilotGeometry, screenCoverage: primitive.ScreenCoverage, sceneCapture: primitive.SceneCapture, modelTextureOwner: primitive.ModelTextureOwner);
                }
                if (linked)
                {
                    arena = arena.Write(address, NativeBattleLogicalOrdering.LinkBytes(links.LastHeaderLink));
                    if (rootOffset is int root)
                    {
                        arena = arena.Write(root, BitConverter.GetBytes(proxyAddress));
                    }
                }
            }
        }
        if (acceptedEnd != batch.AllocationBytes && !batch.NativeUnlinkedAllocation)
        {
            throw new InvalidDataException("Native accepted effect packet extent differs from its original final cursor.");
        }
    }
}
