using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods;

public sealed record DecodedModImage(PixelImage Image, IReadOnlyList<PixelImage> MipLevels);

/// <summary>CPU decoding shared by texture-package adapters. MipLevels includes the base image.</summary>
public static class ModImageDecoder
{
    private static readonly ConditionalWeakTable<ModFile, DecodedFileCache> decodedFiles = new();
    private readonly record struct CompressedPreloadBudget(long EncodedBytes, long MaterializationBytes);

    /// <summary>Reuses living mip images across catalog generations without retaining unloaded images or files.</summary>
    public static DecodedModImage Decode(ModFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return decodedFiles.GetValue(file, _ => new DecodedFileCache()).Get(file, null)!;
    }

    internal static DecodedModImage DecodeWholeContent(ModFile file) => DecodeContent(file, true, null);

    internal static DecodedModImage DecodeContent(ModFile file, bool retainBc7, DemasterTextureResolver.BattleContentRetention? retention)
    {
        return decodedFiles.GetValue(file, _ => new DecodedFileCache()).Get(file, null, retainBc7, retention: retention)!;
    }

    internal static DecodedModImage? TryPrepareBc7Content(ModFile file, byte[] retainedBytes)
    {
        return decodedFiles.GetValue(file, _ => new DecodedFileCache()).Get(file, null, retainBc7: true, preparedBytes: retainedBytes);
    }

    internal static DecodedModImage? TryDecodeForPreload(ModFile file, long byteBudget, bool retainBc7 = false)
    {
        return decodedFiles.GetValue(file, _ => new DecodedFileCache()).Get(file, byteBudget, retainBc7);
    }

    internal static (DecodedModImage Image, long EncodedBytes, long MaterializationBytes)? TryRetainCompressedForPreload(ModFile file, long encodedBytes, long materializationBytes)
    {
        CompressedPreloadBudget budget = new(encodedBytes, materializationBytes);
        DecodedModImage? image = decodedFiles.GetValue(file, _ => new DecodedFileCache()).Get(file, null, compressedBudget: budget);
        return image is not null && MeasureCompressedImage(image, budget) is { } cost ? (image, cost.EncodedBytes, cost.MaterializationBytes) : null;
    }

    private sealed class DecodedFileCache
    {
        private readonly object sync = new();
        private object? fileVersion;
        private WeakReference<PixelImage>[]? levels;

        public DecodedModImage? Get(ModFile file, long? byteBudget, bool retainBc7 = false, CompressedPreloadBudget? compressedBudget = null, DemasterTextureResolver.BattleContentRetention? retention = null, byte[]? preparedBytes = null)
        {
            lock (sync)
            {
                if (levels is not null)
                {
                    PixelImage[] living = new PixelImage[levels.Length];
                    bool complete = true;
                    for (int i = 0; i < levels.Length; i++)
                    {
                        if (!levels[i].TryGetTarget(out PixelImage? image))
                        {
                            complete = false;
                            break;
                        }
                        living[i] = image;
                    }
                    if (complete)
                    {
                        if (preparedBytes is not null || byteBudget is long limit && living.Sum(image => (long)image.Width * image.Height * 4) > limit)
                        {
                            return null;
                        }
                        return new(living[0], Array.AsReadOnly(living));
                    }
                }
                object? sourceVersion = (retainBc7 || compressedBudget.HasValue) && file.OpenTextureVersion is not null ? fileVersion ??= new object() : null;
                DecodedModImage? decoded = preparedBytes is null
                    ? DecodeFile(file, byteBudget, retainBc7, compressedBudget, sourceVersion, retention)
                    : RetainBc7(preparedBytes, file.RelativePath, sourceVersion);
                if (decoded is null)
                {
                    return null;
                }
                levels = decoded.MipLevels.Select(image => new WeakReference<PixelImage>(image)).ToArray();
                return decoded;
            }
        }
    }

    private static DecodedModImage? DecodeFile(ModFile file, long? byteBudget, bool retainBc7, CompressedPreloadBudget? compressedBudget, object? fileVersion, DemasterTextureResolver.BattleContentRetention? retention)
    {
        try
        {
            if (compressedBudget is { } compressed)
            {
                return RetainCompressedFile(file, compressed, fileVersion);
            }
            if (byteBudget is long limit && !FitsPreloadBudget(file, limit))
            {
                return null;
            }
            ReadOnlyMemory<byte> bytes;
            if (retention?.Read(file) is { } retained)
            {
                bytes = retained;
            }
            else if (retainBc7 && file.RelativePath.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) && file.OpenTextureVersion is { } open)
            {
                using FileStream input = open();
                byte[] snapshot = GC.AllocateUninitializedArray<byte>(checked((int)input.Length));
                input.ReadExactly(snapshot);
                bytes = snapshot;
            }
            else
            {
                bytes = file.ReadTextureContent();
            }
            if (byteBudget is long budget && (bytes.Length > budget || TextureImageDecoder.EstimateDecodedBytes(bytes.Span, file.RelativePath) > budget))
            {
                return null;
            }
            if (retainBc7 && RetainBc7(bytes, file.RelativePath, fileVersion) is { } source)
            {
                return source;
            }
            DecodedTextureImage image = TextureImageDecoder.Decode(bytes.Span, file.RelativePath);
            return new(image.Image, image.MipLevels);
        }
        catch (Exception exception) when (exception is not (ModTextureLoadException or OutOfMemoryException or OperationCanceledException))
        {
            throw new ModTextureLoadException(file.PackageId, file.RelativePath, exception);
        }
    }

    private static CompressedPreloadBudget? MeasureCompressedImage(DecodedModImage image, CompressedPreloadBudget budget)
    {
        if (Bc7TextureLevel.Find(image.Image) is not { } source || source.EncodedFileBytes > budget.EncodedBytes || image.MipLevels.Any(mip => mip.HasExposedPixels))
        {
            return null;
        }
        long materializationBytes = image.MipLevels.Sum(mip => (long)mip.Width * mip.Height * 4);
        return materializationBytes <= budget.MaterializationBytes ? new(source.EncodedFileBytes, materializationBytes) : null;
    }

    private static DecodedModImage? RetainCompressedFile(ModFile file, CompressedPreloadBudget budget, object? fileVersion)
    {
        if (file.OpenTextureVersion is not { } open)
        {
            return null;
        }
        using FileStream stream = open();
        if (stream.Length > budget.EncodedBytes)
        {
            return null;
        }
        Span<byte> header = stackalloc byte[148];
        int read = stream.ReadAtLeast(header, header.Length, false);
        if (!TextureImageDecoder.HasBc7LevelHeader(header[..read], file.RelativePath) || TextureImageDecoder.EstimateDecodedBytes(header[..read], file.RelativePath) > budget.MaterializationBytes)
        {
            return null;
        }
        byte[] bytes = GC.AllocateUninitializedArray<byte>(checked((int)stream.Length));
        header.CopyTo(bytes);
        stream.ReadExactly(bytes.AsSpan(header.Length));
        return RetainBc7(bytes, file.RelativePath, fileVersion);
    }

    private static DecodedModImage? RetainBc7(ReadOnlyMemory<byte> bytes, string relativePath, object? fileVersion)
    {
        return TextureImageDecoder.RetainBc7Levels(bytes, relativePath, fileVersion) is { } image ? new(image.Image, image.MipLevels) : null;
    }

    private static bool FitsPreloadBudget(ModFile file, long byteBudget)
    {
        if (file.OpenTextureVersion is not { } open)
        {
            return false;
        }
        using FileStream stream = open();
        if (stream.Length > byteBudget)
        {
            return false;
        }
        Span<byte> header = stackalloc byte[128];
        int read = stream.ReadAtLeast(header, header.Length, false);
        return TextureImageDecoder.EstimateDecodedBytes(header[..read], file.RelativePath) <= byteBudget;
    }

    public static DecodedModImage Decode(byte[] bytes, string path)
    {
        DecodedTextureImage decoded = TextureImageDecoder.Decode(bytes, path);
        return new DecodedModImage(decoded.Image, decoded.MipLevels);
    }
}
