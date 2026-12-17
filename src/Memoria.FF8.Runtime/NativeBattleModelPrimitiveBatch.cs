using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>Transient view of a model packet and its retained owners.</summary>
internal readonly record struct NativeBattleModelPrimitive(int Bucket, NativeBattleImmutableSlice<uint> Words, NativeBattleImmutableSlice<int> VertexPayload4)
{
    internal ImmutableArray<NativeBattleGfPacketByteState>? PhysicalWriteMask { get; init; }
    internal NativeBattleImmutableSlice<BattleSceneScreenPoint>? ProjectedCoordinates { get; init; }
    internal NativeBattlePilotGeometryReference Pilot { get; init; }
    internal NativeBattlePilotVisualGeometry? PilotGeometry => Pilot.ToGeometry();
    internal string? PresentationActorId { get; init; }
    internal NativeBattleModelTextureOwner? ModelTextureOwner { get; init; }
    internal NativeBattleScreenCoverage? ScreenCoverage { get; init; }
    internal NativeBattleSceneCapture? SceneCapture { get; init; }

    public static implicit operator NativeBattleModelPrimitive(NativeBattleGeometryPrimitive primitive)
    {
        ArgumentNullException.ThrowIfNull(primitive);
        return new(primitive.Bucket, primitive.Words, primitive.VertexPayload4)
        {
            PhysicalWriteMask = primitive.PhysicalWriteMask,
            ProjectedCoordinates = primitive.ProjectedCoordinates,
            Pilot = primitive.PilotGeometry,
            PresentationActorId = primitive.PresentationActorId,
            ModelTextureOwner = primitive.ModelTextureOwner,
            ScreenCoverage = primitive.ScreenCoverage,
            SceneCapture = primitive.SceneCapture
        };
    }
}

internal readonly record struct NativeBattleModelPrimitiveRow(int Bucket, int Owner, NativeBattleImmutableSliceAddress Words, NativeBattleImmutableSliceAddress VertexPayload4, NativeBattleImmutableSliceAddress ProjectedCoordinates);

// A nonnegative key holds a mesh emission, physical mask and signed one-based pilot index.
// Negative keys select full-width entries, allocated only for batches exceeding the compact ranges.
internal readonly record struct NativeBattleModelRowOwner(int Emission, int PhysicalMaskIndex, int PilotIndex)
{
    private const int EmissionBits = 12;
    private const int MaskBits = 2;
    private const int PilotBits = 31 - EmissionBits - MaskBits;
    private const int PilotLimit = 1 << (PilotBits - 1);

    internal int Encode(ref List<NativeBattleModelRowOwner>? overflow)
    {
        if ((uint)Emission < 1 << EmissionBits && (uint)PhysicalMaskIndex < 1 << MaskBits && PilotIndex >= -PilotLimit && PilotIndex < PilotLimit)
        {
            return (Emission << (MaskBits + PilotBits)) | (PhysicalMaskIndex << PilotBits) | (PilotIndex & ((1 << PilotBits) - 1));
        }
        overflow ??= [];
        overflow.Add(this);
        return -overflow.Count;
    }

    internal static NativeBattleModelRowOwner Decode(int key, ImmutableArray<NativeBattleModelRowOwner> overflow)
    {
        if (key < 0)
        {
            return overflow[~key];
        }
        int emission = key >> (MaskBits + PilotBits);
        int mask = (key >> PilotBits) & ((1 << MaskBits) - 1);
        int pilot = (key << (32 - PilotBits)) >> (32 - PilotBits);
        return new(emission, mask, pilot);
    }
}

internal readonly record struct NativeBattleModelEmission(string? PresentationActorId, NativeBattleModelTextureOwner? ModelTextureOwner, NativeBattleSceneCapture? SceneCapture, NativeBattlePilotVisualIdentity PilotIdentity, bool PilotContinuous, bool PilotScreenSpace)
{
    internal NativeBattlePilotModelPose? ModelPose { get; init; }
    internal int ModelPoseMesh { get; init; } = -1;
}

/// <summary>The builder publishes one immutable emission table shared by retained packet and pilot pages.</summary>
internal sealed class NativeBattleModelEmissionStorage
{
    private List<NativeBattleModelEmission>? pending;
    private ImmutableArray<NativeBattleModelEmission> published;

    internal int Add(in NativeBattleModelEmission emission)
    {
        if (!published.IsDefault)
        {
            throw new InvalidOperationException("Published model emission metadata cannot be modified.");
        }
        pending ??= [];
        int index = pending.Count;
        pending.Add(emission);
        return index;
    }

    internal ref readonly NativeBattleModelEmission Read(int index) => ref published.ItemRef(index);

    internal bool OwnsPose(int emission, NativeBattlePilotModelPose pose)
    {
        return pending is not null && (uint)emission < pending.Count && ReferenceEquals(pending[emission].ModelPose, pose);
    }

    internal bool OwnsPoseMesh(int emission, NativeBattlePilotModelPose.Surface surface)
    {
        if (pending is null || (uint)emission >= pending.Count)
        {
            return false;
        }
        NativeBattleModelEmission value = pending[emission];
        return ReferenceEquals(value.ModelPose, surface.ModelPose) && (uint)value.ModelPoseMesh < surface.ModelPose.Surfaces.Length && ReferenceEquals(surface.ModelPose.Surfaces[value.ModelPoseMesh], surface);
    }

    internal void Freeze()
    {
        if (!published.IsDefault)
        {
            throw new InvalidOperationException("Published model emission metadata cannot be modified.");
        }
        published = pending is null ? [] : [.. pending];
        pending = null;
    }
}

/// <summary>Owns published immutable pages for retained ordering, transaction replay and frame consumers.</summary>
internal sealed class NativeBattleModelPrimitiveBatch
{
    private const int PageSize = 64;
    private readonly ImmutableArray<NativeBattleModelPrimitiveRow[]> pages;
    private readonly NativeBattleModelEmissionStorage? emissions;
    private readonly NativeBattleImmutableSlice<uint>.PageTable words;
    private readonly NativeBattleImmutableSlice<int>.PageTable depths;
    private readonly NativeBattleImmutableSlice<BattleSceneScreenPoint>.PageTable positions;
    private readonly ImmutableArray<ImmutableArray<NativeBattleGfPacketByteState>> physicalMasks;
    private readonly ImmutableArray<NativeBattlePilotGeometryReference> externalPilots;
    private readonly ImmutableArray<NativeBattleModelRowOwner> extendedOwners;
    private readonly ImmutableArray<NativeBattleGeometryPrimitive> objects;

    private NativeBattleModelPrimitiveBatch(ImmutableArray<NativeBattleModelPrimitiveRow[]> pages, int count, NativeBattleModelEmissionStorage emissions, NativeBattleImmutableSlice<uint>.PageTable words, NativeBattleImmutableSlice<int>.PageTable depths, NativeBattleImmutableSlice<BattleSceneScreenPoint>.PageTable positions, ImmutableArray<ImmutableArray<NativeBattleGfPacketByteState>> physicalMasks, ImmutableArray<NativeBattlePilotGeometryReference> externalPilots, ImmutableArray<NativeBattleModelRowOwner> extendedOwners)
    {
        this.pages = pages;
        this.emissions = emissions;
        this.words = words;
        this.depths = depths;
        this.positions = positions;
        this.physicalMasks = physicalMasks;
        this.externalPilots = externalPilots;
        this.extendedOwners = extendedOwners;
        Count = count;
    }

    private NativeBattleModelPrimitiveBatch(ImmutableArray<NativeBattleGeometryPrimitive> objects)
    {
        this.objects = objects;
        Count = objects.IsDefault ? 0 : objects.Length;
    }

    internal int Count { get; }
    internal bool IsDefault => pages.IsDefault && objects.IsDefault;
    internal bool IsEmpty => Count == 0;
    internal bool UsesRawRows => !pages.IsDefault;

    internal NativeBattleModelPrimitive this[int index]
    {
        get
        {
            if (!objects.IsDefault)
            {
                return objects[index];
            }
            ref readonly NativeBattleModelPrimitiveRow row = ref ReadRow(index);
            NativeBattleModelRowOwner owner = ReadOwner(in row);
            ref readonly NativeBattleModelEmission emission = ref ReadRawEmission(owner.Emission);
            return new(row.Bucket, ReadWords(in row), ReadVertexPayload4(in row))
            {
                PhysicalWriteMask = physicalMasks[owner.PhysicalMaskIndex],
                ProjectedCoordinates = ReadProjectedCoordinates(in row),
                Pilot = ReadRawPilot(in owner, in emission),
                PresentationActorId = emission.PresentationActorId,
                ModelTextureOwner = emission.ModelTextureOwner,
                SceneCapture = emission.SceneCapture
            };
        }
    }

    internal ref readonly NativeBattleModelPrimitiveRow ReadRow(int index) => ref pages[index / PageSize][index % PageSize];
    internal NativeBattleModelRowOwner ReadOwner(in NativeBattleModelPrimitiveRow row) => NativeBattleModelRowOwner.Decode(row.Owner, extendedOwners);
    internal ref readonly NativeBattleModelEmission ReadRawEmission(int emission) => ref emissions!.Read(emission);
    private ref readonly NativeBattleModelEmission ReadEmission(int index) => ref emissions!.Read(ReadOwner(in ReadRow(index)).Emission);

    internal int ReadBucket(int index) => UsesRawRows ? ReadRow(index).Bucket : objects[index].Bucket;
    internal NativeBattleImmutableSlice<uint> ReadWords(int index) => UsesRawRows ? ReadWords(in ReadRow(index)) : (NativeBattleImmutableSlice<uint>)objects[index].Words;
    internal NativeBattleImmutableSlice<int> ReadVertexPayload4(int index) => UsesRawRows ? ReadVertexPayload4(in ReadRow(index)) : (NativeBattleImmutableSlice<int>)objects[index].VertexPayload4;
    internal NativeBattleImmutableSlice<uint> ReadWords(in NativeBattleModelPrimitiveRow row) => words.Read(row.Words);
    internal NativeBattleImmutableSlice<int> ReadVertexPayload4(in NativeBattleModelPrimitiveRow row) => depths.Read(row.VertexPayload4);
    internal NativeBattleImmutableSlice<BattleSceneScreenPoint>? ReadProjectedCoordinates(in NativeBattleModelPrimitiveRow row) => row.ProjectedCoordinates.IsEmpty ? null : positions.Read(row.ProjectedCoordinates);
    internal NativeBattleImmutableSlice<BattleSceneScreenPoint>? ReadProjectedCoordinates(int index)
    {
        if (!UsesRawRows)
        {
            return objects[index].ProjectedCoordinates;
        }
        return ReadProjectedCoordinates(in ReadRow(index));
    }
    internal NativeBattlePilotGeometryReference ReadPilot(int index)
    {
        if (!UsesRawRows)
        {
            return objects[index].PilotGeometry;
        }
        NativeBattleModelRowOwner owner = ReadOwner(in ReadRow(index));
        return ReadRawPilot(in owner, in ReadRawEmission(owner.Emission));
    }

    internal NativeBattlePilotGeometryReference ReadRawPilot(in NativeBattleModelRowOwner owner, in NativeBattleModelEmission emission)
    {
        // Posed polygons share the mesh owner in their emission. Screen-space rows retain their separate page.
        return owner.PilotIndex switch
        {
            0 => default,
            > 0 => emission.ModelPose!.RetainPolygon(emission.ModelPoseMesh, owner.PilotIndex - 1),
            _ => externalPilots[-owner.PilotIndex - 1]
        };
    }
    internal string? ReadPresentationActorId(int index) => UsesRawRows ? ReadEmission(index).PresentationActorId : objects[index].PresentationActorId;
    internal NativeBattleModelTextureOwner? ReadModelTextureOwner(int index) => UsesRawRows ? ReadEmission(index).ModelTextureOwner : objects[index].ModelTextureOwner;
    internal NativeBattleScreenCoverage? ReadScreenCoverage(int index) => UsesRawRows ? null : objects[index].ScreenCoverage;
    internal NativeBattleSceneCapture? ReadSceneCapture(int index) => UsesRawRows ? ReadEmission(index).SceneCapture : objects[index].SceneCapture;
    internal ImmutableArray<NativeBattleGfPacketByteState>? ReadPhysicalWriteMask(int index) => UsesRawRows ? physicalMasks[ReadOwner(in ReadRow(index)).PhysicalMaskIndex] : objects[index].PhysicalWriteMask;

    public static implicit operator NativeBattleModelPrimitiveBatch(ImmutableArray<NativeBattleGeometryPrimitive> primitives)
    {
        return new(primitives);
    }

    internal sealed class Builder(int maximumPolygons = int.MaxValue)
    {
        private readonly List<NativeBattleModelPrimitiveRow[]> pages = [];
        private readonly NativeBattleModelEmissionStorage emissions = new();
        private readonly List<ImmutableArray<NativeBattleGfPacketByteState>> physicalMasks = [];
        private List<NativeBattlePilotGeometryReference>? externalPilots;
        private List<NativeBattleModelRowOwner>? extendedOwners;
        private int count;
        private bool frozen;
        private int triangleMaskIndex = -1;
        private int quadMaskIndex = -1;
        private NativeBattleModelPilotPage? pilotPage;
        private readonly NativeBattleImmutableSlice<uint>.Builder words = new(indexPages: true);
        private readonly NativeBattleImmutableSlice<int>.Builder depths = new(indexPages: true);
        private readonly NativeBattleImmutableSlice<BattleSceneScreenPoint>.Builder positions = new(indexPages: true);

        internal int BeginEmission(in NativeBattleModelEmission emission) => emissions.Add(emission);

        internal void AddRaw(int bucket, ReadOnlySpan<uint> packet, ReadOnlySpan<int> vertexDepths, ReadOnlySpan<BattleSceneScreenPoint> coordinates,
            ImmutableArray<NativeBattleGfPacketByteState> mask, NativeBattlePilotGeometryReference geometry, int emission)
        {
            RequireOpen();
            int pilotIndex = 0;
            if (geometry.TryGetEmissionPolygon(emissions, emission, out int polygon))
            {
                pilotIndex = checked(polygon + 1);
            }
            else if (!geometry.IsEmpty)
            {
                if (!geometry.HasModelEmission(emissions, emission))
                {
                    throw new ArgumentException("Raw model rows require pilot geometry from the same emission storage.", nameof(geometry));
                }
                externalPilots ??= [];
                externalPilots.Add(geometry);
                pilotIndex = -externalPilots.Count;
            }
            AppendRawRow(bucket, packet, vertexDepths, coordinates, FindPhysicalMask(mask), pilotIndex, emission);
        }

        internal void AddPosedRaw(int bucket, ReadOnlySpan<uint> packet, ReadOnlySpan<int> vertexDepths, ReadOnlySpan<BattleSceneScreenPoint> coordinates, bool quad, int polygon, int emission)
        {
            RequireOpen();
            // The producer has already matched its authored polygon array to this emission's posed surface.
            ref int maskIndex = ref (quad ? ref quadMaskIndex : ref triangleMaskIndex);
            if (maskIndex < 0)
            {
                maskIndex = FindPhysicalMask(NativeBattleGeometryPackets.RawPhysicalWriteMask(quad));
            }
            AppendRawRow(bucket, packet, vertexDepths, coordinates, maskIndex, checked(polygon + 1), emission);
        }

        private int FindPhysicalMask(ImmutableArray<NativeBattleGfPacketByteState> mask)
        {
            int maskIndex = physicalMasks.IndexOf(mask);
            if (maskIndex < 0)
            {
                maskIndex = physicalMasks.Count;
                physicalMasks.Add(mask);
            }
            return maskIndex;
        }

        private void AppendRawRow(int bucket, ReadOnlySpan<uint> packet, ReadOnlySpan<int> vertexDepths, ReadOnlySpan<BattleSceneScreenPoint> coordinates, int maskIndex, int pilotIndex, int emission)
        {
            // A standalone batch has at most one row per enabled polygon, even before clipping.
            int remaining = Math.Min(maximumPolygons - count, NativeBattleImmutableSliceAddress.PageLength);
            if (count % PageSize == 0)
            {
                pages.Add(new NativeBattleModelPrimitiveRow[Math.Min(PageSize, remaining)]);
            }
            NativeBattleModelRowOwner owner = new(emission, maskIndex, pilotIndex);
            pages[count / PageSize][count % PageSize] = new(bucket, owner.Encode(ref extendedOwners), words.AppendAddress(packet, 10 * remaining), depths.AppendAddress(vertexDepths, 4 * remaining), positions.AppendAddress(coordinates, 4 * remaining));
            count++;
        }

        internal NativeBattlePilotGeometryReference AddPilot(in NativeBattleModelPilotRow geometry)
        {
            RequireOpen();
            if (pilotPage is null || pilotPage.IsFull)
            {
                pilotPage = new(emissions);
            }
            return pilotPage.Append(geometry);
        }

        private void RequireOpen()
        {
            if (frozen)
            {
                throw new InvalidOperationException("Published model packet pages cannot be modified.");
            }
        }

        internal NativeBattleModelPrimitiveBatch Freeze()
        {
            RequireOpen();
            frozen = true;
            emissions.Freeze();
            return new(pages.ToImmutableArray(), count, emissions, words.FreezePageTable(), depths.FreezePageTable(), positions.FreezePageTable(), [.. physicalMasks], externalPilots is null ? [] : [.. externalPilots], extendedOwners is null ? [] : [.. extendedOwners]);
        }
    }
}
