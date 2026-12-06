using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleEffect167BodyStep(NativeBattleEffectMemory Memory, NativeBattleEffectArena Temporary464, NativeBattleEffectArena Scratch, NativeBattleGfGeometryBatch Batch);
public sealed record NativeBattleEffect167DrawBody464(uint TemporaryAddress, BattleModelOwner Actor, NativeBattlePackedMatrix32 OffsetWorld) : NativeBattleEffect167Operation
{
    [System.Text.Json.Serialization.JsonIgnore]
    public NativeBattlePilotVisualIdentity? PilotIdentity { get; init; }
}

public static partial class NativeBattleEffect167BodyDrawing
{
    public static NativeBattleEffect167BodyStep Draw(NativeBattleEffectMemory memory, NativeBattleEffectArena temporary464, uint temporaryAddress, Func<uint, int, NativeBattleEffectArena> readGeometry, uint geometryAddress, ImmutableArray<NativeBattlePackedMatrix32> currentCpuBones, NativeBattleEffectArena scratch, int scratchLength, NativeBattleCameraProjection projection, ImmutableArray<uint> pointerMapping, int packetCursor, int tableBaseBucket = 17, int depthShift = 2, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        return Draw(memory, temporary464, temporaryAddress, NativeBattleModelGeometrySource.FromNumericArena(geometryAddress, readGeometry), currentCpuBones, scratch, scratchLength, projection, pointerMapping, packetCursor, tableBaseBucket, depthShift, pilotIdentity);
    }

    public static NativeBattleEffect167BodyStep Draw(NativeBattleEffectMemory memory, NativeBattleEffectArena temporary464, uint temporaryAddress, NativeBattleModelGeometrySource geometrySource, ImmutableArray<NativeBattlePackedMatrix32> currentCpuBones, NativeBattleEffectArena scratch, int scratchLength, NativeBattleCameraProjection projection, ImmutableArray<uint> pointerMapping, int packetCursor, int tableBaseBucket = 17, int depthShift = 2, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        NativeBattleModelGeometryCursor geometryAddress = new(geometrySource);
        if (pointerMapping.IsDefault || pointerMapping.Length != 56 || pointerMapping.Any(value => value > 5) || scratchLength < 0 || scratchLength > NativeBattleEffectArena.Length || (scratchLength & 7) != 0)
        {
            throw new InvalidDataException("Body drawing requires its bounded current scratch and clipping pointer table.");
        }
        NativeBattleScriptedGraphicsMemory controls = memory.ScriptedGraphics ?? throw new NotSupportedException("Body drawing requires current projection controls.");
        BodyRegisters registers = new(memory.GeometryRegisters ?? throw new NotSupportedException("Body drawing requires current geometry registers."), memory.ScriptedColorRegisters ?? throw new NotSupportedException("Body drawing requires current arithmetic registers."), projection, controls, pilotIdentity.HasValue);
        NativeBattleScriptedLightingMemory lighting = memory.ScriptedLighting ?? throw new NotSupportedException("Body drawing requires current plane controls.");
        NativeBattleScriptedLightingMatrix light = lighting.LightMatrix ?? new(new byte[20].ToImmutableArray(), new bool[20].ToImmutableArray());
        byte[] plane = temporary464.Read(0xA0, 8);
        byte[] lightBytes = light.Bytes.ToArray();
        bool[] lightKnown = light.Known.ToArray();
        Array.Copy(plane, lightBytes, 8);
        Array.Fill(lightKnown, true, 0, 8);
        light = new(lightBytes.ToImmutableArray(), lightKnown.ToImmutableArray());
        lighting = lighting with { LightMatrix = light, BackColor = (lighting.BackColor ?? NativeBattleScriptedBackColor.Unknown()).WriteLane(0, Signed(temporary464, 0xA6)) };
        memory = memory with { ScriptedLighting = lighting };
        NativeBattleLightBackTransform.PreparedTransform planeTransform = NativeBattleLightBackTransform.Prepare(lighting);
        Span<byte> pointerTable = stackalloc byte[56 * 4];
        for (int index = 0; index < 56; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(pointerTable[(index * 4)..], checked(temporaryAddress + 0x40u + pointerMapping[index] * 16));
        }
        temporary464 = temporary464.Write(0xB0, pointerTable);
        temporary464 = Put(temporary464.MarkUnknown(0x24, 4).MarkUnknown(0x2C, 4), 0x28, unchecked((uint)depthShift));
        ArgumentOutOfRangeException.ThrowIfNegative(packetCursor);
        ImmutableArray<NativeBattleGfGeometryAttempt>.Builder attempts = ImmutableArray.CreateBuilder<NativeBattleGfGeometryAttempt>();
        int allocated = 0;
        int pilotObject = 0;
        uint pilotFace = 0;
        int pilotHalf = 0;
        int pilotMatrixRole = 0x190;
        System.Numerics.Vector3[]? pilotWorld = pilotIdentity.HasValue ? new System.Numerics.Vector3[4] : null;
        int objects = unchecked((int)geometryAddress.ReadFields(4).UInt32(0));
        if (objects < 0)
        {
            throw new InvalidDataException("Body geometry requires a current object directory.");
        }
        for (int item = 0; item < objects; item++)
        {
            NativeBattleModelGeometryCursor cursor = checked(geometryAddress + (geometryAddress + 4u + (uint)item * 4).ReadFields(4).UInt32(0));
            if ((Dword(temporary464, 0x10) & (1u << (item & 31))) == 0)
            {
                continue;
            }
            pilotObject = item;
            int output = 0;
            int groups = cursor.ReadFields(2).Int16(0);
            cursor += 2;
            for (int group = 0; group < groups; group++)
            {
                int bone = cursor.ReadFields(2).Int16(0);
                int count = (cursor + 2).ReadFields(2).Int16(0);
                cursor += 4;
                if ((uint)bone >= (uint)currentCpuBones.Length || count < 0 || output > scratchLength - count * 8)
                {
                    throw new InvalidDataException("Body vertices leave their current bone or scratch owner.");
                }
                registers.LoadBoneMatrix(currentCpuBones[bone]);
                if (count == 0)
                {
                    continue;
                }
                NativeBattleActionMatrix matrix = registers.CurrentMatrix();
                NativeBattleVector last = default;
                NativeBattleFullMacVertex result = default;
                for (int vertex = 0; vertex < count; vertex++)
                {
                    NativeBattleModelGeometryRead source = cursor.ReadFields(6);
                    last = new(source.Int16(0), source.Int16(2), source.Int16(4));
                    cursor += 6;
                    result = NativeBattleGfMatrices.TransformMac460840(matrix, last);
                    scratch = Store(scratch, output, result);
                    output += 8;
                }
                // Every bone transform rewrites the same V0/MAC/IR/FLAG fields. Only the
                // final write survives the group; each saturated scratch row is still stored.
                registers.SetBoneResult(last, result);
            }
            cursor = cursor.Align4();
            for (int format = 0; format < 4; format++)
            {
                temporary464 = PutWord(temporary464, 8 + format * 2, (cursor + (uint)format * 2).ReadFields(2).UInt16(0));
            }
            cursor += 12;
            temporary464 = Put(temporary464, 0, cursor);
            if (Word(temporary464, 0xC) != 0 || Word(temporary464, 0xE) != 0)
            {
                throw new NotSupportedException("Body drawing requires its admitted textured source formats.");
            }
            registers.LoadProjectionMatrix(temporary464, 0x190, loadRotation: true);
            pilotMatrixRole = 0x190;
            for (int format = 0; format < 2; format++)
            {
                bool quad = format == 1;
                int count = Word(temporary464, 8 + format * 2);
                for (int face = 0; face < count; face++)
                {
                    pilotFace = cursor.PresentationCursor;
                    pilotHalf = 0;
                    NativeBattleModelGeometryRead source = cursor.ReadFields(quad ? 20 : 16);
                    CopyCorner(source, 0, 0);
                    CopyCorner(source, 2, 1);
                    CopyCorner(source, 4, 2);
                    Project(0x40, 0x50, 0x60);
                    temporary464 = Put(Put(temporary464, 0x1C, source.UInt32(8)), 0x20, source.UInt32(12));
                    temporary464 = PutWord(temporary464, 0x46, source.UInt16(8));
                    temporary464 = PutWord(temporary464, 0x56, source.UInt16(12));
                    temporary464 = PutWord(temporary464, 0x66, source.UInt16(quad ? 16 : 6));
                    uint flags = Required(registers.Flags);
                    temporary464 = Put(temporary464, 0x3C, flags);
                    if ((flags & 0x60000) == 0)
                    {
                        uint area = registers.Clip();
                        temporary464 = Put(temporary464, 0x30, area);
                        if (unchecked((int)area) > 0)
                        {
                            Classify();
                            if (quad)
                            {
                                pilotHalf = 1;
                                CopyCorner(source, 6, 0);
                                CopyCorner(source, 2, 1);
                                CopyCorner(source, 4, 2);
                                Project(0x40, 0x50, 0x60);
                                temporary464 = PutWord(temporary464, 0x46, source.UInt16(18));
                                temporary464 = PutWord(temporary464, 0x56, source.UInt16(12));
                                temporary464 = PutWord(temporary464, 0x66, source.UInt16(16));
                                temporary464 = Put(temporary464, 0x3C, Required(registers.Flags));
                                Classify();
                            }
                        }
                    }
                    cursor += quad ? 20u : 16u;
                }
            }
        }
        return new(registers.Publish(memory), temporary464, scratch, new(attempts.ToImmutable(), allocated));

        void CopyCorner(NativeBattleModelGeometryRead source, int indexOffset, int slot)
        {
            int selected = source.UInt16(indexOffset) & 0xFFF;
            int offset = selected * 8;
            if (offset > scratchLength - 8)
            {
                throw new InvalidDataException("Body face leaves its current eight-byte scratch rows.");
            }
            temporary464 = NativeBattleEffectNodeContextMemory.Copy(scratch, offset, temporary464, 0x40 + slot * 16, 8);
        }

        void Project(int first, int second, int third) => registers.ProjectTriple(temporary464, first, second, third, pilotWorld);

        void Classify()
        {
            Span<int> distances = stackalloc int[3];
            for (int slot = 0; slot < 2; slot++)
            {
                NativeBattleVector point = registers.Vector(slot);
                distances[slot] = Math.Clamp(Required(planeTransform.X.Evaluate(point.X, point.Y, point.Z)), short.MinValue, short.MaxValue);
            }
            NativeBattleVector last = registers.Vector(2);
            NativeBattleLightBackTransform.Result planeResult = planeTransform.Evaluate(last.X, last.Y, last.Z);
            distances[2] = Required(planeResult.FirstIr);
            registers.SetPlaneResult(planeResult);
            int state = 0;
            Span<byte> edgeBytes = stackalloc byte[8];
            for (int edge = 0; edge < 3; edge++)
            {
                int bit = distances[edge] != 0 && (distances[edge] ^ distances[(edge + 1) % 3]) < 0 ? 1 << edge : 0;
                BinaryPrimitives.WriteUInt32LittleEndian(edgeBytes, (uint)bit);
                BinaryPrimitives.WriteInt32LittleEndian(edgeBytes[4..], distances[edge]);
                temporary464 = temporary464.Write(0x78 + edge * 16, edgeBytes);
                state |= bit;
            }
            temporary464 = Put(temporary464, 0x14, (uint)state);
            if (state == 0)
            {
                if ((distances[0] | distances[1] | distances[2]) > 0)
                {
                    Translation(0x1B0);
                    Packet([0x40, 0x50, 0x60], true);
                    Translation(0x190);
                }
                else
                {
                    Packet([0x40, 0x50, 0x60], false);
                }
                return;
            }
            for (int edge = 0; edge < 3; edge++)
            {
                if ((state & (1 << edge)) != 0)
                {
                    temporary464 = Intersect(temporary464, 0x40 + edge * 16, 0x40 + ((edge + 1) % 3) * 16, 0xA0, 0x70 + edge * 16);
                }
            }
            if (state is >= 1 and <= 6)
            {
                int pointerStart = 0xB0 + state * 32;
                Span<int> row = stackalloc int[8];
                for (int index = 0; index < row.Length; index++)
                {
                    row[index] = checked((int)(Dword(temporary464, pointerStart + index * 4) - temporaryAddress));
                }
                bool positive = unchecked((int)Dword(temporary464, row[3] + 12)) > 0;
                ReadOnlySpan<int> triangle = row[..3];
                ReadOnlySpan<int> remainder = row.Slice(4, state is 1 or 2 or 4 ? 3 : 4);
                Packet(positive ? remainder : triangle, true);
                Translation(0x1B0);
                Packet(positive ? triangle : remainder, true);
            }
            Translation(0x190);
        }

        void Translation(int offset)
        {
            registers.LoadProjectionMatrix(temporary464, offset, loadRotation: false);
            pilotMatrixRole = offset;
        }

        void Packet(ReadOnlySpan<int> rows, bool project)
        {
            bool quad = rows.Length == 4;
            if (project)
            {
                Project(rows[0], rows[1], rows[2]);
            }
            SkinWrites packet = new(quad ? 40 : 32, allocated);
            packet.Word(0, quad ? 0x09000000u : 0x07000000u);
            packet.Word(4, Dword(temporary464, 0x18) | (Dword(temporary464, 0x20) & 0x02000000) | (quad ? 0x2C000000u : 0x24000000u));
            packet.Word(12, Dword(temporary464, 0x1C));
            packet.Word(20, Dword(temporary464, 0x20) & 0x01FFFFFF);
            for (int corner = 0; corner < 3; corner++)
            {
                packet.Word(8 + corner * 8, registers.Screen(corner));
                packet.Word16(12 + corner * 8, Word(temporary464, rows[corner] + 6));
            }
            if (quad)
            {
                registers.ProjectFourth(temporary464, rows[3], pilotWorld);
                packet.Word(32, registers.Screen(2));
                packet.Word16(36, Word(temporary464, rows[3] + 6));
            }
            short scale = (quad ? controls.Zsf4 : controls.Zsf3) ?? throw new NotSupportedException("Body drawing requires its current depth-average scale.");
            uint depth = registers.Average(quad, scale);
            temporary464 = Put(temporary464, 0x38, depth);
            ImmutableArray<int> sidecars = [unchecked((int)registers.Depth(0)), unchecked((int)registers.Depth(1)), unchecked((int)registers.Depth(2)), unchecked((int)registers.Depth(3))];
            NativeBattleGeometryPrimitive primitive = new(unchecked(tableBaseBucket + ((int)depth >> (depthShift & 31))), packet.Words(), sidecars);
            if (pilotIdentity is { } identity && pilotWorld is not null)
            {
                int role = unchecked(((identity.Primitive * 397 + pilotObject) * 397 + (int)pilotFace) * 397 + pilotHalf);
                role = unchecked(role * 397 + pilotMatrixRole);
                foreach (int row in rows)
                {
                    role = unchecked(role * 397 + row);
                }
                primitive = primitive with { PilotGeometry = new(identity with { Primitive = role }, pilotWorld[0], pilotWorld[1], pilotWorld[2], quad ? pilotWorld[3] : default, checked((byte)rows.Length)) { SourceDepths = new(sidecars[0], sidecars[1], sidecars[2], sidecars[3]), UseSourceDepths = true } };
            }
            attempts.Add(packet.Attempt(primitive));
            allocated += quad ? 40 : 32;
            temporary464 = temporary464.MarkUnknown(0x2C, 4);
        }

    }

    public static NativeBattleEffectArena Intersect(NativeBattleEffectArena context, int first, int second, int plane, int output)
    {
        ReadOnlySpan<int> a = stackalloc int[] { Signed(context, first), Signed(context, first + 2), Signed(context, first + 4) };
        ReadOnlySpan<int> delta = stackalloc int[] { Signed(context, second) - a[0], Signed(context, second + 2) - a[1], Signed(context, second + 4) - a[2] };
        ReadOnlySpan<int> normal = stackalloc int[] { Signed(context, plane), Signed(context, plane + 2), Signed(context, plane + 4) };
        int denominator = unchecked(normal[0] * delta[0] + normal[1] * delta[1] + normal[2] * delta[2]) >> 12;
        if (denominator == 0)
        {
            denominator = 1;
        }
        int numerator = unchecked((Signed(context, plane + 6) << 12) + normal[0] * a[0] + normal[1] * a[1] + normal[2] * a[2]);
        int factor = unchecked(-(numerator / denominator));
        for (int axis = 0; axis < 3; axis++)
        {
            context = PutWord(context, output + axis * 2, unchecked((ushort)(a[axis] + (unchecked(delta[axis] * factor) >> 12))));
        }
        int firstUv = Word(context, first + 6);
        int secondUv = Word(context, second + 6);
        int u = unchecked(((secondUv & 255) - (firstUv & 255)) * factor) >> 12;
        u = unchecked(u + (firstUv & 255));
        int v = unchecked(((secondUv & 0xFF00) - (firstUv & 0xFF00)) * factor) >> 12;
        v = unchecked(v + (firstUv & 0xFF00));
        return PutWord(context, output + 6, unchecked((ushort)(u | (v & 0xFF00))));
    }

    private static NativeBattleEffectArena Store(NativeBattleEffectArena arena, int offset, NativeBattleFullMacVertex vertex)
    {
        Span<byte> bytes = stackalloc byte[6];
        BinaryPrimitives.WriteInt16LittleEndian(bytes, (short)Math.Clamp(vertex.X, short.MinValue, short.MaxValue));
        BinaryPrimitives.WriteInt16LittleEndian(bytes[2..], (short)Math.Clamp(vertex.Y, short.MinValue, short.MaxValue));
        BinaryPrimitives.WriteInt16LittleEndian(bytes[4..], (short)Math.Clamp(vertex.Z, short.MinValue, short.MaxValue));
        return arena.Write(offset, bytes);
    }

    private static NativeBattleEffectArena Put(NativeBattleEffectArena arena, int offset, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return arena.Write(offset, bytes);
    }

    private static NativeBattleEffectArena PutWord(NativeBattleEffectArena arena, int offset, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        return arena.Write(offset, bytes);
    }

    private static ushort Word(NativeBattleEffectArena arena, int offset) => arena.ReadUInt16(offset);
    private static short Signed(NativeBattleEffectArena arena, int offset) => arena.ReadInt16(offset);
    private static uint Dword(NativeBattleEffectArena arena, int offset) => arena.ReadUInt32(offset);
    private static int Required(int? value) => value ?? throw new NotSupportedException("Body drawing requires its current arithmetic result.");
    private static uint Required(uint? value) => value ?? throw new NotSupportedException("Body drawing requires its current geometry result.");
    private static NativeBattleEffectArena Put(NativeBattleEffectArena arena, int field, NativeBattleModelGeometryCursor cursor) => cursor.Write(arena, field);

}
