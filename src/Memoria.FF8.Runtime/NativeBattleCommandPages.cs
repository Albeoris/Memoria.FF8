using System.Buffers;
using System.Runtime.CompilerServices;

namespace Memoria.FF8.Runtime;

/// <summary>Owned fixed pages shared by the ordering traversal and published command deliveries.</summary>
internal readonly record struct NativeBattleCommandPages<T> where T : struct
{
    private const int PageSize = 256;
    private readonly T[][]? pages;

    private NativeBattleCommandPages(T[][] pages, int length)
    {
        this.pages = pages;
        Length = length;
    }

    internal static NativeBattleCommandPages<T> Empty { get; } = new([], 0);
    internal bool IsDefault => pages is null;
    internal int Length { get; }

    internal ref readonly T this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Length, nameof(index));
            return ref pages![index / PageSize][index % PageSize];
        }
    }

    internal static NativeBattleCommandPages<T> Create(ReadOnlySpan<T> values)
    {
        if (values.IsEmpty)
        {
            return Empty;
        }
        T[][] pages = new T[(values.Length - 1) / PageSize + 1][];
        for (int page = 0; page < pages.Length; page++)
        {
            int offset = page * PageSize;
            T[] entries = new T[PageSize];
            values.Slice(offset, Math.Min(PageSize, values.Length - offset)).CopyTo(entries);
            pages[page] = entries;
        }
        return new(pages, values.Length);
    }

    public Enumerator GetEnumerator() => new(this);

    public struct Enumerator
    {
        private readonly NativeBattleCommandPages<T> commands;
        private int index;

        internal Enumerator(NativeBattleCommandPages<T> commands)
        {
            this.commands = commands;
            index = -1;
        }

        public readonly ref readonly T Current => ref commands[index];

        public bool MoveNext()
        {
            if (index < commands.Length)
            {
                index++;
            }
            return index < commands.Length;
        }

        internal void Reset() => index = -1;
    }

    internal sealed class Builder(bool rentPages = false) : IDisposable
    {
        private List<T[]>? pages;
        private int length;
        private bool frozen;

        internal void Add(in T command)
        {
            RequireOpen();
            int offset = length % PageSize;
            if (offset == 0)
            {
                List<T[]> active = pages ??= [];
                if (rentPages)
                {
                    active.EnsureCapacity(active.Count + 1);
                    active.Add(ArrayPool<T>.Shared.Rent(PageSize));
                }
                else
                {
                    active.Add(new T[PageSize]);
                }
            }
            pages![^1][offset] = command;
            length++;
        }

        internal NativeBattleCommandPages<T> Freeze()
        {
            RequireOpen();
            if (rentPages)
            {
                throw new InvalidOperationException("Rented command pages cannot be published.");
            }
            frozen = true;
            NativeBattleCommandPages<T> result = pages is null ? Empty : new(pages.ToArray(), length);
            pages = null;
            return result;
        }

        internal ReadOnlyRows Borrow()
        {
            RequireOpen();
            if (!rentPages)
            {
                throw new InvalidOperationException("Only temporary command pages may be borrowed.");
            }
            frozen = true;
            return new(this, length);
        }

        public void Dispose()
        {
            if (rentPages && pages is not null)
            {
                foreach (T[] page in pages)
                {
                    ArrayPool<T>.Shared.Return(page, clearArray: RuntimeHelpers.IsReferenceOrContainsReferences<T>());
                }
                pages = null;
            }
            frozen = true;
        }

        internal ref struct ReadOnlyRows
        {
            private readonly Builder? builder;
            private readonly NativeBattleCommandPages<T> owned;
            private int index;

            internal ReadOnlyRows(Builder builder, int length)
            {
                this.builder = builder;
                Length = length;
                index = -1;
            }

            internal ReadOnlyRows(NativeBattleCommandPages<T> owned)
            {
                this.owned = owned;
                Length = owned.Length;
                index = -1;
            }

            internal readonly int Length { get; }

            public readonly ReadOnlyRows GetEnumerator() => this;

            public bool MoveNext()
            {
                if (index < Length)
                {
                    index++;
                }
                return index < Length;
            }

            public readonly ref readonly T Current => ref this[index];

            internal readonly ref readonly T this[int index]
            {
                get
                {
                    if (builder is null)
                    {
                        return ref owned[index];
                    }
                    List<T[]> active = builder.pages ?? throw new ObjectDisposedException(nameof(Builder));
                    return ref active[index / PageSize][index % PageSize];
                }
            }
        }

        private void RequireOpen()
        {
            if (frozen)
            {
                throw new InvalidOperationException("The native command page builder is already frozen.");
            }
        }
    }

    internal NativeBattleCommandPages<T> Map(Func<T, T> transform, Func<T, T, bool> sameOwners)
    {
        if (Length == 0)
        {
            return this;
        }
        T[][]? mappedPages = null;
        for (int page = 0; page < pages!.Length; page++)
        {
            T[] original = pages[page];
            T[]? mapped = null;
            int used = Math.Min(PageSize, Length - page * PageSize);
            for (int index = 0; index < used; index++)
            {
                ref readonly T item = ref original[index];
                T replacement = transform(item);
                if (!sameOwners(item, replacement))
                {
                    mapped ??= (T[])original.Clone();
                    mapped[index] = replacement;
                }
            }
            if (mapped is not null)
            {
                mappedPages ??= (T[][])pages.Clone();
                mappedPages[page] = mapped;
            }
        }
        return mappedPages is null ? this : new(mappedPages, Length);
    }
}
