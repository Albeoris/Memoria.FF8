using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
namespace Memoria.FF8.Runtime;

public sealed record NativeBattleGeometryPacket(int Bucket, NativeBattlePrimitivePacket Packet, ImmutableArray<int> VertexPayload4);
public sealed record NativeBattleGeometryPrimitive(int Bucket, ImmutableArray<uint> Words, ImmutableArray<int> VertexPayload4)
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal uint? PacketReadDrawMode { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool UsesModelMaterial { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? PresentationActorId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleModelTextureOwner? ModelTextureOwner { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleScreenCoverage? ScreenCoverage { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleSceneCapture? SceneCapture { get; init; } = NativeBattleSceneCapture.Current;
    public ImmutableArray<NativeBattleGfPacketByteState>? PhysicalWriteMask { get; init; }
    public ImmutableArray<BattleSceneScreenPoint>? ProjectedCoordinates { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public NativeBattlePilotVisualGeometry? PilotGeometry { get; init; }
}

/// <summary>50FDF0's original FT3/FT4 packet emission; inputs are original records, never float-renderer depth estimates.</summary>
public static class NativeBattleGeometryPackets
{
    public const int MainSceneTableBase = 17;
    public const byte MainSceneDepthShift = 4;

    private static readonly ImmutableArray<NativeBattleGfPacketByteState> TriangleMask = PhysicalMask(false);
    private static readonly ImmutableArray<NativeBattleGfPacketByteState> QuadMask = PhysicalMask(true);
    public static NativeBattleGeometryPacket? Emit50FDF0(ReadOnlySpan<byte> polygon, IReadOnlyList<NativeBattleProjectedVertex> vertices, bool quad, uint colorFlags28, int tableBaseBucket, byte depthShift, uint packetAddress, short? colorDepth36 = null, NativeBattleSummonColors? colorRules = null)
    {
        NativeBattleGeometryPrimitive? primitive = EmitRaw50FDF0(polygon, vertices, quad, colorFlags28, tableBaseBucket, depthShift, colorDepth36, colorRules);
        return primitive is null ? null : new(primitive.Bucket, new(packetAddress, primitive.Words), primitive.VertexPayload4);
    }

    public static NativeBattleGeometryPrimitive? EmitRaw50FDF0(ReadOnlySpan<byte> polygon, IReadOnlyList<NativeBattleProjectedVertex> vertices, bool quad, uint colorFlags28, int tableBaseBucket, byte depthShift, short? colorDepth36 = null, NativeBattleSummonColors? colorRules = null, IReadOnlyList<BattleSceneScreenPoint>? projectedCoordinates = null)
    {
        return BuildRaw50FDF0(polygon, vertices, quad, colorFlags28, tableBaseBucket, depthShift, colorDepth36, colorRules, projectedCoordinates)?.ToPrimitive();
    }

    internal static RawPacket? BuildRaw50FDF0(ReadOnlySpan<byte> polygon, IReadOnlyList<NativeBattleProjectedVertex> vertices, bool quad, uint colorFlags28, int tableBaseBucket, byte depthShift, short? colorDepth36, NativeBattleSummonColors? colorRules, IReadOnlyList<BattleSceneScreenPoint>? projectedCoordinates)
    {
        Span<uint> words = stackalloc uint[quad ? 10 : 8];
        Span<int> depths = stackalloc int[4];
        Span<BattleSceneScreenPoint> coordinates = stackalloc BattleSceneScreenPoint[quad ? 4 : 3];
        if (!TryBuildRaw50FDF0(polygon, vertices, quad, colorFlags28, tableBaseBucket, depthShift, colorDepth36, colorRules, projectedCoordinates, words, depths, coordinates, out int bucket))
        {
            return null;
        }
        return CaptureRawPacket(bucket, quad, words, depths, projectedCoordinates is null ? default : coordinates);
    }

    internal static bool TryBuildRaw50FDF0(ReadOnlySpan<byte> polygon, IReadOnlyList<NativeBattleProjectedVertex> vertices, bool quad, uint colorFlags28, int tableBaseBucket, byte depthShift, short? colorDepth36, NativeBattleSummonColors? colorRules, IReadOnlyList<BattleSceneScreenPoint>? projectedCoordinates, Span<uint> words, Span<int> depths, Span<BattleSceneScreenPoint> coordinates, out int bucket, BattleSceneVisibleArea? sampledStageArea = null)
    {
        VertexInput input = new(vertices, projectedCoordinates);
        return TryBuildRaw50FDF0(polygon, input, quad, colorFlags28, tableBaseBucket, depthShift, colorDepth36, colorRules, new(input.HasCoordinates, sampledStageArea), words, depths, coordinates, out bucket);
    }

    internal readonly ref struct VertexInput
    {
        private readonly IReadOnlyList<NativeBattleProjectedVertex>? vertexList;
        private readonly IReadOnlyList<BattleSceneScreenPoint>? coordinateList;
        private readonly ReadOnlySpan<NativeBattleProjectedVertex> vertices;
        private readonly ReadOnlySpan<BattleSceneScreenPoint> coordinates;
        private readonly ReadOnlySpan<byte> viewportFlags;

        internal VertexInput(IReadOnlyList<NativeBattleProjectedVertex> vertices, IReadOnlyList<BattleSceneScreenPoint>? coordinates)
        {
            vertexList = vertices;
            coordinateList = coordinates;
            HasCoordinates = coordinates is not null;
        }

        internal VertexInput(ReadOnlySpan<NativeBattleProjectedVertex> vertices, ReadOnlySpan<BattleSceneScreenPoint> coordinates, bool hasCoordinates, ReadOnlySpan<byte> viewportFlags = default)
        {
            this.vertices = vertices;
            this.coordinates = coordinates;
            this.viewportFlags = viewportFlags;
            HasCoordinates = hasCoordinates;
        }

        internal bool HasCoordinates { get; }
        internal bool HasViewportFlags => !viewportFlags.IsEmpty;
        internal int Count => vertexList?.Count ?? vertices.Length;
        internal int CoordinateCount => coordinateList?.Count ?? coordinates.Length;
        internal NativeBattleProjectedVertex Vertex(int index) => vertexList is null ? vertices[index] : vertexList[index];
        internal BattleSceneScreenPoint Point(int index) => coordinateList is null ? coordinates[index] : coordinateList[index];
        internal byte ViewportFlags(int index) => viewportFlags[index];
    }

    internal readonly struct ClipContext
    {
        internal ClipContext(bool hasCoordinates, BattleSceneVisibleArea? sampledArea = null)
        {
            VisibleArea = sampledArea ?? BattleSceneVisibleArea.Current;
            SceneViewport = sampledArea.HasValue || VisibleArea != BattleSceneVisibleArea.Native;
            NativeClip = !sampledArea.HasValue;
            ScreenMask = SceneViewport ? 0 : hasCoordinates ? 0xF00000u : 0x3F00000u;
        }

        internal BattleSceneVisibleArea VisibleArea { get; }
        internal bool SceneViewport { get; }
        internal bool NativeClip { get; }
        internal uint ScreenMask { get; }
    }

    internal static bool TryBuildRaw50FDF0(ReadOnlySpan<byte> polygon, scoped VertexInput vertices, bool quad, uint colorFlags28, int tableBaseBucket, byte depthShift, short? colorDepth36, NativeBattleSummonColors? colorRules, in ClipContext clip, Span<uint> words, Span<int> depths, Span<BattleSceneScreenPoint> coordinates, out int bucket)
    {
        bucket = 0;
        int baseLength = quad ? 20 : 16;
        bool perPolygonColor = polygon.Length == baseLength + 4;
        if (polygon.Length != baseLength && !perPolygonColor || depthShift > 31)
        {
            throw new InvalidDataException("Native50FDF0 requires an original16-byte FT3 or20-byte FT4 record and its original depth shift.");
        }
        ushort first = BinaryPrimitives.ReadUInt16LittleEndian(polygon);
        int bias = (first >> 12) - 8;
        int count = quad ? 4 : 3;
        int vertexCount = vertices.Count;
        bool hasCoordinates = vertices.HasCoordinates;
        bool hasViewportFlags = vertices.HasViewportFlags;
        Span<NativeBattleProjectedVertex> corners = stackalloc NativeBattleProjectedVertex[4];
        coordinates = coordinates[..count];
        if (hasCoordinates && vertices.CoordinateCount != vertexCount)
        {
            throw new InvalidDataException("Expanded geometry requires a full coordinate for every projected vertex.");
        }
        uint anyClip = 0;
        uint sharedClip = uint.MaxValue;
        int sharedViewportFlags = 15;
        int minDepth = ushort.MaxValue;
        for (int corner = 0; corner < count; corner++)
        {
            int index = corner == 0 ? first & 0xFFF : BinaryPrimitives.ReadUInt16LittleEndian(polygon[(corner * 2)..]);
            if ((uint)index >= vertexCount)
            {
                throw new InvalidDataException("Native50FDF0 polygon references a missing original projected vertex.");
            }
            NativeBattleProjectedVertex vertex = vertices.Vertex(index);
            corners[corner] = vertex;
            if (hasCoordinates)
            {
                coordinates[corner] = vertices.Point(index);
                if (hasViewportFlags)
                {
                    sharedViewportFlags &= vertices.ViewportFlags(index);
                }
            }
            anyClip |= vertex.DepthAndClip;
            sharedClip &= vertex.DepthAndClip;
            minDepth = Math.Min(minDepth, vertex.Depth);
        }
        // Expanded scene coordinates retain their full precision; native packed-word consumers keep their original arithmetic.
        if ((anyClip & 0x60000) != 0 || (sharedClip & clip.ScreenMask) != 0)
        {
            return false;
        }
        if (!hasCoordinates)
        {
            if (!Accept510680(corners[0].Screen, corners[1].Screen, corners[2].Screen))
            {
                return false;
            }
            if (clip.SceneViewport)
            {
                for (int corner = 0; corner < count; corner++)
                {
                    uint screen = corners[corner].Screen;
                    coordinates[corner] = new(unchecked((short)screen), unchecked((short)(screen >> 16)));
                }
                if (clip.VisibleArea.RejectPolygon(coordinates, nativeClip: false))
                {
                    return false;
                }
            }
        }
        else if (hasViewportFlags && sharedViewportFlags != 0 || !AcceptExpanded(coordinates[0], coordinates[1], coordinates[2]) || !hasViewportFlags && clip.VisibleArea.RejectPolygon(coordinates, clip.NativeClip))
        {
            return false;
        }
        uint uv1Page = BinaryPrimitives.ReadUInt32LittleEndian(polygon[12..]);
        uint command;
        if (perPolygonColor)
        {
            short cue = colorDepth36 ?? throw new NotSupportedException("Native50FDF0 colored groups require their actual context WORD36 depth-cue owner.");
            command = BinaryPrimitives.ReadUInt32LittleEndian(polygon[baseLength..]);
            if (cue != 0)
            {
                //5099D0 overwrites RFC/GFC/BFC from contextRGB28 before every mesh;50FDF0 writes RGB6 and the signedIR0 WORD36.
                //The quad's additional08000000 write to IR0 has no effect on45F270's signed lowWORD read.
                command = (colorRules ?? throw new NotSupportedException("Native50FDF0 colored depth cue requires its authenticated45F270 interpolation constants.")).Interpolate(command, cue, colorFlags28);
            }
        }
        else
        {
            command = (colorFlags28 & 0x2FFFFFF) | (quad ? 0x2C000000u : 0x24000000u);
            if ((uv1Page & 0xFE000000) != 0)
            {
                command |= 0x2000000;
            }
        }
        words[0] = (quad ? 9u : 7u) << 24;
        words[1] = command;
        words[2] = corners[0].Screen;
        words[3] = BinaryPrimitives.ReadUInt32LittleEndian(polygon[8..]);
        words[4] = corners[1].Screen;
        words[5] = uv1Page;
        words[6] = corners[2].Screen;
        words[7] = BinaryPrimitives.ReadUInt16LittleEndian(polygon[(quad ? 16 : 6)..]);
        if (quad)
        {
            words[8] = corners[3].Screen;
            words[9] = BinaryPrimitives.ReadUInt16LittleEndian(polygon[18..]);
        }
        depths[3] = 0;
        for (int corner = 0; corner < count; corner++)
        {
            depths[corner] = bias + corners[corner].Depth;
        }
        bucket = checked(tableBaseBucket + (minDepth >> depthShift));
        return true;
    }

    internal static ImmutableArray<NativeBattleGfPacketByteState> RawPhysicalWriteMask(bool quad)
    {
        return quad ? QuadMask : TriangleMask;
    }

    internal static RawPacket CaptureRawPacket(int bucket, bool quad, ReadOnlySpan<uint> words, ReadOnlySpan<int> depths, ReadOnlySpan<BattleSceneScreenPoint> coordinates)
    {
        return new(bucket, ImmutableArray.Create(words), ImmutableArray.Create(depths), RawPhysicalWriteMask(quad), coordinates.IsEmpty ? null : ImmutableArray.Create(coordinates));
    }

    internal readonly record struct RawPacket(int Bucket, ImmutableArray<uint> Words, ImmutableArray<int> VertexPayload4, ImmutableArray<NativeBattleGfPacketByteState> PhysicalWriteMask, ImmutableArray<BattleSceneScreenPoint>? ProjectedCoordinates)
    {
        public NativeBattleGeometryPrimitive ToPrimitive(NativeBattlePilotVisualGeometry? geometry = null, string? actorId = null, NativeBattleModelTextureOwner? material = null)
        {
            NativeBattleSceneCapture? sceneCapture = NativeBattleSceneCapture.Current;
            return new(Bucket, Words, VertexPayload4)
            {
                PhysicalWriteMask = PhysicalWriteMask,
                ProjectedCoordinates = ProjectedCoordinates,
                PilotGeometry = geometry,
                SceneCapture = sceneCapture,
                PresentationActorId = actorId,
                ModelTextureOwner = sceneCapture is null && geometry?.ForeignSurface is null ? material : null
            };
        }
    }

    private static ImmutableArray<NativeBattleGfPacketByteState> PhysicalMask(bool quad)
    {
        NativeBattleGfPacketByteState[] mask = new NativeBattleGfPacketByteState[quad ? 40 : 32];
        Array.Fill(mask, NativeBattleGfPacketByteState.Known);
        mask[30] = NativeBattleGfPacketByteState.Untouched;
        mask[31] = NativeBattleGfPacketByteState.Untouched;
        if (quad)
        {
            mask[38] = NativeBattleGfPacketByteState.Untouched;
            mask[39] = NativeBattleGfPacketByteState.Untouched;
        }
        return ImmutableCollectionsMarshal.AsImmutableArray(mask);
    }

    private static bool AcceptExpanded(BattleSceneScreenPoint a, BattleSceneScreenPoint b, BattleSceneScreenPoint c)
    {
        return ((long)b.Y - c.Y) * ((long)b.X - a.X) - ((long)b.Y - a.Y) * ((long)b.X - c.X) < 0;
    }

    public static bool Accept510680(uint a, uint b, uint c)
    {
        int ax = unchecked((short)a);
        int bx = unchecked((short)b);
        int cx = unchecked((short)c);
        int ay = unchecked((int)a) >> 16;
        int by = unchecked((int)b) >> 16;
        int cy = unchecked((int)c) >> 16;
        return unchecked((by - cy) * (bx - ax) - (by - ay) * (bx - cx)) < 0;
    }
}
