using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect209Controller;
using static Memoria.FF8.Runtime.NativeBattleEffect209Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect209Lower
{
    private const int GridTemplateLength = 40;
    private const int GridRecordLength = 96;
    private static readonly ImmutableArray<NativeBattleGfPacketByteState> GridTemplateWriteMask = CreateGridTemplateWriteMask();

    public static NativeBattleEffect209Frame InitializeGrid7F40(NativeBattleEffect209Frame frame)
    {
        for (int row = 0; row < GridRows; row++)
        {
            for (int column = 0; column < GridColumns; column++)
            {
                uint address = GridAddress + (uint)((row * GridColumns + column) * 12);
                ushort edge = (ushort)((row is 0 or 27 ? 1 : 0) | (column is 0 or 40 ? 2 : 0));
                frame.State.WriteWord(address + 4, unchecked((ushort)(-164 + column * 8)));
                frame.State.WriteWord(address + 6, unchecked((ushort)(-112 + row * 8)));
                frame.State.WriteWord(address + 8, 0);
                frame.State.WriteWord(address + 10, edge);
            }
        }
        NativeBattleGuardianWorkBuffer work = frame.Memory.GuardianWorkBuffer ?? throw new NotSupportedException("Effect209 requires its current screen template bank.");
        work.Validate();
        int cursor = checked((int)(frame.State.ReadDword(GuardianGlobal) - GuardianAddress));
        Span<byte> record = stackalloc byte[GridRecordLength];
        for (int row = 0; row < 27; row++)
        {
            for (int column = 0; column < 40; column++)
            {
                uint grid = GridAddress + (uint)((row * 41 + column) * 12);
                work.Arena.ReadInto(cursor, record);
                BinaryPrimitives.WriteUInt32LittleEndian(record, grid);
                BinaryPrimitives.WriteUInt32LittleEndian(record[4..], grid + GridStride);
                BinaryPrimitives.WriteUInt32LittleEndian(record[8..], grid + GridColumns * GridStride);
                BinaryPrimitives.WriteUInt32LittleEndian(record[12..], grid + (GridColumns + 1) * GridStride);
                for (int side = 0; side < 2; side++)
                {
                    int offset = 16 + side * GridTemplateLength;
                    int x = column * 8;
                    int y = row * 8;
                    byte left = unchecked((byte)(x & 63));
                    byte right = unchecked((byte)((x & 63) + (column == 39 ? 7 : 8)));
                    byte top = (byte)y;
                    byte bottom = (byte)(row == 26 ? 215 : y + 8);
                    BinaryPrimitives.WriteUInt32LittleEndian(record[offset..], 0x09000000);
                    BinaryPrimitives.WriteUInt32LittleEndian(record[(offset + 4)..], 0x2C808080);
                    record[offset + 12] = left;
                    record[offset + 13] = top;
                    record[offset + 20] = right;
                    record[offset + 21] = top;
                    record[offset + 28] = left;
                    record[offset + 29] = bottom;
                    record[offset + 36] = right;
                    record[offset + 37] = bottom;
                    BinaryPrimitives.WriteUInt16LittleEndian(record[(offset + 22)..], unchecked((ushort)(((x >> 6) + 25) | 0x120)));
                }
                work.Write(cursor, record);
                cursor += GridRecordLength;
            }
        }
        return frame;
    }

    public static NativeBattleEffect209Frame DeformGrid80F0(NativeBattleEffect209Frame frame, int age, int duration, NativeBattleEffect209Inputs inputs)
    {
        (frame, uint temporary) = Allocate(frame, 12);
        NativeBattleEffect209PointStep anchor = inputs.Point502170(frame, frame.State.ReadModel(CasterGlobal), 0xF1, 0, Context(frame, temporary, 12));
        frame = PublishContext(anchor.Frame, temporary, anchor.Output8, 8);
        frame = LoadMatrix(frame, inputs.ReadView(frame));
        NativeBattleGeometryRegisterStep registers = NativeBattleGeometry.ProjectSingle(NativeBattleGeometry.LoadVector(Registers(frame), 0, Vector(anchor.Output8), OptionalWord(anchor.Output8, 6)), inputs.ReadProjection(frame), frame.Memory.ScriptedGraphics!.Dqa, frame.Memory.ScriptedGraphics.Dqb);
        frame = Publish(frame, registers);
        uint screen = registers.Geometry.Sxy[2]!.Value;
        short x = unchecked((short)((unchecked((short)screen) >> 3) - 164));
        short y = unchecked((short)((unchecked((short)(screen >> 16)) >> 3) - 112));
        frame = PublishContext(frame, temporary, Word(Word(Context(frame, temporary, 12), 8, unchecked((ushort)x)), 10, unchecked((ushort)y)), 12);
        int amplitude = unchecked(500 * NativeBattleCameraMath.Sine(unchecked(age << 11) / duration)) >> 12;
        int phase = unchecked(age * 385);
        int radius = unchecked(600 - age * 9);
        for (int index = 0; index < GridRows * GridColumns; index++)
        {
            uint address = GridAddress + (uint)(index * 12);
            if ((frame.State.ReadWord(address + 10) & 3) != 0)
            {
                continue;
            }
            int dx = unchecked((short)frame.State.ReadWord(address + 4)) - x;
            int dy = unchecked((short)frame.State.ReadWord(address + 6)) - y;
            int distance = NativeBattleRayBomb10Geometry.Sqrt56BEC0(unchecked(dx * dx + dy * dy));
            int cosine = NativeBattleCameraMath.Cosine(unchecked(distance * 96 - phase)) - 4096;
            int scale = unchecked((radius - distance) * amplitude) / radius;
            frame.State.WriteWord(address + 8, unchecked((ushort)(unchecked(cosine * scale) >> 13)));
        }
        return Release(frame, 12);
    }

    public static NativeBattleEffect209Frame DrawGrid8250(NativeBattleEffect209Frame frame, byte side, uint color, NativeBattleEffect209Inputs inputs)
    {
        if (side > 1)
        {
            throw new InvalidDataException("Effect209 requires its current framebuffer side.");
        }
        NativeBattleActionMatrix matrix = NativeBattleCuragaMatrices.Identity8DD770() with { X = 4, Y = 4, Z = 2048 };
        frame = LoadMatrix(frame, NativeBattlePackedMatrix32.FromMatrix(matrix, null));
        frame = inputs.Execute(frame, new NativeBattleEffect209SetProjectionH(2048));
        NativeBattleCameraProjection projection = inputs.ReadProjection(frame) with { FocalLength = 2048 };
        NativeBattleGeometry.LoadedVector0ProjectionAccumulator registers = new(Registers(frame), matrix);
        short dqa = frame.Memory.ScriptedGraphics!.Dqa;
        int dqb = frame.Memory.ScriptedGraphics.Dqb;
        for (int index = 0; index < GridRows * GridColumns; index++)
        {
            uint address = GridAddress + (uint)(index * GridStride);
            NativeBattleVector point = new(unchecked((short)frame.State.ReadWord(address + 4)), unchecked((short)frame.State.ReadWord(address + 6)), unchecked((short)frame.State.ReadWord(address + 8)));
            uint screen = registers.Project(point, projection, dqa, dqb, unchecked((short)frame.State.ReadWord(address + 10))).Projected.Screen;
            ushort x = unchecked((ushort)(unchecked((short)screen) >> 3));
            ushort y = unchecked((ushort)(unchecked((short)(screen >> 16)) >> 3));
            frame.State.WriteDword(address, (uint)x | (uint)y << 16);
        }
        frame = Publish(frame, registers.Publish());
        frame = inputs.Execute(frame, new NativeBattleEffect209SetProjectionH(unchecked((ushort)inputs.ReadScalarFocal(frame))));

        NativeBattleGuardianWorkBuffer work = frame.Memory.GuardianWorkBuffer ?? throw new NotSupportedException("Effect209 requires its current screen template bank.");
        work.Validate();
        uint recordAddress = frame.State.ReadDword(GuardianGlobal);
        uint firstPacketAddress = checked(recordAddress + (uint)(16 + side * GridTemplateLength));
        int packetOffset = checked((int)(firstPacketAddress - GuardianAddress));
        const int count = (GridRows - 1) * (GridColumns - 1);
        ImmutableArray<NativeBattleGfGeometryAttempt>.Builder attempts = ImmutableArray.CreateBuilder<NativeBattleGfGeometryAttempt>(count);
        Span<byte> packet = stackalloc byte[GridTemplateLength];
        Span<bool> known = stackalloc bool[GridTemplateLength];
        using IDisposable sceneCapture = NativeBattleSceneCapture.Begin(NativeBattleSceneCaptureKind.Image, 576, 256);
        for (int index = 0; index < count; index++)
        {
            int recordOffset = checked((int)(recordAddress - GuardianAddress));
            work.Arena.ReadWithKnownness(packetOffset, packet, known);
            BinaryPrimitives.WriteUInt32LittleEndian(packet[4..], color | 0x2C000000);
            for (int corner = 0; corner < 4; corner++)
            {
                uint pointer = work.Arena.ReadUInt32(recordOffset + corner * 4);
                BinaryPrimitives.WriteUInt32LittleEndian(packet[(8 + corner * 8)..], frame.State.ReadDword(pointer));
            }
            if (known.Slice(12, 4).Contains(false) || known.Slice(20, 4).Contains(false) || known.Slice(28, 2).Contains(false) || known.Slice(36, 2).Contains(false))
            {
                throw new NotSupportedException("Native command consumes an unobserved packet byte.");
            }
            ImmutableArray<uint>.Builder words = ImmutableArray.CreateBuilder<uint>(GridTemplateLength / 4);
            for (int offset = 0; offset < GridTemplateLength; offset += 4)
            {
                words.Add(BinaryPrimitives.ReadUInt32LittleEndian(packet[offset..]));
            }
            // FT4 consumes the CLUT and texture page in the first two UV words.
            words[7] &= ushort.MaxValue;
            words[9] &= ushort.MaxValue;
            NativeBattleGeometryPrimitive primitive = new(0x101A, words.MoveToImmutable(), []);
            int relative = index * GridRecordLength;
            if (frame.PresentationIdentity is { } identity)
            {
                primitive = NativeBattleCinematicCapturePresentation.Discrete(primitive, identity with { ResourceGeneration = checked(firstPacketAddress + (uint)relative), Primitive = 0 });
            }
            attempts.Add(new(relative, ImmutableArray.Create<byte>(packet), GridTemplateWriteMask, primitive));
            packetOffset += GridRecordLength;
            recordAddress += GridRecordLength;
        }
        return inputs.Execute(frame, new NativeBattleEffect209DrawGrid(firstPacketAddress, new(attempts.MoveToImmutable(), (count - 1) * GridRecordLength + GridTemplateLength)));
    }

    private static ImmutableArray<NativeBattleGfPacketByteState> CreateGridTemplateWriteMask()
    {
        NativeBattleGfPacketByteState[] mask = new NativeBattleGfPacketByteState[GridTemplateLength];
        mask.AsSpan(4, 4).Fill(NativeBattleGfPacketByteState.Known);
        for (int corner = 0; corner < 4; corner++)
        {
            mask.AsSpan(8 + corner * 8, 4).Fill(NativeBattleGfPacketByteState.Known);
        }
        return ImmutableArray.CreateRange(mask);
    }
}
