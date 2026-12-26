using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleEffectRenderer
{
    // One decoded image per page binding in the active command, independent
    // of the number of frames that update other portions of video memory.
    private readonly Dictionary<PsxTextureLayout, (Ff9BattleEffectMemory Source, PixelImage Image)> pages = [];

    private PixelImage Texture(Ff9BattleEffectMemory memory, int page, int palette)
    {
        page &= 0x19F;
        PsxTextureLayout key = new(page, page >> 7 == 2 ? 0 : palette & 0x7FFF);
        if (pages.TryGetValue(key, out var previous) && memory.SharesTexture(previous.Source, key))
        {
            if (previous.Source != memory)
            {
                pages[key] = (memory, previous.Image);
            }
            return previous.Image;
        }

        PixelImage image = new(PsxTexturePage.Size, PsxTexturePage.Size);
        PsxTexturePage.DecodeRgba32(memory, page, palette, MemoryMarshal.AsBytes(image.Pixels.AsSpan()));
        pages[key] = (memory, image);
        return image;
    }
}
