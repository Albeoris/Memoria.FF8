using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleChoco100Wave(short Height, ushort Radius, ushort Flatten, ushort Frequency, ushort Angle);
public sealed record NativeBattleChoco100ActorDraw(NativeBattleEffectArena Arena, NativeBattleGfGeometryBatch Packets);

public static class NativeBattleChoco100ActorPackets
{
    public static NativeBattleChoco100ActorDraw Emit716DD0(NativeBattleCureActorGeometry geometry, IReadOnlyList<NativeBattleActionMatrix> bodyBones, NativeBattleActionMatrix contextCamera, NativeBattleCameraProjection projection, uint actorColor, NativeBattleChoco100Wave wave, NativeBattleEffectArena arena, int workArenaOffset, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        return Emit716DD0(geometry.Mesh, bodyBones, contextCamera, projection, actorColor, wave, arena, workArenaOffset, geometry.AlreadyRelocated ? null : geometry.Binding, pilotIdentity);
    }

    internal static NativeBattleChoco100ActorDraw Emit716DD0(NativeBattleCureActorGeometry geometry, IReadOnlyList<NativeBattleActionMatrix> bodyBones, NativeBattleActionMatrix contextCamera, NativeBattleCameraProjection projection, uint actorColor, NativeBattleChoco100Wave wave, NativeBattleEffectArena arena, int workArenaOffset, bool wideProjection, NativeBattlePilotVisualIdentity? pilotIdentity)
    {
        return Emit(geometry.Mesh, bodyBones, contextCamera, projection, actorColor, wave, arena, workArenaOffset, wideProjection, geometry.AlreadyRelocated ? null : geometry.Binding, pilotIdentity, geometry.MaterialOwner);
    }

    public static NativeBattleVector DeformVertex(NativeBattleVector vertex, NativeBattleChoco100Wave wave)
    {
        short amplitude = unchecked((short)(unchecked(wave.Height * unchecked((short)wave.Radius)) / 4096));
        short flatZ = unchecked((short)(vertex.Z - unchecked(vertex.Z * unchecked((short)wave.Flatten)) / 4096));
        int angle = unchecked((ushort)(unchecked(wave.Frequency * vertex.Y) + wave.Angle)) & 4095;
        short displacement = unchecked((short)(unchecked(NativeBattleCameraMath.Sine(angle) * amplitude) / 32768));
        return new(vertex.X, vertex.Y, unchecked((short)(flatZ + displacement)));
    }

    public static NativeBattleChoco100ActorDraw Emit716DD0(NativeBattleRawMesh mesh, IReadOnlyList<NativeBattleActionMatrix> bodyBones, NativeBattleActionMatrix contextCamera, NativeBattleCameraProjection projection, uint actorColor, NativeBattleChoco100Wave wave, NativeBattleEffectArena arena, int workArenaOffset, NativeBattleModelTextureBinding? textureBinding = null, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        return Emit(mesh, bodyBones, contextCamera, projection, actorColor, wave, arena, workArenaOffset, false, textureBinding, pilotIdentity, null);
    }

    private static NativeBattleChoco100ActorDraw Emit(NativeBattleRawMesh mesh, IReadOnlyList<NativeBattleActionMatrix> bodyBones, NativeBattleActionMatrix contextCamera, NativeBattleCameraProjection projection, uint actorColor, NativeBattleChoco100Wave wave, NativeBattleEffectArena arena, int workArenaOffset, bool wideProjection, NativeBattleModelTextureBinding? textureBinding, NativeBattlePilotVisualIdentity? pilotIdentity, NativeBattleModelTextureOwner? material)
    {
        mesh.Validate();
        arena.Validate();
        contextCamera.Validate();
        const int reservation = NativeBattleProfiledIoCore.BufferLength;
        if (bodyBones.Count == 0 || workArenaOffset < 0 || workArenaOffset > arena.LogicalLength - reservation || !wideProjection && mesh.Vertices.Length > reservation / 16)
        {
            throw new NotSupportedException("Native deformed actor requires its posed body bones and its owned TIM work buffer.");
        }
        NativeBattleModuleProjectedVertex[] projected = new NativeBattleModuleProjectedVertex[mesh.Vertices.Length];
        NativeBattleVector[]? reached = pilotIdentity.HasValue ? new NativeBattleVector[mesh.Vertices.Length] : null;
        byte[] work = new byte[checked(mesh.Vertices.Length * 16)];
        for (int index = 0; index < mesh.Vertices.Length; index++)
        {
            NativeBattleVector transformed = NativeBattleCureActorPackets.TransformBone4607E0(mesh.Vertices[index], bodyBones);
            NativeBattleVector deformed = DeformVertex(transformed, wave);
            if (reached is not null)
            {
                reached[index] = deformed;
            }
            int offset = index * 16;
            BinaryPrimitives.WriteInt16LittleEndian(work.AsSpan(offset), deformed.X);
            BinaryPrimitives.WriteInt16LittleEndian(work.AsSpan(offset + 2), deformed.Y);
            BinaryPrimitives.WriteInt16LittleEndian(work.AsSpan(offset + 4), deformed.Z);
            projected[index] = NativeBattleModuleProjection.Project45FE10(contextCamera, deformed, projection);
            BinaryPrimitives.WriteUInt32LittleEndian(work.AsSpan(offset + 8), projected[index].Screen);
            BinaryPrimitives.WriteUInt32LittleEndian(work.AsSpan(offset + 12), projected[index].Depth);
        }
        if (work.Length != 0)
        {
            // The projected model remains complete in managed storage even when the retained TIM buffer holds fewer rows.
            int retainedLength = Math.Min(reservation, work.Length);
            arena = arena.Write(workArenaOffset, work.AsSpan(0, retainedLength));
            for (int offset = 0; offset < retainedLength; offset += 16)
            {
                arena.MarkUnknown(workArenaOffset + offset + 6, 2);
            }
        }
        ImmutableArray<NativeBattleGfGeometryAttempt>.Builder attempts = ImmutableArray.CreateBuilder<NativeBattleGfGeometryAttempt>();
        Span<NativeBattleModuleProjectedVertex> corners = stackalloc NativeBattleModuleProjectedVertex[4];
        Span<uint> words = stackalloc uint[10];
        Span<byte> packetBytes = stackalloc byte[40];
        int allocation = 0;
        int polygonIdentity = -1;
        //Only the original plain FT3 and FT4 directories are visited, in that order.
        foreach (NativeBattleRawPolygon polygon in mesh.Polygons.Where(polygon => !polygon.Quad && polygon.Bytes.Length == 16).Concat(mesh.Polygons.Where(polygon => polygon.Quad && polygon.Bytes.Length == 20)))
        {
            polygonIdentity++;
            ImmutableArray<byte> source = textureBinding is null ? polygon.Bytes : NativeBattleRawGeometryPackets.Relocate507550(polygon, textureBinding);
            int count = polygon.Quad ? 4 : 3;
            for (int corner = 0; corner < count; corner++)
            {
                int index = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan().Slice(corner * 2)) & 0xFFF;
                corners[corner] = (uint)index < projected.Length ? projected[index] : throw new InvalidDataException("Native deformed actor polygon references an absent work vertex.");
            }
            if (NativeBattleModulePackets.Nclip(corners[0].Screen, corners[1].Screen, corners[2].Screen) <= 0)
            {
                continue;
            }
            int length = polygon.Quad ? 40 : 32;
            words[0] = polygon.Quad ? 0x09000000u : 0x07000000u;
            uint color = (polygon.Quad ? 0x2C000000u : 0x24000000u) | (actorColor & 0xFFFFFF);
            if ((source[15] & 2) != 0)
            {
                color |= 0x02000000;
            }
            words[1] = color;
            words[2] = corners[0].Screen;
            words[3] = BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan()[8..]);
            words[4] = corners[1].Screen;
            words[5] = BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan()[12..]);
            words[6] = corners[2].Screen;
            words[7] = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan()[(polygon.Quad ? 16 : 6)..]);
            if (polygon.Quad)
            {
                words[8] = corners[3].Screen;
                words[9] = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan()[18..]);
            }
            ReadOnlySpan<uint> packetWords = words[..(length / sizeof(uint))];
            for (int word = 0; word < packetWords.Length; word++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(packetBytes[(word * sizeof(uint))..], packetWords[word]);
            }
            int depth0 = corners[0].Depth;
            int depth1 = corners[1].Depth;
            int depth2 = corners[2].Depth;
            int depth3 = polygon.Quad ? corners[3].Depth : 0;
            int depthSum = depth0 + depth1 + depth2 + depth3;
            int bucket = 17 + (polygon.Quad ? depthSum >> 6 : (depthSum / 3) >> 4);
            NativeBattleSceneCapture? sceneCapture = NativeBattleSceneCapture.Current;
            NativeBattlePilotVisualGeometry? visual = null;
            if (pilotIdentity is { } identity)
            {
                System.Numerics.Vector3 World(int corner)
                {
                    int vertex = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan().Slice(corner * 2)) & 0xFFF;
                    return NativeBattlePilotVisualGeometry.CameraToWorld(NativeBattlePilotVisualGeometry.Transform(contextCamera, reached![vertex]), projection);
                }
                visual = new(identity with { Primitive = unchecked(identity.Primitive * 397 + polygonIdentity) }, World(0), World(1), World(2), polygon.Quad ? World(3) : default, checked((byte)count))
                {
                    SourceDepths = new(depth0, depth1, depth2, depth3),
                    UseSourceDepths = true
                };
            }
            NativeBattleGeometryPrimitive primitive = new(bucket, ImmutableArray.Create(packetWords), ImmutableArray.Create(depth0, depth1, depth2, depth3))
            {
                PilotGeometry = visual,
                SceneCapture = sceneCapture,
                ModelTextureOwner = sceneCapture is null && visual?.ForeignSurface is null ? material : null
            };
            attempts.Add(new(allocation, ImmutableArray.Create((ReadOnlySpan<byte>)packetBytes[..length]), NativeBattleGeometryPackets.RawPhysicalWriteMask(polygon.Quad), primitive));
            allocation = checked(allocation + length);
        }
        return new(arena, new(attempts.ToImmutable(), allocation));
    }
}
