using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Remastered;

public sealed partial class RemasteredGameDataSource
{
    private const int StockGfScale = 3;
    private const int StockGfRowHeight = 128 * StockGfScale;
    private const int StockGfAtlasLimit = 16;
    private const long StockGfAtlasByteLimit = 64L * 1024 * 1024;
    private readonly Dictionary<StockGfAtlasKey, LinkedListNode<StockGfAtlasEntry>> stockGfAtlases = [];
    private readonly LinkedList<StockGfAtlasEntry> stockGfAtlasOrder = [];
    private long stockGfAtlasBytes;

    private readonly record struct StockGfAtlasKey(string Name, string Variant, int FirstImage, int ImageCount, int CanvasWidth)
    {
        internal string Path(int row) => $"textures/battle.fs/hd_new/{Name}_{FirstImage + row}{Variant}.png";
        internal long ByteLength => (long)CanvasWidth * StockGfScale * StockGfRowHeight * 2 * 4;
    }

    private sealed record StockGfAtlasEntry(StockGfAtlasKey Key, StockGfAtlas? Atlas)
    {
        internal long Bytes => Atlas is null ? 0 : Key.ByteLength;
    }

    private sealed class StockGfAtlas(PixelImage image, string origin)
    {
        private sealed record Crop(int X, int Y, WeakReference<PixelImage> Pixels);
        private Crop? lastCrop;

        internal PixelImage Image { get; } = image;
        internal string Origin { get; } = origin;
        internal Lazy<PixelImage> SamplingImage { get; } = new(() => image);

        internal PixelImage Select(int x, int y, int width, int height)
        {
            if (x == 0 && y == 0 && width == Image.Width && height == Image.Height)
            {
                return Image;
            }
            // VRAM revisions can select the same installed pixels with different sampler bindings.
            // Share only a still-live crop, without keeping another allocation resident.
            Crop? previous = Volatile.Read(ref lastCrop);
            if (previous is not null && previous.X == x && previous.Y == y && previous.Pixels.TryGetTarget(out PixelImage? cached) && cached.Width == width && cached.Height == height)
            {
                return cached;
            }
            PixelImage selected = CropStockGfAtlas(Image, x, y, width, height);
            Volatile.Write(ref lastCrop, new(x, y, new(selected)));
            return selected;
        }
    }

    private TextureReplacement? ResolveStockGfAtlas(TextureBuildContext context)
    {
        if (context.Source.Edition != GameDataEdition.Remastered || context.NativeAtlas is not { } address || !TryStockGfAtlasKey(address, out StockGfAtlasKey key))
        {
            return null;
        }
        if (GetStockGfAtlas(key) is not { } atlas)
        {
            return null;
        }

        int x = (address.X + address.SampleXOffset) * StockGfScale;
        int y = address.Y * StockGfScale;
        int width = address.Width * StockGfScale;
        int height = address.Height * StockGfScale;
        PixelImage selected = atlas.Select(x, y, width, height);
        return new(selected, atlas.Origin, context.LogicalWidth, context.LogicalHeight)
        {
            NativeBattleSampling = new(TextureNativeBattleAllocation.EffectAtlas, atlas.SamplingImage, x, y, width, height) { Resident = address.SamplerResident }
        };
    }

    public PixelImage? PrepareInstalledGfAtlas(TextureSourceAtlasAddress address, long byteBudget)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return TryStockGfAtlasKey(address, out StockGfAtlasKey key) && key.ByteLength <= byteBudget ? GetStockGfAtlas(key)?.Image : null;
    }

    private static bool TryStockGfAtlasKey(TextureSourceAtlasAddress address, out StockGfAtlasKey key)
    {
        key = default;
        if (address is not { UnsupportedReason: null, CanvasHeight: 256 } || address.CanvasWidth is not (256 or 384 or 512) || address.FirstImage is < 0 or > 6 || address.Name is not { Length: 6 } || !address.Name.StartsWith("mag", StringComparison.OrdinalIgnoreCase) || address.Name.AsSpan(3).IndexOfAnyExceptInRange('0', '9') >= 0)
        {
            return false;
        }
        address.Validate();
        key = new(address.Name, address.Variant, address.FirstImage, address.ImageCount, address.CanvasWidth);
        return true;
    }

    private StockGfAtlas? GetStockGfAtlas(StockGfAtlasKey key)
    {
        lock (stockGfAtlases)
        {
            if (stockGfAtlases.TryGetValue(key, out LinkedListNode<StockGfAtlasEntry>? cached))
            {
                stockGfAtlasOrder.Remove(cached);
                stockGfAtlasOrder.AddFirst(cached);
                return cached.Value.Atlas;
            }
            StockGfAtlasEntry entry = new(key, ReadStockGfAtlas(key));
            while (stockGfAtlasOrder.Last is { } oldest && (stockGfAtlases.Count >= StockGfAtlasLimit || stockGfAtlasBytes > StockGfAtlasByteLimit - entry.Bytes))
            {
                stockGfAtlases.Remove(oldest.Value.Key);
                stockGfAtlasBytes -= oldest.Value.Bytes;
                stockGfAtlasOrder.RemoveLast();
            }
            stockGfAtlases.Add(key, stockGfAtlasOrder.AddFirst(entry));
            stockGfAtlasBytes += entry.Bytes;
            return entry.Atlas;
        }
    }

    private StockGfAtlas? ReadStockGfAtlas(StockGfAtlasKey key)
    {
        int width = key.CanvasWidth * StockGfScale;
        PixelImage? atlas = null;
        string[] origins = new string[key.ImageCount];
        for (int row = 0; row < key.ImageCount; row++)
        {
            string path = key.Path(row);
            // Loose markers belong to the separate mod resolver. This provider reads the installed archive rows.
            if (FindStockFile(path) is not { } file)
            {
                return null;
            }
            using Stream stream = file.OpenRead();
            byte[] encoded = Read(stream);
            if (TextureImageDecoder.EstimateDecodedBytes(encoded, path) > (long)width * StockGfRowHeight * 4)
            {
                return null;
            }
            PixelImage image = TextureImageDecoder.Decode(encoded, path).Image;
            if (image.Width != StockGfRowHeight && image.Width != width || image.Height != StockGfRowHeight && !(image.Width == 768 && image.Height == 192))
            {
                return null;
            }
            atlas ??= new(width, StockGfRowHeight * 2);
            for (int line = 0; line < image.Height; line++)
            {
                image.Pixels.AsSpan(line * image.Width, image.Width).CopyTo(atlas.Pixels.AsSpan((row * StockGfRowHeight + line) * width, image.Width));
            }
            origins[row] = file.Origin;
        }
        return new(atlas!, string.Join(" + ", origins));
    }

    private static PixelImage CropStockGfAtlas(PixelImage atlas, int x, int y, int width, int height)
    {
        PixelImage crop = new(width, height);
        int copyWidth = Math.Clamp(atlas.Width - x, 0, width);
        for (int row = 0; row < height; row++)
        {
            ReadOnlySpan<Rgba32> source = atlas.Pixels.AsSpan((y + row) * atlas.Width, atlas.Width);
            Span<Rgba32> target = crop.Pixels.AsSpan(row * width, width);
            if (copyWidth > 0)
            {
                source.Slice(x, copyWidth).CopyTo(target);
            }
            target[copyWidth..].Fill(source[^1]);
        }
        return crop;
    }

    private void ClearStockGfAtlases()
    {
        lock (stockGfAtlases)
        {
            stockGfAtlases.Clear();
            stockGfAtlasOrder.Clear();
            stockGfAtlasBytes = 0;
        }
    }
}
