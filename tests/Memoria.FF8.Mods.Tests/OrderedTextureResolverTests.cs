using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods.Tests;

public sealed class OrderedTextureResolverTests
{
    [Fact]
    public void SparsePaletteSlotsFallThroughProvidersLazilyAndCacheEachSelectedContribution()
    {
        TextureBuildContext context = Context();
        TextureReplacement high = Replacement("high");
        TextureReplacement middle = Replacement("middle");
        int highSlots = 0;
        int middleSlots = 0;
        Resolver first = new(_ => high with { NativePaletteVariants = new(slot =>
        {
            highSlots++;
            return slot == 2 ? high : null;
        }) });
        Resolver second = new(_ => middle with { NativePaletteVariants = new(slot =>
        {
            middleSlots++;
            return slot == 20 ? middle : null;
        }) });
        Resolver missing = new(_ => null);
        TextureReplacement combined = Assert.IsType<TextureReplacement>(new OrderedTextureResolver(first, second, missing).Resolve(context));
        Assert.Equal(0, second.Calls);
        Assert.Same(high, combined.NativePaletteVariants!.Select(2));
        Assert.Equal(0, second.Calls);
        Assert.Same(middle, combined.NativePaletteVariants.Select(20));
        Assert.Same(middle, combined.NativePaletteVariants.Select(20));
        Assert.Null(combined.NativePaletteVariants.Select(21));
        Assert.Null(combined.NativePaletteVariants.Select(21));
        Assert.Equal(1, first.Calls);
        Assert.Equal(1, second.Calls);
        Assert.Equal(1, missing.Calls);
        Assert.Equal(3, highSlots);
        Assert.Equal(2, middleSlots);
        Assert.Equal(16, context.Key.Palette);
        Assert.Equal(16, context.NativeAlias!.Palette);
        Assert.Equal(-1, context.NativeAlias.FieldPaletteSlot);
    }

    [Fact]
    public void OrdinaryLowerReplacementFillsOnlyMissingSlotsAndAnOrdinaryHigherWinnerKeepsPriority()
    {
        TextureReplacement high = Replacement("native explicit target");
        TextureReplacement low = Replacement("lower provider");
        Resolver sparse = new(_ => high with { NativePaletteVariants = new(slot => slot == 3 ? high : null) });
        Resolver lower = new(_ => low);
        TextureReplacement combined = Assert.IsType<TextureReplacement>(new OrderedTextureResolver(sparse, lower).Resolve(Context()));
        Assert.Same(high, combined.NativePaletteVariants!.Select(3));
        Assert.Same(low, combined.NativePaletteVariants.Select(20));
        Assert.Same(low, combined.NativePaletteVariants.Select(21));
        Assert.Equal(1, lower.Calls);
        Resolver unseen = new(_ => throw new InvalidOperationException("A lower provider must not replace an explicit winner."));
        Assert.Same(high, new OrderedTextureResolver(new Resolver(_ => high), unseen).Resolve(Context()));
        Assert.Equal(0, unseen.Calls);
    }

    private static TextureBuildContext Context()
    {
        return new(new(new("field/example/example.mim"), "tile/0", 16), new("test", GameDataEdition.Classic, []), 1, "classic-field-tile", 16, 16, () => new PixelImage(16, 16))
        {
            NativeAlias = new(new("field/example/example.mim"), "page/0", 16, 0, 0, 16, 16, 256, 256) { FieldPaletteSlot = -1 }
        };
    }

    private static TextureReplacement Replacement(string provenance) => new(new PixelImage(16, 16), provenance, 16, 16);

    private sealed class Resolver(Func<TextureBuildContext, TextureReplacement?> resolve) : ITextureReplacementResolver
    {
        public int Calls { get; private set; }
        public TextureReplacement? Resolve(TextureBuildContext context)
        {
            Calls++;
            return resolve(context);
        }
    }
}
