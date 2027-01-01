using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Memoria.FF8.Mods.Tests;

public sealed class JunctionResourceLanguageTests
{
    [Fact]
    public void TextLanguageBelongsToThePublishedResourceAndChangesRequireReloadAfterConsumption()
    {
        using InMemoryResourceSource source = new(new("fixture", GameDataEdition.Classic, [], "en"));
        ResourceService service = new(source);
        ResourceKey menu = new("menu/mngrp.bin");
        ResourceKey kernel = new("main/kernel.bin");
        ModPackage package = new("language", "Translation", ModFormat.Junction, true, true, ModEffectiveStatus.Active, "")
        {
            JunctionMetadata = new() { TextLanguage = "ja" }
        };
        ModFile file = new(package.Id, ModFormat.Junction, "direct/text/mngrp/000.msd", 1, () => []);
        ModCatalogSnapshot catalog = new(1, [package], [file]);
        Dictionary<ResourceKey, EncodedResource> resources = [];
        JunctionTextLayer.Publish(file, resources, menu, [64], JunctionTextLayer.TextLanguage(catalog, file));
        service.Prepare(null, encodedResources: resources.Values).Commit();
        Assert.Equal("ja", service.TextLanguage(menu));
        Assert.Equal("en", service.TextLanguage(kernel));
        Assert.Equal("en", service.ResourceLanguage);
        Assert.Equal("en", service.Source.Language);
        Assert.Equal([64], service.Read(menu));
        JunctionTextLayer.Publish(file, resources, menu, [64], "en");
        Assert.Throws<ResourceReloadRequiredException>(() => service.Prepare(null, encodedResources: resources.Values).Commit());
        Assert.Equal("ja", service.TextLanguage(menu));
    }

    [Fact]
    public void JapaneseFallbackEscapesWesternGlyphsAndPackedPairsWithoutChangingTagParameters()
    {
        byte[] western = [0x41, 0xE8, 0x06, 0x22, 0x42];
        byte[] mixed = JunctionTextLayer.Translate(western, [], 0, [], japanese: true);
        Assert.Equal([0x1F, 0x41, 0x1F, 0x67, 0x1F, 0x6C, 0x06, 0x22, 0x1F, 0x42], mixed);
        Assert.Equal(NativeTextEncoding.Create("en").GetString(western), NativeTextEncoding.Create("ja").GetString(mixed));
        Assert.Equal([0x0B, 0x44, 0x45, 0x1F, 0x46], JunctionTextLayer.Translate([0x0B, 0x44, 0x45, 0x46], [], 0, [], japanese: true, informationLinks: true));
        Assert.Equal([0x41], JunctionTextLayer.Translate(western, [(western, [0x41])], 0, [], japanese: true));
        Assert.Throws<FormatException>(() => NativeTextEncoding.Create("ja").GetString(new byte[] { 0x1F }));
    }

    [Theory]
    [InlineData(77)]
    [InlineData(79)]
    public void MagazineSpriteDirectoryUsesItsDeclaredExtent(int entries)
    {
        int start = 4 + entries * 4;
        byte[] index = new byte[start + 16];
        WriteInt32LittleEndian(index, entries);
        WriteInt32LittleEndian(index.AsSpan(4), start);
        WriteInt32LittleEndian(index.AsSpan(start), 1);
        WriteUInt16LittleEndian(index.AsSpan(start + 6), 0x36A0);
        WriteUInt16LittleEndian(index.AsSpan(start + 8), 16);
        WriteUInt16LittleEndian(index.AsSpan(start + 10), 12);
        WriteUInt16LittleEndian(index.AsSpan(start + 14), 0xAE);
        Assert.Equal((16, 12), NativeMagazineArtwork.GetDimensions(index, 0));
        WriteInt32LittleEndian(index.AsSpan(4), start - 4);
        Assert.Throws<InvalidDataException>(() => NativeMagazineArtwork.GetDimensions(index, 0));
    }
}
