using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

internal readonly record struct NativeBattleImmutableSliceAddress(int Page, ushort Start, ushort Count)
{
    internal bool IsEmpty => Page == 0;
}

/// <summary>A value span retained on an owned immutable packet page.</summary>
internal readonly struct NativeBattleImmutableSlice<T> where T : unmanaged
{
    private readonly ImmutableArray<T> page;
    private readonly int start;

    private NativeBattleImmutableSlice(ImmutableArray<T> page, int start, int length)
    {
        this.page = page;
        this.start = start;
        Length = length;
    }

    internal int Length { get; }
    internal bool IsDefault => page.IsDefault;
    internal bool IsEmpty => Length == 0;
    internal bool IsDefaultOrEmpty => IsEmpty;
    internal T this[int index] => AsSpan()[index];

    internal ReadOnlySpan<T> AsSpan()
    {
        return page.AsSpan(start, Length);
    }

    internal NativeBattleImmutableSlice<T> Slice(int offset, int length)
    {
        _ = AsSpan().Slice(offset, length);
        return new(page, start + offset, length);
    }

    internal ImmutableArray<T> ToImmutableArray()
    {
        return page.IsDefault || start == 0 && Length == page.Length ? page : ImmutableArray.Create(AsSpan());
    }

    public static implicit operator NativeBattleImmutableSlice<T>(ImmutableArray<T> values)
    {
        return new(values, 0, values.IsDefault ? 0 : values.Length);
    }

    internal readonly struct PageTable(ImmutableArray<T[]> pages)
    {
        internal NativeBattleImmutableSlice<T> Read(NativeBattleImmutableSliceAddress address)
        {
            if (address.IsEmpty)
            {
                return ImmutableArray<T>.Empty;
            }
            T[] page = pages[address.Page - 1];
            // An oversized slice has an exact page of its own.
            int count = address.Count == 0 ? page.Length : address.Count;
            return new(ImmutableCollectionsMarshal.AsImmutableArray(page), address.Start, count);
        }
    }

    /// <summary>Appends disjoint slices. A batch never publishes its slices before freezing all its builders.</summary>
    internal sealed class Builder(bool indexPages = false)
    {
        private const int PageLength = 512;
        private readonly List<T[]>? pages = indexPages ? [] : null;
        private T[]? active;
        private int length;
        private bool frozen;

        internal NativeBattleImmutableSlice<T> Append(ReadOnlySpan<T> values)
        {
            if (frozen)
            {
                throw new InvalidOperationException("Published packet pages cannot be changed.");
            }
            if (values.IsEmpty)
            {
                return ImmutableArray<T>.Empty;
            }
            if (active is null || active.Length - length < values.Length)
            {
                active = new T[Math.Max(PageLength, values.Length)];
                pages?.Add(active);
                length = 0;
            }
            values.CopyTo(active.AsSpan(length));
            NativeBattleImmutableSlice<T> result = new(ImmutableCollectionsMarshal.AsImmutableArray(active), length, values.Length);
            length += values.Length;
            return result;
        }

        internal NativeBattleImmutableSliceAddress AppendAddress(ReadOnlySpan<T> values)
        {
            List<T[]> indexed = pages ?? throw new InvalidOperationException("Packet slice addresses require their page table owner.");
            NativeBattleImmutableSlice<T> slice = Append(values);
            return slice.IsEmpty ? default : new(indexed.Count, checked((ushort)slice.start), slice.Length > ushort.MaxValue ? (ushort)0 : (ushort)slice.Length);
        }

        internal PageTable FreezePageTable()
        {
            List<T[]> indexed = pages ?? throw new InvalidOperationException("Packet slice addresses require their page table owner.");
            ImmutableArray<T[]> retained = [.. indexed];
            indexed.Clear();
            Freeze();
            return new(retained);
        }

        internal void Freeze()
        {
            frozen = true;
            active = null;
        }
    }
}
