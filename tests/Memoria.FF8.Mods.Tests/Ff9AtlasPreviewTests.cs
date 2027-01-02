using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets.Localization;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Mods.Tests;

public sealed class Ff9AtlasPreviewTests
{
    private const string AtlasPath = "FF9_Data/EmbeddedAsset/ui/atlas/General Atlas.png";

    [Fact]
    public void AppendedSheetRepositionsNamedSpritesAndLeavesNewRegionsTransparent()
    {
        Rgba32 red = new(255, 0, 0);
        Rgba32 blue = new(0, 0, 255);
        Rgba32 green = new(0, 255, 0, 127);
        PixelImage original = new(3, 2, [red, blue, green, blue, red, green]);
        UnityUiAtlas basis = new(Texture(original), 1, new Dictionary<string, UnityUiSprite>
        {
            ["large"] = new(0, 0, 2, 2, default, default),
            ["small"] = new(2, 1, 1, 1, default, default),
            ["hidden"] = new(2, 0, 1, 1, default, default)
        });
        PixelImage replacement = new(6, 4);
        replacement[0, 0] = red;
        ModFile picture = new("atlas", ModFormat.MemoriaIX, AtlasPath, 1, () => LocalizationArtworkExporter.EncodePng(replacement));
        const string sheet = """
            :append=true
            small;0;2;1;2;0;0
            large;2;0;4;4;0;0
            added;0;0;1;1;0;0
            hidden;0;0;0;0;0;0
            """;
        ModFile descriptor = new("atlas", ModFormat.MemoriaIX, AtlasPath + ".tpsheet", 2, () => Encoding.UTF8.GetBytes(sheet));

        ModPreviewComparison comparison = ModPreviewDocument.CompareFf9Atlas(basis, picture, descriptor, TestContext.Current.CancellationToken);
        PixelImage before = Assert.IsType<PixelImage>(comparison.Before.Image);
        Assert.Equal((6, 4), (before.Width, before.Height));
        Rgba32[] expected =
        [
            default, default, red, red, blue, blue,
            default, default, red, red, blue, blue,
            green, default, blue, blue, red, red,
            green, default, blue, blue, red, red
        ];
        Assert.Equal(expected, before.Pixels);
        Assert.Equal(replacement.Pixels, Assert.IsType<PixelImage>(comparison.After.Image).Pixels);
        UnityUiAtlas applied = Ff9AtlasAdapter.Apply(basis, picture, descriptor);
        Assert.Same(basis.Texture, applied.Texture);
        Assert.NotNull(applied.Sprites["large"].Texture);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompleteReplacementKeepsTheOriginalSheet(bool hasDescriptor)
    {
        PixelImage original = new(2, 1, [new(1, 2, 3), new(4, 5, 6)]);
        UnityUiAtlas basis = new(Texture(original), 1, new Dictionary<string, UnityUiSprite>());
        PixelImage replacement = new(1, 1, [new(7, 8, 9)]);
        ModFile picture = new("atlas", ModFormat.MemoriaIX, AtlasPath, 1, () => LocalizationArtworkExporter.EncodePng(replacement));
        ModFile? descriptor = hasDescriptor ? new("atlas", ModFormat.MemoriaIX, Path.ChangeExtension(AtlasPath, ".tpsheet"), 2, () => ":append=false\nnew;0;0;1;1;0;0"u8.ToArray()) : null;

        ModPreviewComparison comparison = ModPreviewDocument.CompareFf9Atlas(basis, picture, descriptor, TestContext.Current.CancellationToken);
        Assert.Equal(original.Pixels, Assert.IsType<PixelImage>(comparison.Before.Image).Pixels);
        Assert.Equal(replacement.Pixels, Assert.IsType<PixelImage>(comparison.After.Image).Pixels);
        UnityUiAtlas applied = Ff9AtlasAdapter.Apply(basis, picture, descriptor);
        Assert.Equal(Texture(replacement).Data, applied.Texture.Data);
    }

    private static UnityTexture2D Texture(PixelImage image)
    {
        return UnityTexture2D.FromRgba32("General Atlas", image.Width, image.Height, MemoryMarshal.AsBytes(image.Pixels.AsSpan()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AppendedSheetPreviewMatchesInstalledSprites(bool fromDownload)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrEmpty(directory), "Configure MEMORIA_FF9_GAME_DIR to compare installed atlas sprites.");
        using Ff9Resources resources = new(directory);
        UnityUiAtlas atlas = resources.ReadUiAtlas("General Atlas");
        UnityUiSprite pointer = atlas.Sprites["world_map_full_pointer_location"];
        PixelImage original = new(atlas.Texture.Width, atlas.Texture.Height);
        atlas.Texture.DecodeRgba32(MemoryMarshal.AsBytes(original.Pixels.AsSpan()));

        DirectoryInfo temporary = Directory.CreateTempSubdirectory("atlas-preview-");
        try
        {
            string archive = Path.Combine(temporary.FullName, "atlas.zip");
            PixelImage replacement = new(pointer.Width * 4, pointer.Height * 4);
            replacement[0, 0] = new(7, 8, 9);
            string sheet = $":format=40000\n:size={replacement.Width}x{replacement.Height}\n:append=true\nworld_map_full_pointer_location;0;0;{replacement.Width};{replacement.Height};0;0";
            using (ZipArchive package = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                using (Stream image = package.CreateEntry(AtlasPath).Open())
                {
                    image.Write(LocalizationArtworkExporter.EncodePng(replacement));
                }
                using Stream descriptor = package.CreateEntry(AtlasPath + ".tpsheet").Open();
                descriptor.Write(Encoding.UTF8.GetBytes(sheet));
            }
            string mods = Path.Combine(temporary.FullName, "Mods");
            ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(mods), mods, "FFIX/US/test", junctionSupported: false);
            const string xml = "<ModCatalog><Mod><Name>Atlas</Name><InstallationPath>Atlas</InstallationPath><Version>1.0</Version><DownloadFormat/><DownloadUrl>https://example.invalid/atlas.zip</DownloadUrl></Mod></ModCatalog>";
            RemoteModEntry entry = Assert.Single(Ff9ModCatalog.Parse(Encoding.UTF8.GetBytes(xml), out _));
            CancellationToken token = TestContext.Current.CancellationToken;
            ModPackageInstallPlan plan = fromDownload ? await installer.ReviewDownloadAsync(archive, entry, token) : await installer.InspectAsync(archive, entry, token);
            using ModPreviewDocument preview = await installer.OpenPreviewAsync(plan, token);
            ModPreviewEntry line = Assert.Single(preview.Entries, item => item.Id == AtlasPath);
            ModPreviewComparison comparison = await preview.CompareAsync(line, new(directory), token);
            PixelImage before = Assert.IsType<PixelImage>(comparison.Before.Image);
            Assert.Equal((replacement.Width, replacement.Height), (before.Width, before.Height));
            for (int y = 0; y < before.Height; y++)
            {
                for (int x = 0; x < before.Width; x++)
                {
                    Assert.Equal(original[pointer.X + x / 4, pointer.Y + y / 4], before[x, y]);
                }
            }
            Assert.Equal(replacement.Pixels, Assert.IsType<PixelImage>(comparison.After.Image).Pixels);
            if (fromDownload)
            {
                Assert.False(Directory.Exists(ModPackageInstaller.StateDirectoryFor(mods)));
            }
            await installer.DiscardAsync(plan, token);
        }
        finally
        {
            temporary.Delete(true);
        }
    }
}
