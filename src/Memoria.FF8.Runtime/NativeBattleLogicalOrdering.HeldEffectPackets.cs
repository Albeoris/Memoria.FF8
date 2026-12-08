using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

internal readonly record struct NativeBattleReturnedEffectOwner(uint Descriptor, BattleActionHeaderReference Header);

internal sealed record NativeBattleHeldEffectPacket(int Bucket, ImmutableArray<uint> Words, ushort Flags, ImmutableArray<int> Depths, ImmutableArray<BattleSceneScreenPoint>? ProjectedCoordinates, NativeBattlePilotVisualGeometry? Geometry, NativeBattleScreenCoverage? Coverage);

internal sealed record NativeBattleHeldEffectPackets(NativeBattleReturnedEffectOwner Source, ImmutableArray<NativeBattleHeldEffectPacket> Packets)
{
    internal const string BankName = "HeldEffect";

    internal NativeBattleLogicalOrdering Replay(NativeBattleReturnedEffectOwner source, NativeBattleLogicalOrdering ordering, NativeBattlePrimitiveTables tables)
    {
        if (source != Source || source.Descriptor == 0 || Packets.IsDefault)
        {
            throw new InvalidDataException("Held battle packets must belong to the same active returned descriptor and action header.");
        }
        tables.Validate();
        using NativeBattleLogicalOrdering.Builder links = new(ordering);
        if (Packets.Length > NativeBattlePrimitiveOrdering.ProxyCapacity - links.ProxyCount)
        {
            throw new NotSupportedException("Held battle packets would exceed the current ordering proxy capacity.");
        }
        int offset = 0;
        byte buffer = ordering.TableBuffer ?? throw new InvalidDataException("Held battle packets require the current ordering table bank.");
        foreach (NativeBattleHeldEffectPacket packet in Packets)
        {
            ValidateCommands(packet.Words, tables.WordLengths);
            links.Prepend(packet.Bucket, new(BankName, buffer, offset), packet.Words, packet.Flags, packet.Depths, projectedCoordinates: packet.ProjectedCoordinates, pilotGeometry: packet.Geometry, screenCoverage: packet.Coverage);
            offset = checked(offset + packet.Words.Length * sizeof(uint));
        }
        return links.ToImmutable();
    }

    private static void ValidateCommands(ImmutableArray<uint> words, ImmutableArray<byte> wordLengths)
    {
        if (words.IsDefaultOrEmpty || 1 + (words[0] >> 24) != words.Length)
        {
            throw new InvalidDataException("Held battle packets require a complete normalized native packet.");
        }
        for (int index = 1; index < words.Length;)
        {
            byte opcode = (byte)(words[index] >> 24);
            if (opcode is not (0 or >= 0x20 and <= 0x7F or 0xE1))
            {
                throw new NotSupportedException($"Held battle packet opcode 0x{opcode:X2} requires its original replay ownership.");
            }
            int count = opcode == 0 ? 1 : Math.Max(1, (int)wordLengths[opcode]);
            if (count > words.Length - index)
            {
                throw new InvalidDataException("Held battle packet ends inside an original command.");
            }
            index += count;
        }
    }
}

internal sealed class NativeBattleHeldPacketCapture(NativeBattleReturnedEffectOwner source, Func<bool> hasOpenOrderingScope, Action release) : IDisposable
{
    private bool disposed;

    internal List<NativeBattleHeldEffectPacket?> Packets { get; } = [];

    internal NativeBattleHeldEffectPackets Complete()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (hasOpenOrderingScope() || Packets.Contains(null))
        {
            throw new NotSupportedException("This returned effect uses an ordering path outside the bounded held-packet contract.");
        }
        var completed = new NativeBattleHeldEffectPackets(source, Packets.Select(packet => packet!).ToImmutableArray());
        Dispose();
        return completed;
    }

    public void Dispose()
    {
        if (!disposed)
        {
            release();
            disposed = true;
        }
    }
}

public sealed partial record NativeBattleLogicalOrdering
{
    internal NativeBattleHeldPacketCapture BeginReturnedEffectPacketCapture(NativeBattleReturnedEffectOwner source)
    {
        if (source.Descriptor == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(source));
        }
        return RequireOwner().BeginReturnedEffectPacketCapture(source);
    }

    private sealed partial class Owner
    {
        private NativeBattleHeldPacketCapture? heldPacketCapture;

        internal NativeBattleHeldPacketCapture BeginReturnedEffectPacketCapture(NativeBattleReturnedEffectOwner source)
        {
            if (heldPacketCapture is not null || HasMarks)
            {
                throw new InvalidOperationException("Held battle packet capture must start at the outer producer boundary.");
            }
            var capture = new NativeBattleHeldPacketCapture(source, () => HasMarks, () => heldPacketCapture = null);
            heldPacketCapture = capture;
            return capture;
        }
    }
}
