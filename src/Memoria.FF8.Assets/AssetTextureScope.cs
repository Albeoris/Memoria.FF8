using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using System.Collections;
using System.Numerics;

namespace Memoria.FF8.Assets;

/// <summary>Connects decoded source assets to the common texture lifecycle, before native packing.</summary>
internal sealed class AssetTextureScope(ResourceService? resources, bool measure = false, IReadOnlyDictionary<TextureKey, ResourceService.PreparedTexture>? prepared = null) : IDisposable
{
    private readonly HashSet<TextureKey> keys = [];
    private readonly Dictionary<TextureKey, (PixelImage Original, AssetHandle<TextureValue> Handle)>? measured = measure ? [] : null;
    private IReadOnlyDictionary<TextureKey, ResourceService.PreparedTexture>? preparedTextures = prepared;
    private Dictionary<ResourceKey, ResourceContent>? preparedSources;
    private long measuredGeneration = -1;
    private long measuredPaletteGeneration = -1;
    private long measuredBytes;

    public int KeyCount => keys.Count;

    public long EstimateBytes()
    {
        if (measured is null || resources is null)
        {
            return measuredBytes;
        }
        long paletteGeneration = measured.Values.Sum(pair => pair.Handle.Value.NativePaletteVariants?.Generation ?? 0);
        if (measuredGeneration == resources.CatalogGeneration && measuredPaletteGeneration == paletteGeneration)
        {
            return measuredBytes;
        }
        HashSet<PixelImage> images = new(ReferenceEqualityComparer.Instance);
        foreach ((PixelImage original, AssetHandle<TextureValue> handle) in measured.Values)
        {
            images.Add(original);
            TextureValue value = handle.Value;
            images.Add(value.Image);
            foreach (TextureValue palette in value.NativePaletteVariants?.MaterializedValues ?? [])
            {
                images.Add(palette.Image);
                if (palette.MipLevels is { } paletteMips)
                {
                    images.UnionWith(paletteMips);
                }
            }
            if (value.MipLevels is { } mips)
            {
                images.UnionWith(mips);
            }
            if (value.Variants is { } variants)
            {
                images.UnionWith(variants.Values);
            }
            if (value.Animation is { } animation)
            {
                images.UnionWith(animation.Frames);
            }
        }
        measuredBytes = measured.Count * 512L + images.Sum(image => 48L + 4L * image.Width * image.Height);
        measuredGeneration = resources.CatalogGeneration;
        measuredPaletteGeneration = paletteGeneration;
        return measuredBytes;
    }

    public AssetHandle<TextureValue>? Register(TextureKey key, PixelImage image, string layout, TextureSourceRegion? region = null, Func<int, PixelImage>? palettes = null, int paletteCount = 1, long? revision = null, TextureSourceAddress? nativeAlias = null, TextureSourcePageAddress? nativePage = null, TextureSourceAddress? nativeSheet = null, string? requestedVariant = null, ResourceSourceDescriptor? sourceDescriptor = null, int? logicalWidth = null, int? logicalHeight = null, Func<IReadOnlyDictionary<string, PixelImage>>? nativeVariants = null, Func<PixelImage, string, PixelImage>? projectNativeVariant = null, Func<TextureValue>? originalForAuthoring = null)
    {
        if (resources is null)
        {
            return null;
        }
        bool retain = !keys.Contains(key);
        ResourceService.PreparedTexture? preparedTexture = preparedTextures?.GetValueOrDefault(key);
        ResourceContent encoded = ReadEncodedSource(key.Owner, preparedTexture?.Content);
        TextureBuildContext context = new(key, sourceDescriptor ?? resources.Source, revision ?? encoded.Revision, layout, logicalWidth ?? image.Width, logicalHeight ?? image.Height, () => image, region, palettes, paletteCount, encoded) { NativeAlias = nativeAlias, NativePage = nativePage, NativeSheet = nativeSheet, RequestedVariant = requestedVariant, NativeVariants = nativeVariants, ProjectNativeVariant = projectNativeVariant, OriginalForAuthoring = originalForAuthoring };
        AssetHandle<TextureValue> handle = resources.GetPreparedTexture(context, retain, preparedTexture);
        keys.Add(key);
        if (measured is not null)
        {
            measured[key] = (image, handle);
            measuredGeneration = -1;
        }
        return handle;
    }

    private ResourceContent ReadEncodedSource(ResourceKey key, ResourceService.PreparedContent? prepared)
    {
        ResourceService owner = resources!;
        if (prepared is null)
        {
            return owner.Get(key);
        }
        preparedSources ??= [];
        if (!preparedSources.TryGetValue(key, out ResourceContent? content))
        {
            content = new(key, prepared.Format, prepared.Revision, prepared.Provenance, () => owner.Get(key).OpenRead());
            preparedSources.Add(key, content);
        }
        return content;
    }

    public IReadOnlyList<PixelImage> RegisterList(ResourceKey owner, IReadOnlyList<PixelImage> images, string layout, string prefix = "texture", long? revision = null, int? logicalWidth = null, int? logicalHeight = null, TextureSourceAddress? nativeAlias = null)
    {
        if (resources is null)
        {
            return images;
        }
        AssetHandle<TextureValue>[] handles = images.Select((image, index) => Register(new TextureKey(owner, $"{prefix}/{index}"), image, layout, revision: revision, logicalWidth: logicalWidth, logicalHeight: logicalHeight, nativeAlias: nativeAlias)!).ToArray();
        return new ResourceTextureList(handles);
    }

    public AssetHandle<TextureValue>? RegisterAtlas(TextureKey key, IReadOnlyList<TextureKey> dependencies, IReadOnlyList<(int X, int Y)> positions, int width, int height)
    {
        if (resources is null)
        {
            return null;
        }
        bool retain = !keys.Contains(key);
        AssetHandle<TextureValue> handle = resources.GetTransformedTexture(new TextureTransformContext(key, [.. dependencies], images => TextureAtlasBuilder.Build(images, positions, width, height)), retain);
        keys.Add(key);
        return handle;
    }

    public void Dispose()
    {
        resources?.Release(keys);
        keys.Clear();
        measured?.Clear();
        measuredBytes = 0;
        measuredGeneration = -1;
    }

    public void CompletePreparedRegistration()
    {
        preparedTextures = null;
        preparedSources = null;
    }

    internal IReadOnlyDictionary<TextureKey, ResourceService.PreparedTexture> CapturePreparedTextures()
    {
        return resources!.CapturePreparedTextures(keys);
    }
}

/// <summary>A stable list whose images follow the resource generation without rebuilding the scene.</summary>
public sealed class ResourceTextureList(AssetHandle<TextureValue>[] textures) : IReadOnlyList<PixelImage>
{
    private readonly TextureValue[]? snapshot;
    private IReadOnlyList<TextureKey>? snapshotKeys;

    private ResourceTextureList(TextureValue[] snapshot) : this(Array.Empty<AssetHandle<TextureValue>>())
    {
        this.snapshot = snapshot;
    }

    public int Count => snapshot?.Length ?? textures.Length;
    internal IReadOnlyList<TextureKey> LiveTextureKeys => snapshot is null ? TextureKeys : [];
    public IReadOnlyList<TextureKey> TextureKeys => snapshotKeys ?? textures.Select(texture => texture.TextureKey).OfType<TextureKey>().ToArray();
    public PixelImage this[int index] => GetTexture(index).Image;
    public TextureValue GetTexture(int index) => snapshot?[index] ?? textures[index].Value;
    public static ResourceTextureList FromResolvedTextures(TextureValue[] values) => new((TextureValue[])values.Clone());
    private ResourceTextureList? lastSnapshot;

    public ResourceTextureList Snapshot()
    {
        if (snapshot is not null)
        {
            return this;
        }
        TextureValue[]? previous = lastSnapshot?.snapshot;
        TextureValue[]? values = previous is null ? new TextureValue[Count] : null;
        for (int index = 0; index < Count; index++)
        {
            TextureValue value = GetTexture(index);
            if (values is null && !ReferenceEquals(previous![index], value))
            {
                values = (TextureValue[])previous.Clone();
            }
            if (values is not null)
            {
                values[index] = value;
            }
        }
        if (values is not null)
        {
            lastSnapshot = new ResourceTextureList(values) { snapshotKeys = lastSnapshot?.TextureKeys ?? TextureKeys };
        }
        return lastSnapshot!;
    }

    public static Vector2 LogicalSize(IReadOnlyList<PixelImage> textures, int index)
    {
        if (textures is ResourceTextureList resources)
        {
            TextureValue value = resources.GetTexture(index);
            return new Vector2(value.LogicalWidth, value.LogicalHeight);
        }
        return new Vector2(textures[index].Width, textures[index].Height);
    }

    public static Vector2 PhysicalScale(IReadOnlyList<PixelImage> textures, int index)
    {
        PixelImage image = textures[index];
        return new Vector2(image.Width, image.Height) / LogicalSize(textures, index);
    }
    public IEnumerator<PixelImage> GetEnumerator() => Enumerable.Range(0, Count).Select(index => this[index]).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
