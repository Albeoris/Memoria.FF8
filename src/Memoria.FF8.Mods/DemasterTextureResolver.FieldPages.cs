using System.Globalization;
using System.Text.RegularExpressions;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods;

public sealed partial class DemasterTextureResolver
{
    private const string FieldPageLayout = "native-field-background-page";
    private const string FieldPagePrefix = "textures/field_bg/";
    private static readonly Regex fieldPageTarget = new(@"\Atextures/field_bg/(?<prefix>[a-z0-9_]{2})/(?<map>[a-z0-9_]{2,})/\k<map>_(?<page>0|[1-9]|1[0-5])(?:_(?<palette>0|[1-9][0-9]{0,2}))?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private TextureReplacement? ResolveFieldPage(TextureBuildContext context)
    {
        if (!TryFieldPageAddress(context, out string map, out int nativePage, out TextureSourceAddress address))
        {
            return null;
        }
        if (address.FieldPaletteSlot == -1)
        {
            if (!fieldPageOwners.Contains((map, nativePage)))
            {
                return null;
            }
            if (!RequiresFieldPaletteSlot(context, map, nativePage, address))
            {
                return ResolveFieldPage(context, map, nativePage, address, 0);
            }
            return new(context.Original, context.Source.Id, 16, 16)
            {
                NativePaletteVariants = new(slot => ResolveFieldPage(context, map, nativePage, address, slot))
            };
        }
        return ResolveFieldPage(context, map, nativePage, address, address.FieldPaletteSlot ?? address.Palette);
    }

    public TexturePaletteBinding DescribePaletteBinding(TextureBuildContext context)
    {
        if (TryFieldPageAddress(context, out string map, out int page, out TextureSourceAddress address) && address.FieldPaletteSlot == -1)
        {
            if (!fieldPageOwners.Contains((map, page)))
            {
                return TexturePaletteBinding.Missing;
            }
            if (RequiresFieldPaletteSlot(context, map, page, address))
            {
                return TexturePaletteBinding.RequiresSlot;
            }
            return FieldBackgroundCandidates(map, page, 0).Any(path => catalog.FindAll(ModFormat.Demaster, path).Count != 0) ? TexturePaletteBinding.Resolved : TexturePaletteBinding.Missing;
        }
        return Resolve(context)?.PaletteBinding ?? TexturePaletteBinding.Missing;
    }

    private bool RequiresFieldPaletteSlot(TextureBuildContext context, string map, int page, TextureSourceAddress address)
    {
        bool directColor = address.FieldTexturePage is ushort nativePage ? (nativePage >> 7 & 3) == 2 : context.Region.BitsPerPixel == 16;
        return !directColor && fieldPagePaletteSlots.TryGetValue((map, page), out int[]? slots) && slots.Any(slot => CanUseFieldPaletteSlot(context, address, slot));
    }

    private static bool CanUseFieldPaletteSlot(TextureBuildContext context, TextureSourceAddress address, int slot)
    {
        if (address.FieldTexturePage is ushort page)
        {
            return Memoria.FF8.Runtime.NativeFieldPaletteSlots.CanAddress(page, slot);
        }
        return slot >= 0 && slot < (context.Region.BitsPerPixel == 8 ? 32 : 256);
    }

    private TextureReplacement? ResolveFieldPage(TextureBuildContext context, string map, int nativePage, TextureSourceAddress address, int paletteSlot)
    {
        foreach (string path in FieldBackgroundCandidates(map, nativePage, paletteSlot))
        {
            ModFile? file = catalog.FindAll(ModFormat.Demaster, path).FirstOrDefault();
            if (file is null)
            {
                continue;
            }
            DecodedModImage decoded = ModImageDecoder.Decode(file);
            if (decoded.Image.Width <= 0 || decoded.Image.Width != decoded.Image.Height || decoded.Image.Width % 256 != 0)
            {
                throw new ModTextureLoadException(file.PackageId, file.RelativePath, new InvalidDataException("Demaster field pages require a square image with a positive integral scale of the native 256x256 canvas."));
            }
            bool stpOnly = address.StpPalette == TextureStpPalette.AllVisible;
            PixelImage? native = null;
            if (address.StpPalette == TextureStpPalette.Mixed && Array.Exists(context.Original.Pixels, color => color.A == 128))
            {
                native = context.Original;
                stpOnly = !Array.Exists(native.Pixels, color => color.A == 255);
            }
            List<PixelImage> levels = [];
            foreach (PixelImage mip in decoded.MipLevels)
            {
                if ((long)address.X * mip.Width % 256 != 0 || (long)address.Y * mip.Height % 256 != 0 || (long)16 * mip.Width % 256 != 0 || (long)16 * mip.Height % 256 != 0)
                {
                    break;
                }
                int width = mip.Width / 16;
                int height = mip.Height / 16;
                if (width == 0 || height == 0)
                {
                    break;
                }
                int x = (int)((long)address.X * mip.Width / 256);
                int y = (int)((long)address.Y * mip.Height / 256);
                PixelImage crop = new(width, height);
                for (int row = 0; row < height; row++)
                {
                    mip.Pixels.AsSpan((y + row) * mip.Width + x, width).CopyTo(crop.Pixels.AsSpan(row * width, width));
                }
                if (stpOnly || native is not null)
                {
                    RestoreFieldStp(crop, stpOnly ? null : native);
                }
                levels.Add(crop);
            }
            return new(levels[0], $"{file.PackageId}/{file.RelativePath}@{file.Revision}", 16, 16, levels.AsReadOnly());
        }
        return null;
    }

    private static void RestoreFieldStp(PixelImage crop, PixelImage? mixedTile)
    {
        // HD artwork owns the silhouette. An STP-only tile also blends detail extending beyond the original silhouette.
        // On mixed tiles the source texel distinguishes blended pixels from opaque scenery.
        for (int y = 0; y < crop.Height; y++)
        {
            int nativeY = (int)((2L * y + 1) * 16 / (2L * crop.Height));
            for (int x = 0; x < crop.Width; x++)
            {
                Rgba32 color = crop[x, y];
                if (color.A == 0)
                {
                    continue;
                }
                int nativeX = (int)((2L * x + 1) * 16 / (2L * crop.Width));
                if (mixedTile is null || mixedTile[nativeX, nativeY].A == 128)
                {
                    crop[x, y] = color with { A = 128 };
                }
            }
        }
    }

    private static bool TryFieldPageAddress(TextureBuildContext context, out string map, out int nativePage, out TextureSourceAddress address)
    {
        map = "";
        nativePage = 0;
        address = context.NativeAlias!;
        if (!HasLayout(context.Source, FieldPageLayout) || context.LogicalWidth != 16 || context.LogicalHeight != 16 || address is null || context.Key.Owner != address.Owner || context.Key.Palette != address.Palette || address.Palette is < 0 or > 15 || address.Width != 16 || address.Height != 16 || address.CanvasWidth != 256 || address.CanvasHeight != 256 || address.X is < 0 or > 240 || address.Y is < 0 or > 240)
        {
            return false;
        }
        string tile = context.Key.Subresource;
        string page = address.Subresource;
        string[] owner = address.Owner.Path.Split('/');
        if (owner.Length != 3 || owner[0] != "field" || owner[1].Length < 2 || owner[1].Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_') || owner[2] != $"{owner[1]}.mim" || !tile.StartsWith("tile/", StringComparison.Ordinal) || !TryNonnegative(tile[5..], out int tileIndex) || tile != $"tile/{tileIndex}" || !page.StartsWith("page/", StringComparison.Ordinal) || !TryNonnegative(page[5..], out nativePage) || nativePage is < 16 or > 31 || page != $"page/{nativePage}")
        {
            return false;
        }
        map = owner[1];
        return true;
    }

    private static bool IsFieldPageTarget(string stem)
    {
        return DescribeFieldPageTarget(stem) is not null;
    }

    internal static (string Map, int NativePage, int? Palette)? DescribeFieldPageTarget(string stem)
    {
        if (!stem.StartsWith(FieldPagePrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        Match match = fieldPageTarget.Match(stem);
        string map = match.Groups["map"].Value;
        if (!match.Success || !map.StartsWith(match.Groups["prefix"].Value, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        int page = int.Parse(match.Groups["page"].ValueSpan, CultureInfo.InvariantCulture);
        int? palette = match.Groups["palette"].Success ? int.Parse(match.Groups["palette"].ValueSpan, CultureInfo.InvariantCulture) : null;
        return palette > 255 ? null : (map.ToLowerInvariant(), page + 16, palette);
    }
}
