using System.Numerics;
using System.Security.Cryptography;
using Albeoris.Games.FF8.Imaging;
using Albeoris.Games.FF8.Imaging.Tim;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public readonly record struct WorldSpawn(int X, int Z, short NativeHeight, ushort Unknown);
public readonly record struct WorldGround(float Height, WorldTriangle Triangle, int Segment);
public readonly record struct WorldSky(Vector3 Position, Rgba32 Top, Rgba32 Center, Rgba32 Bottom, int Radius = 0)
{
    public bool NativeStarsEnabled { get; init; }
}
public sealed record WorldTriangle(Vector3 A, Vector3 B, Vector3 C, Vector2 UvA, Vector2 UvB, Vector2 UvC, byte TexturePage, byte Palette, byte GroundType, byte TextureFlags, byte VertexFlags)
{
    public int NativeBlockIndex { get; init; }
    public int NativePolygonIndex { get; init; }
    public Vector3 NormalA { get; init; }
    public Vector3 NormalB { get; init; }
    public Vector3 NormalC { get; init; }
    public bool Walkable => (VertexFlags & 0x80) != 0;
    public bool Forest => GroundType <= 5;
    public bool Road => (TextureFlags & 0x20) != 0;
    public bool Water => (TextureFlags & 0x40) != 0;
    public bool Transparent => (TextureFlags & 0x10) != 0;
    public bool FieldEntrance => (TextureFlags & 8) != 0;
}

public sealed record WorldSegment(int MapId, int SourceId, uint GroupId, IReadOnlyList<WorldTriangle> Triangles);

/// <summary>Reads selected original world segments. Coordinates use centered native X/Z and upward elevation.</summary>
public sealed partial class WorldAssets : IDisposable
{
    public const int SegmentBytes = 0x9000;
    public const int SegmentUnits = 8192;
    public const int Columns = 32;
    public const int Rows = 24;
    private readonly IResourceSource? ownedSource;
    private Stream? terrain;
    private readonly byte[] wmset;
    private readonly int[] sections;
    private readonly WorldMapLocations mapLocations;
    // A render visits a 9-by-9 window. Keep a full 9-by-32 latitude band
    // and room for its next row so turns across the map seam reuse terrain.
    internal const int MaximumLoadedSegments = 10 * Columns;
    private readonly object terrainGate = new();
    private readonly Dictionary<(int MapId, int SourceId), LinkedListNode<DecodedWorldTerrain>> segments = [];
    private readonly LinkedList<DecodedWorldTerrain> recentSegments = new();
    private byte[]? segmentBuffer;
    private readonly Dictionary<(int, int), PixelImage> textures = [];
    private readonly Dictionary<(int, int), AssetHandle<TextureValue>> textureHandles = [];
    private readonly Dictionary<int, (TimImage Tim, TextureSourceAddress? Alias)> terrainTextureSources = [];
    private readonly ResourceService resources;
    private readonly ResourceKey worldSettingsKey;
    private readonly AssetTextureScope textureScope;
    private readonly IModelOverrideSource? modelOverrides;
    private readonly string? nativeSourceFieldName;
    private AssetHandle<TextureValue>? roadHandle;
    private bool roadsPrepared;
    private byte[]? texl;
    private PixelImage? roads;
    private readonly Dictionary<byte, FieldModel> worldCharacterModels = [];
    private WorldFieldEntryReader? fieldEntries;
    private WorldFieldEntryReader? worldEvents;

    public WorldAssets(string gameDirectory, ResourceService? resources = null, IModelOverrideSource? modelOverrides = null, string? nativeSourceFieldName = null)
    {
        if (resources is null)
        {
            IResourceSource source = GameDataSourceFactory.Open(gameDirectory);
            ownedSource = source;
            resources = new ResourceService(source);
        }
        this.resources = resources;
        vibrationProfiles = new VibrationProfileResource(resources);
        worldSettingsKey = NativeResourceNames.WorldSettings(resources.ResourceLanguage);
        this.modelOverrides = modelOverrides;
        this.nativeSourceFieldName = nativeSourceFieldName;
        textureScope = new AssetTextureScope(resources);
        try
        {
            // Archive providers can materialize the whole WMX when opened. Keep that
            // snapshot for the random segment reads made over this world's lifetime.
            terrain = resources.Get(new ResourceKey("world/wmx.obj")).OpenRead();
            if (!terrain.CanSeek || terrain.Length != 835L * SegmentBytes)
            {
                throw new InvalidDataException("Unexpected WMX segment count.");
            }
            wmset = resources.Read(worldSettingsKey);
            sections = WorldAssetReader.ReadSections(wmset);
            mapLocations = new WorldMapLocations(wmset);
            Spawns = WorldAssetReader.ReadSpawns(wmset, sections);
            Skies = WorldAssetReader.InnerPointers(wmset, sections[32]).Select(pointer => WorldAssetReader.ReadSky(wmset, sections[32] + pointer)).ToArray();
        }
        catch
        {
            terrain?.Dispose();
            textureScope.Dispose();
            ownedSource?.Dispose();
            throw;
        }
    }

    public IReadOnlyList<WorldSpawn> Spawns { get; }
    public bool UsesRemasteredRuntime => resources.GetSource<IGameRuntimeSource>()?.NativeRuntimeProfile?.ExecutableHash == NativeFieldRuntimeProfile.RemasteredEnImageHash;
    public IReadOnlyList<WorldSky> Skies { get; }
    public int LoadedSegmentCount
    {
        get
        {
            lock (terrainGate)
            {
                return segments.Count;
            }
        }
    }
    public int LoadedTextureCount => textures.Count;
    public FieldModel Squall => GetFootModel(0);
    public WorldFieldEntryReader FieldEntries => fieldEntries ??= ReadFieldEntries();
    public WorldFieldEntryReader WorldEvents => worldEvents ??= FieldEntries.ReadWorldEvents(wmset.AsSpan(sections[36], sections[37] - sections[36]));
    public string AllocationProgramSha256 => Convert.ToHexString(SHA256.HashData(wmset));

    public WorldFieldSelection? SelectWorldCallback(WorldFieldSelectionInput input, byte terrainTextureFlags, Func<ushort, bool> nearAllocatedShape, NativeWorldEventFlags savedWorldFlags116, Func<ushort, ushort, bool?>? evaluateRuntimePredicate = null)
    {
        //53FAC0 returns immediately after a54D7E0 packet, before consulting545EA0.
        return WorldEvents.SelectWorldEvent(input, nearAllocatedShape, savedWorldFlags116, evaluateRuntimePredicate) ?? FieldEntries.Select(input, terrainTextureFlags, evaluateRuntimePredicate);
    }

    public FieldModel GetFootModel(byte entityType)
    {
        //546E10 maps foot entity identity to the stored character shape.
        if (!NativeWorldEntityTypes.IsOrdinaryFoot(entityType))
        {
            throw new NotSupportedException($"Native foot entity type {entityType} has no implemented original model path.");
        }
        return GetWorldCharacterModel(NativeGardenEntityShape(entityType));
    }

    public FieldModel GetMountedChocoboRiderModel(byte entityType)
    {
        const int mountedClipCount = 8;
        FieldModel rider = GetFootModel(entityType);
        if (rider.Animations.Count >= mountedClipCount)
        {
            return rider;
        }

        // Some native riders have only the on-foot clips in chara.one.
        // Complete the mounted clip bank from the original compatible world rig.
        FieldModel source = GetFootModel(0);
        if (source.Animations.Count < mountedClipCount || !rider.Bones.Select(bone => bone.Parent).SequenceEqual(source.Bones.Select(bone => bone.Parent)))
        {
            throw new NotSupportedException("Mounted Chocobo requires a rider model with mounted clips or a compatible original world rig.");
        }
        return rider with { Animations = rider.Animations.Concat(source.Animations.Skip(rider.Animations.Count).Take(mountedClipCount - rider.Animations.Count)).ToArray() };
    }

    public FieldModel GetChocoboModel(bool companion = false)
    {
        return GetWorldCharacterModel(companion ? (byte)3 : (byte)2);
    }

    private FieldModel GetWorldCharacterModel(byte shape)
    {
        if (!worldCharacterModels.TryGetValue(shape, out FieldModel? model))
        {
            model = WorldAssetReader.ReadWorldCharacter(Read("chara.one"), shape);
            model = model with { Textures = textureScope.RegisterList(new ResourceKey("world/chara.one"), model.Textures, "classic-model", $"model/{shape}/texture") };
            worldCharacterModels.Add(shape, model);
        }
        return modelOverrides?.Apply($"world/{shape}", model) ?? model;
    }

    public short GetNativeMapLocationId(int x, int rawZ) => mapLocations.GetPlaceId(x, rawZ);

    private WorldFieldEntryReader ReadFieldEntries()
    {
        return WorldFieldEntryReader.Read(wmset.AsSpan(sections[7], sections[8] - sections[7]), resources.Read(new ResourceKey("main/wm2field.tbl")));
    }

    public static int SegmentAt(float x, float z)
    {
        int column = (int)MathF.Floor((Wrap(x, Columns * SegmentUnits) + 131072) / SegmentUnits);
        int row = (int)MathF.Floor((Wrap(z, Rows * SegmentUnits) + 98304) / SegmentUnits);
        return row * Columns + column;
    }

    public static float Wrap(float coordinate, int span)
    {
        return coordinate - MathF.Floor((coordinate + span / 2f) / span) * span;
    }

    public WorldSegment GetSegment(int mapId, IReadOnlyDictionary<int, int>? replacements = null)
    {
        return GetDecodedSegment(mapId, replacements).Segment;
    }

    private DecodedWorldTerrain GetDecodedSegment(int mapId, IReadOnlyDictionary<int, int>? replacements)
    {
        ObjectDisposedException.ThrowIf(terrain is null, this);
        ArgumentOutOfRangeException.ThrowIfNegative(mapId);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(mapId, Columns * Rows);
        return GetDecodedSegment(mapId, replacements?.GetValueOrDefault(mapId, mapId) ?? mapId);
    }

    private DecodedWorldTerrain GetDecodedSegment(int mapId, int sourceId)
    {
        lock (terrainGate)
        {
            Stream source = terrain ?? throw new ObjectDisposedException(nameof(WorldAssets));
            if (segments.TryGetValue((mapId, sourceId), out LinkedListNode<DecodedWorldTerrain>? node))
            {
                if (!ReferenceEquals(node, recentSegments.Last))
                {
                    recentSegments.Remove(node);
                    recentSegments.AddLast(node);
                }
                return node.Value;
            }

            ArgumentOutOfRangeException.ThrowIfNegative(sourceId);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(sourceId, 835);
            source.Seek((long)sourceId * SegmentBytes, SeekOrigin.Begin);
            segmentBuffer ??= new byte[SegmentBytes];
            source.ReadExactly(segmentBuffer);
            DecodedWorldTerrain decoded = WorldAssetReader.ReadSegment(segmentBuffer, mapId, sourceId);
            if (segments.Count == MaximumLoadedSegments)
            {
                WorldSegment oldest = recentSegments.First!.Value.Segment;
                segments.Remove((oldest.MapId, oldest.SourceId));
                recentSegments.RemoveFirst();
            }
            segments.Add((mapId, sourceId), recentSegments.AddLast(decoded));
            return decoded;
        }
    }

    public WorldGround? FindGround(float x, float z, IReadOnlyDictionary<int, int>? replacements = null, float? nearHeight = null)
    {
        x = Wrap(x, Columns * SegmentUnits);
        z = Wrap(z, Rows * SegmentUnits);
        int mapId = SegmentAt(x, z);
        WorldGround? result = null;
        foreach (WorldTriangle triangle in GetSegment(mapId, replacements).Triangles)
        {
            if (!WorldAssetReader.TryHeight(triangle, x, z, out float height))
            {
                continue;
            }
            if (result is null || (nearHeight.HasValue ? MathF.Abs(height - nearHeight.Value) < MathF.Abs(result.Value.Height - nearHeight.Value) : height > result.Value.Height))
            {
                result = new WorldGround(height, triangle, mapId);
            }
        }
        return result;
    }

    public WorldGround? FindNativeGround(int x, int z, IReadOnlyDictionary<int, int>? replacements = null, int? previousHeight = null, int entityType = 0, byte? previousGroundType = null)
    {
        x = (int)Wrap(x, Columns * SegmentUnits);
        z = (int)Wrap(z, Rows * SegmentUnits);
        int mapId = SegmentAt(x, z);
        WorldGround? selected = null;
        foreach (WorldTriangle triangle in GetSegment(mapId, replacements).Triangles)
        {
            byte permission = NativeWorldEntityTypes.IsOrdinaryFoot(entityType) || NativeCarWorldRuntimeState.IsSupportedEntity(entityType) ? Memoria.FF8.Runtime.NativeWorldTerrain.PermissionMask(entityType) : throw new NotSupportedException("Original advisory world terrain selection for this entity is unrepresented.");
            if ((triangle.VertexFlags & permission) == 0 || !WorldAssetReader.TryNativeHeight(triangle, x, z, out int height) || previousHeight.HasValue && !triangle.Forest && previousGroundType is not <= 5 && Math.Abs(height - previousHeight.Value) >= 200)
            {
                continue;
            }
            WorldGround next = new(height, triangle, mapId);
            if (!NativeCarWorldRuntimeState.IsSupportedEntity(entityType))
            {
                return next;
            }
            if (selected is WorldGround prior && (prior.Height != height || prior.Triangle.GroundType != triangle.GroundType || prior.Triangle.FieldEntrance != triangle.FieldEntrance))
            {
                throw new NotSupportedException("Native car ground selection requires unrepresented polygon-cache precedence at overlapping accepted surfaces.");
            }
            selected ??= next;
        }
        return selected;
    }

    public PixelImage GetTexture(WorldTriangle triangle, ushort replacementMask = 0, NativeWorldTextureAnimationState? animation = null)
    {
        if (triangle.Road)
        {
            if (!roadsPrepared)
            {
                roads = CreateRoadAtlas();
                roadsPrepared = true;
            }
            return roadHandle?.Value.Image ?? roads!;
        }
        if (triangle.Water)
        {
            return ReadWaterTexture((triangle.TexturePage << 4) | triangle.Palette, animation);
        }
        int sourcePage = SelectTerrainTexturePage(triangle.TexturePage, replacementMask);
        if (!textures.TryGetValue((sourcePage, triangle.Palette), out PixelImage? image))
        {
            if (!terrainTextureSources.TryGetValue(sourcePage, out var source))
            {
                texl ??= Read("texl.obj");
                TimImage page = WorldAssetReader.ReadTim(texl, sourcePage * 0x12800).Image;
                source = (page, ReadTerrainTextureAlias(triangle.TexturePage, page, replacementMask));
                terrainTextureSources.Add(sourcePage, source);
            }
            TimImage tim = source.Tim;
            image = tim.Decode(triangle.Palette);
            AssetHandle<TextureValue>? handle = textureScope.Register(new TextureKey(new ResourceKey("world/texl.obj"), $"texl/{sourcePage}", triangle.Palette), image, "classic-world-texl", new TextureSourceRegion(tim.X, tim.Y, tim.PixelMode == TimPixelMode.Indexed4 ? 4 : 8), tim.Decode, tim.Palettes.Count, nativeAlias: source.Alias);
            if (handle is not null)
            {
                textureHandles.Add((sourcePage, triangle.Palette), handle);
            }
            textures.Add((sourcePage, triangle.Palette), image);
        }
        return textureHandles.TryGetValue((sourcePage, triangle.Palette), out AssetHandle<TextureValue>? current) ? current.Value.Image : image;
    }

    private PixelImage? CreateRoadAtlas()
    {
        return CreateSourceAtlas(38, null, "roads", "classic-world-road-region", 256, 256, out roadHandle);
    }

    private PixelImage? CreateSourceAtlas(int section, int[]? selected, string name, string layout, int width, int height, out AssetHandle<TextureValue>? handle)
    {
        int[] pointers = WorldAssetReader.InnerPointers(wmset, sections[section]);
        int[] members = selected ?? Enumerable.Range(0, pointers.Length).ToArray();
        List<TextureKey> dependencies = [];
        List<(int X, int Y)> positions = [];
        ResourceKey owner = worldSettingsKey;
        for (int index = 0; index < members.Length; index++)
        {
            int member = members[index];
            TimImage tim = WorldAssetReader.ReadTim(wmset, sections[section] + pointers[member]).Image;
            PixelImage decoded = tim.Decode();
            TextureKey key = new(owner, $"{name}/{member}");
            TextureSourceRegion region = new(tim.X, tim.Y, tim.PixelMode == TimPixelMode.Indexed4 ? 4 : 8);
            textureScope.Register(key, decoded, layout, region, palette => tim.Decode(palette), tim.Palettes.Count);
            dependencies.Add(key);
            positions.Add(selected is null ? ((tim.X - 832) * 4, tim.Y - 256) : (index % 4 * 64, index / 4 * 64));
        }
        handle = textureScope.RegisterAtlas(new TextureKey(owner, name + "-atlas"), dependencies, positions, width, height);
        return null;
    }

    private byte[] Read(string name)
    {
        return resources.Read(new ResourceKey("world/" + name));
    }

    public void Dispose()
    {
        lock (terrainGate)
        {
            Stream? terrainSource = terrain;
            terrain = null;
            recentSegments.Clear();
            segments.Clear();
            segmentBuffer = null;
            terrainSource?.Dispose();
        }
        textureScope.Dispose();
        ownedSource?.Dispose();
    }
}
