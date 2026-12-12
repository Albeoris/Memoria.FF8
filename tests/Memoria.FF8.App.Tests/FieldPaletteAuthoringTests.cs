using Albeoris.Games.FF8.Imaging;
using Albeoris.Games.FF8.Imaging.Map;
using ImageMagick;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Mods;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class FieldPaletteAuthoringTests
{
    private static readonly ResourceSourceDescriptor Source = new("synthetic", GameDataEdition.Classic, ["native-field-background-page", "classic-ffnx"]);
    private const string Stem = "textures/field_bg/ex/example/example_0";

    [Fact]
    public void ResolvedExportRequiresAnExecutedSlotButOriginalAndExplicitSlotsRemainAvailable()
    {
        using InMemoryResourceSource source = new(Source);
        ResourceService resources = new(source);
        TextureBuildContext context = Context();
        resources.Prepare(new Resolver()).Commit();
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => resources.ResolveForExport(context));
        Assert.Contains("tile/0", error.Message);
        Assert.Contains("slot", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal((byte)10, resources.ResolveOriginalForExport(context).Image[0, 0].R);
        Assert.Equal((byte)80, resources.ResolveForExport(context.WithNativePaletteSlot(6)).Image[0, 0].R);
    }

    [Fact]
    public void BulkCapturedExportRejectsAmbiguityBeforeWritingEarlierImages()
    {
        string directory = Path.Combine(Path.GetTempPath(), "memoria-field-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            TextureBuildContext first = Context();
            TextureBuildContext second = Context(tile: 1);
            TextureSourceSnapshot ordinary = new(first, new(Image(40), 16, 16, "ordinary"), 0);
            TextureSourceSnapshot ambiguous = new(second, Deferred(second), 0);
            Assert.Throws<NotSupportedException>(() => TextureExchange.Export([ordinary, ambiguous], directory, resolved: true, cancellationToken: TestContext.Current.CancellationToken));
            Assert.True(!Directory.Exists(directory) || !Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Any());
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void CapturedExecutedSlotExportsSelectedPixelsAndKeepsTheAuthoredTarget()
    {
        string directory = Path.Combine(Path.GetTempPath(), "memoria-field-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            TextureBuildContext original = Context();
            TextureBuildContext selected = original.WithNativePaletteSlot(6);
            string path = Assert.Single(TextureExchange.Export([new TextureSourceSnapshot(selected, Deferred(original), 0)], directory, resolved: true, cancellationToken: TestContext.Current.CancellationToken).Files);
            Assert.Equal((byte)80, TextureImageDecoder.Decode(File.ReadAllBytes(path), path).Image[0, 0].R);
            Assert.Equal(TextureTarget.FromContext(original), TextureExchange.ReadMetadata(path)!.Target);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Theory]
    [InlineData(0x10, 4, 1)]
    [InlineData(0x90, 8, 32)]
    [InlineData(0x90, 8, 31)]
    [InlineData(0x110, 16, 20)]
    public void PlainPagesRemainExportableWhenOtherSuffixesCannotAddressTheNativeTile(int page, int bits, int impossible)
    {
        using InMemoryResourceSource source = new(Source);
        ResourceService resources = new(source);
        resources.Prepare(new DemasterTextureResolver(new(1, [], [Page(Stem + ".png", 70), Page(Stem + $"_{impossible}.png", 90)]))).Commit();
        TextureValue value = resources.ResolveForExport(Context(page: page, bits: bits));
        Assert.Equal((byte)70, value.Image[0, 0].R);
    }

    [Fact]
    public void APlainPageWithoutSuffixesRemainsExportable()
    {
        using InMemoryResourceSource source = new(Source);
        ResourceService resources = new(source);
        resources.Prepare(new DemasterTextureResolver(new(1, [], [Page(Stem + ".png", 70)]))).Commit();
        Assert.Equal((byte)70, resources.ResolveForExport(Context()).Image[0, 0].R);
    }

    [Fact]
    public void PlainAndAmbiguousPreflightDoNotReadReplacementPixels()
    {
        using InMemoryResourceSource source = new(Source);
        ResourceService resources = new(source);
        int reads = 0;
        ModFile plain = Page(Stem + ".png", 70);
        ModFile guarded = new(plain.PackageId, plain.Format, plain.RelativePath, plain.Revision, () =>
        {
            reads++;
            return plain.ReadBytes();
        });
        resources.Prepare(new DemasterTextureResolver(new(1, [], [guarded]))).Commit();
        resources.ValidateNativePaletteForExport(Context());
        Assert.Equal(0, reads);
        resources.Prepare(new DemasterTextureResolver(new(1, [], [guarded, Page(Stem + "_2.png", 90)]))).Commit();
        Assert.Throws<NotSupportedException>(() => resources.ValidateNativePaletteForExport(Context()));
        Assert.Equal(0, reads);
        resources.ValidateNativePaletteForExport(Context().WithNativePaletteSlot(2));
        Assert.Equal(0, reads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AlternateFieldProviderPreflightKeepsPriorityWithoutReadingImageBytes(bool atlas)
    {
        using InMemoryResourceSource source = new(Source);
        ResourceService resources = new(source);
        int reads = 0;
        ModFile page = Page(Stem + ".png", 70);
        string path = atlas ? "mods/textures/field/mapdata/example/example.png" : "field/mapdata/ex/example/example_13.png";
        ModFile file = new("Junction/Fixture", ModFormat.Junction, path, 1, () =>
        {
            reads++;
            return page.ReadBytes();
        });
        TextureBuildContext native = Context();
        TextureBuildContext context = new(native.Key, Source, 1, native.Layout, 16, 16, () => Image(10), native.Region)
        {
            NativeAlias = native.NativeAlias,
            NativeSheet = new(native.Key.Owner, "background-atlas", 0, 0, 0, 16, 16, 256, 256)
        };
        resources.Prepare(new OrderedTextureResolver(new FfnxTextureResolver(new(1, [], [file])), new Resolver())).Commit();
        resources.ValidateNativePaletteForExport(context);
        Assert.Equal(0, reads);
        Assert.Equal((byte)70, resources.ResolveForExport(context).Image[0, 0].R);
        Assert.True(reads > 0);
    }

    [Fact]
    public void OriginalExportRetainsItsStreamingSourceLifetime()
    {
        string directory = Path.Combine(Path.GetTempPath(), "memoria-field-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            IEnumerable<TextureSourceSnapshot> Read()
            {
                yield return new(Context(), Deferred(Context()), 0);
                Assert.Single(Directory.EnumerateFiles(directory, "*.png", SearchOption.AllDirectories));
                yield return new(Context(tile: 1), Deferred(Context(tile: 1)), 0);
            }
            Assert.Equal(2, TextureExchange.Export(Read(), directory, cancellationToken: TestContext.Current.CancellationToken).Written);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void DirectColorHasOneKnownSlotAndOrdinaryHigherProvidersKeepTheirPriority()
    {
        using InMemoryResourceSource source = new(Source);
        ResourceService resources = new(source);
        resources.Prepare(new DemasterTextureResolver(new(1, [], [Page(Stem + ".png", 70), Page(Stem + "_0.png", 90)]))).Commit();
        Assert.Equal((byte)90, resources.ResolveForExport(Context(page: 0x110, bits: 16)).Image[0, 0].R);
        resources.Prepare(new OrderedTextureResolver(new FixedResolver(new(Image(60), "higher", 16, 16)), new Resolver())).Commit();
        Assert.Equal((byte)60, resources.ResolveForExport(Context()).Image[0, 0].R);
    }

    [Fact]
    public void CanonicalFieldOverridePreflightUsesItsBindingWithoutDecodingAgain()
    {
        using InMemoryResourceSource source = new(Source);
        ResourceService resources = new(source);
        TextureBuildContext context = Context();
        ModFile pixels = Page(Stem + ".png", 60);
        ModFile file = new("Memoria/Fixture", ModFormat.Memoria, TextureTarget.FromContext(context).CanonicalPath(), 1, pixels.ReadBytes);
        Assert.True(NativeTextureMods.TryPrepare(new(1, [], [file]), out NativeTextureMods native, out _, TestContext.Current.CancellationToken));
        native.ReleasePreparationPixels();
        int decodes = native.ImageDecodeCount;
        resources.Prepare(new OrderedTextureResolver(native, new Resolver())).Commit();
        resources.ValidateNativePaletteForExport(context);
        Assert.Equal(decodes, native.ImageDecodeCount);
        Assert.Equal((byte)60, resources.ResolveForExport(context).Image[0, 0].R);
    }

    [Theory]
    [InlineData(0x50, 4, 1)]
    [InlineData(0xD0, 8, 31)]
    public void ReachableAlternateSuffixesRequireTheExecutedSlot(int page, int bits, int slot)
    {
        using InMemoryResourceSource source = new(Source);
        ResourceService resources = new(source);
        resources.Prepare(new DemasterTextureResolver(new(1, [], [Page(Stem + ".png", 70), Page(Stem + $"_{slot}.png", 90)]))).Commit();
        Assert.Throws<NotSupportedException>(() => resources.ResolveForExport(Context(page: page, bits: bits)));
        Assert.Equal((byte)90, resources.ResolveForExport(Context(page: page, bits: bits).WithNativePaletteSlot(slot)).Image[0, 0].R);
    }

    private static TextureBuildContext Context(int tile = 0, int page = 0x10, int bits = 4)
    {
        ResourceKey owner = new("field/example/example.mim");
        MapTile map = new() { PackedTexture = (byte)page, Unknown = (byte)(page >> 8), PackedPalette = 0x3CC0 };
        return new(new(owner, $"tile/{tile}", map.PaletteId), Source, 1, "classic-field-tile", 16, 16, () => Image(10), new(BitsPerPixel: bits))
        {
            NativeAlias = FieldBackgroundTileDecoder.Address(owner, map) with { FieldPaletteSlot = -1 }
        };
    }

    private static PixelImage Image(byte red) => new(16, 16, Enumerable.Repeat(new Rgba32(red, 0, 0), 256).ToArray());
    private static TextureValue Deferred(TextureBuildContext context) => new(context.Original, 16, 16, "unallocated") { NativePaletteVariants = new(slot => new(Image((byte)(slot == 6 ? 80 : 90)), 16, 16, "selected")) };

    private static ModFile Page(string path, byte red)
    {
        using MagickImage image = new(new MagickColor(red, 0, 0), 256, 256);
        byte[] bytes = image.ToByteArray(MagickFormat.Png);
        return new("Demaster/Fixture", ModFormat.Demaster, path, 1, () => bytes);
    }

    private sealed class Resolver : ITextureReplacementResolver
    {
        public TextureReplacement? Resolve(TextureBuildContext context) => new(context.Original, "unallocated", 16, 16) { NativePaletteVariants = new(slot => new(Image((byte)(slot == 6 ? 80 : 90)), "selected", 16, 16)) };
    }

    private sealed class FixedResolver(TextureReplacement replacement) : ITextureReplacementResolver
    {
        public TextureReplacement? Resolve(TextureBuildContext context) => replacement;
    }
}
