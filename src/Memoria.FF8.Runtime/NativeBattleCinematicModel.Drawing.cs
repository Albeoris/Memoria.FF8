using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleWaterExecutionFields;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleCinematicModelDraw(NativeBattleWaterExecutionFrame Frame, int ProjectedBytesWritten, NativeBattleGfGeometryBatch Packets)
{
    public uint? SourceCursor { get; init; }
}

public static partial class NativeBattleCinematicModel
{
    public static NativeBattleWaterExecutionFrame PrepareDraw(NativeBattleWaterExecutionFrame frame, NativeBattleCinematicModelServices services)
    {
        uint model = BinaryPrimitives.ReadUInt32LittleEndian(ReadSlot(frame, 0xBC, 4));
        frame = AdvanceAndCompose(frame, model, services);
        model = BinaryPrimitives.ReadUInt32LittleEndian(ReadSlot(frame, 0xBC, 4));
        uint manager = CoreDword(frame, 0x27973EC);
        uint work = CoreDword(frame, unchecked(manager + 0x74));
        return frame with { Arena = frame.Arena.Write(ArenaOffset(unchecked(model + 0x44), 4), BitConverter.GetBytes(work)) };
    }

    public static NativeBattleCinematicModelDraw Render(NativeBattleWaterExecutionFrame frame, uint model, NativeBattleCameraProjection projection, NativeBattleSummonColors colors, Func<uint, int> resolveOrderingTable, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        return Render(frame, model, projection, colors, resolveOrderingTable, pilotIdentity, null);
    }

    internal static NativeBattleCinematicModelDraw Render(NativeBattleWaterExecutionFrame frame, uint model, NativeBattleCameraProjection projection, NativeBattleSummonColors colors, Func<uint, int> resolveOrderingTable, NativeBattlePilotVisualIdentity? pilotIdentity, ReadOnlyMemory<byte>? selectedBody, NativeBattleCinematicGeometryCache? geometryCache = null)
    {
        uint table = Dword(unchecked(model + 0x14));
        uint skeleton = Dword(table);
        uint geometry = Dword(unchecked(table + 4));
        if (pilotIdentity is { } resourceIdentity && (resourceIdentity.Effect is 208 or 211 or 219 or 228 or 236 or 237 or 243 or 244 or 245 or 246 or 247 || (NativeBattleCinematic30Presentation.Owns(resourceIdentity.Effect) || NativeBattleCinematic31Presentation.Owns(resourceIdentity.Effect) || NativeBattleCinematic33Presentation.Owns(resourceIdentity.Effect))))
        {
            pilotIdentity = resourceIdentity with { ResourceGeneration = unchecked(resourceIdentity.ResourceGeneration * 397 ^ geometry) };
        }
        int objects = selectedBody is { } selected ? BinaryPrimitives.ReadInt32LittleEndian(selected.Span) : unchecked((int)Dword(geometry));
        if (objects == 0)
        {
            // 5099D0 publishes color before entering the object loop. An empty table leaves all draw cursors intact.
            return new(frame, 0, new([], 0));
        }
        if (objects != 1)
        {
            throw new NotSupportedException($"Native cinematic embedded geometry object count {objects} requires its selected rendering contract.");
        }
        uint mask = Dword(unchecked(model + 0x60));
        if ((mask & 1) == 0)
        {
            return new(frame, 0, new([], 0));
        }
        int boneCount = frame.Arena.ReadByte(ArenaOffset(skeleton, 1));
        NativeBattleCinematicGeometry decoded = geometryCache is null ? NativeBattleCinematicGeometryCache.Decode(ReadGeometry, boneCount) : geometryCache.Read(geometry, boneCount, ReadGeometry);
        NativeBattleRawMesh mesh = decoded.Mesh;
        int sourceEnd = decoded.End;
        int length = checked(mesh.Vertices.Length * 8);
        uint work = Dword(unchecked(model + 0x44));
        int workOffset = ArenaOffset(work, length);
        if (Overlaps(work, length, geometry, sourceEnd) || Overlaps(work, length, skeleton, checked(16 + boneCount * 48)) || Overlaps(work, length, model, 0x80) || Overlaps(model, 0x80, geometry, sourceEnd))
        {
            throw new NotSupportedException("Native cinematic embedded rendering requires nonoverlapping current source, model and projection work owners.");
        }
        ImmutableArray<NativeBattleActionMatrix>.Builder bones = ImmutableArray.CreateBuilder<NativeBattleActionMatrix>(boneCount);
        for (int index = 0; index < boneCount; index++)
        {
            bones.Add(NativeBattleArenaPose.ReadMatrix(frame.Arena, ArenaOffset(unchecked(skeleton + 0x20u + 0x30u * (uint)index), 32)));
        }
        NativeBattleGeometryViewport viewport = new(Word(unchecked(model + 0x54)), Word(unchecked(model + 0x56)), Word(unchecked(model + 0x58)), Word(unchecked(model + 0x5A)));
        uint color = Dword(unchecked(model + 0x5C));
        short cue = Word(unchecked(model + 0x64));
        uint orderingTable = frame.ReadTemporaryDword(0x14C);
        NativeBattleRawModelBodyDraw draw = NativeBattleRawModelBodyDrawing.Draw5099D0(mesh, bones.MoveToImmutable(), projection, color, 1, new byte[length].ToImmutableArray(), colors, 4, viewport, resolveOrderingTable(orderingTable), cue, pilotIdentity is { } identity ? identity with { Primitive = unchecked(identity.Primitive * 397 + (int)geometry) } : null);
        if (draw.ProjectedBytesWritten != length)
        {
            throw new InvalidDataException("Native cinematic embedded projection did not publish its complete output records.");
        }
        NativeBattleEffectArena arena = frame.Arena.Write(workOffset, draw.ProjectedScratch.AsSpan());
        byte[] header = new byte[8];
        for (int index = 0; index < 4; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(index * 2), decoded.Counts[index]);
        }
        arena = arena.Write(ArenaOffset(unchecked(model + 0x48), 8), header).Write(ArenaOffset(unchecked(model + 0x40), 4), BitConverter.GetBytes(unchecked(geometry + (uint)decoded.Faces)));
        return new(frame with { Arena = arena }, length, draw.Packets) { SourceCursor = unchecked(geometry + (uint)sourceEnd) };

        uint Dword(uint address) => frame.Arena.ReadUInt32(ArenaOffset(address, 4));
        short Word(uint address) => frame.Arena.ReadInt16(ArenaOffset(address, 2));

        void ReadGeometry(int offset, Span<byte> destination)
        {
            if (selectedBody is { } body)
            {
                body.Span.Slice(offset, destination.Length).CopyTo(destination);
            }
            else
            {
                frame.Arena.ReadInto(ArenaOffset(unchecked(geometry + (uint)offset), destination.Length), destination);
            }
        }
    }

    private static bool Overlaps(uint first, int firstLength, uint second, int secondLength) => (long)first < (long)second + secondLength && (long)second < (long)first + firstLength;
}
