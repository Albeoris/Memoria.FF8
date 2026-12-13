using System.Collections.Immutable;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class RemasteredStockGfAtlasTests : IDisposable
{
    private const string Prefix = "textures/battle.fs/hd_new/";
    private readonly string directory = Path.Combine(Path.GetTempPath(), "Memoria.StockGfAtlas.Tests", Guid.NewGuid().ToString("N"));
    private static readonly Rgba32 Upper = new(25, 50, 75, 181);
    private static readonly Rgba32 Lower = new(80, 90, 100, 255);

    [Fact]
    public void StockRowsUseTheNativeOffsetsAndShareOneAllocationAcrossTextureRevisions()
    {
        using RemasteredGameDataSource source = Stock(("mag325_0.png", Solid(384, 384, Upper)), ("mag325_1.png", Solid(384, 384, Lower)));
        TextureNativeBattleResident resident = new(29, 0, 186);
        TextureSourceAtlasAddress address = new("mag325", 0, 2, 256, 256, 124, 126, 12, 4) { SamplerResident = resident };
        TextureReplacement before = Assert.IsType<TextureReplacement>(source.Resolve(Context(source.Descriptor, address, 1)));
        TextureReplacement after = Assert.IsType<TextureReplacement>(source.Resolve(Context(source.Descriptor, address with { X = 0, Y = 130 }, 27)));
        TextureNativeBattleSampling selected = Assert.IsType<TextureNativeBattleSampling>(before.NativeBattleSampling);
        Assert.Equal(TextureNativeBattleAllocation.EffectAtlas, selected.Allocation);
        Assert.Equal(resident, selected.Resident);
        Assert.Equal((372, 378, 36, 12), (selected.X, selected.Y, selected.Width, selected.Height));
        Assert.Equal(Upper, before.Image[0, 0]);
        Assert.Equal(Lower, before.Image[0, 6]);
        Assert.Equal(default, before.Image[12, 0]);
        Assert.Equal((768, 768), (selected.Image.Value.Width, selected.Image.Value.Height));
        Assert.Same(selected.Image, after.NativeBattleSampling!.Image);
        Assert.Equal(Lower, after.Image[0, 0]);
    }

    [Fact]
    public void RepeatedFullPagesShareTheLiveCropButKeepTheirOwnSamplerBinding()
    {
        using RemasteredGameDataSource source = Stock(("mag095_0.png", Solid(1536, 384, Upper)), ("mag095_1.png", Solid(1536, 384, Lower)));
        TextureSourceAtlasAddress page = new("mag095", 0, 2, 512, 256, 0, 0, 256, 256);
        TextureReplacement first = Assert.IsType<TextureReplacement>(source.Resolve(Context(source.Descriptor, page, 1)));
        TextureNativeBattleResident resident = new(29, 0, 186);
        TextureReplacement repeated = Assert.IsType<TextureReplacement>(source.Resolve(Context(source.Descriptor, page with { SamplerResident = resident }, 2)));
        Assert.Same(first.Image, repeated.Image);
        Assert.Null(first.NativeBattleSampling!.Resident);
        Assert.Equal(resident, repeated.NativeBattleSampling!.Resident);
        TextureReplacement shifted = Assert.IsType<TextureReplacement>(source.Resolve(Context(source.Descriptor, page with { SampleXOffset = 256 }, 3)));
        Assert.NotSame(first.Image, shifted.Image);
        Assert.Equal(768, shifted.NativeBattleSampling!.X);
        Assert.Equal(Upper, shifted.Image[0, 0]);
        Assert.Equal(Lower, shifted.Image[767, 767]);
    }

    [Fact]
    public void StockPrewarmingReturnsTheExactLiveAllocationWithinItsByteBudget()
    {
        using RemasteredGameDataSource source = Stock(("mag325_0.png", Solid(384, 384, Upper)), ("mag325_1.png", Solid(384, 384, Lower)));
        INativeBattleGfAtlasSource provider = source;
        TextureSourceAtlasAddress full = new("mag325", 0, 2, 256, 256, 0, 0, 256, 256);
        const long bytes = 768L * 768 * 4;
        Assert.Null(provider.PrepareInstalledGfAtlas(full, bytes - 1));
        PixelImage warm = Assert.IsType<PixelImage>(provider.PrepareInstalledGfAtlas(full, bytes));
        Assert.Equal(Lower, warm[0, 384]);
        TextureReplacement live = Assert.IsType<TextureReplacement>(source.Resolve(Context(source.Descriptor, full with { Y = 128, Width = 4, Height = 4 }, 16)));
        Assert.Same(warm, live.NativeBattleSampling!.Image.Value);
        Assert.Equal(Lower, live.Image[0, 0]);
    }

    [Fact]
    public void ActiveModHasPriorityAndAnUnresolvedModCanUseTheStockSource()
    {
        using RemasteredGameDataSource source = Stock(("mag325_0.png", Solid(384, 384, Upper)));
        ResourceService resources = new(source);
        TextureSourceAtlasAddress address = new("mag325", 0, 1, 256, 256, 16, 16, 8, 8);
        resources.Prepare(new ExampleMod()).Commit();
        TextureValue mod = resources.GetTexture(Context(source.Descriptor, address, 1)).Value;
        Assert.True(mod.IsModReplacement);
        Assert.Equal(Lower, mod.Image[0, 0]);

        resources.Prepare(null).Commit();
        TextureValue stock = resources.GetTexture(Context(source.Descriptor, address, 1)).Value;
        Assert.True(stock.IsReplacement);
        Assert.False(stock.IsModReplacement);
        Assert.Equal(Upper, stock.Image[0, 0]);
        Assert.Contains("main.zzz:", stock.Provenance, StringComparison.Ordinal);
    }

    [Fact]
    public void ARequiredRowMarkerOrMissingRowKeepsTheOriginalTexturePath()
    {
        using RemasteredGameDataSource source = Stock(("mag325_0.png", Solid(4, 4, Upper)), ("mag326_4.png", Solid(384, 384, Lower)));
        Assert.Null(source.Resolve(Context(source.Descriptor, new("mag325", 0, 1, 256, 256, 0, 0, 16, 16))));
        Assert.Null(source.Resolve(Context(source.Descriptor, new("mag326", 4, 2, 256, 256, 0, 0, 16, 16))));
        TextureReplacement singleRow = Assert.IsType<TextureReplacement>(source.Resolve(Context(source.Descriptor, new("mag326", 4, 1, 256, 256, 0, 128, 16, 16))));
        Assert.Equal(default, singleRow.Image[0, 0]);
        Assert.Equal(Lower, singleRow.NativeBattleSampling!.Image.Value[0, 0]);
    }

    [Fact]
    public void PartialAndWideRowsPreserveUnwrittenPaddingAndNativeEdgeClamping()
    {
        using RemasteredGameDataSource source = Stock(("mag095_0.png", Solid(384, 384, Lower)), ("mag095_1.png", Solid(1536, 384, Upper)), ("mag089_2.png", Solid(768, 192, Upper)));
        TextureSourceAtlasAddress wide = new("mag095", 0, 2, 512, 256, 135, 140, 16, 4) { SampleXOffset = 384 };
        TextureReplacement wideResult = Assert.IsType<TextureReplacement>(source.Resolve(Context(source.Descriptor, wide)));
        Assert.Equal(1536, wideResult.NativeBattleSampling!.Image.Value.Width);
        Assert.All(wideResult.Image.Pixels, pixel => Assert.Equal(Upper, pixel));
        TextureReplacement partial = Assert.IsType<TextureReplacement>(source.Resolve(Context(source.Descriptor, new("mag089", 2, 1, 256, 256, 0, 62, 16, 4))));
        Assert.Equal(Upper, partial.Image[0, 0]);
        Assert.Equal(default, partial.Image[0, 6]);
    }

    [Fact]
    public void StageClassicAndOrdinaryModelQueriesDoNotAcquireEffectAtlases()
    {
        using RemasteredGameDataSource source = Stock(("mag325_0.png", Solid(384, 384, Upper)), ("d0c000_0.png", Solid(384, 384, Lower)));
        TextureSourceAtlasAddress address = new("mag325", 0, 1, 256, 256, 0, 0, 16, 16);
        Assert.Null(source.Resolve(Context(source.Descriptor, address, layout: "native-battle-stage-page")));
        Assert.Null(source.Resolve(Context(source.Descriptor with { Edition = GameDataEdition.Classic }, address)));
        Assert.Null(source.Resolve(Context(source.Descriptor, address with { Name = "d0c000" })));
        Assert.Null(source.Resolve(Context(source.Descriptor, address with { UnsupportedReason = "Unordered copy history." })));
    }

    [Theory]
    [InlineData("mag186_a.dat", 0xBD, "mag325", 0)]
    [InlineData("mag186_a.dat", 0xBC, "mag325", 2)]
    [InlineData("mag325_a.dat", 0xBD, "mag325", 0)]
    [InlineData("mag326_a.dat", 0xBC, "mag326", 2)]
    public void InstalledTimUploadsSelectTheirOriginalStockRows(string owner, ushort page, string stem, int firstImage)
    {
        using RemasteredGameDataSource source = Installed(out string game);
        NativeBattleEffectHeapAllocation tim = new(owner, Read(source, new($"battle/{owner}")).ToImmutableArray());
        NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess().EnqueueTim505E30(tim, identity: new(owner, NativeBattleTextureDomain.Battle)).State.Drain505D20().State;
        TextureSourceAtlasAddress address = Assert.IsType<TextureSourceAtlasAddress>(source.TryGetGfAtlasAddress(textures.TextureRegistrations!.Value, page, 0, 8, 132, 16, 16));
        Assert.Equal(stem, address.Name);
        Assert.Equal(firstImage, address.FirstImage);
        VerifyInstalledMaterial(source, game, address);
    }

    [Fact]
    public void InstalledBahamutAndSquallRetainTheirOwnMaterialFamilies()
    {
        using RemasteredGameDataSource source = Installed(out string game);
        RemasteredBattleImageRecord row = Assert.Single(source.ReadBattleImageTable(), item => item.Identity == 201 && item.Member == 0);
        NativeBattleTextureOrigin origin = new("mag201_b.00", 0, NativeBattleTextureRole.Pixels, 8, row.WidthWords, row.Height);
        NativeBattleTextureRegistration registration = new(origin, row.X, row.Y, row.WidthWords, row.Height, []);
        TextureSourceAtlasAddress bahamut = Assert.IsType<TextureSourceAtlasAddress>(source.TryGetGfAtlasAddress([registration], 0xBD, 0, 8, 132, 16, 16));
        VerifyInstalledMaterial(source, game, bahamut);

        ResourceKey squall = new("battle/d0c000.dat");
        source.ReadModel(squall, Read(source, squall));
        TextureBuildContext context = new(new(squall, "texture/0"), source.Descriptor, 1, "classic-battle", 128, 128, () => new PixelImage(128, 128));
        TextureReplacement actor = Assert.IsType<TextureReplacement>(source.Resolve(context));
        Assert.Equal(TextureNativeBattleAllocation.CharacterAtlas, actor.NativeBattleSampling!.Allocation);
        Assert.Equal(ReadStockRow(game, "d0c000_0.png")[24, 12], actor.Image[24, 12]);
    }

    [Fact]
    public void InstalledFourBitOdinTimStaysOnItsIndexedMaterialPath()
    {
        using RemasteredGameDataSource source = Installed(out _);
        const string owner = "mag186_d.dat";
        NativeBattleEffectHeapAllocation tim = new(owner, Read(source, new($"battle/{owner}")).ToImmutableArray());
        NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess().EnqueueTim505E30(tim, identity: new(owner, NativeBattleTextureDomain.Battle)).State.Drain505D20().State;
        Assert.Null(source.TryGetGfAtlasAddress(textures.TextureRegistrations!.Value, 0x19, 0, 0, 0, 128, 128));
    }

    [Fact]
    public void InstalledQuezacotlBodyUploadsUseTheirOwnRowsThroughTheNativeFileSelectors()
    {
        using RemasteredGameDataSource source = Installed(out string game);
        NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess();
        textures = Upload("mag115_h.03");
        textures = Upload("mag115_h.04");
        textures = Upload("mag115_h.09");

        TextureSourceAtlasAddress upper = Address(0xBD, 32, 48, 0, 2);
        TextureSourceAtlasAddress lower = Address(0xBD, 32, 160, 0, 2);
        TextureSourceAtlasAddress single = Address(0xBC, 32, 48, 2, 1);
        Assert.Null(source.TryGetGfAtlasAddress(textures.TextureRegistrations!.Value, 0xBC, 0, 32, 160, 16, 16));
        VerifyRow(upper, 0);
        VerifyRow(lower, 1);
        VerifyRow(single, 2);

        textures = Upload("mag115_h.21");
        Assert.Null(source.TryGetGfAtlasAddress(textures.TextureRegistrations!.Value, 0xBD, 0, 32, 48, 16, 16));

        NativeBattleEffectTextureState Upload(string name)
        {
            NativeBattleEffectHeapAllocation tim = new(name, Read(source, new($"battle/{name}")).ToImmutableArray());
            return textures.EnqueueTim505E30(tim, identity: new(name, NativeBattleTextureDomain.Battle)).State.Drain505D20().State;
        }

        TextureSourceAtlasAddress Address(ushort page, int x, int y, int firstImage, int count)
        {
            TextureSourceAtlasAddress address = Assert.IsType<TextureSourceAtlasAddress>(source.TryGetGfAtlasAddress(textures.TextureRegistrations!.Value, page, 0, x, y, 16, 16));
            Assert.Equal(("mag115", firstImage, count, 128), (address.Name, address.FirstImage, address.ImageCount, address.SplitRowWidth));
            return address;
        }

        void VerifyRow(TextureSourceAtlasAddress address, int row)
        {
            TextureReplacement replacement = Assert.IsType<TextureReplacement>(source.Resolve(Context(source.Descriptor, address)));
            PixelImage image = ReadStockRow(game, $"mag115_{row}.png");
            Assert.Equal(image[address.X * 3, (address.Y % 128) * 3], replacement.Image[0, 0]);
            Assert.Equal(image[(address.X + address.Width) * 3 - 1, (address.Y % 128 + address.Height) * 3 - 1], replacement.Image[replacement.Image.Width - 1, replacement.Image.Height - 1]);
        }
    }

    private static void VerifyInstalledMaterial(RemasteredGameDataSource source, string game, TextureSourceAtlasAddress address)
    {
        TextureReplacement replacement = Assert.IsType<TextureReplacement>(source.Resolve(Context(source.Descriptor, address)));
        PixelImage selected = ReadStockRow(game, $"{address.Name}_{address.FirstImage + 1}{address.Variant}.png");
        Assert.Equal(selected[address.X * 3, (address.Y - 128) * 3], replacement.Image[0, 0]);
        Assert.Equal(selected[(address.X + address.Width) * 3 - 1, (address.Y - 128 + address.Height) * 3 - 1], replacement.Image[replacement.Image.Width - 1, replacement.Image.Height - 1]);
    }

    private static PixelImage ReadStockRow(string game, string row)
    {
        string path = Prefix + row;
        using ZzzArchive main = new(Path.Combine(game, "main.zzz"));
        using ZzzArchive other = new(Path.Combine(game, "other.zzz"));
        using Stream stream = main.Find(path) is null ? other.Open(path) : main.Open(path);
        using MemoryStream data = new();
        stream.CopyTo(data);
        return TextureImageDecoder.Decode(data.ToArray(), path).Image;
    }

    private static byte[] Read(RemasteredGameDataSource source, ResourceKey key)
    {
        using Stream stream = Assert.IsType<ResourceContent>(source.Find(key)).OpenRead();
        using MemoryStream data = new();
        stream.CopyTo(data);
        return data.ToArray();
    }

    private static RemasteredGameDataSource Installed(out string game)
    {
        game = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_DIR") ?? "";
        Assert.SkipUnless(Directory.Exists(game), "Set MEMORIA_FF8_REMASTERED_DIR to test the installed atlas rows.");
        return new(game);
    }

    private RemasteredGameDataSource Stock(params (string Name, byte[] Data)[] files)
    {
        Directory.CreateDirectory(directory);
        GameDataSourceLanguageTests.WriteZzz(Path.Combine(directory, "main.zzz"), files.Select(file => (Prefix + file.Name, file.Data)).ToArray());
        GameDataSourceLanguageTests.WriteZzz(Path.Combine(directory, "other.zzz"));
        return new(directory);
    }

    private static TextureBuildContext Context(ResourceSourceDescriptor source, TextureSourceAtlasAddress address, long revision = 1, string layout = "native-battle-gf-atlas")
    {
        return new(new(new("battle/native-gf-atlas"), "atlas/stock"), source, revision, layout, address.Width, address.Height, () => new PixelImage(address.Width, address.Height)) { NativeAtlas = address };
    }

    private static byte[] Solid(int width, int height, Rgba32 color)
    {
        PixelImage image = new(width, height);
        Array.Fill(image.Pixels, color);
        return LocalizationArtworkExporter.EncodePng(image);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class ExampleMod : ITextureReplacementResolver
    {
        public TextureReplacement? Resolve(TextureBuildContext context)
        {
            PixelImage image = new(context.LogicalWidth, context.LogicalHeight);
            Array.Fill(image.Pixels, Lower);
            return new(image, "test-mod", context.LogicalWidth, context.LogicalHeight);
        }
    }
}
