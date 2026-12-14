using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF8.Runtime;

public readonly record struct NativeBattleDuelEchoProjectedVertex(uint Screen, ushort Depth, ushort Clip)
{
    public byte KnownBytesMask { get; init; } = byte.MaxValue;
}
public sealed record NativeBattleDuelEchoPacketsResult(NativeBattleModulePoolTask Context, NativeBattleGfGeometryBatch Batch);

/// <summary>68AAE0's original flat-lit textured echo faces over a retained projected vertex stream.</summary>
public static class NativeBattleDuelEchoPackets
{
    public static NativeBattleDuelEchoPacketsResult Emit68AAE0(NativeBattleModulePoolTask context, int offset, ImmutableArray<byte> faces, Func<int, NativeBattleDuelEchoProjectedVertex> readVertex, int tableBaseBucket, byte depthShift, short zsf3, short zsf4, Action<NativeBattleModulePoolTask, int, int>? observeContext = null, NativeBattlePilotVisualIdentity? pilotIdentity = null, Func<int, System.Numerics.Vector3>? readWorld = null)
    {
        if (faces.IsDefault)
        {
            throw new InvalidDataException("Native Duel echo requires its actual face owner.");
        }
        return Emit(context, offset, faces.AsSpan(), readVertex, tableBaseBucket, depthShift, zsf3, zsf4, observeContext, pilotIdentity, readWorld);
    }

    internal static NativeBattleDuelEchoPacketsResult Emit(NativeBattleModulePoolTask context, int offset, ReadOnlySpan<byte> faces, Func<int, NativeBattleDuelEchoProjectedVertex> readVertex, int tableBaseBucket, byte depthShift, short zsf3, short zsf4, Action<NativeBattleModulePoolTask, int, int>? observeContext = null, NativeBattlePilotVisualIdentity? pilotIdentity = null, Func<int, System.Numerics.Vector3>? readWorld = null)
    {
        if (depthShift > 31)
        {
            throw new InvalidDataException("Native Duel echo requires its actual face owner and depth shift.");
        }
        ushort triangles = context.ReadWord(offset + 8);
        ushort quads = context.ReadWord(offset + 10);
        if (faces.Length != checked(triangles * 16 + quads * 20))
        {
            throw new InvalidDataException("Native Duel echo faces differ from their original context counts.");
        }
        ImmutableArray<NativeBattleGfGeometryAttempt>.Builder attempts = ImmutableArray.CreateBuilder<NativeBattleGfGeometryAttempt>();
        int allocated = 0;
        int source = 0;
        Span<byte> projectedBytes = stackalloc byte[8];
        Span<NativeBattleModuleProjectedVertex> projected = stackalloc NativeBattleModuleProjectedVertex[4];
        Span<int> sourceVertices = stackalloc int[4];
        Span<Vector3> corners = stackalloc Vector3[4];
        Span<uint> words = stackalloc uint[10];
        Span<byte> packetBytes = stackalloc byte[40];
        for (int group = 0; group < 2; group++)
        {
            bool quad = group != 0;
            int faceLength = quad ? 20 : 16;
            Span<NativeBattleModuleProjectedVertex> vertices = projected[..(quad ? 4 : 3)];
            Span<uint> packet = words[..(quad ? 10 : 8)];
            int length = packet.Length * sizeof(uint);
            ImmutableArray<NativeBattleGfPacketByteState> mask = NativeBattleGeometryPackets.RawPhysicalWriteMask(quad);
            int countOffset = offset + 8 + group * 2;
            ushort count = context.ReadWord(countOffset);
            context = context.WriteWord(countOffset, unchecked((ushort)(count - 1)));
            observeContext?.Invoke(context, countOffset, 2);
            for (int faceIndex = 0; faceIndex < count; faceIndex++)
            {
                ReadOnlySpan<byte> face = faces.Slice(source, faceLength);
                bool clipped = false;
                ushort clipAnd = ushort.MaxValue;
                byte known = byte.MaxValue;
                uint depthSum = 0;
                for (int corner = 0; corner < vertices.Length; corner++)
                {
                    int vertex = BinaryPrimitives.ReadUInt16LittleEndian(face.Slice(corner * 2)) & 0xFFF;
                    NativeBattleDuelEchoProjectedVertex selected = readVertex(vertex);
                    sourceVertices[corner] = vertex;
                    vertices[corner] = new(selected.Screen, selected.Depth, 0);
                    int target = offset + 28 + corner * 8;
                    BinaryPrimitives.WriteUInt32LittleEndian(projectedBytes, selected.Screen);
                    BinaryPrimitives.WriteUInt16LittleEndian(projectedBytes.Slice(4), selected.Depth);
                    BinaryPrimitives.WriteUInt16LittleEndian(projectedBytes.Slice(6), selected.Clip);
                    context = context.WriteBytes(target, projectedBytes);
                    for (int current = 0; current < 8; current++)
                    {
                        if ((selected.KnownBytesMask & (1 << current)) == 0)
                        {
                            context = context.MarkPayloadUnknown(target + current, 1);
                        }
                    }
                    observeContext?.Invoke(context, target, 8);
                    if ((selected.KnownBytesMask & 0xC0) != 0xC0)
                    {
                        throw new NotSupportedException("Native Duel echo clip comparison requires its actual projected clip WORD.");
                    }
                    if (selected.Clip >= 16)
                    {
                        clipped = true;
                        break;
                    }
                    clipAnd &= selected.Clip;
                    known &= selected.KnownBytesMask;
                    depthSum += selected.Depth;
                }
                if (!clipped && (clipAnd & 0xFF) == 0)
                {
                    if (known != byte.MaxValue)
                    {
                        throw new NotSupportedException("Native Duel echo area and depth require the actual projected screen and depth bytes.");
                    }
                    int area = NativeBattleModulePackets.Nclip(vertices[0].Screen, vertices[1].Screen, vertices[2].Screen);
                    context = context.WriteDword(offset + 60, unchecked((uint)area));
                    observeContext?.Invoke(context, offset + 60, 4);
                    if (area >= 0)
                    {
                        uint depth = unchecked(depthSum * (uint)(quad ? zsf4 : zsf3)) >> 12;
                        context = context.WriteDword(offset + 68, depth);
                        observeContext?.Invoke(context, offset + 68, 4);
                        uint color = context.ReadDword(offset + 20) | (quad ? 0x2E000000u : 0x26000000u);
                        packet[0] = (uint)(packet.Length - 1) << 24;
                        packet[1] = color;
                        packet[2] = vertices[0].Screen;
                        packet[3] = BinaryPrimitives.ReadUInt32LittleEndian(face[8..]);
                        packet[4] = vertices[1].Screen;
                        packet[5] = BinaryPrimitives.ReadUInt32LittleEndian(face[12..]) & ~0x02000000u;
                        packet[6] = vertices[2].Screen;
                        // The high halves remain zero in logical words and untouched in physical packet memory.
                        packet[7] = BinaryPrimitives.ReadUInt16LittleEndian(face[(quad ? 16 : 6)..]);
                        if (quad)
                        {
                            packet[8] = vertices[3].Screen;
                            packet[9] = BinaryPrimitives.ReadUInt16LittleEndian(face[18..]);
                        }
                        for (int word = 0; word < packet.Length; word++)
                        {
                            BinaryPrimitives.WriteUInt32LittleEndian(packetBytes[(word * sizeof(uint))..], packet[word]);
                        }
                        int bucket = checked(tableBaseBucket + (int)(depth >> depthShift));
                        ImmutableArray<int> payload = NativeBattleEffectMeshPackets.Payload(vertices, color);
                        NativeBattleSceneCapture? capture = NativeBattleSceneCapture.Current;
                        NativeBattlePilotVisualGeometry? visual = null;
                        if (pilotIdentity is { } identity)
                        {
                            for (int corner = 0; corner < vertices.Length; corner++)
                            {
                                uint screen = vertices[corner].Screen;
                                corners[corner] = readWorld is not null ? readWorld(sourceVertices[corner]) : new(unchecked((short)screen), unchecked((short)(screen >> 16)), 0);
                            }
                            visual = new(identity with { Primitive = unchecked(identity.Primitive * 397 + source) }, corners[0], corners[1], corners[2], quad ? corners[3] : default, (byte)vertices.Length, readWorld is not null)
                            {
                                ScreenSpace = readWorld is null,
                                SourceDepths = new(payload[0], payload[1], payload[2], payload[3]),
                                UseSourceDepths = true
                            };
                        }
                        NativeBattleGeometryPrimitive primitive = new(bucket, ImmutableArray.Create((ReadOnlySpan<uint>)packet), payload) { PilotGeometry = visual, SceneCapture = capture };
                        attempts.Add(new(allocated, ImmutableArray.Create((ReadOnlySpan<byte>)packetBytes[..length]), mask, primitive));
                        allocated = checked(allocated + length);
                    }
                }
                source += faceLength;
                if (faceIndex + 1 < count)
                {
                    context = context.WriteWord(countOffset, unchecked((ushort)(context.ReadWord(countOffset) - 1)));
                    observeContext?.Invoke(context, countOffset, 2);
                }
            }
            if (count != 0)
            {
                context = context.WriteWord(countOffset, ushort.MaxValue);
                observeContext?.Invoke(context, countOffset, 2);
            }
        }
        return new(context, new(attempts.DrainToImmutable(), allocated));
    }
}
