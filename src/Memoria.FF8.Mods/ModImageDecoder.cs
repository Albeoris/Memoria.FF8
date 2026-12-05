using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Mods;

public sealed record DecodedModImage(PixelImage Image, IReadOnlyList<PixelImage> MipLevels);

/// <summary>CPU decoding shared by texture-package adapters. MipLevels includes the base image.</summary>
public static class ModImageDecoder
{
    private static readonly ConditionalWeakTable<ModFile, DecodedFileCache> decodedFiles = new();

    /// <summary>Reuses living mip images across catalog generations without retaining unloaded images or files.</summary>
    public static DecodedModImage Decode(ModFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return decodedFiles.GetValue(file, _ => new DecodedFileCache()).Get(file, null)!;
    }

    internal static DecodedModImage? TryDecodeForPreload(ModFile file, long byteBudget)
    {
        return decodedFiles.GetValue(file, _ => new DecodedFileCache()).Get(file, byteBudget);
    }

    private sealed class DecodedFileCache
    {
        private readonly object sync = new();
        private WeakReference<PixelImage>[]? levels;

        public DecodedModImage? Get(ModFile file, long? byteBudget)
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
                        return byteBudget is long limit && living.Sum(image => image.Pixels.LongLength * 4) > limit ? null : new DecodedModImage(living[0], Array.AsReadOnly(living));
                    }
                }
                DecodedModImage? decoded = DecodeFile(file, byteBudget);
                if (decoded is null)
                {
                    return null;
                }
                levels = decoded.MipLevels.Select(image => new WeakReference<PixelImage>(image)).ToArray();
                return decoded;
            }
        }
    }

    private static DecodedModImage? DecodeFile(ModFile file, long? byteBudget)
    {
        try
        {
            if (byteBudget is long limit && !FitsPreloadBudget(file, limit))
            {
                return null;
            }
            byte[] bytes = file.ReadBytes();
            if (byteBudget is long budget && (bytes.LongLength > budget || Memoria.FF8.Resources.TextureImageDecoder.EstimateDecodedBytes(bytes, file.RelativePath) > budget))
            {
                return null;
            }
            return Decode(bytes, file.RelativePath);
        }
        catch (Exception exception) when (exception is not (ModTextureLoadException or OutOfMemoryException or OperationCanceledException))
        {
            throw new ModTextureLoadException(file.PackageId, file.RelativePath, exception);
        }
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
        return Memoria.FF8.Resources.TextureImageDecoder.EstimateDecodedBytes(header[..read], file.RelativePath) <= byteBudget;
    }

    public static DecodedModImage Decode(byte[] bytes, string path)
    {
        Memoria.FF8.Resources.DecodedTextureImage decoded = Memoria.FF8.Resources.TextureImageDecoder.Decode(bytes, path);
        return new DecodedModImage(decoded.Image, decoded.MipLevels);
    }
}
