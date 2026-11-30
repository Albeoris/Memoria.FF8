using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class BattleRenderer
{
    private static readonly ConditionalWeakTable<PixelImage, PixelImage> PetrifiedActorTextures = new();

    private static PixelImage CreatePetrifiedActorTexture(PixelImage source)
    {
        PixelImage result = new(source.Width, source.Height);
        for (int index = 0; index < source.Pixels.Length; index++)
        {
            Rgba32 pixel = source.Pixels[index];
            int level = NativeBattleStatusPalette.PetrifyLevel(pixel.R >> 3, pixel.G >> 3, pixel.B >> 3);
            byte gray = (byte)((level << 3) | (level >> 2));
            result.Pixels[index] = new(gray, gray, gray, pixel.A);
        }
        return result;
    }

}
