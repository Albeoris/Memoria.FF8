using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.Unity.Formats;

public readonly record struct UnitySubmeshRange(int Offset, int Count, int FirstVertex, int VertexCount, UnityBounds Bounds);
public readonly record struct UnityVertexChannel(int Stream, int Offset, int Components);

public readonly record struct UnityBoneWeight(Vector4 Weights, int A, int B, int C, int D)
{
    internal Vector3 Skin(Vector3 point, Matrix4x4[] matrices)
    {
        Vector3 result = Vector3.Zero;
        if (Weights.X != 0)
        {
            result += Vector3.Transform(point, matrices[A]) * Weights.X;
        }
        if (Weights.Y != 0)
        {
            result += Vector3.Transform(point, matrices[B]) * Weights.Y;
        }
        if (Weights.Z != 0)
        {
            result += Vector3.Transform(point, matrices[C]) * Weights.Z;
        }
        if (Weights.W != 0)
        {
            result += Vector3.Transform(point, matrices[D]) * Weights.W;
        }
        return result;
    }
}

/// <summary>Unity 5.2 uncompressed, indexed triangle geometry in mesh-local coordinates.</summary>
public sealed class UnityMesh
{
    public string Name { get; }
    public bool IsReadable { get; }
    public bool KeepVertices { get; }
    public bool KeepIndices { get; }
    public int UsageFlags { get; }
    public uint EnabledChannels { get; }
    public uint RootBoneNameHash { get; }
    public IReadOnlyList<uint> BoneNameHashes { get; }
    public UnityBounds Bounds { get; }
    public IReadOnlyList<UnitySubmeshRange> Ranges { get; }
    public IReadOnlyList<UnityVertexChannel> Channels { get; }
    public Vector3[] Vertices { get; }
    public Vector3[] Normals { get; }
    public Vector4[] Tangents { get; }
    public Vector2[] Uvs { get; }
    public Vector2[] SecondaryUvs { get; }
    public IReadOnlyList<int[]> Submeshes { get; }
    public IReadOnlyList<Matrix4x4> BindPoses { get; }
    public IReadOnlyList<UnityBoneWeight> BoneWeights { get; }

    public static UnityMesh Read(UnityArchive archive, UnityObject asset)
    {
        return new UnityMesh(UnityModelData.Open(archive, asset, 43));
    }

    public static UnityMesh Parse(byte[] data)
    {
        return new UnityMesh(UnityModelData.Reader(data));
    }

    private UnityMesh(UnityReader reader)
    {
        Name = reader.AlignedString();
        UnitySubmeshRange[] ranges = new UnitySubmeshRange[reader.Count(44)];
        for (int i = 0; i < ranges.Length; i++)
        {
            int offset = reader.Int32();
            int count = reader.Int32();
            if (reader.Int32() != 0)
            {
                throw new NotSupportedException("Expected a triangle-list mesh.");
            }

            ranges[i] = new UnitySubmeshRange(offset, count, reader.Int32(), reader.Int32(), UnityBounds.Read(reader));
        }
        Ranges = ranges;

        for (int i = 0; i < 4; i++)
        {
            if (reader.Int32() != 0)
            {
                throw new NotSupportedException("Unity blend shapes are not supported.");
            }
        }

        Matrix4x4[] poses = new Matrix4x4[reader.Count(64)];
        for (int i = 0; i < poses.Length; i++)
        {
            Matrix4x4 source = new(
                reader.Number(), reader.Number(), reader.Number(), reader.Number(),
                reader.Number(), reader.Number(), reader.Number(), reader.Number(),
                reader.Number(), reader.Number(), reader.Number(), reader.Number(),
                reader.Number(), reader.Number(), reader.Number(), reader.Number());
            poses[i] = Matrix4x4.Transpose(source);
        }
        BindPoses = poses;

        uint[] hashes = new uint[reader.Count(4)];
        if (hashes.Length != poses.Length)
        {
            throw new InvalidDataException("Unity bind poses and bone name tables disagree.");
        }
        for (int i = 0; i < hashes.Length; i++)
        {
            hashes[i] = (uint)reader.Int32();
        }
        BoneNameHashes = hashes;
        RootBoneNameHash = (uint)reader.Int32();
        if (reader.Byte() != 0)
        {
            throw new NotSupportedException("Compressed Unity mesh data is not supported.");
        }

        IsReadable = reader.Byte() != 0;
        KeepVertices = reader.Byte() != 0;
        KeepIndices = reader.Byte() != 0;
        byte[] indexData = reader.Bytes(reader.Int32());
        reader.Align();
        UnityBoneWeight[] weights = new UnityBoneWeight[reader.Count(32)];
        for (int i = 0; i < weights.Length; i++)
        {
            Vector4 w = new(reader.Number(), reader.Number(), reader.Number(), reader.Number());
            int a = ReadBone(reader, w.X, poses.Length);
            int b = ReadBone(reader, w.Y, poses.Length);
            int c = ReadBone(reader, w.Z, poses.Length);
            int d = ReadBone(reader, w.W, poses.Length);
            weights[i] = new UnityBoneWeight(w, a, b, c, d);
        }
        BoneWeights = weights;

        EnabledChannels = (uint)reader.Int32();
        int vertexCount = reader.Int32();
        if (vertexCount < 1 || (weights.Length > 0 && weights.Length != vertexCount))
        {
            throw new InvalidDataException("Invalid Unity mesh vertex or skin count.");
        }

        UnityVertexChannel[] channels = ReadChannels(reader, EnabledChannels);
        Channels = channels;
        byte[] bytes = reader.Bytes(reader.Int32());
        reader.Align();
        ReadUncompressedTrailer(reader);
        Bounds = UnityBounds.Read(reader);
        UsageFlags = reader.Int32();
        if (reader.Int32() != 0 || reader.Int32() != 0)
        {
            throw new NotSupportedException("Baked Unity collision meshes are not supported.");
        }
        reader.Finish();
        int[] strides = new int[256];
        foreach (UnityVertexChannel channel in channels)
        {
            if (channel.Components > 0)
            {
                strides[channel.Stream] = Math.Max(strides[channel.Stream], channel.Offset + channel.Components * 4);
            }
        }

        // Every stream begins at a 16-byte boundary relative to the vertex payload.
        int[] offsets = new int[strides.Length];
        long position = 0;
        for (int i = 0; i < strides.Length; i++)
        {
            if (strides[i] == 0)
            {
                continue;
            }

            position = (position + 15) & ~15L;
            offsets[i] = (int)position;
            position += (long)strides[i] * vertexCount;
            if (position > bytes.Length)
            {
                throw new InvalidDataException("Truncated Unity vertex stream.");
            }
        }

        if (position != bytes.Length)
        {
            throw new InvalidDataException("Unexpected trailing data in Unity vertex stream.");
        }

        Vertices = new Vector3[vertexCount];
        Normals = new Vector3[vertexCount];
        Tangents = channels.Length > 7 && channels[7].Components == 4 ? new Vector4[vertexCount] : [];
        Uvs = channels[3].Components >= 2 ? new Vector2[vertexCount] : [];
        SecondaryUvs = channels.Length > 4 && channels[4].Components >= 2 ? new Vector2[vertexCount] : [];
        for (int i = 0; i < vertexCount; i++)
        {
            Vertices[i] = ReadVector(channels[0], i);
            Normals[i] = ReadVector(channels[1], i);
            if (Tangents.Length != 0)
            {
                UnityVertexChannel tangent = channels[7];
                int offset = ChannelOffset(tangent, i);
                float w = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(offset + 12));
                if (!float.IsFinite(w))
                {
                    throw new InvalidDataException("Invalid Unity tangent channel value.");
                }
                Tangents[i] = new Vector4(ReadVector(tangent, i), w);
            }
            if (Uvs.Length != 0)
            {
                Vector3 uv = ReadVector(channels[3], i);
                Uvs[i] = new Vector2(uv.X, uv.Y);
            }
            if (SecondaryUvs.Length != 0)
            {
                Vector3 uv = ReadVector(channels[4], i);
                SecondaryUvs[i] = new Vector2(uv.X, uv.Y);
            }
        }

        Submeshes = ReadIndices(ranges, indexData, vertexCount);

        int ChannelOffset(UnityVertexChannel channel, int i)
        {
            return offsets[channel.Stream] + i * strides[channel.Stream] + channel.Offset;
        }

        Vector3 ReadVector(UnityVertexChannel channel, int i)
        {
            int offset = ChannelOffset(channel, i);
            float x = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(offset));
            float y = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(offset + 4));
            float z = channel.Components > 2 ? BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(offset + 8)) : 0;
            if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z))
            {
                throw new InvalidDataException("Invalid Unity vertex channel value.");
            }

            return new Vector3(x, y, z);
        }
    }

    private static int ReadBone(UnityReader reader, float weight, int count)
    {
        int index = reader.Int32();
        if (weight < 0 || weight > 1 || (weight > 0 && (uint)index >= count))
        {
            throw new InvalidDataException("Invalid Unity bone influence.");
        }

        return index;
    }

    private static void ReadUncompressedTrailer(UnityReader reader)
    {
        // Even uncompressed meshes carry ten empty packed vectors. Five include a floating-point range and start.
        for (int i = 0; i < 10; i++)
        {
            int count = reader.Int32();
            if (i is 0 or 1 or 2 or 3 or 7)
            {
                reader.Number();
                reader.Number();
            }
            if (count != 0 || reader.Int32() != 0 || reader.Byte() != 0)
            {
                throw new NotSupportedException("Unexpected packed data in an uncompressed Unity mesh.");
            }
            reader.Align();
        }
        if (reader.Int32() != 0)
        {
            throw new NotSupportedException("Unexpected packed UV channels in an uncompressed Unity mesh.");
        }
    }

    private static UnityVertexChannel[] ReadChannels(UnityReader reader, uint enabled)
    {
        int count = reader.Count(4);
        if (count > 8)
        {
            throw new NotSupportedException("Unexpected Unity vertex channel layout.");
        }
        UnityVertexChannel[] channels = new UnityVertexChannel[count];
        uint mask = 0;
        for (int i = 0; i < channels.Length; i++)
        {
            int stream = reader.Byte();
            int offset = reader.Byte();
            int format = reader.Byte();
            int components = reader.Byte();
            if (components > 4 || (components != 0 && format != 0))
            {
                throw new NotSupportedException("Expected float32 Unity vertex channels.");
            }

            if (components != 0)
            {
                foreach (UnityVertexChannel previous in channels.AsSpan(0, i))
                {
                    if (previous.Stream == stream && previous.Components > 0 && offset < previous.Offset + previous.Components * 4 && previous.Offset < offset + components * 4)
                    {
                        throw new InvalidDataException("Overlapping Unity vertex channels.");
                    }
                }
                mask |= 1u << i;
            }
            channels[i] = new UnityVertexChannel(stream, offset, components);
        }

        if (mask != enabled)
        {
            throw new InvalidDataException("Unity vertex channel mask does not match the streams.");
        }
        if ((mask & ~0x9bu) != 0)
        {
            throw new NotSupportedException("Unexpected Unity vertex attributes.");
        }
        if (channels.Length < 4 || channels[0].Components != 3 || channels[1].Components != 3)
        {
            throw new InvalidDataException("Invalid position or normal channel.");
        }
        if (channels[3].Components is not (0 or 2) || channels.Length > 4 && channels[4].Components is not (0 or 2) || channels.Length > 7 && channels[7].Components is not (0 or 4))
        {
            throw new NotSupportedException("Expected two-component Unity UVs and four-component tangents.");
        }

        return channels;
    }

    private static int[][] ReadIndices(UnitySubmeshRange[] ranges, byte[] bytes, int vertexCount)
    {
        // Validate physical coverage independently of the order of the material slots.
        int next = 0;
        foreach (UnitySubmeshRange range in ranges.OrderBy(range => range.Offset))
        {
            if (range.Offset != next || (uint)range.Count > (bytes.Length - next) / 2 || range.Count % 3 != 0)
            {
                throw new InvalidDataException("Invalid Unity submesh index range.");
            }
            next += range.Count * 2;
        }
        if (next != bytes.Length)
        {
            throw new InvalidDataException("Unexpected Unity index buffer length.");
        }

        int[][] parts = new int[ranges.Length][];
        for (int i = 0; i < ranges.Length; i++)
        {
            UnitySubmeshRange range = ranges[i];
            if (range.FirstVertex < 0 || range.VertexCount < 0 || range.FirstVertex > vertexCount - range.VertexCount)
            {
                throw new InvalidDataException("Invalid Unity submesh vertex range.");
            }
            int[] indices = new int[range.Count];
            for (int j = 0; j < indices.Length; j++)
            {
                int index = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(range.Offset + j * 2));
                if ((uint)(index - range.FirstVertex) >= range.VertexCount)
                {
                    throw new InvalidDataException("Unity mesh index outside its submesh vertex range.");
                }

                indices[j] = index;
            }
            parts[i] = indices;
        }

        return parts;
    }
}
