using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public static class NativeBattleGeometry
{
    private readonly record struct LoadedVector0(ImmutableArray<byte> Data, ImmutableArray<bool> Known);
    internal readonly record struct ProjectionControls(uint Mac0, uint Ir0, uint Flags);

    internal struct LoadedVector0ProjectionAccumulator
    {
        private readonly NativeBattleGeometryRegisterStep initial;
        private readonly NativeBattleActionMatrix matrix;
        private bool projected;
        private uint? sxy0;
        private uint? sxy1;
        private uint? sxy2;
        private uint? sz0;
        private uint? sz1;
        private uint? sz2;
        private uint? sz3;
        private NativeBattleVector lastVector;
        private short lastW;
        private NativeBattleModuleProjectionObservation lastObservation;
        private ProjectionControls lastControls;

        internal LoadedVector0ProjectionAccumulator(NativeBattleGeometryRegisterStep initial, NativeBattleActionMatrix matrix)
        {
            this = default;
            this.initial = initial;
            this.matrix = matrix;
        }

        internal NativeBattleModuleDepthCueVertex Project(NativeBattleVector vector, NativeBattleCameraProjection projection, short dqa, int dqb, short w = 0)
        {
            if (!projected)
            {
                Validate(initial);
                sxy0 = initial.Geometry.Sxy[0];
                sxy1 = initial.Geometry.Sxy[1];
                sxy2 = initial.Geometry.Sxy[2];
                sz0 = initial.Geometry.Sz[0];
                sz1 = initial.Geometry.Sz[1];
                sz2 = initial.Geometry.Sz[2];
                sz3 = initial.Geometry.Sz[3];
            }
            NativeBattleModuleProjectionObservation observed = NativeBattleModuleProjection.Observe45FE10(matrix, vector, projection);
            ProjectionControls controls = CalculateProjectionControls(observed, observed.Projected.Flags, dqa, dqb);
            sxy0 = sxy1;
            sxy1 = sxy2;
            sxy2 = observed.Projected.Screen;
            sz0 = sz1;
            sz1 = sz2;
            sz2 = sz3;
            sz3 = observed.Projected.Depth;
            lastVector = vector;
            lastW = w;
            lastObservation = observed;
            lastControls = controls;
            projected = true;
            return new(observed.Projected with { Flags = controls.Flags }, controls.Ir0) { Ir2 = (short)Math.Clamp(observed.Y, short.MinValue, short.MaxValue) };
        }

        internal readonly NativeBattleGeometryRegisterStep Publish()
        {
            if (!projected)
            {
                return initial;
            }
            Span<byte?> bytes = stackalloc byte?[8];
            PackVector(bytes, lastVector, lastW);
            return PublishProjectionState(initial, lastObservation, lastControls, [sxy0, sxy1, sxy2], [sz0, sz1, sz2, sz3], CaptureVector0(bytes));
        }
    }

    public static NativeBattleGeometryRegisterStep LoadDiagonal45DC70(NativeBattleGeometryRegisterStep step, NativeBattleVector vector)
    {
        Validate(step);
        byte?[] rotation = step.Geometry.Rotation20.ToArray();
        short[] values = [vector.X, vector.Y, vector.Z];
        for (int index = 0; index < 3; index++)
        {
            PutWord(rotation, index * 8, values[index]);
            PutWord(rotation, index * 8 + 2, values[index] < 0 ? (short)-1 : (short)0);
        }
        return step with { Geometry = step.Geometry with { Rotation20 = rotation.ToImmutableArray() } };
    }

    public static NativeBattleGeometryRegisterStep LoadSignedIr45DC40(NativeBattleGeometryRegisterStep step, NativeBattleVector vector)
    {
        Validate(step);
        return step with { Colors = step.Colors with { Ir = [(int)vector.X, (int)vector.Y, (int)vector.Z] } };
    }

    public static NativeBattleGeometryRegisterStep OuterProduct45E820(NativeBattleGeometryRegisterStep step)
    {
        Validate(step);
        double x = ReadWord(step.Geometry.Rotation20, 0) / 4096d;
        double y = ReadWord(step.Geometry.Rotation20, 8) / 4096d;
        double z = ReadWord(step.Geometry.Rotation20, 16) / 4096d;
        int vx = unchecked((short)Require(step.Colors.Ir[0]));
        int vy = unchecked((short)Require(step.Colors.Ir[1]));
        int vz = unchecked((short)Require(step.Colors.Ir[2]));
        return step with { Colors = PublishMac(step.Colors, NativePrecision53.RoundInteger(y * vz - z * vy), NativePrecision53.RoundInteger(z * vx - x * vz), NativePrecision53.RoundInteger(x * vy - y * vx), 0) };
    }

    public static NativeBattleGeometryRegisterStep OuterProduct45E670(NativeBattleGeometryRegisterStep step)
    {
        Validate(step);
        int x = ReadWord(step.Geometry.Rotation20, 0);
        int y = ReadWord(step.Geometry.Rotation20, 8);
        int z = ReadWord(step.Geometry.Rotation20, 16);
        int vx = unchecked((short)Require(step.Colors.Ir[0]));
        int vy = unchecked((short)Require(step.Colors.Ir[1]));
        int vz = unchecked((short)Require(step.Colors.Ir[2]));
        return step with { Colors = PublishMac(step.Colors, unchecked(y * vz - z * vy), unchecked(z * vx - x * vz), unchecked(x * vy - y * vx), 0) };
    }

    public static NativeBattleGeometryRegisters LoadMatrix(NativeBattleGeometryRegisters geometry, NativeBattleActionMatrix matrix, bool rotation, bool translation, short? padding)
    {
        geometry.Validate();
        if (!rotation && !translation)
        {
            return geometry;
        }
        matrix.Validate();
        if (rotation)
        {
            byte?[] bytes = new byte?[20];
            for (int index = 0; index < 9; index++)
            {
                PutWord(bytes, index * 2, matrix.Rotation[index]);
            }
            PutWord(bytes, 18, padding);
            geometry = geometry with { Rotation20 = bytes.ToImmutableArray() };
        }
        if (translation)
        {
            geometry = geometry with { Translation = [matrix.X, matrix.Y, matrix.Z] };
        }
        return geometry;
    }

    internal static NativeBattleEffectMemory LoadStrictPackedMatrix(NativeBattleEffectMemory memory, NativeBattlePackedMatrix32 matrix, bool rotation, bool translation, ushort effect)
    {
        matrix.Validate();
        NativeBattleGeometryRegisters geometry = memory.GeometryRegisters ?? throw new NotSupportedException($"Effect{effect} requires current geometry registers.");
        geometry.Validate();
        for (int index = 0; index < 32; index++)
        {
            if ((rotation && index < 18 || translation && index >= 20) && !matrix.Known[index])
            {
                throw new NotSupportedException($"Effect{effect} requires the selected native matrix components.");
            }
        }
        if (rotation)
        {
            geometry = geometry with { Rotation20 = ReadPackedRotation(matrix) };
        }
        if (translation)
        {
            geometry = geometry with { Translation = [BinaryPrimitives.ReadInt32LittleEndian(matrix.Bytes.AsSpan().Slice(20)), BinaryPrimitives.ReadInt32LittleEndian(matrix.Bytes.AsSpan().Slice(24)), BinaryPrimitives.ReadInt32LittleEndian(matrix.Bytes.AsSpan().Slice(28))] };
        }
        return memory with { GeometryRegisters = geometry };
    }

    internal static NativeBattleEffectMemory LoadPackedMatrixWithUnknownInitialState(NativeBattleEffectMemory memory, NativeBattlePackedMatrix32 matrix, bool rotation, bool translation)
    {
        matrix.Validate();
        return memory with { GeometryRegisters = LoadDecodedPackedMatrix(memory.GeometryRegisters ?? NativeBattleGeometryRegisters.Unknown(), matrix, rotation, translation) };
    }

    internal static NativeBattleGeometryRegisters LoadDecodedPackedMatrix(NativeBattleGeometryRegisters current, NativeBattlePackedMatrix32 matrix, bool rotation, bool translation)
    {
        NativeBattleGeometryRegisters geometry = LoadMatrix(current, matrix.ReadMatrix(), rotation, translation, null);
        if (rotation)
        {
            geometry = geometry with { Rotation20 = ReadPackedRotation(matrix) };
        }
        return geometry;
    }

    private static ImmutableArray<byte?> ReadPackedRotation(NativeBattlePackedMatrix32 matrix)
    {
        return Enumerable.Range(0, 20).Select(index => matrix.Known[index] ? (byte?)matrix.Bytes[index] : null).ToImmutableArray();
    }

    public static NativeBattleGeometryRegisterStep LoadVector(NativeBattleGeometryRegisterStep step, int slot, NativeBattleVector vector, short? w)
    {
        Span<byte?> bytes = stackalloc byte?[8];
        PackVector(bytes, vector, w);
        return LoadPackedVector(step, slot, bytes);
    }

    private static void PackVector(Span<byte?> bytes, NativeBattleVector vector, short? w)
    {
        PutWord(bytes, 0, unchecked((short)vector.X));
        PutWord(bytes, 2, unchecked((short)vector.Y));
        PutWord(bytes, 4, unchecked((short)vector.Z));
        PutWord(bytes, 6, w);
    }

    public static NativeBattleGeometryRegisters LoadAnchorScratchXYZ(NativeBattleGeometryRegisters geometry, NativeBattleVector vector)
    {
        geometry.Validate();
        byte?[] bytes = geometry.AnchorScratch8.ToArray();
        PutWord(bytes, 0, unchecked((short)vector.X));
        PutWord(bytes, 2, unchecked((short)vector.Y));
        PutWord(bytes, 4, unchecked((short)vector.Z));
        return geometry with { AnchorScratch8 = bytes.ToImmutableArray() };
    }

    public static NativeBattleGeometryRegisters LoadAnchorScratchZ(NativeBattleGeometryRegisters geometry, short z)
    {
        geometry.Validate();
        byte?[] bytes = geometry.AnchorScratch8.ToArray();
        PutWord(bytes, 4, z);
        return geometry with { AnchorScratch8 = bytes.ToImmutableArray() };
    }

    public static NativeBattleGeometryRegisterStep LoadAnchorVector(NativeBattleGeometryRegisterStep step) => LoadPackedVector(step, 0, step.Geometry.AnchorScratch8.AsSpan());

    public static NativeBattleGeometryRegisterStep LoadIrColumn(NativeBattleGeometryRegisterStep step, ushort x, ushort y, ushort z)
    {
        Validate(step);
        return step with { Colors = step.Colors with { Ir = [(int)x, (int)y, (int)z] } };
    }

    public static NativeBattleGeometryRegisterStep Transform(NativeBattleGeometryRegisterStep step, bool translation = true, bool irInput = false)
    {
        Validate(step);
        NativeBattleVector input = irInput
            ? new(unchecked((short)Require(step.Colors.Ir[0])), unchecked((short)Require(step.Colors.Ir[1])), unchecked((short)Require(step.Colors.Ir[2])))
            : ReadVector(step, 0);
        NativeBattleFullMacVertex mac = NativeBattleGfMatrices.TransformMac460840(ReadMatrix(step.Geometry, translation), input);
        return step with { Colors = PublishMac(step.Colors, mac.X, mac.Y, mac.Z, 0) };
    }

    internal static NativeBattleScriptedColorRegisters TransformLoadedVector0(NativeBattleGeometryRegisterStep step, NativeBattleActionMatrix matrix, NativeBattleVector vector, short? padding)
    {
        Validate(step);
        Span<byte?> bytes = stackalloc byte?[8];
        PackVector(bytes, vector, padding);
        NativeBattleFullMacVertex mac = NativeBattleGfMatrices.TransformMac460840(matrix, vector);
        return PublishMac(step.Colors, mac.X, mac.Y, mac.Z, 0, loadedVector: CaptureVector0(bytes));
    }

    public static NativeBattleGeometryRegisterStep ProjectSingle(NativeBattleGeometryRegisterStep step, NativeBattleCameraProjection projection, short dqa, int dqb)
    {
        Validate(step);
        return ProjectSingleCore(step, ReadMatrix(step.Geometry, true), ReadVector(step, 0), projection, dqa, dqb);
    }

    internal static NativeBattleGeometryRegisterStep ProjectSingle(NativeBattleGeometryRegisterStep step, NativeBattleActionMatrix matrix, NativeBattleCameraProjection projection, short dqa, int dqb)
    {
        Validate(step);
        return ProjectSingleCore(step, matrix, ReadVector(step, 0), projection, dqa, dqb);
    }

    internal static NativeBattleGeometryRegisterStep ProjectLoadedVector0(NativeBattleGeometryRegisterStep step, NativeBattleActionMatrix matrix, NativeBattleVector vector, NativeBattleCameraProjection projection, short dqa, int dqb)
    {
        Validate(step);
        Span<byte?> bytes = stackalloc byte?[8];
        PackVector(bytes, vector, 0);
        return ProjectSingleCore(step, matrix, vector, projection, dqa, dqb, CaptureVector0(bytes));
    }

    private static NativeBattleGeometryRegisterStep ProjectSingleCore(NativeBattleGeometryRegisterStep step, NativeBattleActionMatrix matrix, NativeBattleVector vector, NativeBattleCameraProjection projection, short dqa, int dqb, LoadedVector0? loadedVector = null)
    {
        NativeBattleModuleProjectionObservation observed = NativeBattleModuleProjection.Observe45FE10(matrix, vector, projection);
        return PublishProjection(step, observed, observed.Projected.Flags, dqa, dqb,
            [step.Geometry.Sxy[1], step.Geometry.Sxy[2], observed.Projected.Screen],
            [step.Geometry.Sz[1], step.Geometry.Sz[2], step.Geometry.Sz[3], observed.Projected.Depth], loadedVector);
    }

    public static NativeBattleGeometryRegisterStep ProjectTriple(NativeBattleGeometryRegisterStep step, NativeBattleCameraProjection projection, short dqa, int dqb)
    {
        Validate(step);
        NativeBattleActionMatrix matrix = ReadMatrix(step.Geometry, true);
        NativeBattleModuleProjectionObservation first = NativeBattleModuleProjection.Observe45FE10(matrix, ReadVector(step, 0), projection);
        NativeBattleModuleProjectionObservation second = NativeBattleModuleProjection.Observe45FE10(matrix, ReadVector(step, 1), projection);
        NativeBattleModuleProjectionObservation third = NativeBattleModuleProjection.Observe45FE10(matrix, ReadVector(step, 2), projection);
        return PublishProjection(step, third, first.Projected.Flags | second.Projected.Flags | third.Projected.Flags, dqa, dqb,
            [first.Projected.Screen, second.Projected.Screen, third.Projected.Screen],
            [step.Geometry.Sz[3], first.Projected.Depth, second.Projected.Depth, third.Projected.Depth]);
    }

    internal readonly record struct LoadedProjectionVertex(NativeBattleVector Position, short? Padding, NativeBattleModuleProjectionObservation Observation);

    internal static NativeBattleGeometryRegisterStep ProjectLoadedTriple(NativeBattleGeometryRegisterStep step, ReadOnlySpan<LoadedProjectionVertex> vertices, short dqa, int dqb)
    {
        Validate(step);
        Span<byte?> v0 = stackalloc byte?[8];
        Span<byte?> v1 = stackalloc byte?[8];
        Span<byte?> v2 = stackalloc byte?[8];
        PackVector(v0, vertices[0].Position, vertices[0].Padding);
        PackVector(v1, vertices[1].Position, vertices[1].Padding);
        PackVector(v2, vertices[2].Position, vertices[2].Padding);
        NativeBattleModuleProjectedVertex first = vertices[0].Observation.Projected;
        NativeBattleModuleProjectedVertex second = vertices[1].Observation.Projected;
        NativeBattleModuleProjectionObservation third = vertices[2].Observation;
        ProjectionControls controls = CalculateProjectionControls(third, first.Flags | second.Flags | third.Projected.Flags, dqa, dqb);
        NativeBattleGeometryRegisters geometry = step.Geometry with
        {
            V1 = v1.ToImmutableArray(),
            V2 = v2.ToImmutableArray(),
            Sxy = [first.Screen, second.Screen, third.Projected.Screen],
            Sz = [step.Geometry.Sz[3], first.Depth, second.Depth, third.Projected.Depth],
            Mac0 = controls.Mac0
        };
        return new(geometry, PublishMacState(step.Colors, third.X, third.Y, third.Z, controls.Flags, controls.Ir0, CaptureVector0(v0)));
    }

    internal static NativeBattleGeometryRegisterStep ProjectLoadedSingle(NativeBattleGeometryRegisterStep step, LoadedProjectionVertex vertex, short dqa, int dqb)
    {
        Validate(step);
        Span<byte?> v0 = stackalloc byte?[8];
        PackVector(v0, vertex.Position, vertex.Padding);
        NativeBattleModuleProjectionObservation observed = vertex.Observation;
        return PublishProjection(step, observed, observed.Projected.Flags, dqa, dqb,
            [step.Geometry.Sxy[1], step.Geometry.Sxy[2], observed.Projected.Screen],
            [step.Geometry.Sz[1], step.Geometry.Sz[2], step.Geometry.Sz[3], observed.Projected.Depth], CaptureVector0(v0));
    }

    internal static NativeBattleGeometryRegisterStep ProjectRectangle(NativeBattleGeometryRegisterStep step, ref NativeBattleActionMatrix? retainedMatrix, ReadOnlySpan<NativeBattleVector> corners, short? v1Padding, short? v2Padding, short? v0Padding, NativeBattleCameraProjection projection, short zsf3, short dqa, int dqb, Span<NativeBattleModuleProjectedVertex> projected, out uint average)
    {
        Validate(step);
        NativeBattleActionMatrix matrix = retainedMatrix ??= ReadMatrix(step.Geometry, true);
        // RTPT, AVSZ3 and RTPS run with no intervening consumer of the transient color registers.
        // RTPS overwrites their MAC/IR/FLAG and shifts the three RTPT depths and final two screens.
        projected[0] = NativeBattleModuleProjection.Project45FE10(matrix, corners[0], projection);
        projected[1] = NativeBattleModuleProjection.Project45FE10(matrix, corners[1], projection);
        projected[2] = NativeBattleModuleProjection.Project45FE10(matrix, corners[2], projection);
        average = AverageDepth3(projected[0].Depth, projected[1].Depth, projected[2].Depth, zsf3);
        NativeBattleModuleProjectionObservation last = NativeBattleModuleProjection.Observe45FE10(matrix, corners[3], projection);
        projected[3] = last.Projected;
        Span<byte?> v0 = stackalloc byte?[8];
        PackVector(v0, corners[3], v0Padding);
        Span<byte?> v1 = stackalloc byte?[8];
        PackVector(v1, corners[1], v1Padding);
        Span<byte?> v2 = stackalloc byte?[8];
        PackVector(v2, corners[2], v2Padding);
        ProjectionControls controls = CalculateProjectionControls(last, last.Projected.Flags, dqa, dqb);
        NativeBattleGeometryRegisters geometry = step.Geometry with
        {
            V1 = v1.ToImmutableArray(),
            V2 = v2.ToImmutableArray(),
            Sxy = [projected[1].Screen, projected[2].Screen, projected[3].Screen],
            Sz = [projected[0].Depth, projected[1].Depth, projected[2].Depth, projected[3].Depth],
            Mac0 = controls.Mac0,
            Otz = average
        };
        return new(geometry, PublishMacState(step.Colors, last.X, last.Y, last.Z, controls.Flags, controls.Ir0, CaptureVector0(v0)));
    }

    internal static uint AverageDepth3(ushort a, ushort b, ushort c, short zsf3)
    {
        return unchecked((uint)((a + b + c) * zsf3)) >> 12;
    }

    public static NativeBattleGeometryRegisterStep Clip45EE10(NativeBattleGeometryRegisterStep step)
    {
        Validate(step);
        uint mac = ClipArea45EE10(Require(step.Geometry.Sxy[0]), Require(step.Geometry.Sxy[1]), Require(step.Geometry.Sxy[2]));
        return step with { Geometry = step.Geometry with { Mac0 = mac }, Colors = step.Colors with { Flags = 0 } };
    }

    internal static uint ClipArea45EE10(uint a, uint b, uint c)
    {
        int x0 = unchecked((short)a);
        int x1 = unchecked((short)b);
        int x2 = unchecked((short)c);
        int y0 = unchecked((short)(a >> 16));
        int y1 = unchecked((short)(b >> 16));
        int y2 = unchecked((short)(c >> 16));
        return unchecked((uint)(x0 * (y1 - y2) + x1 * (y2 - y0) + x2 * (y0 - y1)));
    }

    public static NativeBattleGeometryRegisterStep Average45E5C0(NativeBattleGeometryRegisterStep step, short zsf3)
    {
        Validate(step);
        uint result = AverageDepth3(Depth(1), Depth(2), Depth(3), zsf3);
        return step with { Geometry = step.Geometry with { Mac0 = result, Otz = result }, Colors = step.Colors with { Flags = 0 } };

        ushort Depth(int index)
        {
            uint value = step.Geometry.Sz[index] ?? throw new NotSupportedException("Native three-depth averaging requires its actual three SZ values.");
            return unchecked((ushort)value);
        }
    }

    public static NativeBattleGeometryRegisterStep Average45E610(NativeBattleGeometryRegisterStep step, short zsf4)
    {
        Validate(step);
        int sum = 0;
        foreach (uint? value in step.Geometry.Sz)
        {
            sum += unchecked((ushort)Require(value));
        }
        uint result = unchecked((uint)(sum * zsf4)) >> 12;
        return step with { Geometry = step.Geometry with { Mac0 = result, Otz = result }, Colors = step.Colors with { Flags = 0 } };
    }

    private static NativeBattleGeometryRegisterStep PublishProjection(NativeBattleGeometryRegisterStep step, NativeBattleModuleProjectionObservation observed, uint flags, short dqa, int dqb, ImmutableArray<uint?> sxy, ImmutableArray<uint?> sz, LoadedVector0? loadedVector = null)
    {
        return PublishProjectionState(step, observed, CalculateProjectionControls(observed, flags, dqa, dqb), sxy, sz, loadedVector);
    }

    internal static ProjectionControls CalculateProjectionControls(NativeBattleModuleProjectionObservation observed, uint flags, short dqa, int dqb)
    {
        double cue = (double)dqa * observed.Factor;
        cue *= 65536d;
        cue += dqb;
        int ir0 = NativePrecision53.RoundInteger(cue * (1d / 4096d));
        if (ir0 is < 0 or > 4095)
        {
            flags |= 0x1000;
        }
        return new(unchecked((uint)NativePrecision53.RoundInteger(cue)), (uint)Math.Clamp(ir0, 0, 4095), CalculateMacFlags(observed.X, observed.Y, observed.Z, flags));
    }

    private static NativeBattleGeometryRegisterStep PublishProjectionState(NativeBattleGeometryRegisterStep step, NativeBattleModuleProjectionObservation observed, ProjectionControls controls, ImmutableArray<uint?> sxy, ImmutableArray<uint?> sz, LoadedVector0? loadedVector)
    {
        NativeBattleScriptedColorRegisters colors = PublishMacState(step.Colors, observed.X, observed.Y, observed.Z, controls.Flags, controls.Ir0, loadedVector);
        return new(step.Geometry with { Sxy = sxy, Sz = sz, Mac0 = controls.Mac0 }, colors);
    }

    private static NativeBattleScriptedColorRegisters PublishMac(NativeBattleScriptedColorRegisters colors, int x, int y, int z, uint flags, uint? ir0 = null, LoadedVector0? loadedVector = null)
    {
        return PublishMacState(colors, x, y, z, CalculateMacFlags(x, y, z, flags), ir0, loadedVector);
    }

    private static uint CalculateMacFlags(int x, int y, int z, uint flags)
    {
        ReadOnlySpan<int> values = stackalloc int[] { x, y, z };
        ReadOnlySpan<uint> limits = stackalloc uint[] { 0x81000000, 0x80800000, 0x00400000 };
        for (int lane = 0; lane < 3; lane++)
        {
            if (values[lane] is < short.MinValue or > short.MaxValue)
            {
                flags |= limits[lane];
            }
        }
        return flags;
    }

    private static NativeBattleScriptedColorRegisters PublishMacState(NativeBattleScriptedColorRegisters colors, int x, int y, int z, uint flags, uint? ir0, LoadedVector0? loadedVector)
    {
        return colors with
        {
            Mac = [(int?)x, y, z],
            Ir = [(int?)Math.Clamp(x, short.MinValue, short.MaxValue), Math.Clamp(y, short.MinValue, short.MaxValue), Math.Clamp(z, short.MinValue, short.MaxValue)],
            Flags = flags,
            Ir0 = ir0 ?? colors.Ir0,
            NormalInput = loadedVector?.Data ?? colors.NormalInput,
            NormalInputKnown = loadedVector?.Known ?? colors.NormalInputKnown
        };
    }

    private static NativeBattleGeometryRegisterStep LoadPackedVector(NativeBattleGeometryRegisterStep step, int slot, ReadOnlySpan<byte?> bytes)
    {
        Validate(step);
        if (bytes.Length != 8)
        {
            throw new InvalidDataException("Native vector load requires its complete packed input width.");
        }
        if (slot == 0)
        {
            LoadedVector0 loaded = CaptureVector0(bytes);
            return step with { Colors = step.Colors with { NormalInput = loaded.Data, NormalInputKnown = loaded.Known } };
        }
        return slot switch
        {
            1 => step with { Geometry = step.Geometry with { V1 = bytes.ToImmutableArray() } },
            2 => step with { Geometry = step.Geometry with { V2 = bytes.ToImmutableArray() } },
            _ => throw new ArgumentOutOfRangeException(nameof(slot))
        };
    }

    private static LoadedVector0 CaptureVector0(ReadOnlySpan<byte?> bytes)
    {
        byte[] normal = new byte[8];
        bool[] known = new bool[8];
        for (int index = 0; index < bytes.Length; index++)
        {
            normal[index] = bytes[index] ?? 0;
            known[index] = bytes[index].HasValue;
        }
        return new(ImmutableCollectionsMarshal.AsImmutableArray(normal), ImmutableCollectionsMarshal.AsImmutableArray(known));
    }

    private static NativeBattleVector ReadVector(NativeBattleGeometryRegisterStep step, int slot)
    {
        if (slot == 0)
        {
            ImmutableArray<byte> normal = step.Colors.NormalInput ?? throw new NotSupportedException("Native geometry requires its loaded V0 input.");
            ImmutableArray<bool>? mask = step.Colors.NormalInputKnown;
            return new(ReadNormalWord(normal, mask, 0), ReadNormalWord(normal, mask, 2), ReadNormalWord(normal, mask, 4));
        }
        ImmutableArray<byte?> bytes = slot == 1 ? step.Geometry.V1 : step.Geometry.V2;
        return new(ReadWord(bytes, 0), ReadWord(bytes, 2), ReadWord(bytes, 4));
    }

    public static NativeBattleActionMatrix CaptureMatrix(NativeBattleGeometryRegisters geometry) => ReadMatrix(geometry, true);

    private static NativeBattleActionMatrix ReadMatrix(NativeBattleGeometryRegisters geometry, bool translation)
    {
        short[] rotation = new short[9];
        for (int index = 0; index < rotation.Length; index++)
        {
            rotation[index] = ReadWord(geometry.Rotation20, index * 2);
        }
        return new(ImmutableCollectionsMarshal.AsImmutableArray(rotation), translation ? Require(geometry.Translation[0]) : 0, translation ? Require(geometry.Translation[1]) : 0, translation ? Require(geometry.Translation[2]) : 0, 4096);
    }

    private static void PutWord(Span<byte?> bytes, int offset, short? value)
    {
        bytes[offset] = value is { } word ? unchecked((byte)word) : null;
        bytes[offset + 1] = value is { } high ? unchecked((byte)(high >> 8)) : null;
    }

    private static short ReadWord(ImmutableArray<byte?> bytes, int offset) => unchecked((short)(Require(bytes[offset]) | (Require(bytes[offset + 1]) << 8)));

    private static short ReadNormalWord(ImmutableArray<byte> bytes, ImmutableArray<bool>? mask, int offset)
    {
        byte low = Require(mask is { } knownLow && !knownLow[offset] ? (byte?)null : bytes[offset]);
        byte high = Require(mask is { } knownHigh && !knownHigh[offset + 1] ? (byte?)null : bytes[offset + 1]);
        return unchecked((short)(low | (high << 8)));
    }

    private static T Require<T>(T? value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? lane = null) where T : struct => value ?? throw new NotSupportedException($"Native geometry requires the actual retained input lane: {lane}.");

    private static void Validate(NativeBattleGeometryRegisterStep step)
    {
        step.Geometry.Validate();
        step.Colors.Validate();
    }
}
