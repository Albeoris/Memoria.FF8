using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using static Memoria.FF8.Runtime.NativeBattleWaterExecutionFields;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleWaterParticleRectangleResult(NativeBattleWaterExecutionFrame Frame, NativeBattleGfGeometryBatch Packets, uint NextCursor, NativeBattleGeometryRegisterStep Registers);

/// <summary>Rectangle packet stores using the caller's current GTE state and current particle records.</summary>
public static class NativeBattleWaterParticleRectanglePackets
{
    public static NativeBattleWaterParticleRectangleResult DrawA9EE90(NativeBattleWaterExecutionFrame frame, NativeBattleGeometryRegisterStep registers, NativeBattleCameraProjection projection, short zsf3, short dqa, int dqb, Func<uint, int> resolveActualOtBucket, NativeBattleActionMatrix? pilotMatrix = null, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        uint manager = CoreDword(frame, 0x27973EC);
        uint cursor = CoreDword(frame, checked(manager + 0x7C));
        uint source = frame.ReadTemporaryDword(0x90);
        pilotIdentity = NativeBattleCinematicVisualIdentity.SelectedResource(pilotIdentity, source);
        int count = unchecked((int)frame.Arena.ReadUInt32(ArenaOffset(source, 4)));
        if (count < 0)
        {
            throw new NotSupportedException("Native particle rectangle negative record counts are unsupported.");
        }
        using NativeBattleWaterTemporaryFrame.PrivateWrite temporaryWrite = frame.TemporaryFrame.BeginPrivateWrite();
        NativeBattleWaterTemporaryFrame temporary = temporaryWrite.View;
        for (int offset = 0xE4; offset <= 0xFC; offset += 8)
        {
            TemporaryWord(offset, 0);
        }
        ImmutableArray<NativeBattleGfGeometryAttempt>.Builder attempts = ImmutableArray.CreateBuilder<NativeBattleGfGeometryAttempt>();
        int allocated = 0;
        Span<NativeBattleVector> points = stackalloc NativeBattleVector[4];
        Span<NativeBattleModuleProjectedVertex> projected = stackalloc NativeBattleModuleProjectedVertex[4];
        NativeBattleActionMatrix? matrix = null;
        for (int index = 0; index < count; index++)
        {
            uint record = unchecked(source + 4 + (uint)index * 0x14);
            byte selector = frame.Arena.ReadByte(ArenaOffset(unchecked(record + 0x10), 1));
            byte slotFlags = frame.Arena.ReadByte(SlotOffset(frame, 0xDE, 1));
            uint color = selector == 0x80 || (slotFlags & 8) != 0
                ? frame.ReadTemporaryDword(0x98) | 0x2C000000
                : 0x2C000000 | (frame.Arena.ReadUInt32(SlotOffset(frame, 0xCC, 4)) & 0x02000000) | selector | ((uint)selector << 8) | ((uint)selector << 16);
            ushort uv = Word(0xA);
            ushort size = Word(0xC);
            int uSize = size & 0xFF;
            int vPart = size & 0xFF00;
            int baseWidth = uSize << 4;
            int baseHeight = (vPart >> 4) & unchecked((int)0xFFFFFFF0);
            int scaledWidth = unchecked((short)Word(4) * baseWidth) / 4096;
            int scaledHeight = unchecked((short)Word(6) * baseHeight) / 4096;
            int left = unchecked((short)Word(0) + baseWidth / 2 - scaledWidth / 2);
            int top = unchecked((short)Word(2) - scaledHeight / 2 + baseHeight / 2);
            points[0] = new(unchecked((short)left), unchecked((short)top), 0);
            points[1] = new(unchecked((short)(left + scaledWidth)), unchecked((short)top), 0);
            points[2] = new(unchecked((short)left), unchecked((short)(top + scaledHeight)), 0);
            points[3] = new(unchecked((short)(left + scaledWidth)), unchecked((short)(top + scaledHeight)), 0);
            for (int corner = 0; corner < 4; corner++)
            {
                int offset = 0xE0 + corner * 8;
                TemporaryWord(offset, unchecked((ushort)points[corner].X));
                TemporaryWord(offset + 2, unchecked((ushort)points[corner].Y));
                TemporaryWord(offset + 4, 0);
            }
            registers = NativeBattleGeometry.ProjectRectangle(registers, ref matrix, points, Padding(0xEE), Padding(0xF6), Padding(0xFE), projection, zsf3, dqa, dqb, projected, out uint average);
            uint fourth = (uint)(projected[3].Depth >> 2);
            TemporaryDword(0xE0, average);
            TemporaryDword(0xE4, fourth);
            int depth = unchecked((int)(average + fourth)) / 2;
            uint ot = unchecked(frame.ReadTemporaryDword(0x14C) + (uint)((depth >> 2) * 4));
            int bucket = resolveActualOtBucket(ot);
            ushort tpage = (slotFlags & 4) != 0 ? unchecked((ushort)frame.ReadTemporaryDword(0x94)) : Word(0x12);
            int length = (tpage & 0x60) == 0x20 ? 40 : 44;
            byte[] data = new byte[length];
            NativeBattleGfPacketByteState[] mask = new NativeBattleGfPacketByteState[length];
            data[3] = checked((byte)(length / 4 - 1));
            mask[3] = NativeBattleGfPacketByteState.Known;
            StoreDword(4, color);
            StoreWord(0xE, Word(0xE));
            StoreWord(0xC, uv);
            StoreWord(0x14, unchecked((ushort)(uv + uSize)));
            StoreWord(0x1C, unchecked((ushort)(uv + vPart)));
            StoreWord(0x24, unchecked((ushort)(uv + uSize + vPart)));
            StoreWord(0x16, tpage);
            for (int corner = 0; corner < 4; corner++)
            {
                StoreDword(8 + corner * 8, projected[corner].Screen);
            }
            if (length == 44)
            {
                StoreDword(0x28, 0xE1000220);
            }
            ImmutableArray<uint> words = NativeBattleWaterMeshPackets.ReadPacketWords(data);
            NativeBattleGeometryPrimitive primitive = new(bucket, words, [(int)projected[0].Depth, projected[1].Depth, projected[2].Depth, projected[3].Depth]);
            if (pilotIdentity is { } identity && pilotMatrix is { } pilot)
            {
                System.Numerics.Vector3 World(NativeBattleVector point) => NativeBattlePilotVisualGeometry.CameraToWorld(NativeBattlePilotVisualGeometry.Transform(pilot, point), projection);
                primitive = primitive with { PilotGeometry = new(identity with { Primitive = unchecked(identity.Primitive * 397 + index) }, World(points[0]), World(points[1]), World(points[2]), World(points[3]), 4) { ProjectionScreenBounds = new(-8192, -8192, 8184, 8184) } };
            }
            attempts.Add(new(allocated, ImmutableCollectionsMarshal.AsImmutableArray(data), ImmutableCollectionsMarshal.AsImmutableArray(mask), primitive));
            allocated = checked(allocated + length);

            ushort Word(int offset) => frame.Arena.ReadUInt16(ArenaOffset(unchecked(record + (uint)offset), 2));

            void StoreWord(int offset, ushort value)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), value);
                Array.Fill(mask, NativeBattleGfPacketByteState.Known, offset, 2);
            }

            void StoreDword(int offset, uint value)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);
                Array.Fill(mask, NativeBattleGfPacketByteState.Known, offset, 4);
            }
        }
        cursor = unchecked(cursor + (uint)allocated);
        frame = frame with { TemporaryFrame = temporaryWrite.Publish() };
        frame = WriteCoreDword(frame, checked(manager + 0x7C), cursor);
        return new(frame, new(attempts.ToImmutable(), allocated), cursor, registers);

        short? Padding(int offset) => temporary.IsKnown(offset, 2) ? unchecked((short)temporary.ReadUInt16(offset)) : null;

        void TemporaryWord(int offset, ushort value)
        {
            temporary.WriteUInt16(offset, value);
        }

        void TemporaryDword(int offset, uint value)
        {
            temporary.WriteUInt32(offset, value);
        }
    }
}
