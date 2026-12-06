using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleProjectedSpriteHead(NativeBattleEffectMemory Memory, NativeBattleEffectArena TemporaryD8);

public sealed record NativeBattleProjectedSpriteDraw(NativeBattleEffectMemory Memory, NativeBattleEffectArena TemporaryD8, NativeBattleGfGeometryBatch Batch);

public static class NativeBattleProjectedSpriteD8
{
    public const int TemporaryLength = 0xD8;
    private static readonly ImmutableArray<NativeBattleGfPacketByteState> PartialQuadWrites = MakePartialQuadMask();
    private static readonly ImmutableArray<NativeBattleGfPacketByteState> CompleteQuadWrites = Enumerable.Range(0, 40).Select(index => index is 30 or 31 or 38 or 39 ? NativeBattleGfPacketByteState.Untouched : NativeBattleGfPacketByteState.Known).ToImmutableArray();
    private static readonly ImmutableArray<NativeBattleGfPacketByteState> QuadLinkWrites = Enumerable.Repeat(NativeBattleGfPacketByteState.Untouched, 40).ToImmutableArray();
    private static readonly ImmutableArray<NativeBattleGfPacketByteState> EnvironmentWrites = Enumerable.Range(0, 12).Select(index => index < 8 ? NativeBattleGfPacketByteState.Known : NativeBattleGfPacketByteState.Untouched).ToImmutableArray();

    public static NativeBattleProjectedSpriteHead PrepareHead(NativeBattleEffectMemory memory, NativeBattleModulePoolTask task, NativeBattlePackedMatrix32 packedCamera, NativeBattleEffectArena temporaryD8)
    {
        packedCamera.Validate();
        NativeBattleActionMatrix camera = packedCamera.ReadMatrix();
        NativeBattleGeometryRegisterStep step = new(memory.GeometryRegisters ?? throw new NotSupportedException("Projected sprite requires its actual geometry register owner."), memory.ScriptedColorRegisters ?? throw new NotSupportedException("Projected sprite requires its actual data register owner."));
        for (int row = 0; row < 3; row++)
        {
            for (int column = 0; column < 3; column++)
            {
                temporaryD8 = Word(temporaryD8, 0xB8 + row * 6 + column * 2, unchecked((ushort)camera.Rotation[column * 3 + row]));
            }
        }
        NativeBattleVector position = new(Signed(task, 0x1C), Signed(task, 0x1E), Signed(task, 0x20));
        temporaryD8 = Dword(Dword(Dword(temporaryD8, 0xCC, unchecked((uint)(int)position.X)), 0xD0, unchecked((uint)(int)position.Y)), 0xD4, unchecked((uint)(int)position.Z));
        short? padding = packedCamera.Known[18] && packedCamera.Known[19] ? BinaryPrimitives.ReadInt16LittleEndian(packedCamera.Bytes.AsSpan().Slice(18, 2)) : null;
        step = step with { Geometry = NativeBattleGeometry.LoadMatrix(step.Geometry, camera, true, false, padding) };
        for (int column = 0; column < 3; column++)
        {
            step = NativeBattleGeometry.LoadIrColumn(step, ReadWord(temporaryD8, 0xB8 + column * 2), ReadWord(temporaryD8, 0xBE + column * 2), ReadWord(temporaryD8, 0xC4 + column * 2));
            step = NativeBattleGeometry.Transform(step, false, true);
            for (int row = 0; row < 3; row++)
            {
                temporaryD8 = Word(temporaryD8, 0xB8 + row * 6 + column * 2, unchecked((ushort)(step.Colors.Ir[row] ?? throw new InvalidDataException("Projected sprite matrix product did not publish its IR output."))));
            }
        }
        step = step with { Geometry = NativeBattleGeometry.LoadMatrix(step.Geometry, camera, false, true, null) };
        step = NativeBattleGeometry.LoadVector(step, 0, position, position.Z < 0 ? (short)-1 : (short)0);
        step = NativeBattleGeometry.Transform(step);
        for (int axis = 0; axis < 3; axis++)
        {
            temporaryD8 = Dword(temporaryD8, 0xCC + axis * 4, unchecked((uint)(step.Colors.Mac[axis] ?? throw new InvalidDataException("Projected sprite translation did not publish its MAC output."))));
        }
        NativeBattleActionMatrix matrix = ReadMatrix(temporaryD8, 0xB8);
        (byte[] paddingBytes, bool[] paddingKnown) = temporaryD8.ReadSnapshot(0xCA, 2);
        padding = paddingKnown.All(value => value) ? BinaryPrimitives.ReadInt16LittleEndian(paddingBytes) : null;
        step = step with { Geometry = NativeBattleGeometry.LoadMatrix(step.Geometry, matrix, true, true, padding) };
        temporaryD8 = Dword(temporaryD8, 0, task.ReadDword(0x4C));
        temporaryD8 = Word(temporaryD8, 4, task.ReadWord(0x50));
        temporaryD8 = Word(temporaryD8, 0x24, 0);
        temporaryD8 = Word(temporaryD8, 0xB4, task.ReadWord(0x56));
        return new(memory with { GeometryRegisters = step.Geometry, ScriptedColorRegisters = step.Colors }, temporaryD8);
    }

    public static NativeBattleProjectedSpriteDraw Draw(NativeBattleProjectedSpriteHead head, Func<uint, NativeBattleModuleResource> readResource, NativeBattleCameraProjection projection, short cameraRoll, int tableBaseBucket, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        return DrawCore(head, readResource, projection, cameraRoll, tableBaseBucket, true, 2, false, pilotIdentity: pilotIdentity);
    }

    internal static NativeBattleProjectedSpriteDraw DrawUnbiased571C80(NativeBattleEffectMemory memory, NativeBattleEffectArena temporary180, Func<uint, NativeBattleModuleResource> readResource, NativeBattleCameraProjection projection, short cameraRoll, int tableBaseBucket, byte depthShift, bool allowCallerScale = false, bool allowFirstPaletteOverride = false, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        return DrawCore(new(memory, temporary180), readResource, projection, cameraRoll, tableBaseBucket, false, depthShift, allowCallerScale, allowFirstPaletteOverride, pilotIdentity);
    }

    private static NativeBattleProjectedSpriteDraw DrawCore(NativeBattleProjectedSpriteHead head, Func<uint, NativeBattleModuleResource> readResource, NativeBattleCameraProjection projection, short cameraRoll, int tableBaseBucket, bool readD8DepthBias, byte depthShift, bool allowCallerScale, bool allowFirstPaletteOverride = false, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        NativeBattleEffectArena temporary = head.TemporaryD8;
        ushort callerFlags = ReadWord(temporary, 0x24);
        int supportedFlags = readD8DepthBias ? 0x100 : allowCallerScale ? 0x10F : 0x10D;
        if (!readD8DepthBias && allowFirstPaletteOverride)
        {
            supportedFlags |= 0x10;
        }
        if ((callerFlags & ~supportedFlags) != 0)
        {
            throw new InvalidDataException("Projected sprite dispatcher requires its supported actual caller flags.");
        }
        NativeBattleModuleResource resource = readResource(unchecked((uint)ReadInt(temporary, 0)));
        ushort phase = ReadWord(temporary, 4);
        ReadOnlySpan<byte> quads = resource.ReadProjectedFrame571C80(phase, out int entry, out short next, out bool extendedFrame);
        ushort flags = (ushort)(callerFlags | (extendedFrame ? 0x100 : 0));
        temporary = Word(Word(Word(temporary, 0x24, flags), 0x26, BinaryPrimitives.ReadUInt16LittleEndian(resource.Bytes.AsSpan().Slice(8, 2))), 0x28, unchecked((ushort)next));
        temporary = Dword(Dword(temporary, 0x2C, checked(resource.Address + (uint)entry + 4)), 0x30, checked((uint)(quads.Length / 20)));
        for (int offset = 0x48; offset <= 0x60; offset += 8)
        {
            temporary = Word(temporary, offset, 0);
        }
        NativeBattleGeometryRegisterStep step = new(head.Memory.GeometryRegisters ?? throw new NotSupportedException("Projected sprite requires its actual geometry register owner."), head.Memory.ScriptedColorRegisters ?? throw new NotSupportedException("Projected sprite requires its actual data register owner."));
        Span<byte> captured = stackalloc byte[32];
        Span<bool> capturedKnown = stackalloc bool[32];
        NativeBattleModuleSpriteSetup.CopyCurrentMatrix(step.Geometry, captured, capturedKnown);
        temporary = temporary.WriteWithKnownness(0x84, captured, capturedKnown);
        int callerAngle = (flags & 1) != 0 ? unchecked(ReadInt(temporary, 8) - cameraRoll) : -(int)cameraRoll;
        NativeBattleActionMatrix main = ReadMatrix(temporary, 0x84);
        if (callerAngle != 0)
        {
            main = NativeBattleGfMatrices.RotateZ56D090(main, callerAngle);
        }
        if (!readD8DepthBias && allowCallerScale && (flags & 2) != 0)
        {
            temporary = Dword(temporary, 0x14, 4096);
            ReadOnlySpan<int> scales = [ReadInt(temporary, 0x0C), ReadInt(temporary, 0x10), 4096];
            short[] rotation = new short[9];
            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 3; column++)
                {
                    int index = row * 3 + column;
                    rotation[index] = unchecked((short)(unchecked(main.Rotation[index] * scales[row]) >> 12));
                }
            }
            main = main with { Rotation = ImmutableCollectionsMarshal.AsImmutableArray(rotation) };
        }
        WriteRotation(temporary, 0x84, main.Rotation.AsSpan());
        if ((flags & 4) == 0)
        {
            temporary = Dword(temporary, 0x1C, 0x808080);
        }
        uint? tint = null;
        if (!quads.IsEmpty)
        {
            Span<byte> rgb = stackalloc byte[3];
            temporary.ReadInto(0x1C, rgb);
            tint = (uint)(rgb[0] | rgb[1] << 8 | rgb[2] << 16);
        }
        for (int index = 0; index < 4; index++)
        {
            if ((flags & (0x10 << index)) == 0)
            {
                temporary.WriteByte(0x20 + index, resource.Bytes[4 + index]);
            }
        }
        temporary = Dword(Dword(Dword(Dword(Dword(temporary, 0xB0, (flags & 8) != 0 ? 1u : 0u), 0xAC, 0), 0xA4, 4096), 0xA8, 0), 0x3C, uint.MaxValue);
        if (depthShift > 31)
        {
            throw new InvalidDataException("Native571DC0 requires its original depth shift.");
        }
        int attemptCapacity = Math.Min(8, quads.Length / 20 * 2 + ((flags & 0x100) != 0 ? 1 : 0));
        ImmutableArray<NativeBattleGfGeometryAttempt>.Builder attempts = ImmutableArray.CreateBuilder<NativeBattleGfGeometryAttempt>(attemptCapacity);
        Span<NativeBattleVector> corners = stackalloc NativeBattleVector[4];
        Span<NativeBattleModuleProjectedVertex> vertices = stackalloc NativeBattleModuleProjectedVertex[4];
        Span<NativeBattleGeometry.LoadedProjectionVertex> projected = stackalloc NativeBattleGeometry.LoadedProjectionVertex[3];
        int cursor = 0;
        for (int offset = 0; offset < quads.Length; offset += 20)
        {
            ReadOnlySpan<byte> quad = quads.Slice(offset, 20);
            ushort quadFlags = BinaryPrimitives.ReadUInt16LittleEndian(quad.Slice(14));
            if ((quadFlags >> 12) > 3)
            {
                throw new NotSupportedException("Projected sprite requires its four original palette BYTE selectors.");
            }
            if ((quadFlags & 0xC00) != 0)
            {
                short angle = BinaryPrimitives.ReadInt16LittleEndian(quad.Slice(12));
                if (angle == 0 || ReadInt(temporary, 0xAC) != angle)
                {
                    temporary = Dword(Dword(Dword(temporary, 0xA4, unchecked((uint)NativeBattleCameraMath.Cosine(angle))), 0xA8, unchecked((uint)NativeBattleCameraMath.Sine(angle))), 0xAC, unchecked((uint)(int)angle));
                }
            }
            short width = (short)(8 * quad[0]);
            short height = (short)(8 * quad[2]);
            corners[0] = new(unchecked((short)-width), unchecked((short)-height), 0);
            corners[1] = new(width, unchecked((short)-height), 0);
            corners[2] = new(unchecked((short)-width), height, 0);
            corners[3] = new(width, height, 0);
            for (int index = 0; index < 4; index++)
            {
                temporary = Word(Word(temporary, 0x44 + index * 8, unchecked((ushort)corners[index].X)), 0x46 + index * 8, unchecked((ushort)corners[index].Y));
            }
            // The column products are consumed only by this matrix, and RTPT overwrites
            // their MAC, IR and FLAG outputs before any external register read.
            NativeBattleActionMatrix matrix = NativeBattlePoseMatrices.ModuleSpriteQuadCamera(main, quad);
            WriteRotation(temporary, 0x64, matrix.Rotation.AsSpan());
            temporary = Dword(Dword(Dword(temporary, 0x78, unchecked((uint)matrix.X)), 0x7C, unchecked((uint)matrix.Y)), 0x80, unchecked((uint)matrix.Z));
            step = step with { Geometry = NativeBattleGeometry.LoadMatrix(step.Geometry, matrix, true, true, Padding(temporary, 0x76)) };
            short? firstPadding = Padding(temporary, 0x4A);
            step.Colors.Validate();
            projected[0] = new(corners[0], firstPadding, default);
            for (int index = 1; index < 3; index++)
            {
                projected[index] = new(corners[index], Padding(temporary, 0x4A + index * 8), default);
            }
            NativeBattleScriptedGraphicsMemory controls = head.Memory.ScriptedGraphics ?? throw new NotSupportedException("Projected sprite requires its actual projection controls.");
            for (int index = 0; index < 3; index++)
            {
                projected[index] = projected[index] with { Observation = NativeBattleModuleProjection.Observe45FE10(matrix, corners[index], projection) };
            }
            step = NativeBattleGeometry.ProjectLoadedTriple(step, projected, controls.Dqa, controls.Dqb);
            uint projectedFlags = step.Colors.Flags!.Value;
            temporary = Dword(temporary, 0x40, projectedFlags);
            byte[] candidate = new byte[40];
            int palette = unchecked((sbyte)temporary.ReadByte(0x20 + (quadFlags >> 12)));
            ushort clut = unchecked((ushort)(BinaryPrimitives.ReadUInt16LittleEndian(quad.Slice(6)) + (palette << 6)));
            if ((projectedFlags & 0x60000) != 0)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(candidate, 0x9000000);
                for (int channel = 0; channel < 3; channel++)
                {
                    candidate[4 + channel] = unchecked((byte)((quad[1] * ((tint!.Value >> (channel * 8)) & 255)) >> 7));
                }
                candidate[7] = quad[3];
                quad.Slice(4, 4).CopyTo(candidate.AsSpan(12));
                BinaryPrimitives.WriteUInt16LittleEndian(candidate.AsSpan(14), clut);
                candidate[20] = candidate[36] = unchecked((byte)Math.Min(quad[4] + quad[0] - ((flags & 8) != 0 ? 1 : 0), 255));
                candidate[21] = quad[5];
                candidate[28] = quad[4];
                attempts.Add(new(cursor, ImmutableCollectionsMarshal.AsImmutableArray(candidate), PartialQuadWrites, null));
                continue;
            }
            for (int index = 0; index < 3; index++)
            {
                vertices[index] = new(step.Geometry.Sxy[index]!.Value, (ushort)step.Geometry.Sz[index + 1]!.Value, 0);
            }
            NativeBattleGeometry.LoadedProjectionVertex fourth = new(corners[3], Padding(temporary, 0x62), NativeBattleModuleProjection.Observe45FE10(matrix, corners[3], projection));
            step = NativeBattleGeometry.ProjectLoadedSingle(step, fourth, controls.Dqa, controls.Dqb);
            vertices[3] = new(step.Geometry.Sxy[2]!.Value, (ushort)step.Geometry.Sz[3]!.Value, 0);
            int depth = ReadInt(temporary, 0x3C);
            bool first = depth < 0;
            if (first)
            {
                short zsf4 = controls.Zsf4 ?? throw new NotSupportedException("Projected sprite requires its reached AVSZ4 scale owner.");
                step = NativeBattleGeometry.Average45E610(step, zsf4);
                depth = unchecked((int)step.Geometry.Otz!.Value);
            }
            if (readD8DepthBias)
            {
                depth = Math.Max(0, unchecked(depth + unchecked((short)ReadWord(temporary, 0xB4))));
            }
            temporary = Dword(temporary, 0x3C, unchecked((uint)depth));
            int bucket = unchecked(tableBaseBucket + (depth >> depthShift));
            NativeBattleGeometryPrimitive primitive = NativeBattleModulePackets.EncodeSpriteQuad571DC0(quad, vertices, bucket, clut, tint!.Value, (flags & 8) != 0);
            if (pilotIdentity is { } identity)
            {
                primitive = primitive with { PilotGeometry = NativeBattleModulePackets.CaptureSpritePilot571DC0(identity, offset / 20, main, matrix, quad, width, height, projection) };
            }
            for (int index = 0; index < primitive.Words.Length; index++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(candidate.AsSpan(index * 4), primitive.Words[index]);
            }
            ImmutableArray<byte> quadBytes = ImmutableCollectionsMarshal.AsImmutableArray(candidate);
            attempts.Add(new(cursor, quadBytes, CompleteQuadWrites, null));
            bool extended = first && (flags & 0x100) != 0;
            if (extended)
            {
                byte[] environment = new byte[12];
                BinaryPrimitives.WriteUInt32LittleEndian(environment, 0x1000000);
                BinaryPrimitives.WriteUInt32LittleEndian(environment.AsSpan(4), 0xE1000220);
                NativeBattleGeometryPrimitive command = new(bucket, [0x1000000, 0xE1000220], [0, 0, 0, 0]);
                attempts.Add(new(cursor + 40, ImmutableCollectionsMarshal.AsImmutableArray(environment), EnvironmentWrites, command));
            }
            attempts.Add(new(cursor, quadBytes, QuadLinkWrites, primitive));
            cursor += extended ? 52 : 40;
        }
        NativeBattleEffectMemory memory = head.Memory with { GeometryRegisters = step.Geometry, ScriptedColorRegisters = step.Colors };
        return new(memory, temporary, new(attempts.DrainToImmutable(), cursor));
    }

    private static ImmutableArray<NativeBattleGfPacketByteState> MakePartialQuadMask()
    {
        NativeBattleGfPacketByteState[] mask = new NativeBattleGfPacketByteState[40];
        foreach (int index in (ReadOnlySpan<int>)[0, 1, 2, 3, 4, 5, 6, 7, 12, 13, 14, 15, 20, 21, 28, 36])
        {
            mask[index] = NativeBattleGfPacketByteState.Known;
        }
        return ImmutableCollectionsMarshal.AsImmutableArray(mask);
    }

    private static short? Padding(NativeBattleEffectArena memory, int offset)
    {
        Span<byte> bytes = stackalloc byte[2];
        Span<bool> known = stackalloc bool[2];
        memory.ReadWithKnownness(offset, bytes, known);
        return known[0] && known[1] ? BinaryPrimitives.ReadInt16LittleEndian(bytes) : null;
    }

    private static NativeBattleActionMatrix ReadMatrix(NativeBattleEffectArena memory, int offset)
    {
        Span<byte> words = stackalloc byte[18];
        memory.ReadInto(offset, words);
        short[] rotation = new short[9];
        for (int index = 0; index < rotation.Length; index++)
        {
            rotation[index] = BinaryPrimitives.ReadInt16LittleEndian(words[(index * 2)..]);
        }
        return new(ImmutableCollectionsMarshal.AsImmutableArray(rotation), ReadInt(memory, offset + 20), ReadInt(memory, offset + 24), ReadInt(memory, offset + 28), 4096);
    }

    private static void WriteRotation(NativeBattleEffectArena memory, int offset, ReadOnlySpan<short> rotation)
    {
        Span<byte> words = stackalloc byte[18];
        for (int index = 0; index < rotation.Length; index++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(words[(index * 2)..], rotation[index]);
        }
        memory.Write(offset, words);
    }

    private static short Signed(NativeBattleModulePoolTask task, int offset) => unchecked((short)task.ReadWord(offset));
    private static ushort ReadWord(NativeBattleEffectArena memory, int offset) => memory.ReadUInt16(offset);
    private static int ReadInt(NativeBattleEffectArena memory, int offset) => memory.ReadInt32(offset);
    private static NativeBattleEffectArena Word(NativeBattleEffectArena memory, int offset, ushort value)
    {
        memory.WriteUInt16(offset, value);
        return memory;
    }
    private static NativeBattleEffectArena Dword(NativeBattleEffectArena memory, int offset, uint value)
    {
        memory.WriteUInt32(offset, value);
        return memory;
    }
}
