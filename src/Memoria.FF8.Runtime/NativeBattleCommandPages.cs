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

    internal sealed class Builder
    {
        private readonly List<T[]> pages = [];
        private int length;
        private bool frozen;
        private int generation;

        internal void Add(in T command)
        {
            RequireOpen();
            int page = length / PageSize;
            if (page == pages.Count)
            {
                pages.Add(new T[PageSize]);
            }
            pages[page][length % PageSize] = command;
            length++;
        }

        // One-shot builders transfer ownership. Live traversal buffers never escape to a reader.
        internal NativeBattleCommandPages<T> Freeze()
        {
            RequireOpen();
            frozen = true;
            NativeBattleCommandPages<T> result = length == 0 ? Empty : new(pages.ToArray(), length);
            pages.Clear();
            length = 0;
            return result;
        }

        internal NativeBattleCommandPages<T> Publish(NativeBattleCommandPages<T> previous, Func<T, T, bool> sameOwner)
        {
            if (length == 0)
            {
                return Empty;
            }
            int count = (length - 1) / PageSize + 1;
            T[][]? result = previous.Length == length ? null : new T[count][];
            for (int page = 0; page < count; page++)
            {
                int start = page * PageSize;
                int used = Math.Min(length - start, PageSize);
                T[] current = pages[page];
                // A shortened final page must release the owners of the removed commands.
                int previousUsed = Math.Min(previous.Length - start, PageSize);
                T[]? original = previousUsed == used ? previous.pages![page] : null;
                if (original is not null)
                {
                    int slot = 0;
                    while (slot < used && sameOwner(current[slot], original[slot]))
                    {
                        slot++;
                    }
                    if (slot == used)
                    {
                        if (result is not null)
                        {
                            result[page] = original;
                        }
                        continue;
                    }
                }
                result ??= (T[][])previous.pages!.Clone();
                result[page] = current.AsSpan(0, used).ToArray();
            }
            return result is null ? previous : new(result, length);
        }

        internal ReadOnlyRows Borrow()
        {
            RequireOpen();
            frozen = true;
            return new(this, length);
        }

        internal void Reset()
        {
            if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            {
                for (int start = 0; start < length; start += PageSize)
                {
                    Array.Clear(pages[start / PageSize], 0, Math.Min(length - start, PageSize));
                }
            }
            generation++;
            length = 0;
            frozen = false;
        }

        internal ref struct ReadOnlyRows
        {
            private readonly Builder builder;
            private readonly int generation;
            private int index;

            internal ReadOnlyRows(Builder builder, int length)
            {
                this.builder = builder;
                generation = builder.generation;
                Length = length;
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
                    ObjectDisposedException.ThrowIf(generation != builder.generation, builder);
                    ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Length, nameof(index));
                    return ref builder.pages[index / PageSize][index % PageSize];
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
