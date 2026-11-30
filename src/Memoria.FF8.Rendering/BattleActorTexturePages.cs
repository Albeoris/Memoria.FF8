using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

internal sealed class BattleActorTexturePages
{
    private const int PageSize = 256;
    private const int MaximumPages = 64;
    private static readonly ConditionalWeakTable<object, BattleActorTexturePages> Allocations = new();
    private readonly Dictionary<Page, LinkedListNode<Entry>> pages = [];
    private readonly LinkedList<Entry> recency = new();

    internal static PixelImage GetNative(NativeBattleEffectTextureState state, ushort page, ushort clut)
    {
        return Allocations.GetValue(state.VramCaptureIdentity, static _ => new()).Get(state, new(page, clut, false, null, null));
    }

    internal static PixelImage GetPc(NativeBattleEffectTextureState state, ushort page, ushort clut, byte? alternatePaletteShift = null, NativeBattlePcDirectTextureFormat? directFormat = null)
    {
        return Allocations.GetValue(state.VramCaptureIdentity, static _ => new()).Get(state, new(page, clut, true, alternatePaletteShift, directFormat));
    }

    private PixelImage Get(NativeBattleEffectTextureState state, Page page)
    {
        lock (pages)
        {
            if (pages.TryGetValue(page, out LinkedListNode<Entry>? node))
            {
                Entry entry = node.Value;
                if (!entry.State.TryGetTarget(out NativeBattleEffectTextureState? observed) || !ReferenceEquals(observed, state))
                {
                    if (!NativeBattleEffectTextureReader.HasSameActorPageSource(entry.Source, state, page.Address, page.Clut, page.Pc))
                    {
                        entry.Image = Decode(state, page);
                    }
                    entry.Source = state.VramReadSource;
                    entry.State.SetTarget(state);
                }
                recency.Remove(node);
                recency.AddLast(node);
                return node.Value.Image;
            }

            PixelImage image = Decode(state, page);
            if (pages.Count == MaximumPages)
            {
                pages.Remove(recency.First!.Value.Key);
                recency.RemoveFirst();
            }
            pages.Add(page, recency.AddLast(new Entry(page, state, image)));
            return image;
        }
    }

    private static PixelImage Decode(NativeBattleEffectTextureState state, Page page)
    {
        return page.Pc
            ? NativeBattleEffectTextureReader.DecodePcRegion(state, page.Address, page.Clut, 0, 0, PageSize, PageSize, page.AlternatePaletteShift, page.DirectFormat)
            : NativeBattleEffectTextureReader.DecodeRegion(state, page.Address, page.Clut, 0, 0, PageSize, PageSize);
    }

    private readonly record struct Page(ushort Address, ushort Clut, bool Pc, byte? AlternatePaletteShift, NativeBattlePcDirectTextureFormat? DirectFormat);

    private sealed class Entry(Page key, NativeBattleEffectTextureState state, PixelImage image)
    {
        public Page Key { get; } = key;
        public WeakReference<NativeBattleEffectTextureState> State { get; } = new(state);
        public NativeBattleVramReadSource Source { get; set; } = state.VramReadSource;
        public PixelImage Image { get; set; } = image;
    }
}
