using System.IO.Hashing;
using System.Numerics;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7FieldRenderer
{
    private sealed class ExternalFieldPages(PcFieldBackground background, PcFieldPalettes palettes, PcFieldTextureSet textures)
    {
        private const int Size = PcFieldTexturePixels.Size;
        private const int CachedPixels = 16 * 1024 * 1024;
        private readonly Dictionary<(int Page, int Palette), Selection> selected = [];
        private readonly Dictionary<Func<PcTextureImage>, PixelImage> decoded = [];
        private readonly Queue<Func<PcTextureImage>> loadOrder = [];
        private int cachedPixels;
        private ushort[][]? initialRows;
        private uint[]? pagePixels;

        private sealed record Selection(PixelImage? Image, ushort[]? Palette);

        public bool InvalidatePalettes(IReadOnlyList<ushort[]>? liveRows)
        {
            bool changed = false;
            foreach (var (key, selection) in selected)
            {
                if (selection.Palette is { } previous && !previous.AsSpan().SequenceEqual(Row(key.Palette, liveRows)))
                {
                    selected.Remove(key);
                    changed = true;
                }
            }
            return changed;
        }

        public BackgroundAtlasRegion? Select(PcFieldTile tile, IReadOnlyList<ushort[]>? liveRows)
        {
            int page = tile.EffectiveTextureId;
            int palette = tile.PaletteId;
            if (palette < 0 || palette >= palettes.Palettes.Count && palettes.Palettes.Count != 0)
            {
                return null;
            }
            if (!selected.TryGetValue((page, palette), out Selection? selection))
            {
                PcFieldTexturePage source = ReadBackgroundTilePage(background, tile);
                ushort[]? row = null;
                ulong? frame = null;
                if (textures.IsAnimated(page, palette))
                {
                    row = source.Depth == 2 ? null : Row(palette, liveRows).ToArray();
                    pagePixels ??= new uint[Size * Size];
                    PcFieldTexturePixels.Decode(source, row, pagePixels);
                    frame = XxHash3.HashToUInt64(MemoryMarshal.AsBytes(pagePixels.AsSpan()));
                }
                Func<PcTextureImage>? decode = textures.Find(page, palette, frame);
                selection = new(decode is null ? null : Decode(decode), row);
                selected.Add((page, palette), selection);
            }
            if (selection.Image is not { } image)
            {
                return null;
            }
            Vector2 start = new(tile.EffectiveSourceX, tile.EffectiveSourceY);
            return new(image, start / Size, (start + new Vector2(tile.PixelSize)) / Size);
        }

        private ushort[] Row(int id, IReadOnlyList<ushort[]>? liveRows)
        {
            return (liveRows ?? (initialRows ??= palettes.CreateCachedBackgroundRows(background)))[id];
        }

        private PixelImage Decode(Func<PcTextureImage> load)
        {
            if (decoded.TryGetValue(load, out PixelImage? image))
            {
                return image;
            }
            image = Ff7TextureDecoder.DecodeExternal(load());
            // Animated fields can contain hundreds of high-resolution frames. Keep visible selections and a bounded history for short loops.
            while (cachedPixels + image.Pixels.Length > CachedPixels && loadOrder.TryDequeue(out Func<PcTextureImage>? oldest))
            {
                cachedPixels -= decoded[oldest].Pixels.Length;
                decoded.Remove(oldest);
            }
            if (image.Pixels.Length <= CachedPixels)
            {
                loadOrder.Enqueue(load);
                decoded.Add(load, image);
                cachedPixels += image.Pixels.Length;
            }
            return image;
        }
    }
}
