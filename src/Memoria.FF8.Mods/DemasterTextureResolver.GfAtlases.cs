using System.Text.RegularExpressions;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods;

public sealed partial class DemasterTextureResolver
{
    private const string GfAtlasLayout = "native-battle-gf-atlas";
    private const string GfAtlasPathPrefix = "textures/battle.fs/hd_new/";
    private const int GfAtlasCropCount = 64;
    private const long GfAtlasCropBytes = 128L * 1024 * 1024;
    private static readonly Regex gfAtlasTarget = new(@"\Atextures/battle\.fs/hd_new/mag[0-9]{3}_[0-7](?:_jp)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex gfAtlasImageTarget = new(@"\Atextures/battle\.fs/hd_new/mag[0-9]{3}_[0246](?:_jp)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private readonly Dictionary<GfAtlasCropKey, LinkedListNode<GfAtlasPixels>> gfAtlasCrops = [];
    private readonly LinkedList<GfAtlasPixels> recentGfAtlasCrops = [];
    private long retainedGfAtlasBytes;

    private readonly record struct GfAtlasCropKey(ModFile File, int CanvasWidth, int CanvasHeight, int X, int Y, int Width, int Height, int SampleXOffset);
    private sealed record GfAtlasPixels(GfAtlasCropKey Key, DecodedModImage Source, IReadOnlyList<PixelImage> MipLevels, int Scale, long Bytes);

    private static bool IsGfAtlasTarget(string stem) => gfAtlasTarget.IsMatch(stem);
    private static bool IsGfAtlasImageTarget(string stem) => gfAtlasImageTarget.IsMatch(stem);

    internal static bool IsGfAtlasImageFile(string path)
    {
        if (!path.StartsWith(GfAtlasPathPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        string extension = Path.GetExtension(path);
        return (extension.Equals(".dds", StringComparison.OrdinalIgnoreCase) || extension.Equals(".png", StringComparison.OrdinalIgnoreCase)) && IsGfAtlasImageTarget(path[..^extension.Length]);
    }

    private static IReadOnlyList<string> CandidateGfAtlasPaths(TextureBuildContext context)
    {
        if (context.NativeAtlas is not { } address || context.Layout != GfAtlasLayout || !HasLayout(context.Source, GfAtlasLayout))
        {
            return [];
        }
        address.Validate();
        return WithExtensions($"{GfAtlasPathPrefix}{address.Name}_{address.FirstImage}{address.Variant}");
    }

    private TextureReplacement? ResolveGfAtlas(TextureBuildContext context)
    {
        if (context.NativeAtlas is not { } address || context.Layout != GfAtlasLayout || !HasLayout(context.Source, GfAtlasLayout))
        {
            return null;
        }
        address.Validate();
        ModFile? file = FindGfAtlas(context);
        if (file is null)
        {
            return null;
        }
        if (address.UnsupportedReason is { } unsupported)
        {
            throw new ModTextureLoadException(file.PackageId, file.RelativePath, new NotSupportedException(unsupported));
        }
        GfAtlasCropKey key = new(file, address.CanvasWidth, address.CanvasHeight, address.X, address.Y, address.Width, address.Height, address.SampleXOffset);
        GfAtlasPixels pixels = ReadGfAtlasPixels(key);
        int scale = pixels.Scale;
        TextureNativeBattleSampling sampling = new(TextureNativeBattleAllocation.EffectAtlas, new(() => pixels.Source.Image), (address.X + address.SampleXOffset) * scale, address.Y * scale, address.Width * scale, address.Height * scale)
        {
            Resident = address.SamplerResident
        };
        return new(pixels.MipLevels[0], $"{file.PackageId}/{file.RelativePath}@{file.Revision}", context.LogicalWidth, context.LogicalHeight, pixels.MipLevels) { NativeBattleSampling = sampling };
    }

    /// <summary>Warms only the selected source image and its mip levels, without admitting new crop or resource handles.</summary>
    public DecodedModImage? PrepareGfAtlas(TextureBuildContext context, long byteBudget)
    {
        if (context.NativeAtlas is not { UnsupportedReason: null } address || FindGfAtlas(context) is not { } file)
        {
            return null;
        }
        DecodedModImage? source = ModImageDecoder.TryDecodeForPreload(file, byteBudget);
        if (source is not null)
        {
            _ = GfAtlasScale(file, source.Image, address.CanvasWidth, address.CanvasHeight);
        }
        return source;
    }

    /// <summary>Checks whether the live atlas lookup selects a mod file without opening that file.</summary>
    public bool HasGfAtlasReplacement(TextureBuildContext context) => FindGfAtlas(context) is not null;

    /// <summary>Retains the selected versioned BC7 source and any requested pixel preparation within the byte budgets.</summary>
    public (DecodedModImage Image, long EncodedBytes, long MaterializationBytes)? PrepareCompressedGfAtlas(TextureBuildContext context, long encodedBytes, long materializationBytes)
    {
        if (encodedBytes <= 0 || materializationBytes <= 0 || context.NativeAtlas is not { UnsupportedReason: null } address || FindGfAtlas(context) is not { } file)
        {
            return null;
        }
        var prepared = ModImageDecoder.TryRetainCompressedForPreload(file, encodedBytes, materializationBytes);
        if (prepared is { } compressed)
        {
            _ = GfAtlasScale(file, compressed.Image.Image, address.CanvasWidth, address.CanvasHeight);
            if (address.PrepareCropPixels)
            {
                foreach (PixelImage image in compressed.Image.MipLevels)
                {
                    if (Bc7TextureLevel.Find(image) is { } blocks)
                    {
                        _ = blocks.ReadPixels();
                    }
                }
            }
            else if (address.PrepareSceneCopyPixels && Bc7TextureLevel.Find(compressed.Image.Image) is { } sceneBlocks)
            {
                _ = sceneBlocks.ReadPixels();
            }
        }
        return prepared;
    }

    private ModFile? FindGfAtlas(TextureBuildContext context) => CandidateGfAtlasPaths(context).SelectMany(path => catalog.FindAll(ModFormat.Demaster, path)).FirstOrDefault();

    private GfAtlasPixels ReadGfAtlasPixels(GfAtlasCropKey key)
    {
        lock (gfAtlasCrops)
        {
            if (gfAtlasCrops.TryGetValue(key, out LinkedListNode<GfAtlasPixels>? cached))
            {
                recentGfAtlasCrops.Remove(cached);
                recentGfAtlasCrops.AddFirst(cached);
                return cached.Value;
            }
        }
        GfAtlasPixels pixels = BuildGfAtlasPixels(key);
        if (pixels.Bytes > GfAtlasCropBytes)
        {
            return pixels;
        }
        lock (gfAtlasCrops)
        {
            if (gfAtlasCrops.TryGetValue(key, out LinkedListNode<GfAtlasPixels>? existing))
            {
                recentGfAtlasCrops.Remove(existing);
                recentGfAtlasCrops.AddFirst(existing);
                return existing.Value;
            }
            while (recentGfAtlasCrops.Last is { } oldest && (gfAtlasCrops.Count >= GfAtlasCropCount || retainedGfAtlasBytes > GfAtlasCropBytes - pixels.Bytes))
            {
                retainedGfAtlasBytes -= oldest.Value.Bytes;
                gfAtlasCrops.Remove(oldest.Value.Key);
                recentGfAtlasCrops.RemoveLast();
            }
            gfAtlasCrops.Add(key, recentGfAtlasCrops.AddFirst(pixels));
            retainedGfAtlasBytes += pixels.Bytes;
            return pixels;
        }
    }

    private GfAtlasPixels BuildGfAtlasPixels(GfAtlasCropKey address)
    {
        ModFile file = address.File;
        DecodedModImage decoded = ModImageDecoder.DecodeWholeContent(file);
        int scale = GfAtlasScale(file, decoded.Image, address.CanvasWidth, address.CanvasHeight);
        long bytes = decoded.MipLevels.Sum(image => (long)image.Width * image.Height * 4) + (Bc7TextureLevel.Find(decoded.Image)?.EncodedFileBytes ?? 0);
        if (address.X == 0 && address.Y == 0 && address.SampleXOffset == 0 && address.Width == address.CanvasWidth && address.Height == address.CanvasHeight)
        {
            return new(address, decoded, decoded.MipLevels, scale, bytes);
        }
        List<PixelImage> levels = [];
        foreach (PixelImage image in decoded.MipLevels)
        {
            if ((long)address.X * image.Width % address.CanvasWidth != 0 || (long)address.Y * image.Height % address.CanvasHeight != 0 || (long)address.Width * image.Width % address.CanvasWidth != 0 || (long)address.Height * image.Height % address.CanvasHeight != 0 || (long)address.SampleXOffset * image.Width % address.CanvasWidth != 0)
            {
                break;
            }
            int x = (int)((long)address.X * image.Width / address.CanvasWidth);
            int y = (int)((long)address.Y * image.Height / address.CanvasHeight);
            int width = (int)((long)address.Width * image.Width / address.CanvasWidth);
            int height = (int)((long)address.Height * image.Height / address.CanvasHeight);
            if (width == 0 || height == 0)
            {
                break;
            }
            int sourceX = checked(x + (int)((long)address.SampleXOffset * image.Width / address.CanvasWidth));
            Bc7TextureLevel? blocks = Bc7TextureLevel.Find(image);
            // Preparing a block crop before the shared pixels would shift a first decode to a later clamped window.
            if (blocks is { HasReadPixels: true } && blocks.TryCropAligned(sourceX, y, width, height) is { } compressedCrop)
            {
                levels.Add(compressedCrop);
                // Reserve bytes for the aligned BC7 blocks and any later RGBA materialization.
                bytes += (long)width * height * 5;
                continue;
            }
            PixelImage crop = new(width, height);
            int copyWidth = Math.Clamp(image.Width - sourceX, 0, width);
            ReadOnlySpan<Rgba32> sourcePixels = blocks is not null ? blocks.ReadPixels() : image.Pixels;
            for (int row = 0; row < height; row++)
            {
                Span<Rgba32> target = crop.Pixels.AsSpan(row * width, width);
                if (copyWidth > 0)
                {
                    sourcePixels.Slice((y + row) * image.Width + sourceX, copyWidth).CopyTo(target);
                }
                if (copyWidth < width)
                {
                    target[copyWidth..].Fill(sourcePixels[(y + row) * image.Width + image.Width - 1]);
                }
            }
            levels.Add(crop);
            bytes += (long)width * height * 4;
        }
        return new(address, decoded, levels.AsReadOnly(), scale, bytes);
    }

    private static int GfAtlasScale(ModFile file, PixelImage image, int width, int height)
    {
        if (image.Width <= 0 || image.Height <= 0 || image.Width % width != 0 || image.Height % height != 0 || image.Width / width != image.Height / height)
        {
            throw new ModTextureLoadException(file.PackageId, file.RelativePath, new InvalidDataException("Whole native GF atlas replacements require equal positive integral scale over their source-published canvas."));
        }
        return image.Width / width;
    }
}
