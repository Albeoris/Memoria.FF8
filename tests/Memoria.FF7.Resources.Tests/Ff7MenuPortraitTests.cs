using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources.Tests;

public sealed class Ff7MenuPortraitTests
{
    [Fact]
    public void NativeUvRegionUsesSelectedPaletteAndKeepsWhiteAndAlphaWithinThePortrait()
    {
        byte[] header = Header();
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0xD0), 1);
        byte[] pixels = new byte[128 * 128];
        pixels[0] = 1;
        pixels[83 + 95 * 128] = 2;
        PcTexture texture = new(128, 128, 1, [new uint[] { 0xFF000000, 0xFF00FF00, 0 }, new uint[] { 0xFFFFFFFF, 0x7F123456, 0xFFABCDEF }], pixels, header);
        Ff7MenuPortrait image = Ff7MenuPortrait.Decode(texture);
        Assert.Equal((84, 96), (image.Width, image.Height));
        Assert.Equal(0x7F123456u, image.Pixels.Span[0]);
        Assert.Equal(0xFFFFFFFFu, image.Pixels.Span[1]);
        Assert.Equal(0xFFABCDEFu, image.Pixels.Span[^1]);
        Assert.Equal(0xFFFFFFFFu, image.Pixels.Span[84]);
    }

    [Fact]
    public void UnsupportedColorKeysAndMalformedPaletteBoundsFailInsteadOfChangingTheImage()
    {
        PcTexture texture = new(128, 128, 1, [new uint[] { 0xFFFFFFFF }], new byte[128 * 128], Header());
        byte[] keyed = Header();
        BinaryPrimitives.WriteUInt32LittleEndian(keyed.AsSpan(8), 1);
        Assert.Throws<NotSupportedException>(() => Ff7MenuPortrait.Decode(texture with { Header = keyed }));
        byte[] perPalette = Header();
        BinaryPrimitives.WriteUInt32LittleEndian(perPalette.AsSpan(0xBC), 1);
        Assert.Throws<NotSupportedException>(() => Ff7MenuPortrait.Decode(texture with { Header = perPalette }));
        byte[] wrongPalette = Header();
        BinaryPrimitives.WriteUInt32LittleEndian(wrongPalette.AsSpan(0xD0), 1);
        Assert.Throws<InvalidDataException>(() => Ff7MenuPortrait.Decode(texture with { Header = wrongPalette }));
        Assert.Throws<InvalidDataException>(() => Ff7MenuPortrait.Decode(texture with { Width = 127 }));
    }

    [Fact]
    public void OptionalInstalledFullRosterUsesTheNativeMenuRectangle()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "Set MEMORIA_FF7_GAME_DIR for the bounded original portrait check.");
        Ff7Installation installation = Ff7Installation.Discover(directory!);
        Ff7Installation second = Ff7Installation.Discover(directory!);
        Ff7MenuResources menu = Ff7MenuResources.LoadPortraits(installation);
        string[] names = ["cloud.tex", "barre.tex", "tifa.tex", "earith.tex", "red.tex", "yufi.tex", "ketc.tex", "bins.tex", "cido.tex", "pcloud.tex", "pcefi.tex"];
        Assert.Equal(names.Order(), menu.Textures.Keys.Order());
        for (int id = 0; id < names.Length; id++)
        {
            PcTexture original = menu.GetPortrait(id);
            Assert.Same(menu.GetRequiredTexture(names[id]), original);
            Ff7MenuPortrait image = installation.GetMenuPortrait(id);
            Assert.Same(image, installation.GetMenuPortrait(id));
            Assert.NotSame(image, second.GetMenuPortrait(id));
            Assert.True(Ff7MenuPortrait.Decode(original).Pixels.Span.SequenceEqual(image.Pixels.Span));
            Assert.Equal((84, 96), (image.Width, image.Height));
            uint first = original.Palettes[(int)original.RenderInfo.PaletteIndex][original.Pixels.Span[0]];
            uint last = original.Palettes[(int)original.RenderInfo.PaletteIndex][original.Pixels.Span[95 * original.Width + 83]];
            Assert.Equal(first, image.Pixels.Span[0]);
            Assert.Equal(last, image.Pixels.Span[^1]);
        }
    }

    [Fact]
    public void PortraitSelectionPinsOneArchiveAndDefersUnrequestedMalformedTextures()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string field = Directory.CreateDirectory(Path.Combine(temp.FullName, "data", "field")).FullName;
            File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(field, "char.lgp"), Array.Empty<byte>());
            string menu = Directory.CreateDirectory(Path.Combine(temp.FullName, "data", "menu")).FullName;
            string archive = Path.Combine(menu, "menu_us.lgp");
            WriteArchive(archive, 0xFF112233, 0xFF445566, malformed: true);

            Ff7Installation first = Ff7Installation.Discover(temp.FullName);
            Assert.Throws<InvalidDataException>(() => Ff7MenuResources.LoadPortraits(first));
            Assert.Equal(0xFF112233u, first.GetMenuPortrait(0).Pixels.Span[0]);

            string replacement = Path.Combine(menu, "next.lgp");
            WriteArchive(replacement, 0xFFAABBCC, 0xFF778899, malformed: false);
            File.Move(replacement, archive, overwrite: true);
            Assert.Equal(0xFF445566u, first.GetMenuPortrait(2).Pixels.Span[0]);
            Assert.Throws<InvalidDataException>(() => first.GetMenuPortrait(1));
            Ff7Installation next = Ff7Installation.Discover(temp.FullName);
            Assert.Equal(0xFFAABBCCu, next.GetMenuPortrait(0).Pixels.Span[0]);
            Assert.Equal(0xFF778899u, next.GetMenuPortrait(2).Pixels.Span[0]);
            Assert.Equal(0xFFAABBCCu, next.GetMenuPortrait(9).Pixels.Span[0]);
            Assert.Equal(0xFF778899u, next.GetMenuPortrait(10).Pixels.Span[0]);
            Assert.Equal(11, Ff7MenuResources.LoadPortraits(next).Textures.Count);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void ExternalPortraitsUseNativeMemberNamesAndDecodeOnlyOncePerSelection()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string field = Directory.CreateDirectory(Path.Combine(temp.FullName, "data", "field")).FullName;
            File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
            string menu = Directory.CreateDirectory(Path.Combine(temp.FullName, "data", "menu")).FullName;
            WriteArchive(Path.Combine(menu, "menu_us.lgp"), 0xFFAABBCC, 0xFF112233, malformed: false);
            string first = Path.Combine(temp.FullName, "a.dds");
            string second = Path.Combine(temp.FullName, "b.png");
            File.WriteAllBytes(first, [1]);
            File.WriteAllBytes(second, [2]);
            Dictionary<string, string> files = new()
            {
                [@"MENU\cloud_00.DDS"] = first,
                ["menu_us/Cloud.tex.png"] = second,
                ["menu.lgp/pcefi_00.dds"] = first,
                ["menu/choco.dds"] = first
            };
            Ff7Installation original = Ff7Installation.Discover(temp.FullName);
            Assert.Throws<NotSupportedException>(() => original.WithReplacements(files));
            List<string> decoded = [];
            Ff7Installation selected = original.WithReplacements(files, path =>
            {
                decoded.Add(path);
                return new Ff7MenuPortrait(1, 1, new uint[] { File.ReadAllBytes(path)[0] });
            });
            Assert.Empty(decoded);
            Assert.Equal(2u, selected.GetMenuPortrait(0).Pixels.Span[0]);
            Assert.Same(selected.GetMenuPortrait(0), selected.GetMenuPortrait("CLOUD.TEX"));
            Assert.Equal(1u, selected.GetMenuPortrait(10).Pixels.Span[0]);
            Assert.Equal(1u, selected.GetMenuPortrait("choco.tex").Pixels.Span[0]);
            Assert.Equal(0xFF112233u, selected.GetMenuPortrait(2).Pixels.Span[0]);
            Assert.Equal(0xFFAABBCCu, original.GetMenuPortrait(0).Pixels.Span[0]);
            Assert.Equal(new[] { second, first, first }, decoded);
            Assert.Throws<ArgumentOutOfRangeException>(() => selected.GetMenuPortrait(11));
            Assert.False(Ff7Installation.SupportsReplacement("menu/choco_01.dds"));
            Assert.False(Ff7Installation.SupportsReplacement("menu/usfont_a_l_16.png"));
            Assert.False(Ff7Installation.SupportsReplacement("menu/unknown.tex.png"));
            using Stream? tex = selected.OpenOriginal("menu/cloud_00.png");
            Assert.Equal(Texture(0xFFAABBCC), Assert.IsType<MemoryStream>(tex).ToArray());
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void WholeArchiveAndLooseTextureOverridesHaveIndependentPortraitCaches()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string field = Directory.CreateDirectory(Path.Combine(temp.FullName, "data", "field")).FullName;
            File.WriteAllBytes(Path.Combine(field, "fflevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
            string menu = Directory.CreateDirectory(Path.Combine(temp.FullName, "data", "menu")).FullName;
            string archive = Path.Combine(menu, "menu_fr.lgp");
            string replacement = Path.Combine(temp.FullName, "complete.bin");
            string portrait = Path.Combine(temp.FullName, "loose.bin");
            WriteArchive(archive, 0xFF112233, 0xFF445566, malformed: false);
            WriteArchive(replacement, 0xFFABCDEF, 0xFFAABBCC, malformed: false);
            File.WriteAllBytes(portrait, Texture(0xFF778899));

            Ff7Installation original = Ff7Installation.Discover(temp.FullName, "fr");
            Assert.Equal(0xFF112233u, original.GetMenuPortrait(0).Pixels.Span[0]);
            Ff7Installation selected = original.WithReplacements(new Dictionary<string, string>
            {
                [@"DATA\menu\Menu_Fr.LGP"] = replacement,
                ["menu.lgp/Cloud.TEX"] = portrait,
                ["menu_us/tifa.tex"] = portrait
            });
            Assert.Equal(0xFF778899u, selected.GetMenuPortrait(0).Pixels.Span[0]);
            Assert.Equal(0xFFAABBCCu, selected.GetMenuPortrait(2).Pixels.Span[0]);
            Assert.Equal(0xFF112233u, original.GetMenuPortrait(0).Pixels.Span[0]);
            Assert.Equal(0xFF445566u, selected.WithReplacements(new Dictionary<string, string>()).GetMenuPortrait(2).Pixels.Span[0]);
            using Stream? installed = selected.OpenOriginal("menu/cloud.tex");
            Assert.NotNull(installed);
            byte[] pixels = new byte[installed.Length];
            installed.ReadExactly(pixels);
            Assert.Equal(Texture(0xFF112233), pixels);
            Assert.Null(selected.OpenOriginal("menu/absent.tex"));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static void WriteArchive(string path, uint cloud, uint tifa, bool malformed)
    {
        (string Name, byte[] Data)[] entries = [("cloud.tex", Texture(cloud)), ("barre.tex", malformed ? [0] : Texture(cloud)), ("tifa.tex", Texture(tifa)), ("earith.tex", Texture(cloud)), ("red.tex", Texture(cloud)), ("yufi.tex", Texture(cloud)), ("ketc.tex", Texture(cloud)), ("bins.tex", Texture(cloud)), ("cido.tex", Texture(cloud)), ("pcloud.tex", Texture(cloud)), ("pcefi.tex", Texture(tifa))];
        using BinaryWriter output = new(File.Create(path));
        output.Write((ushort)0);
        output.Write("SQUARESOFT"u8);
        output.Write(entries.Length);
        int offset = 16 + entries.Length * 27 + 3602;
        foreach ((string name, byte[] data) in entries)
        {
            WriteName(name);
            output.Write(offset);
            output.Write((byte)0);
            output.Write((ushort)0);
            offset += 24 + data.Length;
        }
        output.Write(new byte[3602]);
        foreach ((string name, byte[] data) in entries)
        {
            WriteName(name);
            output.Write(data.Length);
            output.Write(data);
        }

        void WriteName(string name) => output.Write(System.Text.Encoding.ASCII.GetBytes(name.PadRight(20, '\0')));
    }

    private static byte[] Texture(uint color)
    {
        byte[] source = new byte[0xEC + 4 + 128 * 128];
        Header().CopyTo(source, 0);
        foreach ((int offset, uint value) in new (int, uint)[] { (0, 1), (0x30, 1), (0x34, 1), (0x3C, 128), (0x40, 128), (0x58, 1), (0x68, 1), (0xEC, color) })
        {
            BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(offset), value);
        }
        return source;
    }

    private static byte[] Header()
    {
        byte[] header = new byte[0xEC];
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x4C), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x50), 8);
        return header;
    }
}
