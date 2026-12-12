namespace Memoria.FF8.Runtime;

/// <summary>465CE0's per-page/depth CLUT lookup and 4660D0's append-only palette slots.</summary>
public sealed class NativeFieldPaletteSlots
{
    private readonly Dictionary<(int Page, int Depth), List<ushort>> pages = [];

    public static bool CanAddress(ushort texturePage, int slot)
    {
        int depth = texturePage >> 7 & 3;
        if (depth == 2)
        {
            return slot == 0;
        }
        return depth <= 1 && slot >= 0 && slot < (depth == 0 ? 256 : 32) && ((slot & 1) == 0 || (texturePage >> 5 & 3) == 2);
    }

    public int Select(ushort texturePage, ushort clut, bool alternatePalette)
    {
        int depth = texturePage >> 7 & 3;
        if (depth == 3)
        {
            throw new NotSupportedException("The native texture selector rejects reserved texture depth three.");
        }
        if (depth == 2)
        {
            return 0;
        }
        var page = (texturePage & 31, depth);
        if (!pages.TryGetValue(page, out List<ushort>? palettes))
        {
            palettes = [];
            pages.Add(page, palettes);
        }
        clut &= 0x7FFF;
        if (clut == 0)
        {
            clut = 1;
        }
        int slot = palettes.IndexOf(clut);
        if (slot < 0)
        {
            int capacity = depth == 0 ? 128 : 16;
            if (palettes.Count == capacity)
            {
                slot = 0;
            }
            else
            {
                slot = palettes.Count;
                palettes.Add(clut);
            }
        }
        return slot * 2 + (alternatePalette ? 1 : 0);
    }
}
