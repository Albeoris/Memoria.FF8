using System.Numerics;
using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7FieldRenderer
{
    private sealed class FieldBackgroundAtlas
    {
        private const int PageSize = 1024;
        private const int CellSize = 16;
        private readonly PcFieldBackground background;
        private readonly PcFieldPalettes palettes;
        private readonly Dictionary<PcFieldTile, AtlasSlot> slots;
        private readonly List<AtlasPage> pages = [];
        private readonly Dictionary<int, AtlasPalette> indexedPalettes = [];

        public FieldBackgroundAtlas(PcFieldBackground background, PcFieldPalettes palettes, IReadOnlyList<PcFieldTile> tiles)
        {
            this.background = background;
            this.palettes = palettes;
            slots = new(tiles.Count);
            int x = 0;
            int y = 0;
            int rowHeight = 0;
            foreach (PcFieldTile tile in tiles)
            {
                int size = tile.PixelSize;
                if (x + size > PageSize)
                {
                    x = 0;
                    y += rowHeight;
                    rowHeight = 0;
                }
                if (y + size > PageSize)
                {
                    pages.Add(new(y + rowHeight));
                    x = 0;
                    y = 0;
                    rowHeight = 0;
                }
                slots.Add(tile, new(pages.Count, x, y, size));
                x += size;
                rowHeight = Math.Max(rowHeight, size);
            }
            if (rowHeight > 0)
            {
                pages.Add(new(y + rowHeight));
            }
        }

        public void UpdatePalettes(IReadOnlyList<ushort[]>? liveRows)
        {
            if (liveRows is not null && (liveRows.Count != palettes.Palettes.Count || liveRows.Any(row => row.Length != palettes.ColorsPerPalette)))
            {
                throw new InvalidDataException("FFVII presented palette dimensions differ from the selected field.");
            }

            foreach ((int id, AtlasPalette palette) in indexedPalettes)
            {
                PaletteIndices changed = palette.Update(ReadPalette(id, liveRows), ExchangeTransparency(id, liveRows));
                if (changed.IsEmpty)
                {
                    continue;
                }
                foreach (IndexedTile tile in palette.Tiles)
                {
                    if (tile.Used.Intersects(changed))
                    {
                        Paint(tile, palette);
                    }
                }
            }
        }

        public BackgroundAtlasRegion Admit(PcFieldTile tile, IReadOnlyList<ushort[]>? liveRows)
        {
            AtlasSlot slot = slots[tile];
            AtlasPage page = pages[slot.Page];
            if (!slot.Admitted)
            {
                PcFieldTexturePage source = ReadBackgroundTilePage(background, tile);
                if (source.Depth == 2 || tile.PaletteId >= palettes.Palettes.Count)
                {
                    // Direct RGB565 and the synthetic black/white rows never depend on script palette loads.
                    PixelImage decoded = DecodeTile(background, palettes, tile);
                    PixelImage destination = page.GetImage();
                    for (int row = 0; row < slot.Size; row++)
                    {
                        decoded.Pixels.AsSpan(row * slot.Size, slot.Size).CopyTo(destination.Pixels.AsSpan((slot.Y + row) * PageSize + slot.X, slot.Size));
                    }
                    page.Mark(slot);
                }
                else
                {
                    int id = tile.PaletteId;
                    if (id < 0)
                    {
                        throw new InvalidDataException("FFVII background tile selects a palette outside the native texture palette bank.");
                    }
                    if (!indexedPalettes.TryGetValue(id, out AtlasPalette? palette))
                    {
                        palette = new(ReadPalette(id, liveRows), ExchangeTransparency(id, liveRows));
                        indexedPalettes.Add(id, palette);
                    }
                    byte[] indices = new byte[slot.Size * slot.Size];
                    PaletteIndices used = default;
                    for (int row = 0; row < slot.Size; row++)
                    {
                        for (int x = 0; x < slot.Size; x++)
                        {
                            int index = source.GetIndex(tile.EffectiveSourceX + x, tile.EffectiveSourceY + row);
                            if ((uint)index >= palette.Colors.Length)
                            {
                                throw new InvalidDataException("FFVII background tile selects an index outside its palette.");
                            }
                            indices[row * slot.Size + x] = (byte)index;
                            used.Add(index);
                        }
                    }
                    IndexedTile indexed = new(slot, indices, used);
                    Paint(indexed, palette);
                    palette.Tiles.Add(indexed);
                }
                slots[tile] = slot with { Admitted = true };
            }

            PixelImage image = page.GetImage();
            return new(image, new(slot.X / (float)image.Width, slot.Y / (float)image.Height), new((slot.X + slot.Size) / (float)image.Width, (slot.Y + slot.Size) / (float)image.Height));
        }

        public void Publish()
        {
            foreach (AtlasPage page in pages)
            {
                page.Publish();
            }
        }

        private IReadOnlyList<ushort> ReadPalette(int row, IReadOnlyList<ushort[]>? liveRows) => liveRows is null ? palettes.Palettes[row] : liveRows[row];

        private bool ExchangeTransparency(int row, IReadOnlyList<ushort[]>? liveRows) => liveRows is null && background.PaletteHasTransparentColor[row] != 0;

        private void Paint(IndexedTile tile, AtlasPalette palette)
        {
            AtlasSlot slot = tile.Slot;
            AtlasPage page = pages[slot.Page];
            Rgba32[] destination = page.GetImage().Pixels;
            for (int row = 0; row < slot.Size; row++)
            {
                Span<Rgba32> output = destination.AsSpan((slot.Y + row) * PageSize + slot.X, slot.Size);
                ReadOnlySpan<byte> indices = tile.Indices.AsSpan(row * slot.Size, slot.Size);
                for (int x = 0; x < output.Length; x++)
                {
                    output[x] = palette.Colors[indices[x]];
                }
            }
            page.Mark(slot);
        }

        private readonly record struct AtlasSlot(int Page, int X, int Y, int Size, bool Admitted = false);
        private readonly record struct IndexedTile(AtlasSlot Slot, byte[] Indices, PaletteIndices Used);

        private struct PaletteIndices
        {
            private IndexWords words;

            [InlineArray(4)]
            private struct IndexWords
            {
                private ulong word;
            }

            public bool IsEmpty => (words[0] | words[1] | words[2] | words[3]) == 0;
            public bool Intersects(PaletteIndices other) => ((words[0] & other.words[0]) | (words[1] & other.words[1]) | (words[2] & other.words[2]) | (words[3] & other.words[3])) != 0;
            public void Add(int index) => words[index >> 6] |= 1UL << (index & 63);
        }

        private sealed class AtlasPalette
        {
            private readonly ushort[] words;
            public Rgba32[] Colors { get; }
            public List<IndexedTile> Tiles { get; } = [];

            public AtlasPalette(IReadOnlyList<ushort> row, bool exchange)
            {
                words = new ushort[Math.Min(row.Count, 256)];
                Colors = new Rgba32[words.Length];
                Update(row, exchange);
            }

            public PaletteIndices Update(IReadOnlyList<ushort> row, bool exchange)
            {
                PaletteIndices changed = default;
                for (int index = 0; index < words.Length; index++)
                {
                    ushort word = BackgroundPaletteWord(row, index, exchange);
                    if (word != words[index])
                    {
                        words[index] = word;
                        Colors[index] = DecodeBackgroundColor(word);
                        changed.Add(index);
                    }
                }
                return changed;
            }
        }

        private sealed class AtlasPage(int height)
        {
            private readonly ulong[] dirtyRows = new ulong[(int)BitOperations.RoundUpToPowerOf2((uint)height) / CellSize];
            private PixelImage? image;
            private TextureRegionUpdates? updates;
            private bool dirty;

            public PixelImage GetImage()
            {
                if (image is null)
                {
                    image = new(PageSize, dirtyRows.Length * CellSize);
                    updates = TextureRegionUpdates.Create(image);
                }
                return image;
            }

            public void Mark(AtlasSlot slot)
            {
                int size = slot.Size / CellSize;
                ulong cells = ((1UL << size) - 1) << (slot.X / CellSize);
                for (int row = slot.Y / CellSize; row < slot.Y / CellSize + size; row++)
                {
                    dirtyRows[row] |= cells;
                }
                dirty = true;
            }

            public void Publish()
            {
                if (dirty)
                {
                    updates!.Publish(dirtyRows);
                    dirty = false;
                }
            }
        }
    }
}
