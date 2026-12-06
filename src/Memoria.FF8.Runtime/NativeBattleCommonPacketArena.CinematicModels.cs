using System.Buffers;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleCommonPacketArena
{
    internal static (NativeBattlePrimitiveProcess Process, NativeBattleLogicalOrdering Ordering, ImmutableArray<NativeBattlePrimitiveReference> References) AppendCinematicModel(NativeBattlePrimitiveProcess process, NativeBattleLogicalOrdering ordering, NativeBattleModelPrimitiveBatch packets, int allocationBytes)
    {
        process.Validate();
        int start = process.ByteCursor ?? throw new NotSupportedException("Native cinematic model packets require their current COMMON cursor.");
        string bank = process.PacketBank ?? throw new NotSupportedException("Native cinematic model packets require their current COMMON bank.");
        NativeBattleCommonPacketTransaction memory = process.CommonTransaction ?? throw new NotSupportedException("Native cinematic model packets require the current COMMON draw transaction.");
        if (packets.IsEmpty || !packets.UsesRawRows || !BitConverter.IsLittleEndian || allocationBytes <= 0 || start > process.CommonPacketWriteCapacity - allocationBytes)
        {
            throw new InvalidDataException("Native cinematic model packets leave their bounded COMMON allocation.");
        }

        ImmutableArray<NativeBattlePrimitiveReference>.Builder references = ImmutableArray.CreateBuilder<NativeBattlePrimitiveReference>(packets.Count);
        int cursor = start;
        for (int index = 0; index < packets.Count; index++)
        {
            ReadOnlySpan<uint> words = packets.ReadWords(index).AsSpan();
            bool quad = words.Length == 10;
            if ((!quad && words.Length != 8) || words.Length != 1 + (words[0] >> 24) || packets.ReadPhysicalWriteMask(index) != NativeBattleGeometryPackets.RawPhysicalWriteMask(quad))
            {
                throw new InvalidDataException("Native cinematic model packet has an unsupported physical word or write-mask layout.");
            }
            references.Add(new(bank, process.PacketBuffer, cursor));
            cursor = checked(cursor + words.Length * sizeof(uint));
        }
        if (cursor - start != allocationBytes)
        {
            throw new InvalidDataException("Native cinematic model packets disagree with the final COMMON cursor.");
        }
        _ = process.CommonSlices(start, allocationBytes);

        ImmutableArray<NativeBattlePrimitiveReference> accepted = references.MoveToImmutable();
        NativeBattlePlacedModelPrimitives placed = new(packets, accepted, null, null);
        const uint unlinked = uint.MaxValue;
        uint[]? rented = null;
        Span<uint> headers = packets.Count <= 128 ? stackalloc uint[packets.Count] : (rented = ArrayPool<uint>.Shared.Rent(packets.Count)).AsSpan(0, packets.Count);
        try
        {
            // Validate and provision every ordering link before touching the physical COMMON buffers.
            // A rejected tail then rolls the builder back without exposing an accepted prefix.
            using NativeBattleLogicalOrdering.Builder links = new(ordering);
            for (int index = 0; index < packets.Count; index++)
            {
                NativeBattlePrimitiveReference reference = placed.ReadPacket(index);
                bool quad = packets.ReadWords(index).Length == 10;
                InvalidatePacketStores(links, bank, process.PacketBuffer, reference.ByteOffset, NativeBattleGeometryPackets.RawPhysicalWriteMask(quad).AsSpan());
                bool linked = links.ProxyCount < NativeBattlePrimitiveOrdering.ProxyCapacity;
                links.PrependPlacedModel(placed, index);
                headers[index] = linked ? links.LastHeaderLink & 0xFFFFFFu : unlinked;
            }

            for (int index = 0; index < packets.Count; index++)
            {
                ReadOnlySpan<uint> words = packets.ReadWords(index).AsSpan();
                uint? header = headers[index] == unlinked ? null : headers[index];
                memory.AppendPacket(process, placed.ReadPacket(index).ByteOffset, MemoryMarshal.AsBytes(words), NativeBattleGeometryPackets.RawPhysicalWriteMask(words.Length == 10).AsSpan(), header);
            }
            return (process with { ByteCursor = cursor }, links.Commit(), accepted);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<uint>.Shared.Return(rented);
            }
        }
    }
}
