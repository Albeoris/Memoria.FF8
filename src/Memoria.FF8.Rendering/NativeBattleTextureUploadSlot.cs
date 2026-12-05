using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Rendering;

internal sealed class NativeBattleTextureUploadSlot(object owner)
{
    internal const int PageSize = 256;
    private static readonly ConditionalWeakTable<PixelImage, NativeBattleTextureUploadSlot> Slots = new();

    internal object Owner { get; } = owner;

    internal void Register(PixelImage image)
    {
        Slots.TryAdd(image, this);
    }

    internal static NativeBattleTextureUploadSlot? Find(PixelImage image)
    {
        return image.Width == PageSize && image.Height == PageSize && Slots.TryGetValue(image, out NativeBattleTextureUploadSlot? slot) ? slot : null;
    }
}
