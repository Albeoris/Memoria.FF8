using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public static class NativeBattleDuel274MeshPackets
{
    public static NativeBattleGfGeometryBatch EmitBatch68BD50(ImmutableArray<byte> mesh, NativeBattleActionMatrix matrix, NativeBattleCameraProjection projection, int depthBias, uint renderFlags, Func<int, NativeBattleVector> readSelectedVertex, Action<int, uint>? observeContext = null, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        using NativeBattleGfSourceReader reader = new(mesh);
        return EmitBatch68BD50(reader, matrix, projection, depthBias, renderFlags, readSelectedVertex, observeContext, pilotIdentity);
    }

    internal static NativeBattleGfGeometryBatch EmitBatch68BD50(NativeBattleGfSourceReader mesh, NativeBattleActionMatrix matrix, NativeBattleCameraProjection projection, int depthBias, uint renderFlags, Func<int, NativeBattleVector> readSelectedVertex, Action<int, uint>? observeContext = null, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        return NativeBattleEffectMeshPackets.EmitBatch(mesh, matrix, projection, 0x2000, readSelectedVertex, (group, face, corner, offset) => group is 4 or 5 ? EmitGouraud68BDB0(face, corner, group == 5, depthBias, (renderFlags & 0x20) != 0, offset, observeContext) : new([], 0), pilotIdentity: pilotIdentity);
    }

    public static NativeBattleGfGeometryBatch EmitBatch68C320(ImmutableArray<byte> mesh, NativeBattleActionMatrix matrix, NativeBattleCameraProjection projection, ushort verticalOffset, Func<int, NativeBattleVector> readSelectedVertex, Action<int, uint>? observeContext = null, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        using NativeBattleGfSourceReader reader = new(mesh);
        return EmitBatch68C320(reader, matrix, projection, verticalOffset, readSelectedVertex, observeContext, pilotIdentity);
    }

    internal static NativeBattleGfGeometryBatch EmitBatch68C320(NativeBattleGfSourceReader mesh, NativeBattleActionMatrix matrix, NativeBattleCameraProjection projection, ushort verticalOffset, Func<int, NativeBattleVector> readSelectedVertex, Action<int, uint>? observeContext = null, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        return NativeBattleEffectMeshPackets.EmitBatch(mesh, matrix, projection, 0x2000, readSelectedVertex, (group, face, corner, offset) => group == 2 ? EmitFt3_68C350(face, corner, verticalOffset, offset, observeContext) : new([], 0), pilotIdentity: pilotIdentity);
    }

    public static NativeBattleGfGeometryBatch EmitFt3_68C350(ReadOnlySpan<byte> face, Func<int, NativeBattleModuleProjectedVertex> readCorner, ushort verticalOffset, int byteOffset = 0, Action<int, uint>? observeContext = null)
    {
        NativeBattleEffectMeshWindow window = new(0, verticalOffset, new(0, 0, 256, 256), new(0, 0, 256, 128), true, 128);
        NativeBattleEffectMeshPacketContext context = new(0, null, null, null, null, 0, false, null, 17, 2, window);
        NativeBattleModuleProjectedVertex[] vertices = new NativeBattleModuleProjectedVertex[3];
        NativeBattleGfGeometryBatch batch = NativeBattleEffectMeshPackets.EmitTextured(face, Project, false, false, context, null, byteOffset);
        uint flags = vertices.Aggregate(0u, (value, vertex) => value | vertex.Flags);
        observeContext?.Invoke(52, flags);
        if ((flags & 0x60000) == 0)
        {
            observeContext?.Invoke(40, unchecked((uint)NativeBattleModulePackets.Nclip(vertices[0].Screen, vertices[1].Screen, vertices[2].Screen)));
        }
        if (batch.Attempts.Any(attempt => attempt.Primitive is not null))
        {
            observeContext?.Invoke(48, unchecked((uint)vertices.Sum(vertex => (int)vertex.Depth) * 0x155u) >> 12);
        }
        return batch;

        NativeBattleModuleProjectedVertex Project(int corner)
        {
            vertices[corner] = readCorner(corner);
            return vertices[corner];
        }
    }

    public static NativeBattleGfGeometryBatch EmitGouraud68BDB0(ReadOnlySpan<byte> face, Func<int, NativeBattleModuleProjectedVertex> readCorner, bool quad, int depthBias, bool allowBackface, int byteOffset = 0, Action<int, uint>? observeContext = null)
    {
        if (face.Length != (quad ? 24 : 20))
        {
            throw new InvalidDataException("Native Duel Gouraud leaf requires its actual G3/G4 source record.");
        }
        NativeBattleModuleProjectedVertex[] vertices = new NativeBattleModuleProjectedVertex[quad ? 4 : 3];
        for (int corner = 0; corner < 3; corner++)
        {
            vertices[corner] = readCorner(corner);
        }
        int length = quad ? 36 : 28;
        SkinWrites packet = new(length, byteOffset);
        packet.Word(0, (uint)(length / 4 - 1) << 24);
        uint command = BinaryPrimitives.ReadUInt32LittleEndian(face);
        packet.Word(4, command);
        uint firstFlags = vertices[0].Flags | vertices[1].Flags | vertices[2].Flags;
        observeContext?.Invoke(48, firstFlags);
        if ((firstFlags & 0x60000) != 0)
        {
            return Rejected();
        }
        int area = NativeBattleModulePackets.Nclip(vertices[0].Screen, vertices[1].Screen, vertices[2].Screen);
        observeContext?.Invoke(36, unchecked((uint)area));
        if (area < 0 && !allowBackface)
        {
            return Rejected();
        }
        for (int corner = 0; corner < 3; corner++)
        {
            packet.Word(8 + corner * 8, vertices[corner].Screen);
        }
        if (quad)
        {
            vertices[3] = readCorner(3);
            packet.Word(32, vertices[3].Screen);
        }
        if (BattleSceneVisibleArea.RejectPacked(vertices.Select(vertex => vertex.Screen)))
        {
            return Rejected();
        }
        for (int corner = 1; corner < vertices.Length; corner++)
        {
            packet.Word(4 + corner * 8, BinaryPrimitives.ReadUInt32LittleEndian(face[(8 + corner * 4)..]));
        }
        int average = (int)(unchecked((uint)vertices.Sum(vertex => (int)vertex.Depth) * (quad ? 0x100u : 0x155u)) >> 12);
        int biased = unchecked(average + depthBias);
        observeContext?.Invoke(44, unchecked((uint)biased));
        if (biased < 0)
        {
            return Rejected();
        }
        int bucket = checked(17 + (biased >> 2));
        NativeBattleGeometryPrimitive primitive = new(bucket, packet.Words(), NativeBattleEffectMeshPackets.Payload(vertices, command));
        SkinWrites linkOnly = new(length, byteOffset);
        NativeBattleGfGeometryAttempt before = Mode(length, 0xE1000020);
        NativeBattleGfGeometryAttempt after = Mode(length + 8, 0xE1000040);
        return new([packet.Attempt(null), before, linkOnly.Attempt(primitive), after], length + 16);

        NativeBattleGfGeometryBatch Rejected() => new([packet.Attempt(null)], 0);
        NativeBattleGfGeometryAttempt Mode(int offset, uint value)
        {
            SkinWrites mode = new(8, checked(byteOffset + offset));
            mode.Word(0, 0x01000000);
            mode.Word(4, value);
            return mode.Attempt(new(bucket, mode.Words(), [0, 0, 0, 0]));
        }
    }
}
