using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Resolves original live texture identities through the common resource service.</summary>
public interface INativeBattleEffectTextureSource
{
    long Generation { get; }

    NativeBattleSamplerTexture? TrySelectNativeBinding(NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels, byte? alternatePaletteShift, NativeBattlePcDirectTextureFormat? directTextureFormat, TexturePrimitiveSample sample)
    {
        return null;
    }
    PixelImage Apply(PixelImage original, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels = null, byte? alternatePaletteShift = null, NativeBattlePcDirectTextureFormat? directTextureFormat = null);

    void ObservePresented(PixelImage image, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels = null)
    {
    }

    /// <summary>Zero declares sample-neutral output; equal nonzero keys identify equivalent primitive variants.</summary>
    int GetPrimitiveSampleKey(TexturePrimitiveSample sample)
    {
        return 0;
    }

    PixelImage Apply(PixelImage original, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels, byte? alternatePaletteShift, NativeBattlePcDirectTextureFormat? directTextureFormat, TexturePrimitiveSample sample)
    {
        return Apply(original, state, page, clut, u, v, width, height, retainedPixels, alternatePaletteShift, directTextureFormat);
    }

    PixelImage ApplyDecoded(PixelImage original, PixelImage? decodedNative, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels = null, byte? alternatePaletteShift = null, NativeBattlePcDirectTextureFormat? directTextureFormat = null)
        => Apply(original, state, page, clut, u, v, width, height, retainedPixels, alternatePaletteShift, directTextureFormat);

    /// <summary>Sources consuming both decoded native pixels and primitive variants override this overload.</summary>
    PixelImage ApplyDecoded(PixelImage original, PixelImage? decodedNative, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels, byte? alternatePaletteShift, NativeBattlePcDirectTextureFormat? directTextureFormat, TexturePrimitiveSample sample)
    {
        if (GetPrimitiveSampleKey(sample) == 0)
        {
            return ApplyDecoded(original, decodedNative, state, page, clut, u, v, width, height, retainedPixels, alternatePaletteShift, directTextureFormat);
        }
        return Apply(original, state, page, clut, u, v, width, height, retainedPixels, alternatePaletteShift, directTextureFormat, sample);
    }
}

public sealed class NativeBattleEffectTextureSource(ResourceService resources, object? contentRetentionScope) : INativeBattleEffectTextureSource, IDisposable
{
    private sealed record PresentedSource(TextureSourceAddress Alias, TextureSourceRegion Region, int X, int Y, int Width, int Height);
    private const int MaximumResidentContexts = 256;
    private const int MaximumAbsentReplacements = 256;
    private static long nextRevision;
    private static long nextScope;
    private readonly long scope = Interlocked.Increment(ref nextScope);
    private readonly ConditionalWeakTable<NativeBattleEffectTextureState, SourceRevision> revisions = new();
    private readonly ConditionalWeakTable<NativeBattlePcTextureWindowPixels, SourceRevision> retainedRevisions = new();
    private readonly ConditionalWeakTable<NativeBattleEffectTextureState, SourceRevision> absenceRevisions = new();
    private readonly HashSet<AbsentReplacement> absentReplacements = [];
    private long absenceGeneration = -1;
    private readonly Dictionary<TextureKey, LinkedListNode<TextureKey>> retained = [];
    private readonly LinkedList<TextureKey> recent = [];
    private object? lastVramPublication;
    private ImmutableArray<NativeBattleTextureSourceRegion>? lastLiveSources;
    private ImmutableArray<NativeBattleTextureRegistration>? lastRegistrations;
    private ImmutableArray<byte>? lastVramReadTail;
    private SourceRevision? lastRevision;

    public NativeBattleEffectTextureSource(ResourceService resources) : this(resources, null)
    {
    }

    private sealed class SourceRevision
    {
        public long Value { get; } = Interlocked.Increment(ref nextRevision);
    }

    private readonly record struct AbsentReplacement(long SourceRevision, long RetainedRevision, ushort Page, ushort Clut, int U, int V, int Width, int Height, byte? AlternatePaletteShift, NativeBattlePcDirectTextureFormat? DirectTextureFormat, TexturePrimitiveSample? Sample);

    private enum ReplacementAbsence
    {
        Unknown,
        CurrentQuery,
        Stable
    }

    public long Generation => resources.CatalogGeneration;

    /// <summary>Attach source-only descriptors once when a material is built. F2 alone evaluates its cropped previews.</summary>
    public void ObservePresented(PixelImage image, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels = null) =>
        ObservePresented(image, state, page, clut, u, v, width, height, retainedPixels, null);

    public void ObservePresented(PixelImage image, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels, byte? devicePaletteShift)
    {
        ImmutableArray<NativeBattleTextureSourceRegion>? live = retainedPixels is null ? state.LiveTextureSources : retainedPixels.LiveTextureSources;
        int depth = page >> 7 & 3;
        if (live is null || depth == 3 || width <= 0 || height <= 0)
        {
            return;
        }
        int pixelsPerWord = 4 >> depth;
        int queryX = (page & 15) * 64 * pixelsPerWord + u;
        int queryY = (page & 16) * 16 + v;
        int paletteX = (clut & 63) * 16;
        int paletteY = (clut & 0x7FFF) >> 6;
        List<PresentedSource> descriptions = [];
        foreach (NativeBattleTextureSourceRegion source in live.Value)
        {
            if (source.Origin.Role != NativeBattleTextureRole.Pixels || source.Origin.BitsPerPixel != 4 << depth)
            {
                continue;
            }
            int left = Math.Max(queryX, source.X * pixelsPerWord);
            int top = Math.Max(queryY, source.Y);
            int right = Math.Min(queryX + width, (source.X + source.WidthWords) * pixelsPerWord);
            int bottom = Math.Min(queryY + height, source.Y + source.Height);
            if (left >= right || top >= bottom)
            {
                continue;
            }
            string domain = source.Origin.Domain == NativeBattleTextureDomain.Magic ? "magic" : "battle";
            TextureSourceAddress alias = new(new($"{domain}/{source.Origin.Owner}"), source.Origin.Kind == NativeBattleTextureSourceKind.Image ? "image" : $"texture/{source.Origin.Member}", PaletteRow(source, paletteX, paletteY), source.SourceXWords * pixelsPerWord + left - source.X * pixelsPerWord, source.SourceY + top - source.Y, right - left, bottom - top, source.Origin.WidthWords * pixelsPerWord, source.Origin.Height);
            descriptions.Add(new(alias, new(source.X, source.Y, source.Origin.BitsPerPixel, alias.CanvasWidth, alias.CanvasHeight, paletteX, paletteY), left - queryX, top - queryY, right - left, bottom - top));
        }
        if (descriptions.Count == 0)
        {
            return;
        }
        PresentedSource[] sources = descriptions.ToArray();
        ResourceSourceDescriptor descriptor = resources.Source;
        long generation = resources.Generation;
        resources.RegisterTextureImageSourceFactory(image, () => sources.Select(source =>
        {
            TextureSourceAddress alias = source.Alias;
            PixelImage preview = PresentedCrop(image, width, height, source);
            if (devicePaletteShift is byte shift)
            {
                preview = Alternate(preview, shift);
            }
            TextureBuildContext context = new(new(alias.Owner, alias.Subresource, alias.Palette), descriptor, generation, "native-effect-texture", alias.CanvasWidth, alias.CanvasHeight, () => preview, source.Region) { NativeAlias = alias };
            return new TextureSourceSnapshot(context, new(preview, alias.CanvasWidth, alias.CanvasHeight, "captured-native-material"), generation);
        }).ToArray());
    }

    private static PixelImage PresentedCrop(PixelImage image, int width, int height, PresentedSource source)
    {
        int left = checked((int)((long)source.X * image.Width / width));
        int top = checked((int)((long)source.Y * image.Height / height));
        int right = checked((int)((long)(source.X + source.Width) * image.Width / width));
        int bottom = checked((int)((long)(source.Y + source.Height) * image.Height / height));
        if (left == 0 && top == 0 && right == image.Width && bottom == image.Height)
        {
            return image;
        }
        PixelImage crop = new(Math.Max(1, right - left), Math.Max(1, bottom - top));
        for (int row = 0; row < crop.Height; row++)
        {
            image.Pixels.AsSpan((top + row) * image.Width + left, crop.Width).CopyTo(crop.Pixels.AsSpan(row * crop.Width, crop.Width));
        }
        return crop;
    }

    public int GetPrimitiveSampleKey(TexturePrimitiveSample sample)
    {
        if (!float.IsFinite(sample.FirstU) || !float.IsFinite(sample.FirstV))
        {
            throw new InvalidDataException("Native texture sampling requires finite primitive coordinates.");
        }
        return resources.Source.Layouts.Contains("native-battle-gf-atlas") ? sample.FirstV < 0.5f ? 1 : 2 : 0;
    }

    public PixelImage Apply(PixelImage original, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels = null, byte? alternatePaletteShift = null, NativeBattlePcDirectTextureFormat? directTextureFormat = null)
        => ApplyCore(original, null, state, page, clut, u, v, width, height, retainedPixels, alternatePaletteShift, directTextureFormat, null, out _, out _)!;

    public PixelImage Apply(PixelImage original, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels, byte? alternatePaletteShift, NativeBattlePcDirectTextureFormat? directTextureFormat, TexturePrimitiveSample sample)
        => ApplyCore(original, null, state, page, clut, u, v, width, height, retainedPixels, alternatePaletteShift, directTextureFormat, sample, out _, out _)!;

    public PixelImage ApplyDecoded(PixelImage original, PixelImage? decodedNative, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels = null, byte? alternatePaletteShift = null, NativeBattlePcDirectTextureFormat? directTextureFormat = null)
        => ApplyCore(original, decodedNative, state, page, clut, u, v, width, height, retainedPixels, alternatePaletteShift, directTextureFormat, null, out _, out _)!;

    public PixelImage ApplyDecoded(PixelImage original, PixelImage? decodedNative, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels, byte? alternatePaletteShift, NativeBattlePcDirectTextureFormat? directTextureFormat, TexturePrimitiveSample sample)
        => ApplyCore(original, decodedNative, state, page, clut, u, v, width, height, retainedPixels, alternatePaletteShift, directTextureFormat, sample, out _, out _)!;

    public bool TryProveNoReplacement(NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels = null, byte? alternatePaletteShift = null, NativeBattlePcDirectTextureFormat? directTextureFormat = null, TexturePrimitiveSample? sample = null)
    {
        long generation = Generation;
        if (absenceGeneration != generation)
        {
            absentReplacements.Clear();
            absenceGeneration = generation;
        }
        bool cacheable = state.SceneCopies is not { Length: > 0 } && retainedPixels?.SceneCopies is not { Length: > 0 };
        AbsentReplacement key = new(0, 0, page, clut, u, v, width, height, alternatePaletteShift, directTextureFormat, sample);
        SourceRevision? rememberedPixels = null;
        if (cacheable && absentReplacements.Count != 0 && absenceRevisions.TryGetValue(state, out SourceRevision? rememberedState) &&
            (retainedPixels is null || retainedRevisions.TryGetValue(retainedPixels, out rememberedPixels)) &&
            absentReplacements.Contains(key with { SourceRevision = rememberedState.Value, RetainedRevision = rememberedPixels?.Value ?? 0 }))
        {
            return Generation == generation;
        }
        _ = ApplyCore(null, null, state, page, clut, u, v, width, height, retainedPixels, alternatePaletteShift, directTextureFormat, sample, out ReplacementAbsence absence, out _, checkStableMiss: cacheable);
        if (absence == ReplacementAbsence.Unknown || Generation != generation)
        {
            return false;
        }
        if (absence == ReplacementAbsence.Stable)
        {
            if (absentReplacements.Count >= MaximumAbsentReplacements)
            {
                absentReplacements.Clear();
            }
            // The exact state identity also covers the live CLUT for retained pixel windows.
            long sourceRevision = absenceRevisions.GetValue(state, static _ => new()).Value;
            long retainedRevision = retainedPixels is null ? 0 : retainedRevisions.GetValue(retainedPixels, static _ => new()).Value;
            absentReplacements.Add(key with { SourceRevision = sourceRevision, RetainedRevision = retainedRevision });
        }
        return true;
    }

    public NativeBattleSamplerTexture? TrySelectNativeBinding(NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels, byte? alternatePaletteShift, NativeBattlePcDirectTextureFormat? directTextureFormat, TexturePrimitiveSample sample)
    {
        if (alternatePaletteShift is not null)
        {
            return null;
        }
        _ = ApplyCore(null, null, state, page, clut, u, v, width, height, retainedPixels, alternatePaletteShift, directTextureFormat, sample, out _, out TextureNativeBattleSampling? sampling);
        return sampling is null ? null : NativeBattleSamplerTexture.Select(sampling, width, height, 0, 0, width, height);
    }

    /// <summary>Resolves the unconverted replacement for the complete original page before decoding its base pixels.</summary>
    public PixelImage? TryApplyFullPageReplacement(NativeBattleEffectTextureState state, ushort page, ushort clut, NativeBattlePcTextureWindowPixels pixels, TexturePrimitiveSample sample, byte? alternatePaletteShift = null)
    {
        int depth = (page >> 7) & 3;
        int paletteStart = ((clut & 0x7FFF) >> 6) * 1024 + (clut & 63) * 16;
        if (depth >= 2 || pixels.SceneCopies is not null || paletteStart > 1024 * 512 - (depth == 0 ? 16 : 256))
        {
            return null;
        }
        PixelImage? replacement = ApplyCore(null, null, state, page, clut, 0, 0, 256, 256, pixels, alternatePaletteShift, null, sample, out _, out _, fullWindowOnly: true);
        if (replacement is not null)
        {
            state.Validate();
            pixels.ValidateMapping((page & 31) + depth * 32, new(0, 0, 256, 256));
        }
        return replacement;
    }

    private PixelImage? ApplyCore(PixelImage? original, PixelImage? decodedNative, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels, byte? alternatePaletteShift, NativeBattlePcDirectTextureFormat? directTextureFormat, TexturePrimitiveSample? sample, out ReplacementAbsence absence, out TextureNativeBattleSampling? sampling, bool fullWindowOnly = false, bool checkStableMiss = false)
    {
        sampling = null;
        absence = ReplacementAbsence.Unknown;
        bool originalRequested = false;
        bool lookedForReplacement = false;
        // A replacement query only needs the binding. The alpha-palette image is needed when drawing it.
        byte? replacementShift = original is null ? null : alternatePaletteShift;
        int depth = (page >> 7) & 3;
        if (depth == 3 || width <= 0 || height <= 0)
        {
            throw new InvalidDataException("Native effect texture queries require a supported depth and positive logical crop.");
        }
        // Primitive-dependent atlas absence cannot be inferred without the actual sample selector.
        bool hasAtlases = resources.Source.Layouts.Contains("native-battle-gf-atlas");
        if (original is null && sample is null && hasAtlases)
        {
            return null;
        }
        long retainedRevision = retainedPixels is null ? 0 : retainedRevisions.GetValue(retainedPixels, static _ => new()).Value;
        ImmutableArray<NativeBattleTextureRegistration>? registrations = retainedPixels is null ? state.TextureRegistrations : retainedPixels.TextureRegistrations;
        INativeBattleGfAtlasSource? atlasSource = hasAtlases && registrations.HasValue ? resources.GetSource<INativeBattleGfAtlasSource>() : null;
        if (atlasSource is { HasStableAddresses: false })
        {
            checkStableMiss = false;
        }
        if (atlasSource is not null && atlasSource.TryGetGfAtlasAddress(registrations!.Value, page, clut, u, v, width, height, sample) is { } atlas)
        {
            if (original is null && atlas.UnsupportedReason is not null)
            {
                return null;
            }
            int sampleKey = sample is { } primitiveSample ? GetPrimitiveSampleKey(primitiveSample) : 0;
            TextureKey atlasKey = new(new("battle/native-gf-atlas"), $"atlas/{scope}/{page}/{clut}/{u}/{v}/{width}/{height}/retained/{retainedRevision}/sample/{sampleKey}");
            TextureBuildContext atlasContext = new(atlasKey, resources.Source, Revision(state).Value, "native-battle-gf-atlas", width, height, () =>
            {
                originalRequested = true;
                return original ?? NativeBattleEffectTextureReader.DecodePcRegion(state, page, clut, u, v, width, height, alternatePaletteShift, directTextureFormat, retainedPixels);
            })
            {
                NativeAtlas = atlas
            };
            AssetHandle<TextureValue>? atlasHandle = original is null
                ? ResolveReplacement(atlasContext)
                : resources.GetTexture(atlasContext, !retained.ContainsKey(atlasKey));
            if (atlasHandle is not null)
            {
                Retain(atlasKey);
                TextureValue atlasValue = atlasHandle.Value;
                if (atlasValue.IsReplacement)
                {
                    sampling = atlasValue.NativeBattleSampling is { } atlasSampling ? atlasSampling with { DescriptorPage = page & 31 } : null;
                    return replacementShift is byte atlasShift ? Alternate(atlasValue.Image, atlasShift) : atlasValue.Image;
                }
            }
        }
        TextureSourceUpload? upload = resources.Source.Layouts.Contains("demaster-content-upload") ? NativeBattlePcTextureUploadSource.Create(state, page, clut, u, v, width, height, retainedPixels, contentRetentionScope) : null;
        if (upload is not null)
        {
            TextureKey uploadKey = new(new("battle/native-pc-texture"), $"upload/{scope}/{page}/{clut}/{u}/{v}/{width}/{height}/retained/{retainedRevision}");
            TextureBuildContext uploadContext = new(uploadKey, resources.Source, Revision(state).Value, "native-pc-texture-upload", width, height, () =>
            {
                originalRequested = true;
                return original ?? NativeBattleEffectTextureReader.DecodePcRegion(state, page, clut, u, v, width, height, alternatePaletteShift, directTextureFormat, retainedPixels);
            })
            {
                NativeUpload = upload
            };
            AssetHandle<TextureValue>? uploadHandle = original is null
                ? ResolveReplacement(uploadContext)
                : resources.GetTexture(uploadContext, !retained.ContainsKey(uploadKey));
            if (uploadHandle is not null)
            {
                Retain(uploadKey);
                TextureValue uploadValue = uploadHandle.Value;
                if (uploadValue.IsReplacement)
                {
                    sampling = uploadValue.NativeBattleSampling;
                    return replacementShift is byte uploadShift ? Alternate(uploadValue.Image, uploadShift) : uploadValue.Image;
                }
            }
        }
        if (fullWindowOnly)
        {
            return null;
        }
        ImmutableArray<NativeBattleTextureSourceRegion>? sources = retainedPixels is null ? state.LiveTextureSources : retainedPixels.LiveTextureSources;
        if (sources is null)
        {
            absence = NoReplacement();
            return original;
        }
        int pixelsPerWord = 4 >> depth;
        int pageX = (page & 15) * 64;
        int pageY = (page & 16) * 16;
        int queryX = pageX * pixelsPerWord + u;
        int queryY = pageY + v;
        int paletteX = (clut & 63) * 16;
        int paletteY = (clut & 0x7FFF) >> 6;
        List<(PixelImage Image, int X, int Y, int Width, int Height)> replacements = [];
        foreach (NativeBattleTextureSourceRegion source in sources.Value)
        {
            if (source.Origin.Role != NativeBattleTextureRole.Pixels || source.Origin.BitsPerPixel != 4 << depth)
            {
                continue;
            }
            int left = Math.Max(queryX, source.X * pixelsPerWord);
            int top = Math.Max(queryY, source.Y);
            int right = Math.Min(queryX + width, (source.X + source.WidthWords) * pixelsPerWord);
            int bottom = Math.Min(queryY + height, source.Y + source.Height);
            if (left >= right || top >= bottom)
            {
                continue;
            }
            int sourceX = source.SourceXWords * pixelsPerWord + left - source.X * pixelsPerWord;
            int sourceY = source.SourceY + top - source.Y;
            int cropWidth = right - left;
            int cropHeight = bottom - top;
            int paletteRow = PaletteRow(source, paletteX, paletteY);
            string domain = source.Origin.Domain == NativeBattleTextureDomain.Magic ? "magic" : "battle";
            ResourceKey owner = new($"battle/{source.Origin.Owner}");
            TextureKey key = new(owner, $"effect/{scope}/{source.Origin.Domain}/{source.Origin.Kind}/{source.Origin.Member}/{source.X}/{source.Y}/{sourceX}/{sourceY}/{cropWidth}/{cropHeight}/{page}/{clut}/window/{u}/{v}/{width}/{height}/retained/{retainedRevision}", paletteRow);
            TextureSourceAddress alias = new(new($"{domain}/{source.Origin.Owner}"), source.Origin.Kind == NativeBattleTextureSourceKind.Image ? "image" : $"texture/{source.Origin.Member}", paletteRow, sourceX, sourceY, cropWidth, cropHeight, source.Origin.WidthWords * pixelsPerWord, source.Origin.Height);
            int localX = left - queryX;
            int localY = top - queryY;
            TextureSourcePageAddress nativePage = Page(retainedPixels is null ? state.TextureRegistrations : retainedPixels.TextureRegistrations, source, page, paletteX, paletteY, u, v, width, height, left - pageX * pixelsPerWord, top - pageY, cropWidth, cropHeight);
            PixelImage? contextOriginal = alternatePaletteShift is null && localX == 0 && localY == 0 && cropWidth == width && cropHeight == height && decodedNative is { } native && native.Width == width && native.Height == height ? native : null;
            TextureBuildContext context = new(key, resources.Source, Revision(state).Value, "native-effect-texture", cropWidth, cropHeight, () =>
            {
                originalRequested = true;
                return contextOriginal ?? NativeBattleEffectTextureReader.DecodePcRegion(state, page, clut, u + localX, v + localY, cropWidth, cropHeight, directTextureFormat: directTextureFormat, pixelWords: retainedPixels);
            }, new(source.X, source.Y, source.Origin.BitsPerPixel, source.Origin.WidthWords * pixelsPerWord, source.Origin.Height, paletteX, paletteY), paletteCount: source.Origin.PaletteRectangle?.Height ?? 1)
            {
                NativeAlias = alias,
                NativePage = nativePage
            };
            AssetHandle<TextureValue>? handle = ResolveReplacement(context);
            if (handle is null)
            {
                if (retained.Remove(key, out LinkedListNode<TextureKey>? removed))
                {
                    recent.Remove(removed);
                    resources.Release([key]);
                }
                continue;
            }
            Retain(key);
            TextureValue value = handle.Value;
            if (value.IsReplacement)
            {
                sampling = replacements.Count == 0 && localX == 0 && localY == 0 && cropWidth == width && cropHeight == height ? value.NativeBattleSampling : null;
                replacements.Add((replacementShift is byte shift ? Alternate(value.Image, shift) : value.Image, localX, localY, cropWidth, cropHeight));
            }
        }
        if (replacements.Count == 0)
        {
            absence = NoReplacement();
        }
        return original is null ? null : Compose(original, width, height, replacements);

        AssetHandle<TextureValue>? ResolveReplacement(TextureBuildContext context)
        {
            bool retain = !retained.ContainsKey(context.Key);
            if (!checkStableMiss)
            {
                return resources.GetTextureReplacement(context, retain);
            }
            AssetHandle<TextureValue>? handle = resources.GetTextureReplacement(context, out bool stableMiss, retain);
            lookedForReplacement = true;
            checkStableMiss = stableMiss;
            return handle;
        }

        ReplacementAbsence NoReplacement()
        {
            if (originalRequested)
            {
                return ReplacementAbsence.Unknown;
            }
            return checkStableMiss && lookedForReplacement ? ReplacementAbsence.Stable : ReplacementAbsence.CurrentQuery;
        }
    }

    private SourceRevision Revision(NativeBattleEffectTextureState state)
    {
        if (!revisions.TryGetValue(state, out SourceRevision? revision))
        {
            bool samePublication = ReferenceEquals(lastVramPublication, state.VramPublicationIdentity)
                && lastLiveSources == state.LiveTextureSources
                && lastRegistrations == state.TextureRegistrations
                && lastVramReadTail == state.VramReadTail;
            revision = samePublication && lastRevision is not null ? lastRevision : new();
            revisions.Add(state, revision);
        }
        lastVramPublication = state.VramPublicationIdentity;
        lastLiveSources = state.LiveTextureSources;
        lastRegistrations = state.TextureRegistrations;
        lastVramReadTail = state.VramReadTail;
        lastRevision = revision;
        return revision;
    }

    private static int PaletteRow(NativeBattleTextureSourceRegion pixels, int x, int y)
    {
        if (pixels.Origin.PaletteRectangle is not { } canvas)
        {
            return 0;
        }
        return x == canvas.X && y >= canvas.Y && y < canvas.Y + canvas.Height ? y - canvas.Y : 0;
    }

    private static PixelImage Alternate(PixelImage image, byte shift)
    {
        Rgba32[] pixels = new Rgba32[image.Pixels.Length];
        for (int index = 0; index < pixels.Length; index++)
        {
            Rgba32 color = image.Pixels[index];
            ushort word = (ushort)((int)MathF.Round(color.R * 31f / 255) | (int)MathF.Round(color.G * 31f / 255) << 5 | (int)MathF.Round(color.B * 31f / 255) << 10);
            uint packed = color.A == 0 ? 0 : NativeBattlePcPalette.Decode467470(word, shift);
            pixels[index] = new(0, 0, 0, (byte)(packed >> 24));
        }
        return new(image.Width, image.Height, pixels);
    }

    private static TextureSourcePageAddress Page(ImmutableArray<NativeBattleTextureRegistration>? registrations, NativeBattleTextureSourceRegion selected, int page, int paletteX, int paletteY, int queryU, int queryV, int queryWidth, int queryHeight, int x, int y, int width, int height)
    {
        int pageX = (page & 15) * 64;
        int pageY = (page & 16) * 16;
        int pixelsPerWord = 16 / selected.Origin.BitsPerPixel;
        int queryX = pageX * pixelsPerWord + queryU;
        int queryY = pageY + queryV;
        NativeBattleTextureRegistration[] owners = (registrations ?? []).Where(source => source.Origin.BitsPerPixel == selected.Origin.BitsPerPixel && source.OwnedSpans.Any(span => span.X * pixelsPerWord < queryX + queryWidth && (span.X + span.WidthWords) * pixelsPerWord > queryX && span.Y < queryY + queryHeight && span.Y + span.Height > queryY)).OrderBy(source => source.Y).ThenBy(source => source.X).ToArray();
        TexturePageMember[] members = owners.Select(source => new TexturePageMember("effect", source.Origin.Owner, source.Origin.Kind == NativeBattleTextureSourceKind.Image ? -1 : source.Origin.Member, source.X, source.Y, source.WidthWords, source.Height, source.Origin.BitsPerPixel, source.ExactFrame)).ToArray();
        return new(page & 31, x, y, width, height, paletteX, paletteY, members) { Namespace = owners.Length == 0 ? null : owners[0].Origin.Domain == NativeBattleTextureDomain.Magic ? "magic" : "battle" };
    }

    private void Retain(TextureKey key)
    {
        // A newer publication can hold the same resource key. Let an older query run its normal release path.
        absentReplacements.Clear();
        if (retained.TryGetValue(key, out LinkedListNode<TextureKey>? node))
        {
            recent.Remove(node);
            recent.AddLast(node);
            return;
        }
        retained.Add(key, recent.AddLast(key));
        while (retained.Count > MaximumResidentContexts)
        {
            TextureKey oldest = recent.First!.Value;
            recent.RemoveFirst();
            retained.Remove(oldest);
            resources.Release([oldest]);
        }
    }

    private static PixelImage Compose(PixelImage original, int width, int height, IReadOnlyList<(PixelImage Image, int X, int Y, int Width, int Height)> replacements)
    {
        if (replacements.Count == 0)
        {
            return original;
        }
        int scaleX = Math.Max(1, original.Width / width);
        int scaleY = Math.Max(1, original.Height / height);
        foreach (var replacement in replacements)
        {
            scaleX = Math.Max(scaleX, replacement.Image.Width / replacement.Width);
            scaleY = Math.Max(scaleY, replacement.Image.Height / replacement.Height);
        }
        var first = replacements[0];
        if (replacements.Count == 1 && first.X == 0 && first.Y == 0 && first.Width == width && first.Height == height &&
            first.Image.Width == width * scaleX && first.Image.Height == height * scaleY)
        {
            return first.Image;
        }
        PixelImage result = new(width * scaleX, height * scaleY);
        for (int row = 0; row < result.Height; row++)
        {
            for (int column = 0; column < result.Width; column++)
            {
                result[column, row] = original[column * original.Width / result.Width, row * original.Height / result.Height];
            }
        }
        foreach (var replacement in replacements)
        {
            for (int row = 0; row < replacement.Height * scaleY; row++)
            {
                for (int column = 0; column < replacement.Width * scaleX; column++)
                {
                    result[replacement.X * scaleX + column, replacement.Y * scaleY + row] = replacement.Image[column * replacement.Image.Width / (replacement.Width * scaleX), row * replacement.Image.Height / (replacement.Height * scaleY)];
                }
            }
        }
        return result;
    }

    public void Dispose()
    {
        resources.Release(retained.Keys.ToArray());
        retained.Clear();
        recent.Clear();
        absentReplacements.Clear();
        lastVramPublication = null;
        lastLiveSources = null;
        lastRegistrations = null;
        lastVramReadTail = null;
        lastRevision = null;
    }
}
