using System.Buffers.Binary;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect167BodyDrawing
{
    private readonly struct BodyTemporary : IDisposable
    {
        private const int Length = 464;
        private readonly NativeBattleEffectArena arena;
        private readonly byte[]? data;
        private readonly bool[]? known;
        private readonly bool[]? written;

        internal BodyTemporary(NativeBattleEffectArena arena, bool detached = false)
        {
            this.arena = arena;
            if (detached)
            {
                data = new byte[Length];
                known = new bool[Length];
                written = new bool[Length];
                arena.ReadWithKnownness(0, data, known);
            }
        }

        internal ushort Word(int offset) => data is null ? arena.ReadUInt16(offset) : BinaryPrimitives.ReadUInt16LittleEndian(RequireKnown(offset, 2));
        internal uint Dword(int offset) => data is null ? arena.ReadUInt32(offset) : BinaryPrimitives.ReadUInt32LittleEndian(RequireKnown(offset, 4));
        internal short Signed(int offset) => unchecked((short)Word(offset));

        internal void ReadInto(int offset, Span<byte> destination)
        {
            if (data is null)
            {
                arena.ReadInto(offset, destination);
            }
            else
            {
                RequireKnown(offset, destination.Length).CopyTo(destination);
            }
        }

        internal void ReadWithKnownness(int offset, Span<byte> destination, Span<bool> destinationKnown)
        {
            if (data is null)
            {
                arena.ReadWithKnownness(offset, destination, destinationKnown);
            }
            else
            {
                data.AsSpan(offset, destination.Length).CopyTo(destination);
                known.AsSpan(offset, destination.Length).CopyTo(destinationKnown);
            }
        }

        internal BodyPoint ReadPoint(int offset)
        {
            if (data is not null)
            {
                return BodyPoint.Read(data.AsSpan(offset, 8), known.AsSpan(offset, 8));
            }
            Span<byte> bytes = stackalloc byte[8];
            Span<bool> flags = stackalloc bool[8];
            arena.ReadWithKnownness(offset, bytes, flags);
            return BodyPoint.Read(bytes, flags);
        }

        internal void Put(int offset, uint value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
            Write(offset, bytes);
        }

        internal void PutWord(int offset, ushort value)
        {
            Span<byte> bytes = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
            Write(offset, bytes);
        }

        internal void Write(int offset, ReadOnlySpan<byte> bytes)
        {
            if (data is null)
            {
                arena.Write(offset, bytes);
            }
            else
            {
                bytes.CopyTo(data.AsSpan(offset, bytes.Length));
                known.AsSpan(offset, bytes.Length).Fill(true);
                written.AsSpan(offset, bytes.Length).Fill(true);
            }
        }

        internal void CopyCorner(NativeBattleEffectArena scratch, int sourceOffset, int destinationOffset)
        {
            if (data is null)
            {
                NativeBattleEffectNodeContextMemory.Copy(scratch, sourceOffset, arena, destinationOffset, 8);
            }
            else
            {
                scratch.ReadWithKnownness(sourceOffset, data.AsSpan(destinationOffset, 8), known.AsSpan(destinationOffset, 8));
                written.AsSpan(destinationOffset, 8).Fill(true);
            }
        }

        internal void MarkUnknown(int offset, int count)
        {
            if (data is null)
            {
                arena.MarkUnknown(offset, count);
            }
            else
            {
                known.AsSpan(offset, count).Clear();
                written.AsSpan(offset, count).Fill(true);
            }
        }

        public void Dispose()
        {
            if (written is not null)
            {
                // Publish even when native decoding fails: direct callers can still
                // observe reached writes through the supplied temporary arena.
                for (int first = 0; first < written.Length;)
                {
                    if (!written[first])
                    {
                        first++;
                        continue;
                    }
                    int end = first + 1;
                    while (end < written.Length && written[end])
                    {
                        end++;
                    }
                    int count = end - first;
                    arena.WriteWithKnownness(first, data.AsSpan(first, count), known.AsSpan(first, count));
                    first = end;
                }
            }
        }

        private ReadOnlySpan<byte> RequireKnown(int offset, int count)
        {
            if (known.AsSpan(offset, count).Contains(false))
            {
                throw new NotSupportedException("Body drawing requires its current temporary bytes.");
            }
            return data.AsSpan(offset, count);
        }
    }
}
