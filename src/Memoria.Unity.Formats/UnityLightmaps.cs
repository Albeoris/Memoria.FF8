using System.Numerics;

namespace Memoria.Unity.Formats;

public sealed record UnityEnlightenRenderer(UnityReference Renderer, Vector4 DynamicLightmapTransform, int SystemId, string InstanceHash);
public sealed record UnityEnlightenSystem(int RendererIndex, int RendererSize, int AtlasIndex, int OffsetX, int OffsetY, string InputHash, string RadiosityHash);
public sealed record UnityEnlightenAtlas(int Size, string AtlasHash);
public readonly record struct UnityEnlightenTerrain(int FirstSystem, int Columns, int Rows);
public sealed record UnityEnlightenMapping(IReadOnlyList<UnityEnlightenRenderer> Renderers, IReadOnlyList<UnityEnlightenSystem> Systems, IReadOnlyList<UnityEnlightenAtlas> Atlases, IReadOnlyList<UnityEnlightenTerrain> TerrainChunks);
public readonly record struct UnityLightmapData(UnityReference Texture, UnityReference Indirect);
public readonly record struct UnityGiSettings(float BounceScale, float IndirectOutputScale, float AlbedoBoost, float TemporalCoherenceThreshold, int EnvironmentLightingMode, bool BakedLightmaps, bool RealtimeLightmaps);
public sealed record UnityLightmapSettings(UnityEnlightenMapping Mapping, UnityReference Probes, IReadOnlyList<UnityLightmapData> Lightmaps, int Mode, UnityGiSettings GlobalIllumination, int RuntimeCpuUsage);

public readonly record struct UnityProbeIndices(int A, int B, int C, int D);
public readonly record struct UnityProbeTetrahedron(UnityProbeIndices Points, UnityProbeIndices Neighbors, Vector4 Row0, Vector4 Row1, Vector4 Row2);
public sealed record UnityProbeSet(string Hash, int Offset, int Size);
public sealed record UnityLightProbes(string Name, IReadOnlyList<UnityProbeTetrahedron> Tetrahedra, IReadOnlyList<Vector3> HullRays, IReadOnlyList<UnityProbeSet> Sets, IReadOnlyList<Vector3> Positions, IReadOnlyList<int> UnmappedIndices, IReadOnlyList<UnityAmbientProbe> BakedCoefficients);

public sealed partial class UnityArchive
{
    public UnityLightmapSettings ReadLightmapSettings(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 157);
        UnityEnlightenMapping mapping = new(
            ReadRecords(reader, 48, r => new UnityEnlightenRenderer(r.Pointer(), r.Point4(), r.Int32(), Convert.ToHexString(r.Bytes(16)))),
            ReadRecords(reader, 52, r => new UnityEnlightenSystem(r.Int32(), r.Int32(), r.Int32(), r.Int32(), r.Int32(), Convert.ToHexString(r.Bytes(16)), Convert.ToHexString(r.Bytes(16)))),
            ReadRecords(reader, 20, r => new UnityEnlightenAtlas(r.Int32(), Convert.ToHexString(r.Bytes(16)))),
            ReadRecords(reader, 12, r => new UnityEnlightenTerrain(r.Int32(), r.Int32(), r.Int32())));
        UnityReference probes = reader.Pointer();
        UnityLightmapData[] maps = ReadRecords(reader, 24, r => new UnityLightmapData(r.Pointer(), r.Pointer()));
        int mode = reader.Int32();
        UnityGiSettings gi = new(reader.Number(), reader.Number(), reader.Number(), reader.Number(), reader.Int32(), reader.Byte() != 0, AlignedFlag(reader));
        int cpuUsage = reader.Int32();
        reader.Finish();
        return new UnityLightmapSettings(mapping, probes, maps, mode, gi, cpuUsage);
    }

    public UnityLightProbes ReadLightProbes(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 258);
        string name = reader.AlignedString();
        UnityProbeTetrahedron[] tetrahedra = ReadRecords(reader, 80, r => new UnityProbeTetrahedron(Indices(r), Indices(r), r.Point4(), r.Point4(), r.Point4()));
        Vector3[] hull = ReadRecords(reader, 12, r => r.Point());
        UnityProbeSet[] sets = ReadRecords(reader, 24, r => new UnityProbeSet(Convert.ToHexString(r.Bytes(16)), r.Int32(), r.Int32()));
        Vector3[] positions = ReadRecords(reader, 12, r => r.Point());
        int[] indices = ReadRecords(reader, 4, r => r.Int32());
        UnityAmbientProbe[] probes = ReadRecords(reader, 108, ReadAmbientProbe);
        reader.Finish();
        return new UnityLightProbes(name, tetrahedra, hull, sets, positions, indices, probes);

        static UnityProbeIndices Indices(UnityReader r) => new(r.Int32(), r.Int32(), r.Int32(), r.Int32());
    }

    private static T[] ReadRecords<T>(UnityReader reader, int size, Func<UnityReader, T> read)
    {
        T[] items = new T[reader.Count(size)];
        for (int i = 0; i < items.Length; i++)
        {
            items[i] = read(reader);
        }
        return items;
    }
}
