using System.Buffers.Binary;
using Albeoris.Games.FF8.Imaging;
using Albeoris.Games.FF8.Imaging.Map;
using Albeoris.Games.FF8.Imaging.Mim;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

/// <summary>Preserves the original CLUT STP bit for textured primitive composition.</summary>
public static class FieldBackgroundTileDecoder
{
    /// <summary>Retains source indices so a PC page's captured alpha palette can differ from the primitive CLUT.</summary>
    public static FieldBackgroundIndexedSource? IndexedSource(MimFile mim, MapTile tile)
    {
        int texturePage = tile.PackedTexture | tile.Unknown << 8;
        int depth = TextureDepth(tile);
        if (depth > 1)
        {
            return null;
        }
        byte[] indices = new byte[MimFile.TileSize * MimFile.TileSize];
        int pageOffset = checked(tile.TextureId * 128);
        int sourceX = depth == 1 ? tile.SourceX : tile.SourceX / 2;
        int sourceWidth = depth == 1 ? MimFile.TileSize : (MimFile.TileSize + (tile.SourceX & 1) + 1) / 2;
        for (int y = 0; y < MimFile.TileSize; y++)
        {
            int source = checked(pageOffset + (tile.SourceY + y) * mim.TextureStride + sourceX);
            if (source < 0 || sourceWidth > mim.TextureData.Length - source)
            {
                throw new InvalidDataException("Original MAP tile addresses outside its MIM atlas.");
            }
            for (int x = 0; x < MimFile.TileSize; x++)
            {
                int nibble = x + (tile.SourceX & 1);
                byte packed = mim.TextureData[source + (depth == 1 ? x : nibble / 2)];
                indices[y * MimFile.TileSize + x] = depth == 1 ? packed : (byte)(packed >> (4 * (nibble & 1)) & 15);
            }
        }
        return new((ushort)(texturePage & 0x19F), indices, mim.Colors);
    }

    /// <summary>4677D0's black RGB and exact ARGB4444 alpha for the PC alpha-only texture profile.</summary>
    public static Rgba32 SubtractiveColor(ushort word, byte shift)
    {
        if (shift > 1)
        {
            throw new NotSupportedException("Native field alpha texture preparation requires the observed palette shift0 or1.");
        }
        int sum = (word & 31) + (word >> 5 & 31) + (word >> 10 & 31);
        byte alpha = (byte)(17 * Math.Min(15, sum >> (shift + 3)));
        return new(0, 0, 0, alpha);
    }

    public static bool SupportsAtlas(IReadOnlyList<MapTile> tiles)
    {
        foreach (MapTile tile in tiles)
        {
            int depth = TextureDepth(tile);
            if (depth == 3 || tile.SourceX % MimFile.TileSize != 0 || tile.SourceY % MimFile.TileSize != 0 || tile.SourceX + MimFile.TileSize > (256 >> depth))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Maps each native source identity to its first MAP-record slot in the packed background atlas.</summary>
    public static IReadOnlyList<TextureSourceAddress> AtlasAddresses(ResourceKey owner, IReadOnlyList<MapTile> tiles)
    {
        if (tiles.Count == 0)
        {
            return [];
        }
        int columns = checked((tiles.Count + 15) / 16);
        int width = checked(columns * MimFile.TileSize);
        bool supported = SupportsAtlas(tiles);
        string subresource = supported ? "background-atlas" : "background-atlas-unsupported-source";
        Dictionary<(int Texture, int X, int Y, int Depth, int Palette), int> first = [];
        TextureSourceAddress[] addresses = new TextureSourceAddress[tiles.Count];
        for (int index = 0; index < tiles.Count; index++)
        {
            MapTile tile = tiles[index];
            int depth = TextureDepth(tile);
            var identity = (tile.TextureId, tile.SourceX / MimFile.TileSize, tile.SourceY / MimFile.TileSize, depth, depth == 2 ? 0 : tile.PaletteId);
            if (!first.TryGetValue(identity, out int slot))
            {
                slot = index;
                first.Add(identity, slot);
            }
            addresses[index] = new(owner, subresource, 0, slot % columns * MimFile.TileSize, slot / columns * MimFile.TileSize, MimFile.TileSize, MimFile.TileSize, width, 256);
        }
        return addresses;
    }

    public static TextureSourceAddress Address(ResourceKey owner, MapTile tile)
    {
        return Address(owner, tile, null);
    }

    public static TextureSourceAddress Address(ResourceKey owner, MapTile tile, MimFile? mim)
    {
        return new(owner, $"page/{16 + tile.TextureId}", tile.PaletteId, tile.SourceX, tile.SourceY, MimFile.TileSize, MimFile.TileSize, 256, 256)
        {
            FieldTexturePage = (ushort)(tile.PackedTexture | tile.Unknown << 8),
            StpPalette = mim is null ? TextureStpPalette.None : ClassifyStpPalette(mim, tile)
        };
    }

    internal static TextureSourceRegion SourceRegion(MapTile tile)
    {
        return new(tile.TextureId * 64, 256, BitsPerPixel(tile));
    }

    private static int TextureDepth(MapTile tile) => ((tile.PackedTexture | tile.Unknown << 8) >> 7) & 3;

    private static int BitsPerPixel(MapTile tile) => TextureDepth(tile) == 2 ? 16 : tile.Uses8BitIndices ? 8 : 4;

    private static TextureStpPalette ClassifyStpPalette(MimFile mim, MapTile tile)
    {
        if (TextureDepth(tile) == 2 || ((tile.PackedTexture >> 5) & 3) == 0 || tile.BlendMode is MapBlendMode.None or MapBlendMode.Subtract)
        {
            return TextureStpPalette.None;
        }
        ReadOnlySpan<ushort> palette = mim.Colors.AsSpan(tile.PaletteId * MimFile.ColorsPerPalette, tile.Uses8BitIndices ? 256 : 16);
        if (!palette.ContainsAnyInRange((ushort)0x8000, ushort.MaxValue))
        {
            return TextureStpPalette.None;
        }
        return palette.ContainsAnyInRange((ushort)1, (ushort)0x7FFF) ? TextureStpPalette.Mixed : TextureStpPalette.AllVisible;
    }

    public static PixelImage Decode(MimFile mim, MapTile tile)
    {
        PixelImage image = new(MimFile.TileSize, MimFile.TileSize);
        int bitsPerPixel = BitsPerPixel(tile);
        int pageOffset = checked(tile.TextureId * 128);
        int sourceX = tile.SourceX * bitsPerPixel / 8;
        int sourceWidth = MimFile.TileSize * bitsPerPixel / 8;
        for (int y = 0; y < MimFile.TileSize; y++)
        {
            int source = checked(pageOffset + (tile.SourceY + y) * mim.TextureStride + sourceX);
            if (source < 0 || sourceWidth > mim.TextureData.Length - source)
            {
                throw new InvalidDataException("Original MAP tile addresses outside its MIM atlas.");
            }
            if (bitsPerPixel == 16)
            {
                for (int x = 0; x < MimFile.TileSize; x++)
                {
                    ushort word = BinaryPrimitives.ReadUInt16LittleEndian(mim.TextureData.AsSpan(source + x * sizeof(ushort)));
                    image[x, y] = Rgba32.FromPsxBgr555(word);
                }
            }
            else
            {
                for (int x = 0; x < MimFile.TileSize; x++)
                {
                    byte packed = mim.TextureData[source + x * bitsPerPixel / 8];
                    int index = bitsPerPixel == 8 ? packed : packed >> (4 * (x & 1)) & 15;
                    image[x, y] = mim.GetColor(tile.PaletteId, index);
                }
            }
        }
        return image;
    }
}
