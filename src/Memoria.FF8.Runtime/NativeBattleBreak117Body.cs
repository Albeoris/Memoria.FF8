using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleBreak117BodyResult(ImmutableArray<NativeBattleGeometryPrimitive> Primitives, byte DitherIndex, ImmutableArray<byte> Projected);

public static class NativeBattleBreak117Body
{
    public static int StoneLevel(int elapsed)
    {
        if ((uint)elapsed >= 60)
        {
            throw new ArgumentOutOfRangeException(nameof(elapsed));
        }
        return elapsed < 9 ? (elapsed << 15) / 9 : elapsed >= 48 ? (0x1E0000 - (elapsed << 15)) / 12 : 32768;
    }

    public static NativeBattleBreak117BodyResult Draw(ImmutableArray<NativeBattleRawMesh> meshes, ImmutableArray<NativeBattleActionMatrix> bones, NativeBattleCameraProjection projection, uint color, uint mask, ImmutableArray<byte> dither, int level, NativeBattleModelTextureBinding? binding, byte ditherIndex, NativeBattlePilotVisualIdentity? pilotIdentity = null, NativeBattleModelTextureOwner? material = null)
    {
        if (meshes.IsDefault || bones.IsDefault || dither.IsDefault || dither.Length != 512 || (uint)level > 32768)
        {
            throw new InvalidDataException("Native Break requires its complete posed model and256-word dither owners.");
        }
        ImmutableArray<NativeBattleGeometryPrimitive>.Builder result = ImmutableArray.CreateBuilder<NativeBattleGeometryPrimitive>();
        NativeBattleProjectedVertex[] projected = [];
        for (int index = 0; index < meshes.Length; index++)
        {
            if ((mask & (1u << (index & 31))) == 0)
            {
                continue;
            }
            NativeBattleRawMesh mesh = meshes[index];
            mesh.Validate();
            if (projected.Length != mesh.Vertices.Length)
            {
                projected = new NativeBattleProjectedVertex[mesh.Vertices.Length];
            }
            for (int vertexIndex = 0; vertexIndex < projected.Length; vertexIndex++)
            {
                NativeBattleRawVertex vertex = mesh.Vertices[vertexIndex];
                if (vertex.Bone >= bones.Length)
                {
                    throw new InvalidDataException("Native Break actor vertex leaves its actual posed bone bank.");
                }
                NativeBattleModuleProjectedVertex p = NativeBattleModuleProjection.Project45FE10(bones[vertex.Bone], vertex.Position, projection);
                ushort depth = p.ReadDepth45E250();
                short x = unchecked((short)p.Screen);
                short y = unchecked((short)(p.Screen >> 16));
                int flags = unchecked((short)depth) <= 0 ? 16 : (x < 0 ? 1 : x >= 2560 ? 2 : 0) | (y < 0 ? 4 : y >= 1728 ? 8 : 0);
                projected[vertexIndex] = new(p.Screen, depth | (uint)flags << 16);
            }
            for (int polygonIndex = 0; polygonIndex < mesh.Polygons.Length; polygonIndex++)
            {
                NativeBattleRawPolygon polygon = mesh.Polygons[polygonIndex];
                ImmutableArray<byte> source = binding is null ? polygon.Bytes : NativeBattleRawGeometryPackets.Relocate507550(polygon, binding);
                bool stone = BinaryPrimitives.ReadUInt16LittleEndian(dither.AsSpan().Slice(ditherIndex * 2)) <= level;
                ditherIndex = unchecked((byte)(ditherIndex + 1));
                if (BuildPacket(source, polygon.Quad, projected, color, stone) is { } packet)
                {
                    NativeBattlePilotVisualGeometry? pilot = null;
                    if (pilotIdentity is { } identity)
                    {
                        System.Numerics.Vector3 World(int corner)
                        {
                            int selector = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan().Slice(corner * 2)) & 4095;
                            NativeBattleRawVertex vertex = mesh.Vertices[selector];
                            return NativeBattlePilotVisualGeometry.CameraToWorld(NativeBattlePilotVisualGeometry.Transform(bones[vertex.Bone], vertex.Position), projection);
                        }
                        pilot = new(identity with { Primitive = unchecked((identity.Primitive * 257 + index) * 65537 + polygonIndex) }, World(0), World(1), World(2), polygon.Quad ? World(3) : default, (byte)(polygon.Quad ? 4 : 3)) { DepthQuantum = 4 };
                    }
                    result.Add(Publish(packet, stone ? null : material, pilot));
                }
            }
        }
        // The native scratch owner keeps the last enabled mesh. Earlier packets already own their projected words.
        byte[] bytes = new byte[projected.Length * 8];
        for (int vertex = 0; vertex < projected.Length; vertex++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(vertex * 8), projected[vertex].Screen);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(vertex * 8 + 4), projected[vertex].DepthAndClip);
        }
        return new(result.DrainToImmutable(), ditherIndex, ImmutableCollectionsMarshal.AsImmutableArray(bytes));
    }

    public static NativeBattleGeometryPrimitive? Polygon(ImmutableArray<byte> source, bool quad, IReadOnlyList<NativeBattleProjectedVertex> projected, uint color, bool stone, NativeBattleModelTextureOwner? material = null)
    {
        return BuildPacket(source, quad, projected, color, stone) is { } packet ? Publish(packet, stone ? null : material, null) : null;
    }

    private static NativeBattleGeometryPrimitive Publish(NativeBattleGeometryPackets.RawPacket packet, NativeBattleModelTextureOwner? material, NativeBattlePilotVisualGeometry? pilot)
    {
        return new(packet.Bucket, packet.Words, packet.VertexPayload4) { PhysicalWriteMask = packet.PhysicalWriteMask, ModelTextureOwner = material, PilotGeometry = pilot };
    }

    private static NativeBattleGeometryPackets.RawPacket? BuildPacket(ImmutableArray<byte> source, bool quad, IReadOnlyList<NativeBattleProjectedVertex> projected, uint color, bool stone)
    {
        int count = quad ? 4 : 3;
        if (source.IsDefault || source.Length != (quad ? 20 : 16))
        {
            throw new NotSupportedException("Native Break petrification requires the original plain textured actor polygon groups.");
        }
        Span<NativeBattleProjectedVertex> vertices = stackalloc NativeBattleProjectedVertex[4];
        int any = 0;
        int shared = 255;
        int depthSum = 0;
        for (int index = 0; index < count; index++)
        {
            int vertex = U16(index * 2) & 4095;
            if (vertex >= projected.Count)
            {
                throw new InvalidDataException("Native Break stone polygon leaves its projected vertex bank.");
            }
            vertices[index] = projected[vertex];
            depthSum += vertices[index].Depth;
            int flags = (int)(vertices[index].DepthAndClip >> 16) & 255;
            any |= flags;
            shared &= flags;
        }
        if (any >= 16 || shared != 0 || NativeBattleModulePackets.Nclip(vertices[0].Screen, vertices[1].Screen, vertices[2].Screen) < 0)
        {
            return null;
        }
        ushort clut = stone ? (ushort)0x3D54 : U16(10);
        ushort page = stone ? (ushort)0xB8 : (ushort)(U16(14) & 0xFDFF);
        Span<uint> words = stackalloc uint[quad ? 10 : 8];
        words[0] = quad ? 0x9000000u : 0x7000000u;
        words[1] = (quad ? 0x2C000000u : 0x24000000u) | color;
        words[2] = vertices[0].Screen;
        words[3] = U16(8) | (uint)clut << 16;
        words[4] = vertices[1].Screen;
        words[5] = U16(12) | (uint)page << 16;
        words[6] = vertices[2].Screen;
        words[7] = U16(quad ? 16 : 6);
        if (quad)
        {
            words[8] = vertices[3].Screen;
            words[9] = U16(18);
        }
        uint average = unchecked((uint)depthSum * (quad ? 256u : 341u)) >> 12;
        ReadOnlySpan<int> depths = [vertices[0].Depth * 4, vertices[1].Depth * 4, vertices[2].Depth * 4, quad ? vertices[3].Depth * 4 : 0];
        return NativeBattleGeometryPackets.CaptureRawPacket(checked(17 + (int)average), quad, words, depths, default);

        ushort U16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan().Slice(offset));
    }
}
