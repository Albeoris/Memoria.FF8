using System.Runtime.CompilerServices;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed record WorldGroundSelection(NativeWorldGroundIdentity Identity, WorldGround Ground);
public sealed record WorldNativeGroundResult(WorldGroundSelection? Center, NativeWorldGroundCacheState Cache, int X, int Z, int GroundYaw, bool Blocked)
{
    public int? PrimaryContact { get; init; }
    public int? BroadContact { get; init; }
    public bool GroundCommitted { get; init; }
    public bool PositionCommitted { get; init; }
}

public sealed partial class WorldAssets
{
    private const int GroundGroupCount = 2;
    private const int GroundCandidatesPerGroup = 8;
    private const int GroundProbesPerCandidate = 5;
    private const int GroundCandidateCount = GroundGroupCount * GroundCandidatesPerGroup;
    private const int GroundProbeCount = GroundCandidateCount * GroundProbesPerCandidate;
    private static readonly (int Cosine, int Sine)[] GroundCandidateRotations = CreateNativeGroundRotations();

    [InlineArray(GroundProbeCount)]
    private struct NativeGroundWorkspace
    {
        private NativeGroundProbe first;
    }

    private struct NativeGroundProbe
    {
        public NativeGroundProbe(int x, int z)
        {
            RawX = x;
            RawZ = z;
            X = (int)Wrap(x, 262144);
            Z = (int)Wrap(z, 196608);
            Cell = NativeCell(X, Z);
            Status = 2;
        }

        public int RawX { get; }
        public int RawZ { get; }
        public int X { get; }
        public int Z { get; }
        public int Cell { get; }
        public int Status { get; set; }
        public WorldGroundSelection? Selected { get; set; }
        public short GroundHeight { get; set; }
        public ushort Flags { get; set; }
    }

    private delegate void ResolveGroundProbe(ref NativeGroundProbe probe);

    public WorldGroundSelection? LookupNativeGround(int x, int z, IReadOnlyDictionary<int, int> replacements, IReadOnlyList<NativeWorldGroundIdentity> cache)
    {
        x = (int)Wrap(x, 262144);
        z = (int)Wrap(z, 196608);
        int cell = NativeCell(x, z);
        foreach (NativeWorldGroundIdentity identity in cache)
        {
            if (identity.Cell == cell && TrySelected(identity, x, z, replacements, out WorldGroundSelection? selected))
            {
                return selected;
            }
        }
        foreach (WorldGroundSelection selected in ContainingNativeGround(cell, x, z, replacements))
        {
            // Native53EB80 is a lookup, not a cache insertion or permission/nearest-height search.
            return selected;
        }
        return null;
    }

    public WorldGround? FindUncachedNativeGround(int x, int z, IReadOnlyDictionary<int, int> replacements, int previousHeight, byte previousType, int entityType)
    {
        NativeGroundProbe probe = new(x, z);
        WorldGroundSelection? candidate = FindNearestUncachedGround(probe, previousHeight, previousType, replacements);
        byte permission = NativeWorldTerrain.PermissionMask(entityType);
        return candidate is { Ground: var ground } && (permission == 0 || (ground.Triangle.VertexFlags & permission) != 0) ? ground : null;
    }

    public WorldTriangle ResolveNativeGroundIdentity(NativeWorldGroundIdentity identity, IReadOnlyDictionary<int, int> replacements)
    {
        identity.Validate();
        int expectedSource = replacements.TryGetValue(identity.MapId, out int replacement) ? replacement : identity.MapId;
        if (identity.SourceId != expectedSource)
        {
            throw new InvalidDataException("Native cached ground source differs from the current original replacement selection.");
        }
        DecodedWorldTerrain decoded = GetDecodedSegment(identity.MapId, expectedSource);
        WorldTerrainBlock block = decoded.Blocks[identity.BlockIndex];
        if (identity.PolygonIndex >= block.TriangleCount)
        {
            throw new InvalidDataException("Native cached original polygon is absent.");
        }
        return decoded.Segment.Triangles[block.FirstTriangle + identity.PolygonIndex];
    }

    public void ValidateNativeGroundCache(NativeWorldGroundCacheState state, IReadOnlyDictionary<int, int> replacements)
    {
        state.Validate();
        foreach (NativeWorldGroundAlternative alternative in state.Alternatives)
        {
            _ = ResolveNativeGroundIdentity(alternative.CurrentGround, replacements);
            _ = ResolveNativeGroundIdentity(alternative.PreviousGround, replacements);
            foreach (NativeWorldGroundIdentity entry in alternative.Entries)
            {
                _ = ResolveNativeGroundIdentity(entry, replacements);
            }
        }
    }

    public WorldNativeGroundResult ResolveNativeGround(int beforeX, int beforeZ, int moveX, int graphicsMoveZ, int previousGroundHeight, int? selectedGroup, NativeWorldGroundCacheState prior, IReadOnlyDictionary<int, int> replacements, byte entityType = 33, bool selectionMayRetainGroup = false, Func<int, int, int, bool>? contact = null, Func<IReadOnlyList<WorldNativeGardenProbe>, int, int>? footprintContact = null, bool commitSuppressed = false, int? currentBodyHeight = null, int rawSpeed = 0)
    {
        bool foot = entityType < 10 || entityType == 128;
        bool car = entityType is >= 32 and <= 40 or 132;
        bool train = entityType is >= 16 and <= 22 or 65 or 66;
        if (!foot && !car && !train && entityType != 49 || selectedGroup is < 0 or > 1 || moveX is < short.MinValue or > short.MaxValue || graphicsMoveZ is < short.MinValue or > short.MaxValue)
        {
            throw new NotSupportedException("Native ground query requires a supported world entity and exact signed-WORD velocity.");
        }
        int radius = NativeWorldTerrain.ProbeRadius(entityType);
        byte permission = NativeWorldTerrain.PermissionMask(entityType);
        if (contact is not null && footprintContact is not null)
        {
            throw new ArgumentException("Native ground contact requires one canonical callback owner.");
        }
        ValidateNativeGroundCache(prior, replacements);
        List<NativeWorldGroundAlternative> alternatives = [];
        WorldGroundSelection? center = null;
        (int X, int Z, int Yaw, bool Blocked, bool Committed, int? Primary, int? Broad)? physical = null;
        NativeGroundWorkspace workspace = default;
        Span<NativeGroundProbe> groups = workspace;
        foreach (NativeWorldGroundAlternative alternative in prior.Alternatives)
        {
            List<NativeWorldGroundIdentity> cache = [.. alternative.Entries];
            InitializeNativeGroundGroups(groups, beforeX, beforeZ, moveX, graphicsMoveZ, radius);
            byte oldType = ResolveNativeGroundIdentity(alternative.CurrentGround, replacements).GroundType;
            ResolveNativeGroundCells(groups, alternative.PreferredGroup, (ref NativeGroundProbe probe) =>
            {
                probe.Selected = ResolveNativeGroundProbe(probe, previousGroundHeight, oldType, cache, replacements);
                //53E6B0 has no permission bit for16..22: those native entities return1.
                probe.Status = probe.Selected is not null && (permission == 0 || (probe.Selected.Ground.Triangle.VertexFlags & permission) != 0) ? 0 : 1;
                probe.GroundHeight = probe.Selected is null ? (short)-1 : unchecked((short)-(int)probe.Selected.Ground.Height);
                probe.Flags = probe.Selected is null ? (ushort)0 : NativeGardenFlags(probe.Selected);
                if (probe.Status != 0)
                {
                    probe.Selected = null;
                }
            });
            int[] selections = selectedGroup is int explicitGroup ? selectionMayRetainGroup && explicitGroup != alternative.PreferredGroup ? [explicitGroup, alternative.PreferredGroup] : [explicitGroup] : [alternative.PreferredGroup];
            foreach (int selection in selections)
            {
                int firstAccepted = FindNativeGroundCandidate(groups, selection);
                List<int> outcomes = [selection];
                if (firstAccepted < 0)
                {
                    if (alternative.FailedSelections is null)
                    {
                        // Unknown count retains both native branches, rather than zero.
                        outcomes.Add(1 - selection);
                    }
                    else if (alternative.FailedSelections >= 4)
                    {
                        outcomes = [1 - selection];
                    }
                }
                foreach (int chosen in outcomes)
                {
                    int acceptedIndex = chosen == selection ? firstAccepted : FindNativeGroundCandidate(groups, chosen);
                    bool blocked = acceptedIndex < 0;
                    ReadOnlySpan<NativeGroundProbe> footprint = blocked ? GroundCandidate(groups, selection, 0) : GroundCandidate(groups, chosen, acceptedIndex);
                    ref readonly NativeGroundProbe acceptedProbe = ref footprint[0];
                    WorldGroundSelection? selected = blocked ? null : acceptedProbe.Selected;
                    bool contactBlocked = false;
                    int? primaryContact = null;
                    int? broadContact = null;
                    if (footprintContact is not null)
                    {
                        int currentHeight = currentBodyHeight ?? unchecked((short)(-previousGroundHeight + (oldType <= 5 ? 320 : 0)));
                        short height = unchecked((short)(selected is null ? currentHeight : NativeWorldTerrain.ResolveHeight(entityType, -(int)selected.Ground.Height, selected.Ground.Triangle.GroundType, currentHeight, rawSpeed: rawSpeed).Height));
                        primaryContact = footprintContact(PublishNativeGardenProbes(footprint, height), 0);
                        broadContact = primaryContact >= 0 ? primaryContact : footprintContact(PublishNativeGardenProbes(footprint, height), 200);
                        contactBlocked = primaryContact >= 0;
                    }
                    if (selected is not null && contact is not null)
                    {
                        //53BB90 commits the candidate height to all five probes before548CD0.
                        //A blocking contact skips the XYZ/ground-pointer commit, without selecting a later fan.
                        int currentHeight = currentBodyHeight ?? unchecked((short)(-previousGroundHeight + (oldType <= 5 ? 320 : 0)));
                        int height = NativeWorldTerrain.ResolveHeight(entityType, -(int)selected.Ground.Height, selected.Ground.Triangle.GroundType, currentHeight, rawSpeed: rawSpeed).Height;
                        contactBlocked = contact(acceptedProbe.X, acceptedProbe.Z, height);
                    }
                    bool rejected = blocked || contactBlocked;
                    bool publication = !rejected && !commitSuppressed;
                    WorldGroundSelection? committed = publication ? selected : null;
                    var outcome = (X: publication ? acceptedProbe.X : beforeX, Z: publication ? acceptedProbe.Z : beforeZ, Yaw: publication ? acceptedIndex * (chosen == 0 ? -160 : 160) : 0, Blocked: rejected, Committed: publication, Primary: primaryContact, Broad: broadContact);
                    if (physical is not null && physical.Value != outcome || center is not null && committed is not null && (center.Ground.Height != committed.Ground.Height || center.Ground.Triangle.GroundType != committed.Ground.Triangle.GroundType || center.Ground.Triangle.TextureFlags != committed.Ground.Triangle.TextureFlags))
                    {
                        throw new NotSupportedException("Retained native world cache/input alternatives disagree on the physical ground result.");
                    }
                    physical ??= outcome;
                    center ??= committed;
                    bool countFailure = blocked && (footprintContact is null || !contactBlocked);
                    int? failures = blocked ? countFailure && alternative.FailedSelections is int count ? unchecked(count + 1) : alternative.FailedSelections : 0;
                    NativeWorldGroundAlternative nextAlternative = new(rejected ? selection : chosen, cache.ToArray(), committed?.Identity ?? alternative.CurrentGround, publication ? alternative.CurrentGround : alternative.PreviousGround) { FailedSelections = failures, TerrainFlag109Bit0 = publication ? (ResolveNativeGroundIdentity(alternative.CurrentGround, replacements).TextureFlags & 8) != 0 : alternative.TerrainFlag109Bit0 };
                    if (!alternatives.Any(existing => existing.PreferredGroup == nextAlternative.PreferredGroup && existing.FailedSelections == nextAlternative.FailedSelections && existing.TerrainFlag109Bit0 == nextAlternative.TerrainFlag109Bit0 && existing.CurrentGround == nextAlternative.CurrentGround && existing.PreviousGround == nextAlternative.PreviousGround && existing.Entries.SequenceEqual(nextAlternative.Entries)))
                    {
                        alternatives.Add(nextAlternative);
                    }
                }
            }
            if (alternatives.Count > 64)
            {
                throw new NotSupportedException("Native retained world ground alternatives exceed the bounded current query representation.");
            }
        }
        NativeWorldGroundCacheState result = prior with { Alternatives = alternatives.ToArray() };
        result.Validate();
        return new WorldNativeGroundResult(center, result, physical!.Value.X, physical.Value.Z, physical.Value.Yaw, physical.Value.Blocked) { PrimaryContact = physical.Value.Primary, BroadContact = physical.Value.Broad, GroundCommitted = physical.Value.Committed, PositionCommitted = physical.Value.Committed };
    }

    private static void InitializeNativeGroundGroups(Span<NativeGroundProbe> groups, int beforeX, int beforeZ, int moveX, int graphicsMoveZ, int radius)
    {
        for (int candidate = 0; candidate < GroundCandidateCount; candidate++)
        {
            (int cosine, int sine) = GroundCandidateRotations[candidate];
            int dx = (int)Math.Round((cosine * moveX + sine * graphicsMoveZ) / 4096d);
            int dz = (int)Math.Round((-sine * moveX + cosine * graphicsMoveZ) / 4096d);
            InitializeNativeGroundFootprint(groups.Slice(candidate * GroundProbesPerCandidate, GroundProbesPerCandidate), beforeX + dx, beforeZ - dz, radius);
        }
    }

    private static Span<NativeGroundProbe> GroundCandidate(Span<NativeGroundProbe> groups, int group, int candidate)
    {
        return groups.Slice((group * GroundCandidatesPerGroup + candidate) * GroundProbesPerCandidate, GroundProbesPerCandidate);
    }

    private static void InitializeNativeGroundFootprint(Span<NativeGroundProbe> probes, int x, int z, int radius)
    {
        probes[0] = new(x, z);
        probes[1] = new(x - radius, z);
        probes[2] = new(x, z - radius);
        probes[3] = new(x + radius, z);
        probes[4] = new(x, z + radius);
    }

    private static int FindNativeGroundCandidate(Span<NativeGroundProbe> groups, int group)
    {
        for (int candidate = 0; candidate < GroundCandidatesPerGroup; candidate++)
        {
            if (AcceptsGroundCandidate(GroundCandidate(groups, group, candidate)))
            {
                return candidate;
            }
        }
        return -1;
    }

    private static bool AcceptsGroundCandidate(ReadOnlySpan<NativeGroundProbe> candidate)
    {
        foreach (ref readonly NativeGroundProbe probe in candidate)
        {
            if (probe.Status != 0)
            {
                return false;
            }
        }
        return true;
    }

    private static void ResolveNativeGroundCells(Span<NativeGroundProbe> groups, int preferredGroup, ResolveGroundProbe resolve)
    {
        // Every queued cell comes from one of the footprint probes. Keep visited cells in FIFO order.
        Span<int> cells = stackalloc int[GroundProbeCount];
        cells[0] = groups[0].Cell;
        int cellCount = 1;
        for (int readIndex = 0; readIndex < cellCount; readIndex++)
        {
            int cell = cells[readIndex];
            for (int offset = 0; offset < GroundGroupCount; offset++)
            {
                int group = preferredGroup ^ offset;
                int? unmatched = null;
                for (int index = 0; index < GroundCandidatesPerGroup; index++)
                {
                    Span<NativeGroundProbe> candidate = GroundCandidate(groups, group, index);
                    foreach (ref NativeGroundProbe probe in candidate)
                    {
                        if (probe.Status != 2)
                        {
                            continue;
                        }
                        if (probe.Cell != cell)
                        {
                            unmatched ??= probe.Cell;
                            continue;
                        }
                        resolve(ref probe);
                    }
                    if (AcceptsGroundCandidate(candidate))
                    {
                        break;
                    }
                }
                if (unmatched is int next && !cells[..cellCount].Contains(next))
                {
                    cells[cellCount++] = next;
                }
            }
            //53BB90 marks the omitted candidates in a completed block3.
            foreach (ref NativeGroundProbe probe in groups)
            {
                if (probe.Status == 2 && probe.Cell == cell)
                {
                    probe.Status = 3;
                }
            }
        }
    }

    private WorldGroundSelection? ResolveNativeGroundProbe(NativeGroundProbe probe, int previousHeight, byte oldType, List<NativeWorldGroundIdentity> cache, IReadOnlyDictionary<int, int> replacements)
    {
        foreach (NativeWorldGroundIdentity identity in cache)
        {
            if (identity.Cell == probe.Cell && TrySelected(identity, probe.X, probe.Z, replacements, out WorldGroundSelection? selected))
            {
                // A cache hit ends the search, even if its permission subsequently refuses.
                return selected;
            }
        }
        WorldGroundSelection? nearest = FindNearestUncachedGround(probe, previousHeight, oldType, replacements);
        if (nearest is not null)
        {
            // Native insertion precedes permission validation and does not deduplicate pointers.
            cache.Insert(0, nearest.Identity);
            if (cache.Count > 12)
            {
                cache.RemoveAt(12);
            }
        }
        return nearest;
    }

    private WorldGroundSelection? FindNearestUncachedGround(NativeGroundProbe probe, int previousHeight, byte oldType, IReadOnlyDictionary<int, int> replacements)
    {
        WorldGroundSelection? nearest = null;
        int distance = int.MaxValue;
        foreach (WorldGroundSelection candidate in ContainingNativeGround(probe.Cell, probe.X, probe.Z, replacements))
        {
            int delta = Math.Abs((int)candidate.Ground.Height - previousHeight);
            if (NativeWorldTerrain.CanSelectUncachedGround(oldType, candidate.Ground.Triangle.GroundType, delta) && delta < distance)
            {
                nearest = candidate;
                distance = delta;
            }
        }
        return nearest;
    }

    private IEnumerable<WorldGroundSelection> ContainingNativeGround(int cell, int x, int z, IReadOnlyDictionary<int, int> replacements)
    {
        int map = cell / 128 / 4 * 32 + cell % 128 / 4;
        int block = cell / 128 % 4 * 4 + cell % 128 % 4;
        DecodedWorldTerrain decoded = GetDecodedSegment(map, replacements);
        WorldTerrainBlock layout = decoded.Blocks[block];
        for (int polygon = 0; polygon < layout.TriangleCount; polygon++)
        {
            WorldTriangle triangle = decoded.Segment.Triangles[layout.FirstTriangle + polygon];
            if (WorldAssetReader.TryNativeHeight(triangle, x, z, out int height))
            {
                yield return new WorldGroundSelection(new NativeWorldGroundIdentity(map, decoded.Segment.SourceId, block, polygon), new WorldGround(height, triangle, map));
            }
        }
    }

    private bool TrySelected(NativeWorldGroundIdentity identity, int x, int z, IReadOnlyDictionary<int, int> replacements, out WorldGroundSelection? selected)
    {
        WorldTriangle triangle = ResolveNativeGroundIdentity(identity, replacements);
        if (WorldAssetReader.TryNativeHeight(triangle, x, z, out int height))
        {
            selected = new WorldGroundSelection(identity, new WorldGround(height, triangle, identity.MapId));
            return true;
        }
        selected = null;
        return false;
    }

    private static int NativeCell(int x, int rawZ) => (rawZ + 294912) % 196608 / 2048 * 128 + (x + 393216) % 262144 / 2048;

    private static (int Cosine, int Sine)[] CreateNativeGroundRotations()
    {
        var rotations = new (int Cosine, int Sine)[GroundCandidateCount];
        for (int group = 0; group < GroundGroupCount; group++)
        {
            for (int candidate = 0; candidate < GroundCandidatesPerGroup; candidate++)
            {
                int yaw = candidate * (group == 0 ? -160 : 160);
                double radians = yaw * 0.0015339808305725455;
                rotations[group * GroundCandidatesPerGroup + candidate] = ((int)Math.Round(Math.Cos(radians) * 4096), (int)Math.Round(Math.Sin(radians) * 4096));
            }
        }
        return rotations;
    }
}
