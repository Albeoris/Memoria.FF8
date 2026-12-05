using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using ImageMagick;
using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Remastered.Tests;

public sealed class RemasteredInstalledSplitIconTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("it")]
    public void InstalledSplitPagesPreserveEveryPixelInAllNativePalettes(string language)
    {
        string directory = InstalledDirectory();
        using RemasteredGameDataSource source = new(directory, language);
        using ZzzArchive archive = new(Path.Combine(directory, "main.zzz"));
        for (int palette = 0; palette < 16; palette++)
        {
            PixelImage atlas = Resolve(source, palette);
            Assert.Equal((2048, 2048), (atlas.Width, atlas.Height));
            for (int page = 0; page < 4; page++)
            {
                PixelImage expected = ReadImage(archive, $"textures/hires/iconfl{page:D2}.tex/{language}/{palette}.png");
                Assert.Equal((1024, 1024), (expected.Width, expected.Height));
                for (int row = 0; row < expected.Height; row++)
                {
                    ReadOnlySpan<Rgba32> actual = atlas.Pixels.AsSpan((page / 2 * 1024 + row) * atlas.Width + page % 2 * 1024, 1024);
                    Assert.True(actual.SequenceEqual(expected.Pixels.AsSpan(row * 1024, 1024)), $"Palette {palette}, page {page}, row {row} changed RGBA pixels.");
                }
            }
        }
    }

    [Fact]
    public void InstalledJapaneseIconsUseTheirUnsplitLocalizedAtlases()
    {
        string directory = InstalledDirectory();
        using RemasteredGameDataSource source = new(directory, "ja");
        using ZzzArchive archive = new(Path.Combine(directory, "main.zzz"));
        for (int palette = 0; palette < 16; palette++)
        {
            PixelImage expected = ReadImage(archive, $"textures/icon.tex/jp/{palette}.png");
            PixelImage actual = Resolve(source, palette);
            Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
            Assert.True(actual.Pixels.AsSpan().SequenceEqual(expected.Pixels));
        }
    }

    [Fact]
    public void InstalledPointerAndCompositeIconsUseSplitArtwork()
    {
        string directory = InstalledDirectory();
        NativeMenuArtwork artwork = NativeMenuArtwork.Load(directory);
        PixelImage pointer = NativeMenuPointer.Read(directory).Image;
        Assert.True(pointer.Pixels.AsSpan().SequenceEqual(artwork.GetIcon(0).Pixels));
        Assert.Contains(pointer.Pixels, pixel => pixel.A == 255);
        Assert.Equal((896, 128), (artwork.GetIcon(68).Width, artwork.GetIcon(68).Height));
        Assert.Equal((512, 64), (artwork.GetIcon(90).Width, artwork.GetIcon(90).Height));
        for (int id = 0; id < artwork.IconCount; id++)
        {
            if (id is >= 128 and < 140)
            {
                continue;
            }
            Assert.NotEmpty(artwork.GetIcon(id).Pixels);
        }
    }

    [Fact]
    public void Live_stock_artwork_resolves_the_demanded_native_palette_and_matches_every_eager_palette()
    {
        string directory = InstalledDirectory();
        using RemasteredGameDataSource source = new(directory, "en");
        ResourceService resources = new(source);
        NativeMenuArtwork demand = NativeMenuArtwork.LoadForCurrentPublication(resources);
        Assert.NotEmpty(demand.GetCharacterPortrait(0).Pixels);
        _ = demand.GetIconBounds(0);
        Assert.Empty(PaletteContexts());
        var first = demand.GetIcon(0);
        Assert.Equal(NativeMenuPointer.Palette, Assert.Single(PaletteContexts()).Key.Palette);
        Assert.Same(first, demand.GetIcon(0));
        PixelImage[] scales = Enumerable.Range(0, 16).Select(palette => demand.GetIcon(0, palette - NativeMenuPointer.Palette)).ToArray();
        Assert.Equal(Enumerable.Range(0, 16), PaletteContexts().Select(context => context.Key.Palette).Order());
        NativeMenuArtwork eager = NativeMenuArtwork.Load(directory, resources);
        for (int palette = 0; palette < scales.Length; palette++)
        {
            PixelImage expected = eager.GetIcon(0, palette - NativeMenuPointer.Palette);
            Assert.Equal((expected.Width, expected.Height), (scales[palette].Width, scales[palette].Height));
            Assert.True(expected.Pixels.AsSpan().SequenceEqual(scales[palette].Pixels), $"Palette {palette} changed native icon pixels.");
        }

        IEnumerable<TextureBuildContext> PaletteContexts() => resources.CaptureTextureContextsForPreparation().Where(context => context.Key.Owner.Path == "menu/icon.tex" && context.Key.Subresource == "atlas");
    }

    [Fact]
    public void Live_replacement_palettes_and_portrait_atlases_are_resolved_only_when_their_sprite_is_used()
    {
        using RemasteredGameDataSource source = new(InstalledDirectory(), "en");
        ResourceService resources = new(source);
        RecordingMenuResolver resolver = new();
        resources.Prepare(resolver).Commit();
        NativeMenuArtwork demand = NativeMenuArtwork.LoadForCurrentPublication(resources);
        Assert.Empty(resolver.Reads);

        PixelImage first = demand.GetIcon(0);
        Assert.Equal(new TextureKey(new("menu/icon.tex"), "atlas", NativeMenuPointer.Palette), Assert.Single(resolver.Reads));
        Assert.Same(first, demand.GetIcon(0));
        Assert.Equal(first.Pixels, demand.ReadPointer().Image.Pixels);

        PixelImage other = demand.GetIcon(0, paletteOffset: 1);
        Assert.NotEqual(first[0, 0], other[0, 0]);
        Assert.Equal(new TextureKey(new("menu/icon.tex"), "atlas", NativeMenuPointer.Palette + 1), resolver.Reads[1]);
        Assert.NotEmpty(demand.GetCharacterPortrait(0).Pixels);
        Assert.Equal(3, resolver.Reads.Count);
        Assert.Equal("menu/face_b00.tex", resolver.Reads[2].Owner.Path);
    }

    private sealed class RecordingMenuResolver : ITextureReplacementResolver
    {
        public List<TextureKey> Reads { get; } = [];

        public TextureReplacement? Resolve(TextureBuildContext context)
        {
            Reads.Add(context.Key);
            if (context.Key.Owner.Path != "menu/icon.tex")
            {
                return null;
            }
            PixelImage image = new(512, 512);
            Array.Fill(image.Pixels, new Rgba32(100, (byte)context.Key.Palette, 50, 255));
            return new(image, "test", 256, 256);
        }
    }

    private static string InstalledDirectory()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory), "Set MEMORIA_FF8_REMASTERED_DIR to run optional installed Remastered checks.");
        return directory!;
    }

    private static PixelImage Resolve(RemasteredGameDataSource source, int palette)
    {
        TextureBuildContext context = new(new TextureKey(new ResourceKey("menu/icon.tex"), "atlas", palette), source.Descriptor, 1, "native-artwork", 256, 256, () => new PixelImage(256, 256));
        return Assert.IsType<TextureReplacement>(source.Resolve(context)).Image;
    }

    private static PixelImage ReadImage(ZzzArchive archive, string path)
    {
        using Stream stream = archive.Open(path);
        using MemoryStream bytes = new();
        stream.CopyTo(bytes);
        using MagickImage image = new(bytes.ToArray());
        using IPixelCollection<byte> pixels = image.GetPixels();
        return new((int)image.Width, (int)image.Height, MemoryMarshal.Cast<byte, Rgba32>(pixels.ToByteArray(PixelMapping.RGBA)!).ToArray());
    }
}
