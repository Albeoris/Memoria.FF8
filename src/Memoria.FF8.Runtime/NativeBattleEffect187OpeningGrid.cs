using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleEffect187OpeningGridStep(NativeBattleEffectMemory Memory, NativeBattleEffectArena Context120, NativeBattleGfGeometryBatch Batch);

public static class NativeBattleEffect187OpeningGrid
{
    private readonly record struct GridVertex(NativeBattleVector? Position, NativeBattleModuleProjectionObservation Projection, Vector3 World);

    public static NativeBattleEffect187OpeningGridStep Draw647B10(NativeBattleEffectMemory memory, NativeBattleEffectArena context, NativeBattleCameraProjection projection) => Draw647B10(memory, context, projection, null);

    public static NativeBattleEffect187OpeningGridStep Draw647B10(NativeBattleEffectMemory memory, NativeBattleEffectArena context, NativeBattleCameraProjection projection, NativeBattlePilotVisualIdentity? pilotIdentity)
    {
        int size = Int(context, 0);
        int uvStep = Int(context, 4);
        int count = Int(context, 8);
        if (uvStep != 32 || (size, count) is not ((256, 32) or (512, 16)))
        {
            throw new NotSupportedException("Effect187 opening grid requires its reached native dimensions.");
        }
        int step = size / uvStep;
        int initialX = Int(context, 12) & 255;
        int initialY = Int(context, 16) & 255;
        int origin = unchecked(-(count / 2) * size);
        Put(context, 0x18, initialY);
        Put(context, 0x1C, unchecked(origin - initialX * step));
        Put(context, 0x20, unchecked(origin - initialY * step));
        Put(context, 0x24, step);
        for (int corner = 0; corner < 4; corner++)
        {
            context.WriteUInt16(0x56 + corner * 8, 0);
        }
        NativeBattleGeometryRegisterStep registers = new(memory.GeometryRegisters ?? throw new NotSupportedException("Effect187 opening grid requires its actual geometry registers."), memory.ScriptedColorRegisters ?? throw new NotSupportedException("Effect187 opening grid requires its actual arithmetic registers."));
        NativeBattleScriptedGraphicsMemory controls = memory.ScriptedGraphics ?? throw new NotSupportedException("Effect187 opening grid requires its current projection controls.");
        ImmutableArray<NativeBattleGfGeometryAttempt>.Builder attempts = ImmutableArray.CreateBuilder<NativeBattleGfGeometryAttempt>(count * count);
        int allocated = 0;
        Vector3[]? world = pilotIdentity is null ? null : new Vector3[4];
        NativeBattleActionMatrix? matrix = null;
        GridVertex[] upper = new GridVertex[count + 1];
        GridVertex[] lower = new GridVertex[count + 1];
        Span<NativeBattleGeometry.LoadedProjectionVertex> vertices = stackalloc NativeBattleGeometry.LoadedProjectionVertex[3];
        uint[] screens = new uint[4];
        for (int row = 0; row < count; row++)
        {
            int currentY = Int(context, 0x18);
            int vStart = currentY & 255;
            int vEnd = vStart + uvStep;
            int vExtent = uvStep;
            if (vEnd >= 256)
            {
                vEnd = 255;
                vExtent = 256 - vStart;
            }
            Put(context, 0x38, vStart);
            Put(context, 0x3C, vEnd);
            Put(context, 0x40, vExtent);
            short top = unchecked((short)(step * currentY + Int(context, 0x20)));
            short bottom = unchecked((short)(step * (currentY + vExtent) + Int(context, 0x20)));
            context.WriteUInt16(0x58, unchecked((ushort)top));
            context.WriteUInt16(0x60, unchecked((ushort)top));
            context.WriteUInt16(0x68, unchecked((ushort)bottom));
            context.WriteUInt16(0x70, unchecked((ushort)bottom));
            Put(context, 0x18, unchecked(currentY + vExtent));
            Put(context, 0x14, initialX);
            for (int column = 0; column < count; column++)
            {
                int currentX = Int(context, 0x14);
                int uStart = currentX & 255;
                int uEnd = uStart + uvStep;
                int uExtent = uvStep;
                if (uEnd >= 256)
                {
                    uEnd = 255;
                    uExtent = 256 - uStart;
                }
                Put(context, 0x2C, uStart);
                Put(context, 0x30, uEnd);
                Put(context, 0x34, uExtent);
                short left = unchecked((short)(step * currentX + Int(context, 0x1C)));
                short right = unchecked((short)(step * (currentX + uExtent) + Int(context, 0x1C)));
                context.WriteUInt16(0x54, unchecked((ushort)left));
                context.WriteUInt16(0x64, unchecked((ushort)left));
                context.WriteUInt16(0x5C, unchecked((ushort)right));
                context.WriteUInt16(0x6C, unchecked((ushort)right));
                Put(context, 0x14, unchecked(currentX + uExtent));
                vertices[0] = Load(0, ref upper[column]);
                vertices[1] = Load(1, ref upper[column + 1]);
                vertices[2] = Load(2, ref lower[column]);
                registers = NativeBattleGeometry.ProjectLoadedTriple(registers, vertices, controls.Dqa, controls.Dqb);
                SkinWrites packet = new(40, allocated);
                packet.Word(0, 0x09000000);
                packet.Word(4, unchecked((uint)Int(context, 0x74)) | 0x2E000000);
                packet.Word16(12, unchecked((ushort)(uStart | vStart << 8)));
                packet.Word16(14, 0x3FD4);
                packet.Word16(20, unchecked((ushort)(uEnd | vStart << 8)));
                packet.Word16(22, 0xB6);
                packet.Word16(28, unchecked((ushort)(uStart | vEnd << 8)));
                packet.Word16(36, unchecked((ushort)(uEnd | vEnd << 8)));
                uint flags = registers.Colors.Flags!.Value;
                context.WriteUInt32(0x50, flags);
                if ((flags & 0x60000) != 0)
                {
                    attempts.Add(packet.Attempt(null));
                    continue;
                }
                for (int corner = 0; corner < 3; corner++)
                {
                    screens[corner] = registers.Geometry.Sxy[corner]!.Value;
                    packet.Word(8 + corner * 8, screens[corner]);
                }
                NativeBattleGeometry.LoadedProjectionVertex last = Load(3, ref lower[column + 1]);
                registers = NativeBattleGeometry.ProjectLoadedSingle(registers, last, controls.Dqa, controls.Dqb);
                screens[3] = registers.Geometry.Sxy[2]!.Value;
                packet.Word(32, screens[3]);
                registers = NativeBattleGeometry.Average45E610(registers, controls.Zsf4 ?? throw new NotSupportedException("Effect187 opening grid requires its actual ZSF4."));
                if (BattleSceneVisibleArea.RejectPacked(screens))
                {
                    attempts.Add(packet.Attempt(null));
                    continue;
                }
                uint depth = registers.Geometry.Otz!.Value;
                context.WriteUInt32(0x4C, depth);
                ImmutableArray<int> depths = registers.Geometry.Sz.Select(value => unchecked((int)value!.Value)).ToImmutableArray();
                NativeBattleGeometryPrimitive primitive = new(unchecked(17 + ((int)depth >> 2)), packet.Words(), depths);
                if (pilotIdentity is { } identity && world is not null)
                {
                    primitive = primitive with { PilotGeometry = new(identity with { Primitive = unchecked(identity.Primitive * 65537 + row * count + column) }, world[0], world[1], world[2], world[3], 4) { SourceDepths = new(depths[0], depths[1], depths[2], depths[3]), UseSourceDepths = true } };
                }
                attempts.Add(packet.Attempt(primitive));
                allocated = checked(allocated + 40);
            }
            (upper, lower) = (lower, upper);
        }
        return new(memory with { GeometryRegisters = registers.Geometry, ScriptedColorRegisters = registers.Colors }, context, new(attempts.MoveToImmutable(), allocated));

        NativeBattleGeometry.LoadedProjectionVertex Load(int corner, ref GridVertex cached)
        {
            int offset = 0x54 + corner * 8;
            Span<byte> bytes = stackalloc byte[8];
            Span<bool> known = stackalloc bool[8];
            context.ReadWithKnownness(offset, bytes, known);
            if (known[..6].Contains(false))
            {
                context.ReadInto(offset, bytes[..6]);
            }
            NativeBattleVector point = new(BinaryPrimitives.ReadInt16LittleEndian(bytes), BinaryPrimitives.ReadInt16LittleEndian(bytes[2..]), BinaryPrimitives.ReadInt16LittleEndian(bytes[4..]));
            short? w = known[6] && known[7] ? BinaryPrimitives.ReadInt16LittleEndian(bytes[6..]) : null;
            if (cached.Position != point)
            {
                if (matrix is null)
                {
                    registers.Geometry.Validate();
                    registers.Colors.Validate();
                    // RTPT, RTPS and AVSZ4 leave the input matrix intact for the rest of the grid.
                    matrix = NativeBattleGeometry.CaptureMatrix(registers.Geometry);
                }
                Vector3 worldPoint = world is null ? default : NativeBattlePilotVisualGeometry.CameraToWorld(NativeBattlePilotVisualGeometry.Transform(matrix, point), projection);
                cached = new(point, NativeBattleModuleProjection.Observe45FE10(matrix, point, projection), worldPoint);
            }
            if (world is not null)
            {
                world[corner] = cached.World;
            }
            return new(point, w, cached.Projection);
        }
    }

    private static int Int(NativeBattleEffectArena context, int offset) => unchecked((int)context.ReadUInt32(offset));

    private static void Put(NativeBattleEffectArena context, int offset, int value)
    {
        context.WriteUInt32(offset, unchecked((uint)value));
    }
}
