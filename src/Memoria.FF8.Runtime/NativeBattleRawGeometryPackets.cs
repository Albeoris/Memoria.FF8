using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public delegate void NativeBattleProjectedScratchWriter(ReadOnlySpan<NativeBattleProjectedVertex> vertices);

public static class NativeBattleRawGeometryPackets
{
    private static readonly NativeBattleModelPrimitiveBatch EmptyModel = new NativeBattleModelPrimitiveBatch.Builder().Freeze();

    public static ImmutableArray<NativeBattleGeometryPrimitive> Emit5099D0(ImmutableArray<NativeBattleRawMesh> meshes, IReadOnlyList<NativeBattleActionMatrix> matrices, NativeBattleCameraProjection projection, uint colorFlags28, uint objectMask32, short? colorDepth36, int tableBaseBucket, byte depthShift, NativeBattleModelTextureBinding? textureBinding, NativeBattleSummonColors? colorRules = null, NativeBattleProjectedScratchWriter? publishProjectedScratch = null, NativeBattleGeometryViewport? viewport = null, NativeBattlePilotVisualIdentity? pilotIdentity = null, bool pilotScreenSpace = false, bool pilotContinuous = true, string? actorId = null, NativeBattleModelTextureOwner? material = null)
    {
        return EmitCore5099D0(meshes, matrices, projection, colorFlags28, objectMask32, colorDepth36, tableBaseBucket, depthShift, textureBinding, colorRules, publishProjectedScratch, viewport, pilotIdentity, pilotScreenSpace, pilotContinuous, actorId, material, null);
    }

    internal static NativeBattleModelPrimitiveBatch EmitModel5099D0(ImmutableArray<NativeBattleRawMesh> meshes, IReadOnlyList<NativeBattleActionMatrix> matrices, NativeBattleCameraProjection projection, uint colorFlags28, uint objectMask32, short? colorDepth36, int tableBaseBucket, byte depthShift, NativeBattleModelTextureBinding? textureBinding, NativeBattleSummonColors? colorRules = null, NativeBattleProjectedScratchWriter? publishProjectedScratch = null, NativeBattleGeometryViewport? viewport = null, NativeBattlePilotVisualIdentity? pilotIdentity = null, bool pilotScreenSpace = false, bool pilotContinuous = true, string? actorId = null, NativeBattleModelTextureOwner? material = null, NativeBattlePilotModelPose? capturedPose = null)
    {
        if (!meshes.IsDefault && meshes.IsEmpty)
        {
            return EmptyModel;
        }
        ReadOnlySpan<NativeBattleRawMesh> source = meshes.AsSpan();
        long maximumPolygons = 0;
        for (int index = 0; index < source.Length; index++)
        {
            if ((objectMask32 & (1u << (index & 31))) != 0)
            {
                maximumPolygons += source[index].Polygons.AsSpan().Length;
            }
        }
        NativeBattleModelPrimitiveBatch.Builder result = new((int)Math.Min(int.MaxValue, maximumPolygons));
        AppendModel5099D0(result, meshes, matrices, projection, colorFlags28, objectMask32, colorDepth36, tableBaseBucket, depthShift, textureBinding, colorRules, publishProjectedScratch, viewport, pilotIdentity, pilotScreenSpace, pilotContinuous, actorId, material, capturedPose);
        return result.Freeze();
    }

    internal static void AppendModel5099D0(NativeBattleModelPrimitiveBatch.Builder result, ImmutableArray<NativeBattleRawMesh> meshes, IReadOnlyList<NativeBattleActionMatrix> matrices, NativeBattleCameraProjection projection, uint colorFlags28, uint objectMask32, short? colorDepth36, int tableBaseBucket, byte depthShift, NativeBattleModelTextureBinding? textureBinding, NativeBattleSummonColors? colorRules = null, NativeBattleProjectedScratchWriter? publishProjectedScratch = null, NativeBattleGeometryViewport? viewport = null, NativeBattlePilotVisualIdentity? pilotIdentity = null, bool pilotScreenSpace = false, bool pilotContinuous = true, string? actorId = null, NativeBattleModelTextureOwner? material = null, NativeBattlePilotModelPose? capturedPose = null)
    {
        EmitCore5099D0(meshes, matrices, projection, colorFlags28, objectMask32, colorDepth36, tableBaseBucket, depthShift, textureBinding, colorRules, publishProjectedScratch, viewport, pilotIdentity, pilotScreenSpace, pilotContinuous, actorId, material, result, capturedPose);
    }

    private static ImmutableArray<NativeBattleGeometryPrimitive> EmitCore5099D0(ImmutableArray<NativeBattleRawMesh> meshes, IReadOnlyList<NativeBattleActionMatrix> matrices, NativeBattleCameraProjection projection, uint colorFlags28, uint objectMask32, short? colorDepth36, int tableBaseBucket, byte depthShift, NativeBattleModelTextureBinding? textureBinding, NativeBattleSummonColors? colorRules = null, NativeBattleProjectedScratchWriter? publishProjectedScratch = null, NativeBattleGeometryViewport? viewport = null, NativeBattlePilotVisualIdentity? pilotIdentity = null, bool pilotScreenSpace = false, bool pilotContinuous = true, string? actorId = null, NativeBattleModelTextureOwner? material = null, NativeBattleModelPrimitiveBatch.Builder? modelResult = null, NativeBattlePilotModelPose? capturedPose = null)
    {
        if (meshes.IsDefault)
        {
            throw new NotSupportedException("Native5099D0 requires its original immutable geometry owner.");
        }
        ImmutableArray<NativeBattleGeometryPrimitive>.Builder? result = modelResult is null ? ImmutableArray.CreateBuilder<NativeBattleGeometryPrimitive>() : null;
        NativeBattleProjectedVertex[]? projectionBuffer = null;
        NativeBattleProjectedVertex[]? scratchBuffer = null;
        BattleSceneScreenPoint[]? coordinateBuffer = null;
        byte[]? viewportBuffer = null;
        NativeBattlePilotModelPose? modelPose = capturedPose ?? (pilotIdentity is { } modelIdentity && !pilotScreenSpace && NativeBattlePilotVisualGeometry.CanCaptureWorld(projection) ? NativeBattlePilotModelPose.Capture(meshes, matrices, projection, modelIdentity, 257, true, pilotContinuous) : null);
        try
        {
            for (int index = 0; index < meshes.Length; index++)
            {
                if ((objectMask32 & (1u << (index & 31))) == 0)
                {
                    continue;
                }
                NativeBattleRawMesh mesh = meshes[index];
                mesh.Validate();
                int count = mesh.Vertices.Length;
                projectionBuffer = EnsureScratchSpace(projectionBuffer, count);
                if (viewport is { } expanded)
                {
                    coordinateBuffer = EnsureScratchSpace(coordinateBuffer, count);
                    if (publishProjectedScratch is not null)
                    {
                        scratchBuffer = EnsureScratchSpace(scratchBuffer, count);
                    }
                    for (int vertexIndex = 0; vertexIndex < count; vertexIndex++)
                    {
                        NativeBattleRawVertex vertex = mesh.Vertices[vertexIndex];
                        var unpacked = NativeBattleGeometryProjection.ProjectUnpacked50F900(ReadMatrix(vertex), vertex.Position, projection, expanded);
                        coordinateBuffer[vertexIndex] = unpacked.Position;
                        NativeBattleProjectedVertex projected = new(unchecked((ushort)unpacked.Position.X) | unchecked((uint)unpacked.Position.Y << 16), unpacked.DepthAndClip);
                        projectionBuffer[vertexIndex] = projected;
                        if (scratchBuffer is not null)
                        {
                            scratchBuffer[vertexIndex] = NativeBattleGeometryProjection.ReclipNativeScratch50F900(unpacked.Position, projected);
                        }
                    }
                }
                else
                {
                    for (int vertexIndex = 0; vertexIndex < count; vertexIndex++)
                    {
                        NativeBattleRawVertex vertex = mesh.Vertices[vertexIndex];
                        projectionBuffer[vertexIndex] = NativeBattleGeometryProjection.Project50F900(ReadMatrix(vertex), vertex.Position, projection, new(0, 0, 320, 216));
                    }
                }
                publishProjectedScratch?.Invoke((scratchBuffer ?? projectionBuffer).AsSpan(0, count));
                IReadOnlyList<System.Numerics.Vector3>? world = modelPose is null || modelResult is not null ? null : modelPose.Positions(index);
                NativeBattlePilotVisualIdentity? meshIdentity = null;
                if (pilotIdentity is { } identity && (pilotScreenSpace || modelPose is not null))
                {
                    meshIdentity = identity with { ResourceGeneration = NativeBattlePilotVisualLifetimes.EpochFor(mesh), Primitive = unchecked(identity.Primitive * 257 + index) };
                }
                // Packet and pilot builders copy their published values before the next mesh reuses this storage.
                ReadOnlySpan<BattleSceneScreenPoint> coordinates = coordinateBuffer is null ? default : coordinateBuffer.AsSpan(0, count);
                NativeBattleGeometryPackets.ClipContext clip = new(coordinateBuffer is not null);
                Span<byte> viewportFlags = default;
                if (!coordinates.IsEmpty)
                {
                    viewportBuffer = EnsureScratchSpace(viewportBuffer, count);
                    viewportFlags = viewportBuffer.AsSpan(0, count);
                    for (int vertexIndex = 0; vertexIndex < count; vertexIndex++)
                    {
                        viewportFlags[vertexIndex] = clip.VisibleArea.PolygonClipFlags(coordinates[vertexIndex], clip.NativeClip);
                    }
                }
                NativeBattleGeometryPackets.VertexInput faceVertices = new(projectionBuffer.AsSpan(0, count), coordinates, coordinateBuffer is not null, viewportFlags);
                AppendProjected5099D0(result, mesh.Polygons, faceVertices, colorFlags28, tableBaseBucket, depthShift, colorDepth36, textureBinding, colorRules, world, meshIdentity, pilotScreenSpace, pilotContinuous, actorId, material, modelResult, modelPose, index, clip);
            }
            return result?.ToImmutable() ?? [];
        }
        finally
        {
            ReturnScratchSpace(projectionBuffer);
            ReturnScratchSpace(scratchBuffer);
            ReturnScratchSpace(coordinateBuffer);
            ReturnScratchSpace(viewportBuffer);
        }

        NativeBattleActionMatrix ReadMatrix(NativeBattleRawVertex vertex)
        {
            return vertex.Bone < matrices.Count ? matrices[vertex.Bone] : throw new InvalidDataException("Native5099D0 lacks the original selected bone matrix.");
        }
    }

    private static T[] EnsureScratchSpace<T>(T[]? buffer, int count)
    {
        if (buffer is not null && buffer.Length >= count)
        {
            return buffer;
        }
        T[] next = ArrayPool<T>.Shared.Rent(count);
        ReturnScratchSpace(buffer);
        return next;
    }

    private static void ReturnScratchSpace<T>(T[]? buffer)
    {
        if (buffer is not null)
        {
            ArrayPool<T>.Shared.Return(buffer);
        }
    }

    public static ImmutableArray<NativeBattleGeometryPrimitive> EmitProjected5099D0(ImmutableArray<NativeBattleRawPolygon> polygons, IReadOnlyList<NativeBattleProjectedVertex> projected, uint colorFlags28, int tableBaseBucket, byte depthShift, short? colorDepth36, NativeBattleModelTextureBinding? textureBinding = null, NativeBattleSummonColors? colorRules = null, IReadOnlyList<BattleSceneScreenPoint>? projectedCoordinates = null, IReadOnlyList<System.Numerics.Vector3>? pilotWorldVertices = null, NativeBattlePilotVisualIdentity? pilotIdentity = null, bool pilotScreenSpace = false, bool pilotContinuous = true, NativeBattlePilotModelPose? modelPose = null)
    {
        ImmutableArray<NativeBattleGeometryPrimitive>.Builder result = ImmutableArray.CreateBuilder<NativeBattleGeometryPrimitive>();
        AppendProjected5099D0(result, polygons, new(projected, projectedCoordinates), colorFlags28, tableBaseBucket, depthShift, colorDepth36, textureBinding, colorRules, pilotWorldVertices, pilotIdentity, pilotScreenSpace, pilotContinuous, modelPose: modelPose);
        return result.ToImmutable();
    }

    internal static int AppendCinematicBodyPackets(NativeBattleModelPrimitiveBatch.Builder batch, ImmutableArray<NativeBattleRawPolygon> polygons, IReadOnlyList<NativeBattleProjectedVertex> projected, uint color, int tableBaseBucket, short cue, NativeBattleSummonColors colors, NativeBattlePilotModelPose? pose)
    {
        NativeBattlePilotVisualIdentity? identity = pose is null ? null : pose.Surfaces[0].Identity;
        return AppendProjected5099D0(null, polygons, new(projected, null), color, tableBaseBucket, 4, cue, null, colors, null, identity, false, true, modelResult: batch, modelPose: pose, pilotMesh: 0);
    }

    private static int AppendProjected5099D0(ImmutableArray<NativeBattleGeometryPrimitive>.Builder? result, ImmutableArray<NativeBattleRawPolygon> polygons, scoped NativeBattleGeometryPackets.VertexInput projected, uint colorFlags28, int tableBaseBucket, byte depthShift, short? colorDepth36, NativeBattleModelTextureBinding? textureBinding, NativeBattleSummonColors? colorRules, IReadOnlyList<System.Numerics.Vector3>? pilotWorldVertices, NativeBattlePilotVisualIdentity? pilotIdentity, bool pilotScreenSpace, bool pilotContinuous, string? actorId = null, NativeBattleModelTextureOwner? material = null, NativeBattleModelPrimitiveBatch.Builder? modelResult = null, NativeBattlePilotModelPose? modelPose = null, int pilotMesh = -1, NativeBattleGeometryPackets.ClipContext? preparedClip = null)
    {
        if (polygons.IsDefault)
        {
            throw new NotSupportedException("Native5099D0 requires its actual four-group polygon records.");
        }
        Span<byte> relocation = stackalloc byte[24];
        Span<uint> words = stackalloc uint[10];
        Span<int> depths = stackalloc int[4];
        Span<BattleSceneScreenPoint> coordinates = stackalloc BattleSceneScreenPoint[4];
        NativeBattleGeometryPackets.ClipContext clip = preparedClip ?? new(projected.HasCoordinates);
        bool retainsAuthoredPolygons = modelResult is not null && modelPose is not null && (uint)pilotMesh < (uint)modelPose.Surfaces.Length && modelPose.Surfaces[pilotMesh].Polygons == polygons;
        int? emission = null;
        int allocationBytes = 0;
        for (int polygonIndex = 0; polygonIndex < polygons.Length; polygonIndex++)
        {
            NativeBattleRawPolygon polygon = polygons[polygonIndex];
            scoped ReadOnlySpan<byte> source = polygon.Bytes.AsSpan();
            if (textureBinding is not null && TryRelocate507550(polygon, textureBinding, relocation))
            {
                source = relocation[..source.Length];
            }
            if (NativeBattleGeometryPackets.TryBuildRaw50FDF0(source, projected, polygon.Quad, colorFlags28, tableBaseBucket, depthShift, colorDepth36, colorRules, clip, words, depths, coordinates, out int bucket))
            {
                ReadOnlySpan<uint> packet = words[..(polygon.Quad ? 10 : 8)];
                ReadOnlySpan<BattleSceneScreenPoint> retainedCoordinates = projected.HasCoordinates ? coordinates[..(polygon.Quad ? 4 : 3)] : default;
                if (modelResult is not null && !emission.HasValue)
                {
                    NativeBattleSceneCapture? sceneCapture = NativeBattleSceneCapture.Current;
                    emission = modelResult.BeginEmission(new(actorId, sceneCapture is null ? material : null, sceneCapture, pilotIdentity.GetValueOrDefault(), pilotContinuous, pilotScreenSpace) { ModelPose = modelPose, ModelPoseMesh = pilotMesh });
                }
                if (retainsAuthoredPolygons)
                {
                    modelResult!.AddPosedRaw(bucket, packet, depths, retainedCoordinates, polygon.Quad, polygonIndex, emission!.Value);
                    allocationBytes = checked(allocationBytes + packet.Length * sizeof(uint));
                    continue;
                }
                NativeBattlePilotGeometryReference pilotGeometry = default;
                // A raw packet can reference the complete posed mesh by authored polygon index.
                if (modelResult is not null && modelPose is not null && pilotMesh >= 0)
                {
                    pilotGeometry = modelPose.RetainPolygon(pilotMesh, polygonIndex);
                }
                else if (pilotIdentity is { } identity && (pilotWorldVertices is not null || pilotScreenSpace))
                {
                    System.Numerics.Vector3 a = Corner(polygon, 0, projected, pilotScreenSpace, pilotWorldVertices);
                    System.Numerics.Vector3 b = Corner(polygon, 1, projected, pilotScreenSpace, pilotWorldVertices);
                    System.Numerics.Vector3 c = Corner(polygon, 2, projected, pilotScreenSpace, pilotWorldVertices);
                    System.Numerics.Vector3 d = polygon.Quad ? Corner(polygon, 3, projected, pilotScreenSpace, pilotWorldVertices) : default;
                    int primitive = unchecked(identity.Primitive * 65537 + polygonIndex);
                    if (modelResult is not null)
                    {
                        pilotGeometry = modelResult.AddPilot(new(a, b, c, d, primitive, emission!.Value, (byte)(polygon.Quad ? 4 : 3)));
                    }
                    else
                    {
                        pilotGeometry = new NativeBattlePilotVisualGeometry(identity with { Primitive = primitive }, a, b, c, d, (byte)(polygon.Quad ? 4 : 3), pilotContinuous) { ScreenSpace = pilotScreenSpace, ModelPose = modelPose };
                    }
                }
                if (modelResult is not null)
                {
                    modelResult.AddRaw(bucket, packet, depths, retainedCoordinates, NativeBattleGeometryPackets.RawPhysicalWriteMask(polygon.Quad), pilotGeometry, emission!.Value);
                    allocationBytes = checked(allocationBytes + packet.Length * sizeof(uint));
                }
                else
                {
                    result!.Add(NativeBattleGeometryPackets.CaptureRawPacket(bucket, polygon.Quad, packet, depths, retainedCoordinates).ToPrimitive(pilotGeometry.ToGeometry(), actorId, material));
                }
            }
        }
        return allocationBytes;
    }

    private static System.Numerics.Vector3 Corner(NativeBattleRawPolygon polygon, int corner, scoped NativeBattleGeometryPackets.VertexInput projected, bool pilotScreenSpace, IReadOnlyList<System.Numerics.Vector3>? pilotWorldVertices)
    {
        ushort selector = BinaryPrimitives.ReadUInt16LittleEndian(polygon.Bytes.AsSpan()[(corner * 2)..]);
        int index = corner == 0 ? selector & 0xFFF : selector;
        if (pilotScreenSpace)
        {
            NativeBattleProjectedVertex vertex = projected.Vertex(index);
            return new(unchecked((short)vertex.Screen), unchecked((short)(vertex.Screen >> 16)), vertex.Depth);
        }
        return pilotWorldVertices![index];
    }

    public static ImmutableArray<byte> Relocate507550(NativeBattleRawPolygon polygon, NativeBattleModelTextureBinding binding)
    {
        Span<byte> relocated = stackalloc byte[24];
        return TryRelocate507550(polygon, binding, relocated) ? ImmutableArray.Create(relocated[..polygon.Bytes.Length]) : polygon.Bytes;
    }

    private static bool TryRelocate507550(NativeBattleRawPolygon polygon, NativeBattleModelTextureBinding binding, Span<byte> relocated)
    {
        int plainLength = polygon.Quad ? 20 : 16;
        if (polygon.Bytes.Length == plainLength + 4)
        {
            //507550 visits only original plain groups0/1; it never rewrites colored groups2/3.
            return false;
        }
        if (polygon.Bytes.Length != plainLength || binding.PaletteRows.IsDefault || binding.PaletteRows.Length != 16)
        {
            throw new InvalidDataException("Native507550 requires its original plain polygon and16-row allocation map.");
        }
        ReadOnlySpan<byte> source = polygon.Bytes.AsSpan();
        ushort clut = BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(10));
        int row = clut >> 6;
        if ((clut & 63) >= 16 || row is < 224 or >= 240)
        {
            return false;
        }
        byte slot = binding.PaletteRows[row - 224] ?? throw new NotSupportedException("Native507550 polygon has no executed507400 palette relocation.");
        if (slot >= 15)
        {
            throw new InvalidDataException("Native507550 slot exceeds the successful original allocation range.");
        }
        int page = slot < 12 ? slot / 2 + 10 : slot - 2;
        int v = slot < 12 ? (slot & 1) << 7 : 128;
        ushort previousPage = BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(14));
        ushort nextClut = (ushort)((clut & 0x803F) | (slot + 224) << 6);
        ushort nextPage = (ushort)((previousPage & 0xFFE0) | page);
        ReadOnlySpan<int> positions = polygon.Quad ? [9, 13, 17, 19] : [7, 9, 13];
        bool changed = nextClut != clut || nextPage != previousPage;
        foreach (int position in positions)
        {
            changed |= source[position] != (byte)((source[position] & 127) | v);
        }
        if (!changed)
        {
            return false;
        }
        source.CopyTo(relocated);
        BinaryPrimitives.WriteUInt16LittleEndian(relocated[10..], nextClut);
        BinaryPrimitives.WriteUInt16LittleEndian(relocated[14..], nextPage);
        foreach (int position in positions)
        {
            relocated[position] = (byte)((relocated[position] & 127) | v);
        }
        return true;
    }
}
