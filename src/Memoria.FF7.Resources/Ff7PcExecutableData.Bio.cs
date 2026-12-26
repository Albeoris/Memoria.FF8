using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7BattleGridCorner(ushort Index, byte U, byte V);
public readonly record struct Ff7BattleGridQuad(Ff7BattleGridCorner A, Ff7BattleGridCorner B, Ff7BattleGridCorner C, Ff7BattleGridCorner D);
public sealed record Ff7BattleEffectGrid(ImmutableArray<Vector3> Vertices, ImmutableArray<Ff7BattleGridQuad> Faces, int Palette);
public sealed record Ff7BattleVertexAnimation(ImmutableArray<Vector3> Positions, ImmutableArray<int> Indices, int FrameStride, int FrameCount);

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleEffectGrid LoadBattleBioGrid(Ff7Installation installation, int index)
    {
        if ((uint)index >= 4)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
        Ff7PcExecutableImage image = GetNativeImage(installation);
        // Both ranks deform the same four base grids. Use the unmodified vertex bank.
        uint address = BinaryPrimitives.ReadUInt32LittleEndian(image.ReadVirtual(0x8F1CD8 + (uint)index * 4, 4));
        return ReadEffectGrid(image, address);
    }

    public static Ff7BattleEffectGrid LoadMeteorainGrid(Ff7Installation installation)
    {
        return ReadEffectGrid(GetNativeImage(installation), 0x82BD88);
    }

    private static Ff7BattleEffectGrid ReadEffectGrid(Ff7PcExecutableImage image, uint address)
    {
        int size = BinaryPrimitives.ReadInt32LittleEndian(image.ReadVirtual(address, 4));
        if (size is <= 0 or > 1024 || (size & 7) != 0)
        {
            throw new InvalidDataException("Invalid FFVII effect grid size.");
        }
        ReadOnlySpan<byte> header = image.ReadVirtual(address + 4 + (uint)size, 8);
        int faces = BinaryPrimitives.ReadUInt16LittleEndian(header[4..]);
        if (BinaryPrimitives.ReadUInt16LittleEndian(header) != 0 || faces is < 1 or > 128)
        {
            throw new InvalidDataException("Invalid FFVII effect grid topology.");
        }
        ImmutableArray<Vector3> vertices = ReadEffectPositions(image.ReadVirtual(address + 4, size));
        ReadOnlySpan<byte> records = image.ReadVirtual(address + 12 + (uint)size, faces * 20);
        ushort clut = BinaryPrimitives.ReadUInt16LittleEndian(records[10..]);
        ImmutableArray<Ff7BattleGridQuad>.Builder quads = ImmutableArray.CreateBuilder<Ff7BattleGridQuad>(faces);
        for (int face = 0; face < faces; face++)
        {
            ReadOnlySpan<byte> row = records.Slice(face * 20, 20);
            if (BinaryPrimitives.ReadUInt16LittleEndian(row[10..]) != clut)
            {
                throw new InvalidDataException("FFVII effect grid changed palette within a draw.");
            }
            quads.Add(new(Corner(row, 0), Corner(row, 1), Corner(row, 2), Corner(row, 3)));
        }
        return new(vertices, quads.MoveToImmutable(), (clut >> 6) - 480);

        Ff7BattleGridCorner Corner(ReadOnlySpan<byte> row, int corner)
        {
            int offset = BinaryPrimitives.ReadUInt16LittleEndian(row[(corner * 2)..]);
            if (offset >= size || (offset & 7) != 0)
            {
                throw new InvalidDataException("Invalid FFVII effect grid vertex offset.");
            }
            int uv = corner == 0 ? 8 : 10 + corner * 2;
            return new((ushort)(offset / 8), row[uv], row[uv + 1]);
        }
    }

    public static Ff7BattleVertexAnimation LoadBattleBioAnimation(Ff7Installation installation, PcPolygonModel mesh, bool area)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        return ReadVertexAnimation(image, mesh, area ? 0x8DF728u : 0x8E9B40u, area ? 15 : 16, area ? 746 : 326);
    }

    private static Ff7BattleVertexAnimation ReadVertexAnimation(Ff7PcExecutableImage image, PcPolygonModel mesh, uint table, int frames, int stride)
    {
        int bytesPerFrame = stride * 8;
        ReadOnlySpan<byte> addresses = image.ReadVirtual(table, frames * 4);
        uint first = BinaryPrimitives.ReadUInt32LittleEndian(addresses);
        for (int frame = 1; frame < frames; frame++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(addresses[(frame * 4)..]) != first + frame * bytesPerFrame)
            {
                throw new InvalidDataException("FFVII effect vertex frames do not match the selected animation.");
            }
        }
        return ReadSequentialVertexAnimation(image, mesh, first, frames, stride);
    }

    private static Ff7BattleVertexAnimation ReadSequentialVertexAnimation(Ff7PcExecutableImage image, PcPolygonModel mesh, uint first, int frames, int stride)
    {
        int bytesPerFrame = stride * 8;
        int count = mesh.Vertices.Count;
        if (mesh.Normals.Count != stride || mesh.Raw.Length < count * 4)
        {
            throw new InvalidDataException("FFVII effect model does not match the selected vertex animation.");
        }
        // Texture seams split model vertices. The trailing index table maps them back to the source vertices.
        ReadOnlySpan<byte> remap = mesh.Raw.Span[^(count * 4)..];
        ImmutableArray<int>.Builder indices = ImmutableArray.CreateBuilder<int>(count);
        for (int vertex = 0; vertex < count; vertex++)
        {
            int index = BinaryPrimitives.ReadInt32LittleEndian(remap[(vertex * 4)..]);
            if ((uint)index >= stride)
            {
                throw new InvalidDataException("FFVII effect model has an invalid animated vertex index.");
            }
            indices.Add(index);
        }
        return new(ReadEffectPositions(image.ReadVirtual(first, frames * bytesPerFrame)), indices.MoveToImmutable(), stride, frames);
    }

    private static ImmutableArray<Vector3> ReadEffectPositions(ReadOnlySpan<byte> source)
    {
        ImmutableArray<Vector3>.Builder vertices = ImmutableArray.CreateBuilder<Vector3>(source.Length / 8);
        for (int offset = 0; offset < source.Length; offset += 8)
        {
            ReadOnlySpan<byte> point = source[offset..];
            vertices.Add(new(BinaryPrimitives.ReadInt16LittleEndian(point), BinaryPrimitives.ReadInt16LittleEndian(point[2..]), BinaryPrimitives.ReadInt16LittleEndian(point[4..])));
        }
        return vertices.MoveToImmutable();
    }
}
