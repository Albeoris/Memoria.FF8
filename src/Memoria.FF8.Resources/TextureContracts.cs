using Albeoris.Games.FF8.Imaging;
using System.Buffers;
using System.Collections.Immutable;

namespace Memoria.FF8.Resources;

public readonly record struct TextureKey(ResourceKey Owner, string Subresource, int Palette = 0);

/// <summary>Original source metadata; compatibility adapters interpret layouts, never renderers.</summary>
public sealed record TextureSourceRegion(int X = 0, int Y = 0, int BitsPerPixel = 0, int CanvasWidth = 256, int CanvasHeight = 256, int? PaletteX = null, int? PaletteY = null);

/// <summary>The installed source image dimensions and native square material pitch, before replacement selection.</summary>
public sealed record TextureModelSheetReference(int ImageWidth, int ImageHeight, int PlaneWidth, int AnchorImageWidth = 0, int AnchorImageHeight = 0)
{
    public string? ImageName { get; init; }
    public bool HasEyePlanes { get; init; }
}

/// <summary>An equivalent region of another native source, before internal texture enlargement.</summary>
public sealed record TextureSourceAddress(ResourceKey Owner, string Subresource, int Palette, int X, int Y, int Width, int Height, int CanvasWidth, int CanvasHeight)
{
    public TextureStpPalette StpPalette { get; init; }
    public int? FieldPaletteSlot { get; init; }
    public ushort? FieldTexturePage { get; init; }
    public bool ModelRowZeroEyeMotion { get; init; }
    public TextureModelSheetReference? ModelSheetReference { get; init; }
}

public enum TextureStpPalette
{
    None,
    AllVisible,
    Mixed
}

public sealed record TexturePageMember(string Kind, string Name, int Texture, int X, int Y, int WidthWords, int Height, int BitsPerPixel, int Frame);
public sealed record TextureSourcePageAddress(int Page, int X, int Y, int Width, int Height, int PaletteX, int PaletteY, IReadOnlyList<TexturePageMember> Members)
{
    public string? Namespace { get; init; }
}

/// <summary>Source-proved native upload bytes and the region consumed by a logical texture. The byte order is preserved verbatim.</summary>
public sealed class TextureSourceUpload
{
    public delegate void PixelWriter(Span<byte> destination);
    public delegate TResult PixelReader<TResult>(ReadOnlySpan<byte> source);

    private readonly Lazy<ReadOnlyMemory<byte>> pixels;
    private readonly PixelWriter? writePixels;

    public TextureSourceUpload(int width, int height, int bytesPerPixel, int nativeMode, Func<ReadOnlyMemory<byte>> pixels, int x = 0, int y = 0, int? regionWidth = null, int? regionHeight = null)
    {
        Width = width;
        Height = height;
        BytesPerPixel = bytesPerPixel;
        NativeMode = nativeMode;
        this.pixels = new Lazy<ReadOnlyMemory<byte>>(pixels);
        X = x;
        Y = y;
        RegionWidth = regionWidth ?? width;
        RegionHeight = regionHeight ?? height;
    }

    /// <summary>The writer fills the exact upload canvas from an immutable source.</summary>
    public TextureSourceUpload(int width, int height, int bytesPerPixel, int nativeMode, PixelWriter writePixels, int x = 0, int y = 0, int? regionWidth = null, int? regionHeight = null)
        : this(width, height, bytesPerPixel, nativeMode, () =>
        {
            byte[] data = new byte[checked(width * height * bytesPerPixel)];
            writePixels(data);
            return data;
        }, x, y, regionWidth, regionHeight)
    {
        this.writePixels = writePixels;
    }

    /// <summary>Reads the exact upload bytes without retaining a separately materialized copy.</summary>
    public TResult ReadPixels<TResult>(PixelReader<TResult> readPixels)
    {
        if (writePixels is null || pixels.IsValueCreated)
        {
            return readPixels(pixels.Value.Span);
        }

        int length = checked(Width * Height * BytesPerPixel);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            Span<byte> data = buffer.AsSpan(0, length);
            writePixels(data);
            return readPixels(data);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public int Width { get; }
    public int Height { get; }
    public int BytesPerPixel { get; }
    public int NativeMode { get; }
    /// <summary>The optional encounter owner of encoded replacements selected for this upload.</summary>
    public object? ContentRetentionScope { get; init; }
    public ReadOnlyMemory<byte> Pixels => pixels.Value;
    public int X { get; }
    public int Y { get; }
    public int RegionWidth { get; }
    public int RegionHeight { get; }
}

public sealed class TextureBuildContext
{
    private readonly Lazy<PixelImage> original;

    public TextureBuildContext(TextureKey key, ResourceSourceDescriptor source, long revision, string layout, int logicalWidth, int logicalHeight, Func<PixelImage> original, TextureSourceRegion? region = null, Func<int, PixelImage>? paletteImage = null, int paletteCount = 1, ResourceContent? encodedSource = null)
    {
        Key = key;
        Source = source;
        Revision = revision;
        Layout = layout;
        LogicalWidth = logicalWidth;
        LogicalHeight = logicalHeight;
        this.original = new Lazy<PixelImage>(original);
        Region = region ?? new TextureSourceRegion(CanvasWidth: logicalWidth, CanvasHeight: logicalHeight);
        PaletteImage = paletteImage;
        PaletteCount = paletteCount;
        EncodedSource = encodedSource;
    }

    public TextureKey Key { get; }
    public string Game { get; init; } = "ff8";
    public Func<TextureValue>? ReadInstalledOriginal { get; internal set; }
    public Func<TextureValue>? ReadInstalledOriginalBase { get; internal set; }
    public Func<IReadOnlyDictionary<string, PixelImage>>? NativeVariants { get; init; }
    public Func<TextureValue>? OriginalForAuthoring { get; init; }
    public Func<TextureValue>? ResolvedForAuthoring { get; init; }
    public Func<PixelImage, string, PixelImage>? ProjectNativeVariant { get; init; }
    public ResourceSourceDescriptor Source { get; }
    public long Revision { get; }
    public string Layout { get; }
    public int LogicalWidth { get; }
    public int LogicalHeight { get; }
    public TextureSourceRegion Region { get; }
    public PixelImage Original => original.Value;
    public Func<int, PixelImage>? PaletteImage { get; }
    public int PaletteCount { get; }
    public ResourceContent? EncodedSource { get; }
    public string? AuthoringSourceSha256 { get; set; }
    public TextureSourceAddress? NativeAlias { get; init; }
    public TextureSourceAddress? NativeSheet { get; init; }
    public TextureSourcePageAddress? NativePage { get; init; }
    public TextureSourceUpload? NativeUpload { get; init; }
    public TextureSourceAtlasAddress? NativeAtlas { get; init; }
    public string? RequestedVariant { get; init; }

    public TextureBuildContext WithNativePaletteSlot(int slot, bool preserveResolvedForAuthoring = true)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        return new(Key, Source, Revision, Layout, LogicalWidth, LogicalHeight, () => Original, Region, PaletteImage, PaletteCount, EncodedSource)
        {
            Game = Game,
            AuthoringSourceSha256 = AuthoringSourceSha256,
            NativeAlias = NativeAlias is { } alias ? alias with { FieldPaletteSlot = slot } : null,
            NativeSheet = NativeSheet,
            NativePage = NativePage,
            NativeUpload = NativeUpload,
            NativeAtlas = NativeAtlas,
            RequestedVariant = RequestedVariant,
            NativeVariants = NativeVariants,
            ProjectNativeVariant = ProjectNativeVariant,
            OriginalForAuthoring = OriginalForAuthoring is { } originalValue ? () => originalValue().SelectNativePalette(slot) : null,
            ResolvedForAuthoring = preserveResolvedForAuthoring && ResolvedForAuthoring is { } resolvedValue ? () => resolvedValue().SelectNativePalette(slot) : null
        };
    }

    public int RequireNativePaletteSlotForExport()
    {
        if (NativeAlias?.FieldPaletteSlot is not int slot || slot < 0)
        {
            throw new NotSupportedException($"Texture '{Key.Owner.Path}#{Key.Subresource}' (palette {Key.Palette}) has unresolved native palette artwork. Use Original for a complete field workspace. Exporting this tile's resolved artwork requires its executed capture or an explicitly selected native palette slot; a scene capture does not establish slots for hidden tiles.");
        }
        return slot;
    }
}

/// <summary>Image and logical canvas are published as a single value. Pixels are already colored.</summary>
public sealed record TextureAnimation(IReadOnlyList<PixelImage> Frames, int FrameDurationMilliseconds)
{
    public PixelImage At(TimeSpan elapsed)
    {
        if (Frames.Count == 0 || FrameDurationMilliseconds <= 0 || elapsed < TimeSpan.Zero)
        {
            throw new InvalidDataException("Texture animation requires frames, a positive duration and a nonnegative clock.");
        }
        return Frames[(int)(elapsed.Ticks / (TimeSpan.TicksPerMillisecond * FrameDurationMilliseconds) % Frames.Count)];
    }
}

public sealed record TextureReplacement(PixelImage Image, string Provenance, int LogicalWidth, int LogicalHeight, IReadOnlyList<PixelImage>? MipLevels = null, IReadOnlyDictionary<string, PixelImage>? Variants = null)
{
    public TexturePaletteBinding PaletteBinding => NativePaletteVariants is null ? TexturePaletteBinding.Resolved : TexturePaletteBinding.RequiresSlot;
    public TextureAnimation? Animation { get; init; }
    public TextureNativeBattleSampling? NativeBattleSampling { get; init; }
    public TexturePaletteVariants<TextureReplacement>? NativePaletteVariants { get; init; }
}

public sealed record TextureValue(PixelImage Image, int LogicalWidth, int LogicalHeight, string Provenance, IReadOnlyList<PixelImage>? MipLevels = null, IReadOnlyDictionary<string, PixelImage>? Variants = null)
{
    public bool IsReplacement { get; init; }
    public bool IsModReplacement { get; init; }
    public TextureAnimation? Animation { get; init; }
    public TextureNativeBattleSampling? NativeBattleSampling { get; init; }
    public TexturePaletteVariants<TextureValue>? NativePaletteVariants { get; init; }

    public TextureValue SelectNativePalette(int slot) => NativePaletteVariants?.Select(slot) ?? this;

    public TextureValue RequireNativePaletteForExport(TextureBuildContext context)
    {
        if (NativePaletteVariants is not { } alternatives)
        {
            return this;
        }
        int slot = context.RequireNativePaletteSlotForExport();
        return alternatives.Select(slot) ?? this with { NativePaletteVariants = null };
    }
}

public interface ITextureReplacementResolver
{
    TextureReplacement? Resolve(TextureBuildContext context);

    /// <summary>Reports binding requirements without preparing pixels when the adapter has filename/source metadata.</summary>
    TexturePaletteBinding DescribePaletteBinding(TextureBuildContext context)
    {
        return Resolve(context)?.PaletteBinding ?? TexturePaletteBinding.Missing;
    }

    /// <summary>Whether a clean miss for these inputs can be reused until the catalog changes.</summary>
    bool CanCacheMissing(TextureBuildContext context) => false;
}

public enum TexturePaletteBinding
{
    Missing,
    Resolved,
    RequiresSlot
}

/// <summary>A native preparation step applied to already resolved source textures.</summary>
public sealed record TextureTransformContext(TextureKey Key, ImmutableArray<TextureKey> Dependencies, Func<IReadOnlyList<TextureValue>, TextureValue> Build);

public sealed class AssetHandle<T> where T : class
{
    private Func<T> read;
    private Func<long> generation;

    internal AssetHandle(Func<T> read, Func<long> generation)
    {
        this.read = read;
        this.generation = generation;
    }

    public T Value => Volatile.Read(ref read)();
    public long Generation => Volatile.Read(ref generation)();
    public TextureKey? TextureKey { get; internal init; }

    internal void Freeze(T value)
    {
        long retiredGeneration = Generation;
        Volatile.Write(ref read, () => value);
        Volatile.Write(ref generation, () => retiredGeneration);
    }
}

public sealed class OrderedTextureResolver(params ITextureReplacementResolver[] resolvers) : ITextureReplacementResolver
{
    public TexturePaletteBinding DescribePaletteBinding(TextureBuildContext context)
    {
        foreach (ITextureReplacementResolver resolver in resolvers)
        {
            TexturePaletteBinding binding = resolver.DescribePaletteBinding(context);
            if (binding != TexturePaletteBinding.Missing)
            {
                return binding;
            }
        }
        return TexturePaletteBinding.Missing;
    }
    public bool CanCacheMissing(TextureBuildContext context)
    {
        foreach (ITextureReplacementResolver resolver in resolvers)
        {
            if (!resolver.CanCacheMissing(context))
            {
                return false;
            }
        }
        return true;
    }

    public TextureReplacement? Resolve(TextureBuildContext context)
    {
        return ResolveFrom(0);

        TextureReplacement? ResolveFrom(int start)
        {
            for (int index = start; index < resolvers.Length; index++)
            {
                if (resolvers[index].Resolve(context) is not { } replacement)
                {
                    continue;
                }
                if (replacement.NativePaletteVariants is not { } variants)
                {
                    return replacement;
                }
                int next = index + 1;
                Lazy<TextureReplacement?> lower = new(() => ResolveFrom(next));
                return replacement with { NativePaletteVariants = new(slot =>
                {
                    if (variants.Select(slot) is { } selected)
                    {
                        return selected;
                    }
                    TextureReplacement? fallback = lower.Value;
                    return fallback?.NativePaletteVariants is { } lowerVariants ? lowerVariants.Select(slot) : fallback;
                }) };
            }
            return null;
        }
    }
}
