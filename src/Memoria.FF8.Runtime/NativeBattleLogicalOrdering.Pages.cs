using System.Collections;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public sealed partial record NativeBattleLogicalOrdering
{
    private readonly record struct PhysicalPacketAddress(string Bank, byte Buffer, int ByteOffset)
    {
        internal static PhysicalPacketAddress From(NativeBattlePrimitiveReference reference)
        {
            return From(reference.Bank, reference.Buffer, reference.ByteOffset);
        }

        internal static PhysicalPacketAddress From(string bank, byte buffer, int byteOffset)
        {
            (byte physicalBuffer, int physicalOffset) = NativeBattlePrimitiveProcess.CommonPhysicalPacketPosition(bank, buffer, byteOffset);
            return new(bank, physicalBuffer, physicalOffset);
        }
    }

    private record struct PacketSlot(NativeBattlePrimitiveReference Reference, NativeBattleImmutableSlice<uint> Words, NativeBattlePrimitiveLink Next, long Generation)
    {
        internal byte? NextTableBuffer { readonly get; set; }
        internal bool RequiresPhysicalRead { readonly get; set; }
        internal uint? AddressedNextAddress { readonly get; set; }
        internal NativeBattleImmutableSlice<BattleSceneScreenPoint>? ProjectedCoordinates { readonly get; set; }
        internal NativeBattlePilotGeometryReference Pilot { readonly get; set; }
        internal string? PresentationActorId { readonly get; set; }
        internal string? TextureSourceOwner { readonly get; set; }
        internal NativeBattleModelTextureOwner? ModelTextureOwner { readonly get; set; }
        internal NativeBattleScreenCoverage? ScreenCoverage { readonly get; set; }
        internal NativeBattleSceneCapture? SceneCapture { readonly get; set; }
        internal PacketObservation? Observation { readonly get; set; }
        internal NativeBattlePlacedModelPrimitives? Placement { readonly get; set; }
        internal int PlacementRow { readonly get; set; }

        internal PacketSlot(NativeBattleLogicalPacket packet) : this(packet.Reference, packet.Words, packet.Next, 0)
        {
            NextTableBuffer = packet.NextTableBuffer;
            RequiresPhysicalRead = packet.RequiresPhysicalRead;
            AddressedNextAddress = packet.AddressedNextAddress;
            ProjectedCoordinates = packet.ProjectedCoordinates;
            Pilot = packet.Pilot;
            PresentationActorId = packet.PresentationActorId;
            TextureSourceOwner = packet.TextureSourceOwner;
            ModelTextureOwner = packet.ModelTextureOwner;
            ScreenCoverage = packet.ScreenCoverage;
            SceneCapture = packet.SceneCapture;
        }

        internal readonly bool ReadsPhysicalBytes(long generation)
        {
            return RequiresPhysicalRead || Generation != generation;
        }

        internal readonly NativeBattleLogicalPacket Capture(long generation)
        {
            bool reset = !RequiresPhysicalRead && Generation != generation;
            return new(Reference, Words.ToImmutableArray(), Next)
            {
                NextTableBuffer = NextTableBuffer,
                RequiresPhysicalRead = RequiresPhysicalRead || reset,
                AddressedNextAddress = reset ? null : AddressedNextAddress,
                ProjectedCoordinates = ProjectedCoordinates?.ToImmutableArray(),
                Pilot = Pilot,
                PresentationActorId = PresentationActorId,
                TextureSourceOwner = TextureSourceOwner,
                ModelTextureOwner = ModelTextureOwner,
                ScreenCoverage = ScreenCoverage,
                SceneCapture = SceneCapture
            };
        }
    }

    // A diagnostics borrow still preserves record identity while its effective row is unchanged.
    private sealed class PacketObservation
    {
        internal NativeBattleLogicalPacket? Authored;
        internal NativeBattleLogicalPacket? AfterDraw;
    }

    private readonly record struct ProxySlot(NativeBattlePrimitiveReference Packet, ushort Flags20, NativeBattleImmutableSlice<int> VertexPayload4, int? ModuleDraw, byte? NextHigh22)
    {
        internal ProxySlot(NativeBattleLogicalProxy proxy) : this(proxy.Packet, proxy.Flags20, proxy.VertexPayload4, proxy.ModuleDraw, proxy.NextHigh22)
        {
        }

        internal NativeBattleLogicalProxy? Observation { get; init; }
        internal NativeBattlePlacedModelPrimitives? Placement { get; init; }
        internal int PlacementRow { get; init; }
        internal int PacketIndex { get; init; } = -1;

        internal NativeBattleLogicalProxy Capture()
        {
            return new(Packet, Flags20, VertexPayload4.ToImmutableArray(), ModuleDraw) { NextHigh22 = NextHigh22 };
        }
    }

    // Pages keep insertions and undo suffixes from copying the contents of earlier pages on growth.
    private sealed class OrderingPages<T>
    {
        private const int PageSize = 128;
        private readonly List<T[]> pages = [];

        internal int Count { get; private set; }
        internal T this[int index]
        {
            get => Slot(index);
            set => Slot(index) = value;
        }

        internal ref T Slot(int index)
        {
            if ((uint)index >= (uint)Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
            return ref pages[index / PageSize][index % PageSize];
        }

        internal void Add(in T value)
        {
            AppendSlot() = value;
        }

        internal ref T AppendSlot()
        {
            int page = Count / PageSize;
            if (page == pages.Count)
            {
                pages.Add(new T[PageSize]);
            }
            int offset = Count % PageSize;
            Count++;
            return ref pages[page][offset];
        }

        internal void Trim(int count)
        {
            if (count >= Count)
            {
                return;
            }
            if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            {
                for (int index = count; index < Count;)
                {
                    int page = index / PageSize;
                    int offset = index % PageSize;
                    int length = Math.Min(PageSize - offset, Count - index);
                    Array.Clear(pages[page], offset, length);
                    index += length;
                }
            }
            Count = count;
        }

        internal void Clear() => Trim(0);
    }

    // Each physical bank owns its writes. Untouched ranges retain their immutable initial roots.
    private sealed class OrderingRoots(ImmutableArray<NativeBattlePrimitiveLink> initial) : IReadOnlyList<NativeBattlePrimitiveLink>
    {
        private const int PageSize = 128;
        private NativeBattlePrimitiveLink[]?[]? pages;

        public int Count => initial.Length;

        public NativeBattlePrimitiveLink this[int index]
        {
            get
            {
                RequireIndex(index);
                NativeBattlePrimitiveLink[]? page = pages?[index / PageSize];
                return page is null ? initial[index] : page[index % PageSize];
            }
            set
            {
                RequireIndex(index);
                int pageIndex = index / PageSize;
                NativeBattlePrimitiveLink[]? page = pages?[pageIndex];
                if (page is null)
                {
                    if (initial[index] == value)
                    {
                        return;
                    }
                    pages ??= new NativeBattlePrimitiveLink[]?[(Count + PageSize - 1) / PageSize];
                    int first = pageIndex * PageSize;
                    page = initial.AsSpan(first, Math.Min(PageSize, Count - first)).ToArray();
                    pages[pageIndex] = page;
                }
                page[index % PageSize] = value;
            }
        }

        private void RequireIndex(int index)
        {
            if ((uint)index >= (uint)Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        internal bool IsEmpty()
        {
            if (initial != EmptyRoots)
            {
                for (int index = 0; index < Count; index++)
                {
                    if (this[index] != EmptyRoots[index])
                    {
                        return false;
                    }
                }
                return true;
            }
            if (pages is not null)
            {
                for (int index = 0; index < pages.Length; index++)
                {
                    if (pages[index] is { } page && !page.AsSpan().SequenceEqual(EmptyRoots.AsSpan(index * PageSize, page.Length)))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        internal ImmutableArray<NativeBattlePrimitiveLink> Capture()
        {
            if (pages is null)
            {
                return initial;
            }
            NativeBattlePrimitiveLink[] snapshot = initial.ToArray();
            for (int index = 0; index < pages.Length; index++)
            {
                if (pages[index] is { } page)
                {
                    page.AsSpan().CopyTo(snapshot.AsSpan(index * PageSize));
                }
            }
            return ImmutableCollectionsMarshal.AsImmutableArray(snapshot);
        }

        public IEnumerator<NativeBattlePrimitiveLink> GetEnumerator()
        {
            for (int index = 0; index < Count; index++)
            {
                yield return this[index];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ProjectedRows<T>(Func<int> count, Func<int, T> read) : IReadOnlyList<T>
    {
        public int Count => count();
        public T this[int index] => read(index);

        public IEnumerator<T> GetEnumerator()
        {
            for (int index = 0; index < Count; index++)
            {
                yield return this[index];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class PacketBank
    {
        internal readonly OrderingPages<PacketSlot> Rows = new();
        internal readonly Dictionary<PhysicalPacketAddress, int> Indices = [];
        internal readonly Dictionary<(string Bank, byte Buffer), PacketRangeIndex> Ranges = [];

        private readonly Stack<PacketRangeIndex> reusableRanges = [];

        internal PacketRangeIndex RentRangeIndex() => reusableRanges.TryPop(out PacketRangeIndex? range) ? range : new();

        internal void Clear()
        {
            Rows.Clear();
            Indices.Clear();
            foreach (PacketRangeIndex range in Ranges.Values)
            {
                range.Clear();
                reusableRanges.Push(range);
            }
            Ranges.Clear();
        }
    }
}
