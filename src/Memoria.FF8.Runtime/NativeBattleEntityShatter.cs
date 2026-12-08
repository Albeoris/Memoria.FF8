using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleEntityShatter(
    [property: JsonRequired] byte Model, [property: JsonRequired] short Scale, [property: JsonRequired] short Turn,
    [property: JsonRequired] int WholeTicks, [property: JsonRequired] ushort? Sound, [property: JsonRequired] ushort? BreakSound,
    [property: JsonRequired] int Speed, [property: JsonRequired] int SpeedRandom, [property: JsonRequired] int Rise,
    [property: JsonRequired] int Gravity, [property: JsonRequired] int Spin, [property: JsonRequired] int Life, [property: JsonRequired] int FadeAfter,
    [property: JsonRequired] byte BurstModel, [property: JsonRequired] short BurstScale, [property: JsonRequired] int BurstTicks)
{
    public void Validate()
    {
        if (Model > 10 || BurstModel > 10 || Scale < 0 || BurstScale < 0 || WholeTicks is < 0 or > 60 || BurstTicks is < 0 or > 60 ||
            Speed is < 0 or > 2000 || SpeedRandom is < 0 or > 2000 || Rise is < -2000 or > 2000 || Gravity is < -200 or > 200 ||
            Spin is < 0 or > 4096 || Life is < 1 or > 120 || FadeAfter is < 0 or > 120)
        {
            throw new InvalidDataException("Entity shatter exceeds its resident model or motion limits.");
        }
    }
}

public sealed class NativeBattleShatterProgram
{
    internal readonly record struct Fragment(NativeBattleStaticMeshResource Mesh, NativeBattleVector Center);

    internal NativeBattleEntityShatter Settings { get; }
    internal NativeBattleStaticMeshResource Whole { get; }
    internal NativeBattleStaticMeshResource? Burst { get; }
    internal ImmutableArray<Fragment> Fragments { get; }

    private NativeBattleShatterProgram(NativeBattleEntityShatter settings, NativeBattleStaticMeshResource whole, NativeBattleStaticMeshResource? burst, ImmutableArray<Fragment> fragments)
    {
        Settings = settings;
        Whole = whole;
        Burst = burst;
        Fragments = fragments;
    }

    public static NativeBattleShatterProgram Prepare(NativeBattleEntityShatter settings, NativeBattleStaticMeshResource whole, NativeBattleStaticMeshResource? burst)
    {
        settings.Validate();
        if (whole.Id != settings.Model || (settings.BurstTicks != 0 && burst?.Id != settings.BurstModel))
        {
            throw new InvalidDataException("Entity shatter models do not match their selected resident meshes.");
        }
        ReadOnlySpan<byte> original = whole.Bytes.AsSpan();
        if (original.Length < 8)
        {
            throw new InvalidDataException("Entity shatter requires a bounded resident mesh header.");
        }
        int vertexCount = BinaryPrimitives.ReadInt32LittleEndian(original[4..]);
        int cursor = BinaryPrimitives.ReadInt32LittleEndian(original);
        if (vertexCount is < 1 or > 4096 || cursor != 8 + 8 * vertexCount || cursor > original.Length - 32)
        {
            throw new InvalidDataException("Entity shatter mesh has an invalid vertex directory.");
        }
        ReadOnlySpan<int> strides = [12, 12, 20, 24, 20, 24, 28, 36];
        var fragments = ImmutableArray.CreateBuilder<Fragment>();
        for (int kind = 0; kind < strides.Length; kind++)
        {
            if (cursor > original.Length - 4)
            {
                throw new InvalidDataException("Entity shatter mesh has an incomplete primitive directory.");
            }
            int count = BinaryPrimitives.ReadInt32LittleEndian(original[cursor..]);
            cursor += 4;
            int width = strides[kind];
            if (count < 0 || count > (original.Length - cursor) / width)
            {
                throw new InvalidDataException("Entity shatter mesh has an invalid primitive group.");
            }
            int corners = 3 + (kind & 1);
            for (int polygon = 0; polygon < count && fragments.Count < 64; polygon++)
            {
                ReadOnlySpan<byte> face = original.Slice(cursor + polygon * width, width);
                fragments.Add(SplitFace(whole, vertexCount, kind, corners, face));
            }
            cursor += count * width;
        }
        if (fragments.Count == 0 || cursor != original.Length)
        {
            throw new InvalidDataException("Entity shatter requires a complete resident model with polygons.");
        }
        return new(settings, whole, burst, fragments.ToImmutable());
    }

    private static Fragment SplitFace(NativeBattleStaticMeshResource mesh, int vertexCount, int group, int corners, ReadOnlySpan<byte> face)
    {
        Span<NativeBattleVector> vertices = stackalloc NativeBattleVector[4];
        int x = 0, y = 0, z = 0;
        for (int i = 0; i < corners; i++)
        {
            int wordOffset = BinaryPrimitives.ReadUInt16LittleEndian(face[(4 + i * 2)..]);
            if ((wordOffset & 1) != 0 || wordOffset / 2 >= vertexCount)
            {
                throw new InvalidDataException("Entity shatter polygon refers outside its resident mesh vertices.");
            }
            ReadOnlySpan<byte> vertex = mesh.Bytes.AsSpan().Slice(8 + wordOffset * 4, 8);
            vertices[i] = new(BinaryPrimitives.ReadInt16LittleEndian(vertex), BinaryPrimitives.ReadInt16LittleEndian(vertex[2..]), BinaryPrimitives.ReadInt16LittleEndian(vertex[4..]));
            x += vertices[i].X;
            y += vertices[i].Y;
            z += vertices[i].Z;
        }
        NativeBattleVector center = new((short)(x / corners), (short)(y / corners), (short)(z / corners));
        int directory = 8 + corners * 8;
        byte[] part = new byte[directory + 32 + face.Length];
        Span<byte> bytes = part;
        BinaryPrimitives.WriteInt32LittleEndian(bytes, directory);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[4..], corners);
        for (int i = 0; i < corners; i++)
        {
            Span<byte> vertex = bytes.Slice(8 + i * 8, 8);
            BinaryPrimitives.WriteInt16LittleEndian(vertex, unchecked((short)(vertices[i].X - center.X)));
            BinaryPrimitives.WriteInt16LittleEndian(vertex[2..], unchecked((short)(vertices[i].Y - center.Y)));
            BinaryPrimitives.WriteInt16LittleEndian(vertex[4..], unchecked((short)(vertices[i].Z - center.Z)));
        }
        int record = directory + 4 * (group + 1);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[(record - 4)..], 1);
        face.CopyTo(bytes[record..]);
        for (int i = 0; i < corners; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes[(record + 4 + 2 * i)..], (ushort)(2 * i));
        }
        return new(new(mesh.Id, mesh.Address, [.. part]), center);
    }
}
