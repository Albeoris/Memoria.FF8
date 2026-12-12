using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleCommonPacketWrite(NativeBattlePrimitiveProcess Process, NativeBattleLogicalOrdering Ordering);

/// <summary>Apply exact ordered common-heap stores, rejected attempts and accepted native OT links.</summary>
public static partial class NativeBattleCommonPacketArena
{
    internal const uint UnlinkedPhysicalHeader = uint.MaxValue;
    internal static readonly ImmutableArray<NativeBattleGfPacketByteState> KnownLinkMask = [NativeBattleGfPacketByteState.Known, NativeBattleGfPacketByteState.Known, NativeBattleGfPacketByteState.Known];
    private static readonly ImmutableArray<NativeBattleGfPacketByteState> UnknownLinkMask = [NativeBattleGfPacketByteState.Unknown, NativeBattleGfPacketByteState.Unknown, NativeBattleGfPacketByteState.Unknown];
    private static readonly ImmutableArray<byte> UnknownLinkBytes = [0, 0, 0];

    public static NativeBattlePrimitiveProcess StorePrimitive(NativeBattlePrimitiveProcess process, int address, NativeBattleGeometryPrimitive primitive, bool linked)
    {
        if (process.CommonTransaction is { } transaction)
        {
            process.ValidateCommonPacketMemory();
            ValidatePrimitiveStore(process, address, primitive.Words, primitive.PhysicalWriteMask, linked && primitive.PhysicalWriteMask.HasValue);
            StorePrimitiveInTransaction(transaction, process, address, primitive.Words, primitive.PhysicalWriteMask, linked);
            return process;
        }
        return process.ApplyCommonWrites(PrimitiveStores(address, primitive, linked));
    }

    internal static void ValidatePrimitiveStore(NativeBattlePrimitiveProcess process, int address, NativeBattleImmutableSlice<uint> words, ImmutableArray<NativeBattleGfPacketByteState>? physicalWriteMask, bool writesHeader)
    {
        int byteLength = checked(words.Length * sizeof(uint));
        _ = process.CommonSlices(address, byteLength);
        if (physicalWriteMask is { } mask)
        {
            if (mask.IsDefault || mask.Length != byteLength)
            {
                throw new InvalidDataException("Native common packet batch requires matching data and original byte masks.");
            }
            NativeBattleCommonPacketTransaction.ValidateMask(mask.AsSpan());
        }
        if (writesHeader)
        {
            _ = process.CommonSlices(address, KnownLinkMask.Length);
        }
    }

    internal static void StorePrimitiveInTransaction(NativeBattleCommonPacketTransaction transaction, NativeBattlePrimitiveProcess process, int address, NativeBattleImmutableSlice<uint> words, ImmutableArray<NativeBattleGfPacketByteState>? physicalWriteMask, bool linked, uint? linkedHeader = null)
    {
        int byteLength = checked(words.Length * sizeof(uint));
        if (physicalWriteMask is not { } mask)
        {
            // Logical-only producers establish knowledge, not invented physical packet bytes.
            transaction.MarkUnknown(process, address, byteLength);
            if (linkedHeader is uint header)
            {
                ReadOnlySpan<byte> link = [(byte)header, (byte)(header >> 8), (byte)(header >> 16)];
                transaction.AppendPacket(process, address, link, KnownLinkMask.AsSpan(), null);
            }
            return;
        }
        byte[]? rented = null;
        Span<byte> data = byteLength <= 256 ? stackalloc byte[byteLength] : (rented = ArrayPool<byte>.Shared.Rent(byteLength)).AsSpan(0, byteLength);
        try
        {
            WritePrimitiveData(data, words, true);
            transaction.AppendPacket(process, address, data, mask.AsSpan(), linkedHeader);
            if (linked && !linkedHeader.HasValue)
            {
                transaction.MarkUnknown(process, address, KnownLinkMask.Length);
            }
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public static ImmutableArray<NativeBattleCommonPacketStore> PrimitiveStores(int address, NativeBattleGeometryPrimitive primitive, bool linked)
    {
        NativeBattleCommonPacketStore store = CreatePrimitiveStore(address, primitive.Words, primitive.PhysicalWriteMask);
        return linked && primitive.PhysicalWriteMask is not null ? [store, new(address, UnknownLinkBytes, UnknownLinkMask)] : [store];
    }

    internal static void AppendPrimitiveStores(ImmutableArray<NativeBattleCommonPacketStore>.Builder stores, int address, NativeBattleImmutableSlice<uint> words, ImmutableArray<NativeBattleGfPacketByteState>? physicalWriteMask, bool linked)
    {
        stores.Add(CreatePrimitiveStore(address, words, physicalWriteMask));
        if (linked && physicalWriteMask is not null)
        {
            stores.Add(new(address, UnknownLinkBytes, UnknownLinkMask));
        }
    }

    private static NativeBattleCommonPacketStore CreatePrimitiveStore(int address, NativeBattleImmutableSlice<uint> words, ImmutableArray<NativeBattleGfPacketByteState>? physicalWriteMask)
    {
        byte[] data = new byte[checked(4 * words.Length)];
        ImmutableArray<NativeBattleGfPacketByteState> mask;
        if (physicalWriteMask is { } physicalMask)
        {
            mask = physicalMask;
        }
        else
        {
            // TODO(TD-009): Other logical emitters do not yet establish actual padding/rejected stores.
            mask = Enumerable.Repeat(NativeBattleGfPacketByteState.Unknown, data.Length).ToImmutableArray();
        }
        WritePrimitiveData(data, words, physicalWriteMask.HasValue);
        return new(address, ImmutableCollectionsMarshal.AsImmutableArray(data), mask);
    }

    private static void WritePrimitiveData(Span<byte> data, NativeBattleImmutableSlice<uint> words, bool physical)
    {
        if (!physical)
        {
            data.Clear();
            return;
        }
        for (int index = 0; index < words.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data[(sizeof(uint) * index)..], words[index]);
        }
    }

    public static NativeBattleCommonPacketWrite Append(NativeBattlePrimitiveProcess process, NativeBattleLogicalOrdering ordering, NativeBattleGfGeometryBatch batch, ushort flags20 = 0, int? moduleDraw = null)
    {
        return Append(process, ordering, batch, flags20, moduleDraw, null);
    }

    internal static NativeBattleCommonPacketWrite Append(NativeBattlePrimitiveProcess process, NativeBattleLogicalOrdering ordering, NativeBattleGfGeometryBatch batch, ushort flags20, int? moduleDraw, int? orderingBucket)
    {
        var written = AppendCore(process, ordering, batch, flags20, moduleDraw, orderingBucket);
        return new(written.Process, written.Ordering);
    }

    internal static (NativeBattlePrimitiveProcess Process, NativeBattleLogicalOrdering Ordering) AppendCore(NativeBattlePrimitiveProcess process, NativeBattleLogicalOrdering ordering, NativeBattleGfGeometryBatch batch, ushort flags20, int? moduleDraw, int? orderingBucket)
    {
        process.Validate();
        int start = process.ByteCursor ?? throw new NotSupportedException("Native common packet receipts require their allocated current cursor.");
        string bank = process.PacketBank ?? throw new NotSupportedException("Native common packet receipts require their allocated physical bank.");
        int capacity = process.CommonPacketWriteCapacity;
        if (batch.Attempts.IsDefault || batch.AllocationBytes < 0 || (batch.AllocationBytes & 3) != 0 || start > capacity - batch.AllocationBytes)
        {
            throw new InvalidDataException("Native common packet receipts require their bounded aligned final allocation.");
        }
        uint[]? rented = null;
        Span<uint> headers = batch.Attempts.Length <= 128 ? stackalloc uint[batch.Attempts.Length] : (rented = ArrayPool<uint>.Shared.Rent(batch.Attempts.Length)).AsSpan(0, batch.Attempts.Length);
        try
        {
            using NativeBattleLogicalOrdering.Builder links = new(ordering);
            int acceptedEnd = 0;
            int writeEnd = start;
            // Validate every store and provision its ordering link before mutating any COMMON bytes.
            for (int index = 0; index < batch.Attempts.Length; index++)
            {
                NativeBattleGfGeometryAttempt attempt = batch.Attempts[index];
                if (attempt is null || attempt.Data.IsDefaultOrEmpty || attempt.WriteMask.IsDefault || attempt.WriteMask.Length != attempt.Data.Length || attempt.ByteOffsetRelative < 0 || (attempt.ByteOffsetRelative & 3) != 0 || (attempt.PacketLength & 3) != 0)
                {
                    throw new InvalidDataException("Native common packet receipt lacks its original aligned stores and mask.");
                }
                int address = checked(start + attempt.ByteOffsetRelative);
                int end = checked(attempt.ByteOffsetRelative + attempt.PacketLength);
                ReadOnlySpan<NativeBattleGfPacketByteState> mask = attempt.WriteMask.AsSpan();
                NativeBattleCommonPacketTransaction.ValidateMask(mask);
                _ = process.CommonSlices(address, attempt.PacketLength);
                writeEnd = Math.Max(writeEnd, checked(address + attempt.PacketLength));
                InvalidatePacketStores(links, bank, process.PacketBuffer, address, mask);
                headers[index] = UnlinkedPhysicalHeader;
                if (attempt.Primitive is not { } primitive)
                {
                    continue;
                }
                if (primitive.Words.IsDefaultOrEmpty || primitive.Words.Length < 1 + (primitive.Words[0] >> 24) || primitive.Words.Length * 4 > attempt.PacketLength || end > batch.AllocationBytes)
                {
                    throw new InvalidDataException("Native linked common packet leaves its accepted allocation.");
                }
                bool linked = links.ProxyCount < NativeBattlePrimitiveOrdering.ProxyCapacity;
                links.Prepend(orderingBucket ?? primitive.Bucket, new(bank, process.PacketBuffer, address), primitive.Words, flags20, primitive.VertexPayload4, moduleDraw, pilotGeometry: primitive.PilotGeometry, screenCoverage: primitive.ScreenCoverage, sceneCapture: primitive.SceneCapture, modelTextureOwner: primitive.ModelTextureOwner);
                if (linked)
                {
                    headers[index] = links.LastHeaderLink & 0xFFFFFFu;
                }
                acceptedEnd = Math.Max(acceptedEnd, end);
            }
            if (acceptedEnd != batch.AllocationBytes && !batch.NativeUnlinkedAllocation)
            {
                throw new InvalidDataException("Native common packet accepted extent differs from its final physical cursor.");
            }
            process = process.ApplyCommonPacketAttempts(start, writeEnd, batch.Attempts, headers);
            return (process with { ByteCursor = checked(start + batch.AllocationBytes) }, links.Commit());
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<uint>.Shared.Return(rented);
            }
        }
    }

    private static void InvalidatePacketStores(NativeBattleLogicalOrdering.Builder links, string bank, byte buffer, int address, ReadOnlySpan<NativeBattleGfPacketByteState> mask)
    {
        for (int offset = 0; offset < mask.Length;)
        {
            NativeBattleGfPacketByteState state = mask[offset];
            int runEnd = offset + 1;
            while (runEnd < mask.Length && mask[runEnd] == state)
            {
                runEnd++;
            }
            if (state != NativeBattleGfPacketByteState.Untouched)
            {
                links.InvalidatePacketRange(bank, buffer, checked(address + offset), runEnd - offset);
            }
            offset = runEnd;
        }
    }
}
