using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleZantetsukenRenderObject(NativeBattleRawMesh Mesh, uint? FaceAddress);
public sealed record NativeBattleZantetsukenRenderInputs(NativeBattlePackedMatrix32 Main, NativeBattlePackedMatrix32 Alternate, ImmutableArray<NativeBattleActionMatrix> Bones, Func<int, short?> ReadBonePadding, NativeBattleCameraProjection Projection, NativeBattleSummonColors Constants, uint TemporaryAddress, uint? VertexScratchAddress, uint? PacketAddress, uint? OrderingAddress, int TableBaseBucket, byte DepthShift, ImmutableArray<uint> ClipIndices)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public NativeBattlePilotVisualIdentity? PilotIdentity { get; init; }
}
public sealed record NativeBattleZantetsukenRenderStep(NativeBattleEffectMemory Memory, NativeBattleEffectArena Temporary1D8, NativeBattleEffectArena VertexScratch, NativeBattleGfGeometryBatch Batch);

public static partial class NativeBattleZantetsukenRendering
{
    public static NativeBattleZantetsukenRenderStep DrawBody(NativeBattleEffectMemory memory, NativeBattleEffectArena temporary1D8, NativeBattleEffectArena vertexScratch, ImmutableArray<NativeBattleZantetsukenRenderObject> objects, NativeBattleZantetsukenRenderInputs inputs, uint objectMask, uint color)
    {
        return new Drawing(memory, temporary1D8, vertexScratch, inputs, false, color, 0).Draw(objects, objectMask);
    }

    public static NativeBattleZantetsukenRenderStep DrawStage(NativeBattleEffectMemory memory, NativeBattleEffectArena temporary1D8, NativeBattleEffectArena vertexScratch, ImmutableArray<NativeBattleZantetsukenRenderObject> objects, NativeBattleZantetsukenRenderInputs inputs, uint color, short depth)
    {
        return new Drawing(memory, temporary1D8, vertexScratch, inputs, true, color, depth).Draw(objects, uint.MaxValue);
    }

    public static NativeBattleEffectArena PreparePlane(NativeBattleEffectArena temporary1D8, NativeBattleModuleAnchor anchor, NativeBattleVector normal, bool writeAnchorW = true)
    {
        short[] values = [anchor.X, anchor.Y, anchor.Z, anchor.W, normal.X, normal.Y, normal.Z, unchecked((short)-(unchecked(anchor.X * normal.X + anchor.Y * normal.Y + anchor.Z * normal.Z) >> 12))];
        for (int index = 0; index < 4; index++)
        {
            if (index != 3 || writeAnchorW)
            {
                temporary1D8 = Word(temporary1D8, 0x48 + index * 2, values[index]);
            }
            temporary1D8 = Word(temporary1D8, 0xA8 + index * 2, values[4 + index]);
        }
        return temporary1D8;
    }

    private sealed partial class Drawing
    {
        private NativeBattleEffectMemory memory;
        private NativeBattleEffectArena temporary;
        private NativeBattleEffectArena scratch;
        private readonly NativeBattleZantetsukenRenderInputs inputs;
        private readonly bool stage;
        private readonly uint color;
        private readonly short depth;
        private readonly ImmutableArray<NativeBattleGfGeometryAttempt>.Builder attempts = ImmutableArray.CreateBuilder<NativeBattleGfGeometryAttempt>();
        private NativeBattleGeometryRegisterStep? registers;
        private NativeBattleLightBackTransform.PreparedTransform? plane;
        private Dictionary<NativeBattleVector, NativeBattleLightBackTransform.Result>? planeVertices;
        private ProjectionMatrix? mainProjection;
        private ProjectionMatrix? alternateProjection;
        private int allocated;
        private readonly Dictionary<int, NativeBattleVector>? capturedPoints;
        private int capturedObject;
        private int capturedFace;
        private int capturedTriangle;
        private int capturedPart;
        private int capturedMatrixRole;

        public Drawing(NativeBattleEffectMemory memory, NativeBattleEffectArena temporary, NativeBattleEffectArena scratch, NativeBattleZantetsukenRenderInputs inputs, bool stage, uint color, short depth)
        {
            if (inputs.DepthShift > 31 || inputs.ClipIndices.IsDefault || inputs.ClipIndices.Length != 56 || inputs.ClipIndices.Any(index => index > 5) || inputs.Bones.IsDefault)
            {
                throw new InvalidDataException("Zantetsuken drawing requires its original clipping table, bone publication and ordering operands.");
            }
            this.memory = memory;
            this.temporary = temporary;
            this.scratch = scratch;
            this.inputs = inputs;
            this.stage = stage;
            this.color = color;
            this.depth = depth;
            capturedPoints = inputs.PilotIdentity.HasValue ? new() : null;
        }

        public NativeBattleZantetsukenRenderStep Draw(ImmutableArray<NativeBattleZantetsukenRenderObject> objects, uint objectMask)
        {
            if (objects.IsDefault)
            {
                throw new InvalidDataException("Zantetsuken drawing requires the actual original object directory.");
            }
            temporary = Matrix(temporary, 0x198, inputs.Main);
            temporary = Matrix(temporary, 0x1B8, inputs.Alternate);
            temporary = Pointer(temporary, 4, inputs.VertexScratchAddress);
            temporary = Put(temporary, 0x10, objectMask);
            if (stage)
            {
                temporary = Put(temporary, 0x14, color);
                temporary = Word(temporary, 0x18, depth);
            }
            else
            {
                temporary = Put(temporary, 0x20, color);
            }
            memory = NativeBattleZantetsukenGte.LoadPlane(memory, temporary.Read(0xA8, 8));
            for (int index = 0; index < inputs.ClipIndices.Length; index++)
            {
                temporary = Put(temporary, 0xB8 + index * 4, checked(inputs.TemporaryAddress + 0x48 + inputs.ClipIndices[index] * 16));
            }
            if (stage)
            {
                NativeBattlePrimitiveProcess process = memory.PrimitiveProcess ?? throw new NotSupportedException("Zantetsuken stage requires its current far-color owner.");
                NativeBattleModelRendererRegisters far = process.ModelRendererRegisters ?? throw new NotSupportedException("Zantetsuken stage requires its retained far-color controls.");
                memory = memory with { PrimitiveProcess = process with { ModelRendererRegisters = far.PublishModelColor(color) } };
            }
            for (int index = 0; index < objects.Length; index++)
            {
                if ((objectMask & (1u << (index & 31))) == 0)
                {
                    continue;
                }
                capturedObject = index;
                planeVertices?.Clear();
                mainProjection?.ClearVertices();
                alternateProjection?.ClearVertices();
                NativeBattleZantetsukenRenderObject selected = objects[index];
                selected.Mesh.Validate();
                TransformVertices(selected.Mesh);
                int[] counts = new int[4];
                foreach (NativeBattleRawPolygon face in selected.Mesh.Polygons)
                {
                    int group = face.Bytes.Length == (face.Quad ? 20 : 16) ? face.Quad ? 1 : 0 : face.Quad ? 3 : 2;
                    counts[group]++;
                }
                for (int group = 0; group < 4; group++)
                {
                    temporary = Word(temporary, 8 + group * 2, unchecked((short)counts[group]));
                }
                temporary = Pointer(temporary, 0, selected.FaceAddress);
                LoadMatrix(inputs.Main);
                temporary = Pointer(temporary, 0x2C, inputs.OrderingAddress);
                temporary = Put(temporary, 0x30, inputs.DepthShift);
                temporary = Pointer(temporary, 0x34, inputs.PacketAddress is uint address ? unchecked(address + (uint)allocated) : null);
                int faceIndex = 0;
                foreach (NativeBattleRawPolygon face in selected.Mesh.Polygons)
                {
                    capturedFace = faceIndex++;
                    int expected = (face.Quad ? 20 : 16) + (stage ? 4 : 0);
                    if (face.Bytes.Length != expected)
                    {
                        continue;
                    }
                    ProcessFace(face);
                }
            }
            if (registers is { } current)
            {
                memory = memory with { GeometryRegisters = current.Geometry, ScriptedColorRegisters = current.Colors };
            }
            return new(memory, temporary, scratch, new(attempts.ToImmutable(), allocated));
        }

        private NativeBattleGeometryRegisterStep Registers => registers ?? new(memory.GeometryRegisters ?? NativeBattleGeometryRegisters.Unknown(), memory.ScriptedColorRegisters ?? NativeBattleScriptedColorRegisters.Unknown());
        private NativeBattleScriptedGraphicsMemory Controls => memory.ScriptedGraphics ?? throw new NotSupportedException("Zantetsuken drawing requires its actual projection and depth averaging controls.");
        private ProjectionMatrix CurrentProjection => (capturedMatrixRole == 0 ? mainProjection : alternateProjection) ?? throw new NotSupportedException("Zantetsuken requires its current draw matrix.");
        private void Publish(NativeBattleGeometryRegisterStep step) => registers = step;

        private NativeBattleLightBackTransform.Result EvaluatePlane(NativeBattleVector vertex)
        {
            Dictionary<NativeBattleVector, NativeBattleLightBackTransform.Result> vertices = planeVertices ??= new();
            if (!vertices.TryGetValue(vertex, out NativeBattleLightBackTransform.Result result))
            {
                NativeBattleLightBackTransform.PreparedTransform controls = plane ??= NativeBattleLightBackTransform.Prepare(memory.ScriptedLighting!);
                result = controls.Evaluate(vertex.X, vertex.Y, vertex.Z);
                vertices.Add(vertex, result);
            }
            return result;
        }

        private void LoadMatrix(NativeBattlePackedMatrix32 matrix, int capturedRole = 0)
        {
            ref ProjectionMatrix? cached = ref (capturedRole == 0 ? ref mainProjection : ref alternateProjection);
            NativeBattleGeometryRegisterStep step = Registers;
            NativeBattleGeometryRegisters geometry;
            if (cached is null)
            {
                short? padding = matrix.Known[18] && matrix.Known[19] ? BinaryPrimitives.ReadInt16LittleEndian(matrix.Bytes.AsSpan(18, 2)) : null;
                NativeBattleActionMatrix value = matrix.ReadMatrix();
                geometry = NativeBattleGeometry.LoadMatrix(step.Geometry, value, true, true, padding);
                cached = new(value, geometry.Rotation20, geometry.Translation, inputs.Projection);
            }
            else
            {
                step.Geometry.Validate();
                geometry = step.Geometry with { Rotation20 = cached.Rotation, Translation = cached.Translation };
            }
            Publish(step with { Geometry = geometry });
            capturedMatrixRole = capturedRole;
        }

        private void TransformVertices(NativeBattleRawMesh mesh)
        {
            ImmutableArray<NativeBattleRawVertexGroup> groups = mesh.PackedVertexGroups ?? throw new NotSupportedException("Zantetsuken requires its original packed six-byte vertex groups and adjacent read bytes.");
            int destination = 0;
            foreach (NativeBattleRawVertexGroup group in groups)
            {
                if (group.Bone >= inputs.Bones.Length || group.Count < 0 || group.Bytes.Length != checked(group.Count * 6 + 6))
                {
                    throw new InvalidDataException("Zantetsuken vertex group leaves its actual current bone or source owner.");
                }
                NativeBattleGeometryRegisterStep step = Registers;
                NativeBattleActionMatrix matrix = inputs.Bones[group.Bone];
                step = step with { Geometry = NativeBattleGeometry.LoadMatrix(step.Geometry, matrix, true, true, inputs.ReadBonePadding(group.Bone)) };
                for (int index = 0; index < group.Count; index++)
                {
                    ReadOnlySpan<byte> bytes = group.Bytes.AsSpan().Slice(index * 6, 6);
                    NativeBattleVector point = new(BinaryPrimitives.ReadInt16LittleEndian(bytes), BinaryPrimitives.ReadInt16LittleEndian(bytes[2..]), BinaryPrimitives.ReadInt16LittleEndian(bytes[4..]));
                    step = step with { Colors = NativeBattleGeometry.TransformLoadedVector0(step, matrix, point, 0) };
                    for (int lane = 0; lane < 3; lane++)
                    {
                        scratch = Word(scratch, destination + lane * 2, unchecked((short)step.Colors.Ir[lane]!.Value));
                    }
                    destination = checked(destination + 8);
                }
                Publish(step);
            }
        }

        private void ProcessFace(NativeBattleRawPolygon polygon)
        {
            ReadOnlySpan<byte> face = polygon.Bytes.AsSpan();
            int count = polygon.Quad ? 4 : 3;
            Span<int> indices = stackalloc int[count];
            for (int index = 0; index < count; index++)
            {
                indices[index] = BinaryPrimitives.ReadUInt16LittleEndian(face[(index * 2)..]) & 0xFFF;
            }
            ushort a = BinaryPrimitives.ReadUInt16LittleEndian(face[8..]);
            ushort b = BinaryPrimitives.ReadUInt16LittleEndian(face[12..]);
            ushort c = BinaryPrimitives.ReadUInt16LittleEndian(face[(polygon.Quad ? 16 : 6)..]);
            uint firstUv = BinaryPrimitives.ReadUInt32LittleEndian(face[8..]);
            uint secondUv = BinaryPrimitives.ReadUInt32LittleEndian(face[12..]);
            if (stage)
            {
                temporary = Put(temporary, 0x20, BinaryPrimitives.ReadUInt32LittleEndian(face[(polygon.Quad ? 20 : 16)..]) & 0x02FFFFFF);
            }
            temporary = Put(temporary, 0x24, firstUv);
            temporary = Put(temporary, 0x28, secondUv);
            capturedTriangle = 0;
            if (!Triangle(indices[..3], [a, b, c], true))
            {
                return;
            }
            if (polygon.Quad)
            {
                capturedTriangle = 1;
                ushort d = BinaryPrimitives.ReadUInt16LittleEndian(face[18..]);
                Triangle([indices[3], indices[1], indices[2]], [d, b, c], false);
            }
        }

        private bool Triangle(ReadOnlySpan<int> indices, ReadOnlySpan<ushort> uv, bool initial)
        {
            capturedPart = 0;
            Span<NativeBattleGeometry.LoadedProjectionVertex> vertices = stackalloc NativeBattleGeometry.LoadedProjectionVertex[3];
            ProjectionMatrix projection = CurrentProjection;
            for (int index = 0; index < 3; index++)
            {
                int offset = 0x48 + index * 16;
                temporary = Copy(scratch, checked(indices[index] * 8), temporary, offset, 8);
                vertices[index] = ReadVertex(offset);
            }
            NativeBattleGeometryRegisterStep step = ProjectVertices(Registers, vertices, [0x48, 0x58, 0x68], projection);
            uint flags = step.Colors.Flags!.Value;
            temporary = Put(temporary, 0x44, flags);
            for (int index = 0; index < 3; index++)
            {
                temporary = Word(temporary, 0x4E + index * 16, unchecked((short)uv[index]));
            }
            Publish(step);
            if (initial)
            {
                if ((flags & 0x60000) != 0)
                {
                    return false;
                }
                step = NativeBattleGeometry.Clip45EE10(step);
                temporary = Put(temporary, 0x38, step.Geometry.Mac0!.Value);
                Publish(step);
                if (stage && unchecked((int)step.Geometry.Mac0.Value) <= 0)
                {
                    return false;
                }
            }
            Span<int> distance = stackalloc int[3];
            NativeBattleLightBackTransform.Result light = default;
            // The first two evaluations supply IR1 for edge classification. The third also leaves the complete MAC/IR/FLAG state.
            for (int index = 0; index < 3; index++)
            {
                light = EvaluatePlane(vertices[index].Position);
                distance[index] = light.FirstIr ?? throw new NotSupportedException("Zantetsuken plane distance requires its actually loaded first light row and back control.");
                temporary = Put(temporary, 0x80 + index * 16, 0);
                temporary = Put(temporary, 0x84 + index * 16, unchecked((uint)distance[index]));
            }
            step = step with { Colors = light.Publish(step.Colors) };
            Publish(step);
            int mask = 0;
            for (int index = 0; index < 3; index++)
            {
                if (distance[index] != 0 && (distance[index] ^ distance[(index + 1) % 3]) < 0)
                {
                    int bit = 1 << index;
                    temporary = Put(temporary, 0x80 + index * 16, (uint)bit);
                    mask |= bit;
                }
            }
            if (stage && initial)
            {
                NativeBattleModelRendererRegisters far = memory.PrimitiveProcess!.ModelRendererRegisters!;
                NativeBattleScriptedColorRegisters shaded = NativeBattleScriptedDpcs.Transform45F270(step.Colors, Read(temporary, 0x20), unchecked((uint)(int)depth), far, inputs.Constants).Registers;
                Publish(step with { Colors = shaded });
                temporary = Put(temporary, 0x20, shaded.Rgb[2] ?? throw new NotSupportedException("Zantetsuken stage color requires its actual source material code."));
            }
            temporary = Put(temporary, 0x1C, (uint)mask);
            if (mask != 0)
            {
                Clip(mask);
            }
            else if ((distance[0] | distance[1] | distance[2]) > 0)
            {
                LoadMatrix(inputs.Alternate, 1);
                Emit([0x48, 0x58, 0x68], unchecked((int)Read(temporary, 0x38)) <= 0, true);
                LoadMatrix(inputs.Main);
            }
            else if (unchecked((int)Read(temporary, 0x38)) > 0)
            {
                Emit([0x48, 0x58, 0x68], false, false);
            }
            return true;
        }
    }

    private sealed class ProjectionMatrix(NativeBattleActionMatrix matrix, ImmutableArray<byte?> rotation, ImmutableArray<int?> translation, NativeBattleCameraProjection projection)
    {
        private readonly Dictionary<NativeBattleVector, NativeBattleModuleProjectionObservation> vertices = new();
        private Dictionary<NativeBattleVector, Vector3>? worlds;

        internal ImmutableArray<byte?> Rotation => rotation;
        internal ImmutableArray<int?> Translation => translation;

        internal void ClearVertices()
        {
            vertices.Clear();
            worlds?.Clear();
        }

        internal NativeBattleModuleProjectionObservation Project(NativeBattleVector vertex, bool originalVertex)
        {
            if (!originalVertex)
            {
                return NativeBattleModuleProjection.Observe45FE10(matrix, vertex, projection);
            }
            if (!vertices.TryGetValue(vertex, out NativeBattleModuleProjectionObservation observation))
            {
                observation = NativeBattleModuleProjection.Observe45FE10(matrix, vertex, projection);
                vertices.Add(vertex, observation);
            }
            return observation;
        }

        internal Vector3 World(NativeBattleVector vertex, bool originalVertex)
        {
            if (!originalVertex)
            {
                return CaptureWorld(vertex);
            }
            Dictionary<NativeBattleVector, Vector3> cached = worlds ??= new();
            if (!cached.TryGetValue(vertex, out Vector3 world))
            {
                world = CaptureWorld(vertex);
                cached.Add(vertex, world);
            }
            return world;
        }

        private Vector3 CaptureWorld(NativeBattleVector vertex) => NativeBattlePilotVisualGeometry.CameraToWorld(NativeBattlePilotVisualGeometry.Transform(matrix, vertex), projection);
    }

    private static NativeBattleEffectArena Word(NativeBattleEffectArena arena, int offset, short value)
    {
        arena.WriteUInt16(offset, unchecked((ushort)value));
        return arena;
    }
    private static uint Read(NativeBattleEffectArena arena, int offset) => arena.ReadUInt32(offset);
    private static short Short(NativeBattleEffectArena arena, int offset) => arena.ReadInt16(offset);
    private static NativeBattleEffectArena Put(NativeBattleEffectArena arena, int offset, uint value)
    {
        arena.WriteUInt32(offset, value);
        return arena;
    }
    private static NativeBattleEffectArena Pointer(NativeBattleEffectArena arena, int offset, uint? value) => value is uint address ? Put(arena, offset, address) : arena.MarkUnknown(offset, 4);
    private static NativeBattleEffectArena Copy(NativeBattleEffectArena source, int sourceOffset, NativeBattleEffectArena destination, int destinationOffset, int length) => NativeBattleEffectNodeContextMemory.Copy(source, sourceOffset, destination, destinationOffset, length);
    private static NativeBattleEffectArena Matrix(NativeBattleEffectArena arena, int offset, NativeBattlePackedMatrix32 matrix)
    {
        matrix.Validate();
        arena = arena.Write(offset, matrix.Bytes.AsSpan());
        for (int index = 0; index < 32; index++)
        {
            if (!matrix.Known[index])
            {
                arena = arena.MarkUnknown(offset + index, 1);
            }
        }
        return arena;
    }
}
