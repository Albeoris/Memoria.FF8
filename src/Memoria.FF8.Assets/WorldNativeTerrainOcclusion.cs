using System.Numerics;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed record WorldNativeTerrainOcclusionResult(bool? Occluded, int Blocks, int Polygons, string? Reason);

internal readonly record struct NativeTerrainScreenBounds(int MinimumX, int MaximumX, int MinimumY, int MaximumY, int MinimumDepth, int MaximumDepth);

public sealed partial class NativeWorldPathProjectionCertificate
{
    // Terrain certificates are created for one camera callback. Shared vertices reuse
    // their projection only within that certificate, including bounded refusals.
    private readonly Dictionary<(NativeWorldPathPosition Position, bool GroundReference, bool Fast), NativeTerrainScreenBounds?> terrainOcclusionProjections = [];

    internal NativeTerrainScreenBounds? ProjectTerrainOcclusion(NativeWorldPathPosition position, bool groundReference = false, bool fast = false)
    {
        var key = (position, groundReference, fast);
        if (!terrainOcclusionProjections.TryGetValue(key, out NativeTerrainScreenBounds? result))
        {
            result = ProjectTerrainOcclusionUncached(position, groundReference, fast);
            terrainOcclusionProjections.Add(key, result);
        }
        return result;
    }

    private NativeTerrainScreenBounds? ProjectTerrainOcclusionUncached(NativeWorldPathPosition position, bool groundReference, bool fast)
    {
        NativeWorldPathWords relative = Relative(position);
        AxisRanges point = OffsetPoint(relative);
        Range initialDepth = RotateRow(view.Third, point);
        int minimumHeight;
        int maximumHeight;
        if (groundReference)
        {
            NativeWorldPathNodeProjection? reference = ProjectNode(position);
            if (reference is null)
            {
                return null;
            }
            minimumHeight = reference.Words.Y;
            maximumHeight = minimumHeight;
        }
        else
        {
            int low = Math.Clamp(initialDepth.Low, 0, ushort.MaxValue);
            int high = Math.Clamp(initialDepth.High, 0, ushort.MaxValue);
            if (high - low > 512)
            {
                return null;
            }
            minimumHeight = short.MaxValue;
            maximumHeight = short.MinValue;
            for (int depth = low; depth <= high; depth++)
            {
                int curve = (depth >> 2) - curveThreshold;
                //4022D0/5513A0 use signed >>12 here, unlike5470E0's two divisions.
                int height = curve < 0 ? relative.Y : unchecked(((4096 - curve) * relative.Y) >> 12) + (curve >> 6) * (curve >> 6);
                short wrappedHeight = unchecked((short)height);
                minimumHeight = Math.Min(minimumHeight, wrappedHeight);
                maximumHeight = Math.Max(maximumHeight, wrappedHeight);
            }
        }
        point = point with { Y = Word(Add(new Range(minimumHeight, maximumHeight), offset.Y)) };
        if (fast)
        {
            return ProjectFastTerrain(point);
        }
        AxisRanges curved = Rotate(view, point);
        Range x = Project(curved.X, curved.Z, 160);
        Range y = Project(curved.Y, curved.Z, 112);
        return new NativeTerrainScreenBounds(x.Low, x.High, y.Low, y.High, Math.Clamp(curved.Z.Low, 0, ushort.MaxValue), Math.Clamp(curved.Z.High, 0, ushort.MaxValue));
    }

    private NativeTerrainScreenBounds? ProjectFastTerrain(AxisRanges point)
    {
        if (!point.Unique || !view.Unique)
        {
            return null;
        }
        static double Dot(AxisRanges row, AxisRanges point)
        {
            return ((double)row.Z.Low * point.Z.Low + (double)row.Y.Low * point.Y.Low + (double)row.X.Low * point.X.Low) / 4096;
        }
        //4023D0 stores its X/Y accumulations as FLOAT before perspective.
        //The depth accumulation stays PC53 double; B693E0=0.125 cancels
        //the input*8 while B693E4=8 scales the zero renderer translation.
        float x = (float)(8 * Dot(view.First, point));
        float y = (float)(8 * Dot(view.Second, point));
        double depth = Dot(view.Third, point);
        int roundedDepth = NativePrecision53.RoundInteger(depth);
        int screenX;
        int screenY;
        if (roundedDepth > focal / 2)
        {
            double ratio = focal / depth;
            screenX = unchecked(8 * 160 + NativePrecision53.RoundInteger(ratio * x));
            screenY = unchecked(8 * 112 + NativePrecision53.RoundInteger(ratio * y));
        }
        else
        {
            screenX = unchecked(8 * 160 + 2 * NativePrecision53.RoundInteger(x));
            screenY = unchecked(8 * 112 + 2 * NativePrecision53.RoundInteger(y));
        }
        //Unlike45FE10,4023D0 does not clamp screen coordinates.
        //Keep the full DWORD for unsigned admission. The later signed depth
        //WORD can be consumed only after 0<depth<0x8000 has been admitted.
        return new(screenX, screenX, screenY, screenY, roundedDepth, roundedDepth);
    }

    private bool? GeneratesTerrainCell(int cell)
    {
        int bodyCell = Sector(Origin);
        int dx = SectorX(cell, bodyCell);
        int dz = SectorZ(cell, bodyCell);
        int x = bodyCell % 128 + dx;
        int z = bodyCell / 128 + dz;
        //53DDA0 generates only this proximity-centered inclusive rectangle.
        //Outside even its widest rounding envelope is a proved exclusion;
        //inside the narrower envelope is a proved generated cell.
        if (x < (int)Math.Floor((Origin.X + 131072d + proximity.X.Low - 10239) / 2048)
            || x > (int)Math.Floor((Origin.X + 131072d + proximity.X.High + 10239) / 2048)
            || z < (int)Math.Floor((-Origin.Z + 98304d + proximity.Z.Low - 10239) / 2048)
            || z > (int)Math.Floor((-Origin.Z + 98304d + proximity.Z.High + 10239) / 2048))
        {
            return false;
        }
        bool generated = x >= (int)Math.Floor((Origin.X + 131072d + proximity.X.High - 10239) / 2048)
            && x <= (int)Math.Floor((Origin.X + 131072d + proximity.X.Low + 10239) / 2048)
            && z >= (int)Math.Floor((-Origin.Z + 98304d + proximity.Z.High - 10239) / 2048)
            && z <= (int)Math.Floor((-Origin.Z + 98304d + proximity.Z.Low + 10239) / 2048);
        return generated ? true : null;
    }

    internal bool? RendersTerrainCell(int cell, int entityType)
    {
        bool? generated = GeneratesTerrainCell(cell);
        if (generated == false)
        {
            return false;
        }
        int bodyCell = Sector(Origin);
        int dx = SectorX(cell, bodyCell);
        int dz = SectorZ(cell, bodyCell);
        int radius = entityType == 50 || entityType is >= 64 and <= 66 ? 3 : 1;
        if (Math.Abs(dx) <= radius && Math.Abs(dz) <= radius)
        {
            return generated;
        }
        //53D3C0 retains a farther generated cell when either of its original
        //flat/vertical bound triangles has an admitted X and SZ3>>2 depth.
        //The projected buffer is pipelined; the second triangle does not
        //belong to the next list cell even though its coordinates are prepared early.
        int originX = dx * 2048;
        int originZ = -dz * 2048;
        int maximumDepth = entityType == 50 ? 8191 : 6144;
        var flat = TerrainCellTriangleAdmission(
            ProjectTerrainCellBound(unchecked((short)originX), 0, unchecked((short)originZ)),
            ProjectTerrainCellBound(unchecked((short)(originX + 2048)), 0, unchecked((short)originZ)),
            ProjectTerrainCellBound(unchecked((short)(originX + 2048)), 0, unchecked((short)(originZ - 2048))), maximumDepth);
        if (flat.Admitted)
        {
            return generated;
        }

        var upright = TerrainCellTriangleAdmission(
            ProjectTerrainCellBound(unchecked((short)originX), 0, unchecked((short)(originZ - 2048))),
            ProjectTerrainCellBound(unchecked((short)(originX + 1024)), 0, unchecked((short)(originZ - 1024))),
            ProjectTerrainCellBound(unchecked((short)(originX + 1024)), -2048, unchecked((short)(originZ - 1024))), maximumDepth);
        if (upright.Admitted)
        {
            return generated;
        }
        return flat.Excluded && upright.Excluded ? false : null;
    }

    private static (bool Admitted, bool Excluded) TerrainCellTriangleAdmission(NativeTerrainScreenBounds a, NativeTerrainScreenBounds b, NativeTerrainScreenBounds c, int maximumDepth)
    {
        static bool AdmittedX(NativeTerrainScreenBounds point) => point.MinimumX >= 0 && point.MaximumX <= 0xA00;
        static bool ExcludedX(NativeTerrainScreenBounds point) => point.MaximumX < 0 || point.MinimumX > 0xA00;

        bool admitted = (AdmittedX(a) || AdmittedX(b) || AdmittedX(c)) && c.MaximumDepth >> 2 <= maximumDepth;
        // Only a proved failure of both native bound triangles excludes a cell.
        // Intervals crossing an admission boundary must remain unknown.
        bool excluded = ExcludedX(a) && ExcludedX(b) && ExcludedX(c) || c.MinimumDepth >> 2 > maximumDepth;
        return (admitted, excluded);
    }

    private NativeTerrainScreenBounds ProjectTerrainCellBound(short x, short y, short z)
    {
        AxisRanges point = new(Range.Exact(x), Range.Exact(y), Range.Exact(z));
        Range depth = Add(RotateRow(view.Third, point), translation.Z);
        Range screenX = Project(Add(RotateRow(view.First, point), translation.X), depth, 160);
        return new(screenX.Low, screenX.High, 0, 0, Math.Clamp(depth.Low, 0, ushort.MaxValue), Math.Clamp(depth.High, 0, ushort.MaxValue));
    }

}

public sealed partial class WorldAssets
{
    public WorldNativeTerrainOcclusionResult CertifyNativeTerrainCameraOcclusion(NativeWorldFootCameraState camera, short groundHeight, IReadOnlyDictionary<int, int> replacements, int entityType = 48, int? nativeCurveThreshold = null)
    {
        if (!NativeWorldEntityTypes.IsOrdinaryFoot(entityType) && entityType is not (48 or 49 or 50) && !NativeCarWorldRuntimeState.IsSupportedEntity(entityType))
        {
            throw new NotSupportedException($"Native terrain camera occlusion has no represented renderer for entity type {entityType}.");
        }
        //5519B0 (ordinary50 fast blocks) never writes203FDC4.552380's
        //scripted50 fast blocks also exclude50. The shared direct5513A0
        //branch below remains the only possible latch producer for entity50.
        NativeWorldPathProjectionCertificate projection = NativeWorldPathProjectionCertificate.CreateTerrainFoot(camera, nativeCurveThreshold ?? (entityType == 50 ? 6144 : 5216));
        NativeTerrainScreenBounds? body = projection.ProjectTerrainOcclusion(new(camera.X, groundHeight, -camera.RawZ), groundReference: true);
        if (body is null)
        {
            return new(null, 0, 0, OcclusionReason("Native5472C0 ground-reference depth has no bounded projection.", camera, groundHeight, entityType));
        }
        int minimumThreshold = (body.Value.MinimumDepth >> 2) - 256;
        int threshold = (body.Value.MaximumDepth >> 2) - 256;
        if (threshold <= 0)
        {
            return new(false, 0, 0, null);
        }
        int centerCell = NativeCell(camera.X, camera.RawZ);
        int blocks = 0;
        int polygons = 0;
        string? uncertain = null;
        Span<NativeTerrainScreenBounds> points = stackalloc NativeTerrainScreenBounds[3];
        //544490's6144 displacement spans3 cells; renderer proximity spans5.
        //One extra cell covers the current signed-WORD movement at a cell edge.
        //This superset may refuse an irrelevant triangle, but cannot certify a missed latch.
        for (int dz = -9; dz <= 9; dz++)
        {
            for (int dx = -9; dx <= 9; dx++)
            {
                int cellX = (centerCell % 128 + dx + 128) % 128;
                int cellZ = (centerCell / 128 + dz + 96) % 96;
                int cell = cellZ * 128 + cellX;
                bool? rendersCell = projection.RendersTerrainCell(cell, entityType);
                if (rendersCell == false)
                {
                    continue;
                }
                int map = cellZ / 4 * 32 + cellX / 4;
                int block = cellZ % 4 * 4 + cellX % 4;
                DecodedWorldTerrain decoded = GetDecodedSegment(map, replacements);
                WorldTerrainBlock layout = decoded.Blocks[block];
                bool direct = layout.VertexCount > 90;
                //552380 sets203FDC4 only for native foot0..9/128; car/Garden
                //can acquire it only in the direct5513A0 path (>90 vertices).
                if (!direct && !NativeWorldEntityTypes.IsOrdinaryFoot(entityType))
                {
                    continue;
                }
                blocks++;
                for (int polygon = 0; polygon < layout.TriangleCount; polygon++)
                {
                    polygons++;
                    //552380 applies its selected native callback to the zero-based
                    //block polygon ordinal before projecting or testing the triangle.
                    if (!direct && !NativeFastTerrainAdmitsPolygon(cell, polygon))
                    {
                        continue;
                    }
                    WorldTriangle triangle = decoded.Segment.Triangles[layout.FirstTriangle + polygon];
                    NativeTerrainScreenBounds? a = projection.ProjectTerrainOcclusion(NativeTerrainPosition(triangle.A), fast: !direct);
                    NativeTerrainScreenBounds? b = projection.ProjectTerrainOcclusion(NativeTerrainPosition(triangle.B), fast: !direct);
                    NativeTerrainScreenBounds? c = projection.ProjectTerrainOcclusion(NativeTerrainPosition(triangle.C), fast: !direct);
                    if (a is null || b is null || c is null)
                    {
                        uncertain ??= $"Native terrain vertex projection exceeds the bounded rounding envelope at map{map}/block{block}/polygon{triangle.NativePolygonIndex}.";
                        continue;
                    }
                    points[0] = a.Value;
                    points[1] = b.Value;
                    points[2] = c.Value;
                    //The fast renderer compares eighth-depth buckets against a
                    //halved quarter-depth threshold, including its lost low bit.
                    int nearDepth = Math.Max(a.Value.MinimumDepth, Math.Max(b.Value.MinimumDepth, c.Value.MinimumDepth));
                    bool depthExcluded = direct ? nearDepth >> 2 >= threshold : nearDepth >> 3 >= threshold >> 1;
                    if (depthExcluded || PolygonClippingExcluded(points, direct))
                    {
                        continue;
                    }
                    bool? frontFace = FacesCamera(points);
                    if (frontFace == false)
                    {
                        //45EE10→45E3C0 rejects signed screen determinant<=0
                        //before either renderer is allowed to publish203FDC4.
                        continue;
                    }
                    bool? xCross = Straddles(points, direct ? 160 : 320, true, direct);
                    bool? yCross = Straddles(points, direct ? 180 : 360, false, direct);
                    bool definitelyCrosses = direct ? xCross == true && yCross == true : xCross == true || yCross == true;
                    bool cannotCross = direct ? xCross == false || yCross == false : xCross == false && yCross == false;
                    if (cannotCross)
                    {
                        continue;
                    }
                    int farDepth = Math.Max(a.Value.MaximumDepth, Math.Max(b.Value.MaximumDepth, c.Value.MaximumDepth));
                    bool depthAdmitted = direct ? farDepth >> 2 < minimumThreshold : farDepth >> 3 < minimumThreshold >> 1;
                    bool clippingAdmitted = PolygonClippingAdmitted(points, direct);
                    if (depthAdmitted && clippingAdmitted && frontFace == true && definitelyCrosses && rendersCell == true)
                    {
                        return new(true, blocks, polygons, null);
                    }
                    uncertain ??= $"Native terrain camera occlusion is ambiguous at map{map}/block{block}/polygon{triangle.NativePolygonIndex}: depth={depthAdmitted}, clip={clippingAdmitted}, front={frontFace}, crossing={definitelyCrosses}, cell={rendersCell}.";
                }
            }
        }
        return uncertain is null ? new(false, blocks, polygons, null) : new(null, blocks, polygons, OcclusionReason(uncertain, camera, groundHeight, entityType));
    }

    private static NativeWorldPathPosition NativeTerrainPosition(Vector3 position)
    {
        return new((int)position.X, -(int)position.Y, -(int)position.Z);
    }

    private static int MinimumUnsigned(int low, int high)
    {
        return high < 0 ? low + 65536 : low < 0 ? 0 : low;
    }

    private static long MinimumUnsignedDword(int low, int high)
    {
        return high < 0 ? unchecked((uint)low) : low < 0 ? 0 : low;
    }

    private static int MaximumUnsigned(int low, int high)
    {
        return high < 0 ? high + 65536 : low < 0 ? 65535 : high;
    }

    private static bool PolygonClippingExcluded(ReadOnlySpan<NativeTerrainScreenBounds> points, bool direct)
    {
        bool allOutsideX = true;
        bool allOutsideY = true;
        foreach (NativeTerrainScreenBounds point in points)
        {
            if (direct)
            {
                allOutsideX &= MinimumUnsigned(point.MinimumX, point.MaximumX) > 0xA00;
                allOutsideY &= MinimumUnsigned(point.MinimumY, point.MaximumY) > 0x780;
            }
            else
            {
                //4023D0 emits vertex admission bits consumed by552380:
                //OR bit0/1 must both exist, AND bit2 must exist, and no
                //vertex may carry the nonpositive-depth high byte.
                if (point.MaximumDepth <= 0 || point.MinimumDepth >= 0x8000)
                {
                    return true;
                }
                allOutsideX &= MinimumUnsignedDword(point.MinimumX, point.MaximumX) >= 0xA00;
                allOutsideY &= MinimumUnsignedDword(point.MinimumY, point.MaximumY) >= 0x700;
            }
        }
        return allOutsideX || allOutsideY;
    }

    private static bool PolygonClippingAdmitted(ReadOnlySpan<NativeTerrainScreenBounds> points, bool direct)
    {
        bool anyInsideX = false;
        bool anyInsideY = false;
        foreach (NativeTerrainScreenBounds point in points)
        {
            if (direct)
            {
                anyInsideX |= MaximumUnsigned(point.MinimumX, point.MaximumX) <= 0xA00;
                anyInsideY |= MaximumUnsigned(point.MinimumY, point.MaximumY) <= 0x780;
            }
            else
            {
                if (point.MinimumDepth <= 0 || point.MaximumDepth >= 0x8000)
                {
                    return false;
                }
                anyInsideX |= point.MinimumX >= 0 && point.MaximumX < 0xA00;
                anyInsideY |= point.MinimumY >= 0 && point.MaximumY < 0x700;
            }
        }
        return anyInsideX && anyInsideY;
    }

    private static bool? FacesCamera(ReadOnlySpan<NativeTerrainScreenBounds> points)
    {
        Span<(int Low, int High)> x = stackalloc (int, int)[3];
        Span<(int Low, int High)> y = stackalloc (int, int)[3];
        for (int index = 0; index < 3; index++)
        {
            x[index] = SignedScreenWords(points[index].MinimumX, points[index].MaximumX);
            y[index] = SignedScreenWords(points[index].MinimumY, points[index].MaximumY);
        }
        long low = 0;
        long high = 0;
        for (int index = 0; index < 3; index++)
        {
            (int Low, int High) first = x[index];
            (int Low, int High) next = y[(index + 1) % 3];
            (int Low, int High) last = y[(index + 2) % 3];
            long differenceLow = (long)next.Low - last.High;
            long differenceHigh = (long)next.High - last.Low;
            long a = (long)first.Low * differenceLow;
            long b = (long)first.Low * differenceHigh;
            long c = (long)first.High * differenceLow;
            long d = (long)first.High * differenceHigh;
            low += Math.Min(Math.Min(a, b), Math.Min(c, d));
            high += Math.Max(Math.Max(a, b), Math.Max(c, d));
        }
        //Native determinant arithmetic wraps DWORD. A wrapping interval remains
        //unknown rather than manufacturing a backface rejection.
        if (low < int.MinValue || high > int.MaxValue)
        {
            return null;
        }
        return low > 0 ? true : high <= 0 ? false : null;
    }

    private static (int Low, int High) SignedScreenWords(int low, int high)
    {
        short first = unchecked((short)low);
        short last = unchecked((short)high);
        return (long)high - low <= ushort.MaxValue && last - first == (long)high - low ? (first, last) : (short.MinValue, short.MaxValue);
    }

    private static bool? Straddles(ReadOnlySpan<NativeTerrainScreenBounds> points, int threshold, bool horizontal, bool direct)
    {
        Span<(int Low, int High)> values = stackalloc (int, int)[3];
        for (int index = 0; index < 3; index++)
        {
            values[index] = horizontal ? SignedScreenWords(points[index].MinimumX, points[index].MaximumX) : SignedScreenWords(points[index].MinimumY, points[index].MaximumY);
        }
        bool maySet = false;
        bool mayClear = false;
        for (int mask = 0; mask < 8; mask++)
        {
            bool allowed = true;
            for (int index = 0; index < 3; index++)
            {
                bool above = (mask & 1 << index) != 0;
                bool canAbove = direct ? MaximumUnsigned(values[index].Low, values[index].High) > threshold : values[index].High > threshold;
                bool canBelow = direct ? MinimumUnsigned(values[index].Low, values[index].High) <= threshold : values[index].Low <= threshold;
                allowed &= above ? canAbove : canBelow;
            }
            if (!allowed)
            {
                continue;
            }
            bool a = (mask & 1) != 0;
            bool b = (mask & 2) != 0;
            bool c = (mask & 4) != 0;
            bool set = direct ? a != b || a != c : a != b && a == c;
            maySet |= set;
            mayClear |= !set;
        }
        return maySet ? mayClear ? null : true : false;
    }

    internal static bool NativeFastTerrainAdmitsPolygon(int cell, int polygon)
    {
        //552380 selects551FE0..552350 by native cell, then passes its
        //zero-based block polygon ordinal. Direct5513A0 does not use this filter.
        return cell switch
        {
            3660 => polygon < 17 || polygon == 18 || polygon == 24 || polygon is > 31 and < 39 or > 39 and < 45 or 46,
            3788 => polygon < 16 || polygon == 18 || polygon == 24 || polygon is > 31 and < 39 or > 39 and < 45 or 46 or 47,
            3916 => polygon < 8 || polygon is > 15 and < 25 or > 25 and < 50,
            5980 => polygon < 40 || polygon is > 54 and < 66 or > 76,
            5981 => polygon < 17 || polygon is > 33 and < 57,
            5982 => polygon < 51 || polygon is > 63 and < 75 or > 85,
            5983 => polygon < 30 || polygon is > 44 and < 60 or > 72,
            5724 or 5725 => polygon < 18 || polygon is > 35 and < 58,
            5726 => polygon < 18 || polygon == 36 || polygon is > 37 and < 60,
            5727 => polygon < 18 || polygon is > 18 and < 24 or > 38 and < 60 or 68 or > 74,
            5852 => polygon < 18 || polygon is > 18 and < 24 or 33 or > 38 and < 60 or > 72,
            5853 => polygon < 35 || polygon is > 49 and < 85 or > 97,
            5854 => polygon < 30 || polygon is > 44 and < 68 or > 80,
            5855 => polygon < 39 || polygon is > 53 and < 83 or 84 or > 95 and < 99 or > 99,
            6108 => polygon < 18 || polygon is > 35 and < 54,
            6109 => polygon < 23 || polygon is > 37 and < 56 or > 68,
            6110 => polygon < 21 || polygon is > 36 and < 51 or > 64,
            6111 => polygon < 30 || polygon is > 45 and < 66 or > 78,
            _ => true
        };
    }

    private static string OcclusionReason(string reason, NativeWorldFootCameraState camera, short groundHeight, int entityType)
    {
        return $"{reason} Input: entity={entityType}, groundHeight={groundHeight}, camera=({camera.X},{camera.RawZ},{camera.NativeHeight}; target={camera.TargetX},{camera.TargetRawZ},{camera.TargetNativeHeight}; yaw={camera.Yaw}, pitch={camera.Pitch}, offsets={camera.OffsetY},{camera.OffsetZ}).";
    }
}
