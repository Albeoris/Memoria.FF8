using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Remastered;

public sealed partial class RemasteredGameDataSource
{
    private const int StockGfScale = 3;
    private const int StockGfRowHeight = 128 * StockGfScale;
    // At most twelve 1536 by 768 RGBA atlases fit within the retained pixel budget.
    private const int StockGfAtlasLimit = 12;
    private readonly Dictionary<StockGfAtlasKey, StockGfAtlas?> stockGfAtlases = [];
    private readonly Queue<StockGfAtlasKey> stockGfAtlasOrder = [];

    private readonly record struct StockGfAtlasKey(string Name, string Variant, int FirstImage, int ImageCount, int CanvasWidth)
    {
        internal string Path(int row) => $"textures/battle.fs/hd_new/{Name}_{FirstImage + row}{Variant}.png";
    }

    private sealed record StockGfAtlas(PixelImage Image, string Origin)
    {
        internal Lazy<PixelImage> SamplingImage { get; } = new(() => Image);
    }

    private TextureReplacement? ResolveStockGfAtlas(TextureBuildContext context)
    {
        if (context.Source.Edition != GameDataEdition.Remastered || context.NativeAtlas is not { UnsupportedReason: null, CanvasHeight: 256 } address || address.CanvasWidth is not (256 or 384 or 512) || address.FirstImage is < 0 or > 6 || address.Name is not { Length: 6 } || !address.Name.StartsWith("mag", StringComparison.OrdinalIgnoreCase) || address.Name.AsSpan(3).IndexOfAnyExceptInRange('0', '9') >= 0)
        {
            return null;
        }
        address.Validate();
        StockGfAtlasKey key = new(address.Name, address.Variant, address.FirstImage, address.ImageCount, address.CanvasWidth);
        if (GetStockGfAtlas(key) is not { } atlas)
        {
            return null;
        }

        int x = (address.X + address.SampleXOffset) * StockGfScale;
        int y = address.Y * StockGfScale;
        int width = address.Width * StockGfScale;
        int height = address.Height * StockGfScale;
        PixelImage selected = CropStockGfAtlas(atlas.Image, x, y, width, height);
        return new(selected, atlas.Origin, context.LogicalWidth, context.LogicalHeight)
        {
            NativeBattleSampling = new(TextureNativeBattleAllocation.EffectAtlas, atlas.SamplingImage, x, y, width, height) { Resident = address.SamplerResident }
        };
    }

    private StockGfAtlas? GetStockGfAtlas(StockGfAtlasKey key)
    {
        lock (stockGfAtlases)
        {
            if (stockGfAtlases.TryGetValue(key, out StockGfAtlas? atlas))
            {
                return atlas;
            }
            atlas = ReadStockGfAtlas(key);
            if (stockGfAtlases.Count == StockGfAtlasLimit)
            {
                stockGfAtlases.Remove(stockGfAtlasOrder.Dequeue());
            }
            stockGfAtlases.Add(key, atlas);
            stockGfAtlasOrder.Enqueue(key);
            return atlas;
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
        if (x == 0 && y == 0 && width == atlas.Width && height == atlas.Height)
        {
            return atlas;
        }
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
        }
    }
}
