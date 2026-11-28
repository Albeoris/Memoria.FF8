using System.Collections;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

/// <summary>Keeps sparse range insertion local to a page while preserving ordered access for receipts and rollback.</summary>
internal struct NativeBattleArenaRangeList : IReadOnlyList<(int Offset, int End)>
{
    private const int PageSize = 256;
    private const int SplitSize = PageSize / 2;
    private List<(int Offset, int End)>? small = [];
    private List<Page>? pages;
    private Stack<Page>? spare;

    public NativeBattleArenaRangeList()
    {
    }

    private sealed class Page
    {
        internal readonly (int Offset, int End)[] Values = new (int, int)[PageSize];
        internal int Start;
        internal int Count;
    }

    public int Count { get; private set; }

    public (int Offset, int End) this[int index]
    {
        get
        {
            if (small is not null)
            {
                return small[index];
            }
            Page page = pages![FindPage(index)];
            return page.Values[index - page.Start];
        }
        set
        {
            if (small is not null)
            {
                small[index] = value;
                return;
            }
            Page page = pages![FindPage(index)];
            page.Values[index - page.Start] = value;
        }
    }

    internal void EnsureCapacity(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        int additional = capacity - Count;
        if (additional <= 0)
        {
            return;
        }
        if (small is not null)
        {
            if (capacity <= PageSize)
            {
                small.EnsureCapacity(capacity);
                return;
            }
            Page first = new() { Count = small.Count };
            small.CopyTo(first.Values);
            pages = [first];
            spare = new();
            small = null;
        }

        List<Page> active = pages!;
        Stack<Page> available = spare!;
        // Each existing page can split once; subsequent splits require another half-page of added records.
        int splits = Math.Min(additional, checked(active.Count + additional / SplitSize));
        active.EnsureCapacity(checked(active.Count + splits));
        available.EnsureCapacity(checked(active.Count + Math.Max(splits, available.Count)));
        while (available.Count < splits)
        {
            available.Push(new());
        }
    }

    internal void Add((int Offset, int End) value)
    {
        Insert(Count, value);
    }

    internal void Insert(int index, (int Offset, int End) value)
    {
        if (small is not null && Count < PageSize)
        {
            small.Insert(index, value);
            Count++;
            return;
        }
        if (small is not null)
        {
            EnsureCapacity(checked(Count + 1));
        }
        List<Page> active = pages!;
        int pageIndex = index == Count ? active.Count - 1 : FindPage(index);
        Page page = active[pageIndex];
        if (page.Count == PageSize)
        {
            if (spare!.Count == 0 || active.Count == active.Capacity)
            {
                EnsureCapacity(checked(Count + 1));
            }
            Page next = spare.Pop();
            next.Start = page.Start + SplitSize;
            next.Count = SplitSize;
            page.Values.AsSpan(SplitSize, SplitSize).CopyTo(next.Values);
            page.Count = SplitSize;
            active.Insert(pageIndex + 1, next);
            if (index >= next.Start)
            {
                pageIndex++;
                page = next;
            }
        }
        int local = index - page.Start;
        Array.Copy(page.Values, local, page.Values, local + 1, page.Count - local);
        page.Values[local] = value;
        page.Count++;
        Count++;
        ShiftPagesAfter(pageIndex, 1);
    }

    internal void RemoveAt(int index)
    {
        if (small is not null)
        {
            small.RemoveAt(index);
            Count--;
            return;
        }
        List<Page> active = pages!;
        int pageIndex = FindPage(index);
        Page page = active[pageIndex];
        int local = index - page.Start;
        page.Count--;
        Array.Copy(page.Values, local + 1, page.Values, local, page.Count - local);
        Count--;
        ShiftPagesAfter(pageIndex, -1);
        if (page.Count == 0 && active.Count > 1)
        {
            active.RemoveAt(pageIndex);
            spare!.Push(page);
        }
    }

    internal void Clear()
    {
        if (small is not null)
        {
            small.Clear();
        }
        else
        {
            List<Page> active = pages!;
            active[0].Count = 0;
            for (int index = active.Count - 1; index > 0; index--)
            {
                spare!.Push(active[index]);
            }
            active.RemoveRange(1, active.Count - 1);
        }
        Count = 0;
    }

    internal int FindFirstEndingAfter(int offset, bool includeTouching)
    {
        if (small is { } values)
        {
            return Search(CollectionsMarshal.AsSpan(values), offset, includeTouching);
        }
        List<Page> active = pages!;
        int first = 0;
        int last = Count == 0 ? 0 : active.Count;
        while (first < last)
        {
            int middle = first + (last - first) / 2;
            Page page = active[middle];
            if (IsBefore(page.Values[page.Count - 1].End, offset, includeTouching))
            {
                first = middle + 1;
            }
            else
            {
                last = middle;
            }
        }
        if (first == active.Count || Count == 0)
        {
            return Count;
        }
        Page selected = active[first];
        return selected.Start + Search(selected.Values.AsSpan(0, selected.Count), offset, includeTouching);
    }

    private static int Search(ReadOnlySpan<(int Offset, int End)> values, int offset, bool includeTouching)
    {
        int first = 0;
        int last = values.Length;
        while (first < last)
        {
            int middle = first + (last - first) / 2;
            if (IsBefore(values[middle].End, offset, includeTouching))
            {
                first = middle + 1;
            }
            else
            {
                last = middle;
            }
        }
        return first;
    }

    private static bool IsBefore(int end, int offset, bool includeTouching)
    {
        return end < offset || !includeTouching && end == offset;
    }

    private int FindPage(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Count);
        List<Page> active = pages!;
        int first = 0;
        int last = active.Count - 1;
        while (first < last)
        {
            int middle = first + (last - first + 1) / 2;
            if (active[middle].Start <= index)
            {
                first = middle;
            }
            else
            {
                last = middle - 1;
            }
        }
        return first;
    }

    private void ShiftPagesAfter(int pageIndex, int delta)
    {
        List<Page> active = pages!;
        for (int index = pageIndex + 1; index < active.Count; index++)
        {
            active[index].Start += delta;
        }
    }

    public Enumerator GetEnumerator() => new(this);
    IEnumerator<(int Offset, int End)> IEnumerable<(int Offset, int End)>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator(NativeBattleArenaRangeList owner) : IEnumerator<(int Offset, int End)>
    {
        private int page;
        private int offset = -1;

        public (int Offset, int End) Current => owner.small is { } values ? values[offset] : owner.pages![page].Values[offset];
        object IEnumerator.Current => Current;

        public bool MoveNext()
        {
            offset++;
            if (owner.small is { } values)
            {
                return offset < values.Count;
            }
            List<Page> active = owner.pages!;
            if (page < active.Count && offset >= active[page].Count)
            {
                page++;
                offset = 0;
            }
            return page < active.Count;
        }

        public void Dispose()
        {
        }

        public void Reset()
        {
            page = 0;
            offset = -1;
        }
    }
}
