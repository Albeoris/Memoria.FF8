using Albeoris.Games.FF8.Imaging;
using Albeoris.Games.FF8.Imaging.Map;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Tests;
using Memoria.FF8.Assets.Localization;

namespace Memoria.FF8.Mods.Tests;

public sealed class DemasterFieldPreviewTests
{
    [Theory]
    [InlineData(0, 20, true)]
    [InlineData(0, 21, false)]
    [InlineData(0x40, 21, true)]
    [InlineData(0x80, 31, false)]
    [InlineData(0xC0, 31, true)]
    [InlineData(0xC0, 32, false)]
    [InlineData(0, 256, false)]
    [InlineData(0x100, 0, true)]
    [InlineData(0x100, 1, false)]
    [InlineData(0x180, 0, false)]
    public void ArtworkAddressabilityRespectsDepthCapacityAndTheNativeAlternatePaletteMode(ushort packedTexture, int slot, bool expected)
    {
        Assert.Equal(expected, ModPreviewResources.CanAddressFieldPaletteSlot(new MapTile { PackedTexture = (byte)packedTexture, Unknown = (byte)(packedTexture >> 8) }, slot));
    }

    [Fact]
    public void ExplicitSlotSelectionPreservesTheOriginalTextureIdentityAndPackedPalette()
    {
        PixelImage original = new(16, 16);
        TextureBuildContext context = new(new(new("field/example/example.mim"), "tile/7", 16), new("test", GameDataEdition.Classic, []), 5, "classic-field-tile", 16, 16, () => original)
        {
            NativeAlias = new(new("field/example/example.mim"), "page/18", 16, 48, 32, 16, 16, 256, 256),
            RequestedVariant = "native",
            AuthoringSourceSha256 = "source"
        };
        TextureBuildContext selected = Assert.IsType<TextureBuildContext>(ModPreviewResources.SelectFieldPreviewSlot(context, 20));
        Assert.Equal(context.Key, selected.Key);
        Assert.Equal(context.NativeAlias with { FieldPaletteSlot = 20 }, selected.NativeAlias);
        Assert.Same(original, selected.Original);
        Assert.Equal(context.RequestedVariant, selected.RequestedVariant);
        Assert.Equal(context.AuthoringSourceSha256, selected.AuthoringSourceSha256);
        Assert.Null(context.NativeAlias.FieldPaletteSlot);
        Assert.Same(context, ModPreviewResources.SelectFieldPreviewSlot(context, null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(20)]
    public void InstalledPageAndExplicitSlotFilesPreviewTheirOwnContributionWithoutRawPaletteMatching(int? slot)
    {
        string directory = TestResources.GameDirectory;
        using IResourceSource source = GameDataSourceFactory.OpenTextureAuthoring(directory, null, "en");
        using GameAssets game = new(directory, resources: new(source));
        TextureBuildContext context = game.LoadAddressableCatalogTextureUnit(new("ff8", "field/bghall_1/bghall_1.mim", "workspace"))!.First(context => context.NativeAlias is not null);
        int page = int.Parse(context.NativeAlias!.Subresource[5..], System.Globalization.CultureInfo.InvariantCulture) - 16;
        PixelImage replacement = new(256, 256);
        Array.Fill(replacement.Pixels, new Rgba32(255, 0, 255));
        byte[] bytes = LocalizationArtworkExporter.EncodePng(replacement);
        string path = $"textures/field_bg/bg/bghall_1/bghall_1_{page}" + (slot is int value ? $"_{value}" : "") + ".png";
        ModFile file = new("Demaster/Fixture", ModFormat.Demaster, path, 1, () => bytes);
        PixelImage siblingImage = new(256, 256);
        Array.Fill(siblingImage.Pixels, new Rgba32(0, 255, 0));
        byte[] siblingBytes = LocalizationArtworkExporter.EncodePng(siblingImage);
        string siblingPath = $"textures/field_bg/bg/bghall_1/bghall_1_{page}" + (slot is null ? "_0" : "") + ".png";
        ModFile sibling = new("Demaster/Fixture", ModFormat.Demaster, siblingPath, 1, () => siblingBytes);
        ModPreviewComparison comparison = Assert.IsType<ModPreviewComparison>(ModPreviewResources.CompareTexture(directory, null, "en", new(1, [], [file, sibling]), path, TestContext.Current.CancellationToken, _ => throw new InvalidOperationException("File artwork preview must not claim package scene visibility.")));
        PixelImage after = Assert.IsType<PixelImage>(comparison.After.Image);
        Assert.Equal((16, 16), (after.Width, after.Height));
        Assert.Contains(after.Pixels, color => color.R == 255 && color.G == 0 && color.B == 255);
        Assert.DoesNotContain(after.Pixels, color => color.R == 0 && color.G == 255 && color.B == 0);
        if (slot is int selected)
        {
            Assert.Contains($"native palette slot {selected}", comparison.After.Text, StringComparison.Ordinal);
        }
        else
        {
            Assert.DoesNotContain("native palette slot", comparison.After.Text, StringComparison.Ordinal);
        }
    }
}
