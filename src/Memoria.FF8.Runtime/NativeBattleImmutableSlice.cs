using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

// Zero means empty. Positive addresses encode a one-based page, offset and length minus one.
// Negative addresses index the table of slices outside the compact range.
internal readonly record struct NativeBattleImmutableSliceAddress(int Value)
{
    private const int PageBits = 9;
    internal const int PageLength = 1 << PageBits;
    internal const int MaximumPage = int.MaxValue >> (2 * PageBits);

    internal bool IsEmpty => Value == 0;
    internal int Page => Value >> (2 * PageBits);
    internal int Start => (Value >> PageBits) & (PageLength - 1);
    internal int Count => (Value & (PageLength - 1)) + 1;

    internal static NativeBattleImmutableSliceAddress Pack(int page, int start, int count)
    {
        return new((page << (2 * PageBits)) | (start << PageBits) | (count - 1));
    }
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

    internal readonly struct PageTable(ImmutableArray<T[]> pages, ImmutableArray<NativeBattleImmutableSlice<T>> overflow)
    {
        internal NativeBattleImmutableSlice<T> Read(NativeBattleImmutableSliceAddress address)
        {
            if (address.IsEmpty)
            {
                return ImmutableArray<T>.Empty;
            }
            if (address.Value < 0)
            {
                return overflow[~address.Value];
            }
            T[] page = pages[address.Page - 1];
            return new(ImmutableCollectionsMarshal.AsImmutableArray(page), address.Start, address.Count);
        }
    }

    /// <summary>Appends disjoint slices. A batch never publishes its slices before freezing all its builders.</summary>
    internal sealed class Builder(bool indexPages = false)
    {
        private List<NativeBattleImmutableSlice<T>>? overflow;
        private readonly List<T[]>? pages = indexPages ? [] : null;
        private T[]? active;
        private int length;
        private bool frozen;

        internal NativeBattleImmutableSlice<T> Append(ReadOnlySpan<T> values, int pageLength = NativeBattleImmutableSliceAddress.PageLength)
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
                active = new T[Math.Max(Math.Min(pageLength, NativeBattleImmutableSliceAddress.PageLength), values.Length)];
                pages?.Add(active);
                length = 0;
            }
            values.CopyTo(active.AsSpan(length));
            NativeBattleImmutableSlice<T> result = new(ImmutableCollectionsMarshal.AsImmutableArray(active), length, values.Length);
            length += values.Length;
            return result;
        }

        internal NativeBattleImmutableSliceAddress AppendAddress(ReadOnlySpan<T> values, int pageLength = NativeBattleImmutableSliceAddress.PageLength)
        {
            List<T[]> indexed = pages ?? throw new InvalidOperationException("Packet slice addresses require their page table owner.");
            NativeBattleImmutableSlice<T> slice = Append(values, pageLength);
            if (slice.IsEmpty)
            {
                return default;
            }
            if (indexed.Count <= NativeBattleImmutableSliceAddress.MaximumPage && slice.Length <= NativeBattleImmutableSliceAddress.PageLength)
            {
                return NativeBattleImmutableSliceAddress.Pack(indexed.Count, slice.start, slice.Length);
            }
            overflow ??= [];
            overflow.Add(slice);
            return new(-overflow.Count);
        }

        internal PageTable FreezePageTable()
        {
            List<T[]> indexed = pages ?? throw new InvalidOperationException("Packet slice addresses require their page table owner.");
            ImmutableArray<T[]> retained = [.. indexed];
            indexed.Clear();
            Freeze();
            ImmutableArray<NativeBattleImmutableSlice<T>> extended = overflow is null ? [] : [.. overflow];
            overflow = null;
            return new(retained, extended);
        }

        internal void Freeze()
        {
            frozen = true;
            active = null;
        }
    }
}
