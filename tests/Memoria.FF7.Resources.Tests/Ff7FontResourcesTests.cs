using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources.Tests;

public sealed class Ff7FontResourcesTests
{
    [Fact]
    public void InstalledEnglishFieldGridMatchesTheWesternLowFontAndItsDoubleSizePages()
    {
        Ff7Installation installation = Installed();
        Ff7FontResources font = Ff7FontResources.Load(installation);
        PcTexture low = installation.ReadTexture("menu/usfont_l.tex");
        PcTexture left = installation.ReadTexture("menu/usfont_a_l.tex");
        PcTexture right = installation.ReadTexture("menu/usfont_b_l.tex");
        Assert.False(font.Japanese);
        for (byte code = 0; code < 95; code++)
        {
            Ff7FontGlyph glyph = font.GetGlyph(code);
            for (int y = glyph.SourceY; y < glyph.SourceY + glyph.Height; y++)
            {
                for (int x = glyph.SourceX; x < glyph.SourceX + glyph.Width; x++)
                {
                    byte index = (byte)font.Atlas.GetPixel(x, y);
                    Assert.Equal(index, low.Pixels.Span[y * low.Width + x]);
                    // The first two rows span both halves and retain the original index within each smoothed 2x2 cell.
                    if (y < 24)
                    {
                        PcTexture page = x * 2 < left.Width ? left : right;
                        int offset = y * 2 * page.Width + x * 2 % page.Width;
                        Assert.True(page.Pixels.Span.Slice(offset, 2).Contains(index) || page.Pixels.Span.Slice(offset + page.Width, 2).Contains(index));
                    }
                }
            }
        }
    }

    [Fact]
    public void ExternalPagesUseTheSelectedPaletteAndNeverSubstituteTheCondensedFont()
    {
        Ff7Installation installation = Installed();
        string file = Path.GetTempFileName();
        try
        {
            Dictionary<string, string> files = new()
            {
                ["menu/usfont_a_l_14.dds"] = file,
                ["menu/usfont_b_h_14.dds"] = file
            };
            PcTextureImage image = new(512, 512, new uint[512 * 512]);
            Ff7FontResources selected = Ff7FontResources.Load(installation.WithReplacements(files, decodeTexture: _ => image));
            Assert.Same(image, selected.ReadWesternPage(false, 14));
            Assert.Null(selected.ReadWesternPage(false, 0));
            Assert.Null(selected.ReadWesternPage(true, 14));
            Assert.Equal(Ff7FontResources.Load(installation).GetGlyph(147), selected.GetGlyph(147));
            Ff7FontResources invalid = Ff7FontResources.Load(installation.WithReplacements(files, decodeTexture: _ => new PcTextureImage(256, 128, new uint[256 * 128])));
            Assert.Throws<InvalidDataException>(() => invalid.ReadWesternPage(false, 14));
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static Ff7Installation Installed()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for the field font check.");
        return Ff7Installation.Discover(root, "en");
    }
}
