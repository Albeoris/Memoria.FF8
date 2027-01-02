using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7NumericWindowTests
{
    [Fact]
    public void SignedDivisionsRetainLeadingZeroTruncationOverflowAndRawAtlasCoordinates()
    {
        IReadOnlyList<Ff7SpecialNumberGlyph> two = Layout(12345, 2);
        Assert.Equal(new[] { (224, 160), (96, 208) }, two.Select(glyph => (glyph.SourceX, glyph.SourceY)));
        Assert.Equal(new[] { (96, 160), (96, 208) }, Layout(5, 2).Select(glyph => (glyph.SourceX, glyph.SourceY)));
        Assert.All(Layout(0, 6), glyph => Assert.Equal((96, 160), (glyph.SourceX, glyph.SourceY)));
        Assert.Equal(6, Layout(0, 6).Count);
        Assert.Equal(new[] { (224, 208), (160, 208), (224, 160), (192, 208), (192, 160), (128, 208), (224, 160), (160, 208) }, Layout(int.MaxValue, 8).Select(glyph => (glyph.SourceX, glyph.SourceY)));
        Assert.Equal((96, 208), (Layout(100000000, 8)[0].SourceX, Layout(100000000, 8)[0].SourceY));
        Assert.Equal(new[] { -32, 32, -32, 0, 0, 64, -32, 0 }, Layout(int.MinValue, 8).Select(glyph => glyph.SourceX));
        Assert.All(Layout(int.MinValue, 8), glyph => Assert.Equal(160, glyph.SourceY));
        Assert.Equal(new[] { 96, 64 }, Layout(-1, 2).Select(glyph => glyph.SourceX));
        Assert.Empty(Layout(123, 0));
        Assert.Empty(Layout(123, 128));
        Assert.Empty(Layout(123, 255));
        Assert.Equal(8, Layout(123, 9).Count);
        Assert.Equal(8, Layout(123, 127).Count);
    }

    [Fact]
    public void NumberPlacementUsesSpecialMarginsWithoutDialoguePaddingOrDrawDrivenChanges()
    {
        Ff7Window window = new(2, 10, 20, 160, 70)
        {
            SpecialType = 2,
            SpecialX = 3,
            SpecialY = 4,
            NativeNumber = 5,
            NativeNumberDigits = 2
        };
        string saved = JsonSerializer.Serialize(window);
        IReadOnlyList<Ff7SpecialNumberGlyph> first = Ff7NumberWindowPresentation.Create(window);
        Assert.Equal(new[] { 13, 29 }, first.Select(glyph => glyph.X));
        Assert.All(first, glyph => Assert.Equal(24, glyph.Y));
        Assert.Equal(first, Ff7NumberWindowPresentation.Create(window));
        Assert.Equal(first, Ff7NumberWindowPresentation.Create(JsonSerializer.Deserialize<Ff7Window>(saved)!));
        Assert.Equal(first, Ff7NumberWindowPresentation.Create(window with { Style = 2, Flags = 255, Rows = 3 }));
        Assert.Equal(saved, JsonSerializer.Serialize(window));
        Assert.Equal(6, new Ff7Window(0, 0, 0, 1, 1).NativeNumberDigits);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void NumberAtlasUsesTheQuadPaletteAndOnlyReplacesTheReferenceAlphaMarker()
    {
        byte[] header = new byte[0xEC];
        header[8] = 1;
        header[0x4C] = 1;
        header[0x50] = 8;
        header[0xC4] = 0x7F;
        byte[] indices = new byte[256 * 256];
        indices[1] = 1;
        indices[2] = 2;
        indices[3] = 3;
        indices[4] = 4;
        uint[] first = [0xFFFFFFFF, 0xFFABCDEF, 0, 0, 0];
        uint[] numbers = [0xFFFFFFFF, 0x11123456, 0xFD234567, 0xFE345678, 0x00FFFFFF];
        var palettes = Enumerable.Repeat<IReadOnlyList<uint>>(first, 12).Append(numbers).ToArray();
        PcTexture texture = new(256, 256, 1, palettes, indices, header);

        Color[] colors = Ff7NumberWindowPresentation.AtlasColors(texture);
        Assert.Equal(Color.Transparent, colors[0]);
        Assert.Equal(new Color(0x12, 0x34, 0x56, 0x11), colors[1]);
        Assert.Equal(new Color(0x23, 0x45, 0x67, 0xFD), colors[2]);
        Assert.Equal(new Color(0x34, 0x56, 0x78, 0x7F), colors[3]);
        Assert.Equal(Color.Transparent, colors[4]);

        Color[] single = Ff7NumberWindowPresentation.AtlasColors(texture with { Palettes = [first] });
        Assert.Equal(new Color(0xAB, 0xCD, 0xEF, 0xFF), single[1]);
    }

    [Fact]
    public void OriginalFieldAtlasUsesQuadPaletteTwelveAndNativeWrappedNegativeColumns()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for the native numeric-window atlas.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        var atlas = Ff7MenuResources.Load(installation).GetRequiredTexture("btl_win_b_l.tex");
        Assert.Equal(256, atlas.Width);
        Assert.Equal(256, atlas.Height);
        Assert.Equal(0U, atlas.RenderInfo.PaletteIndex);
        byte[] original = atlas.Pixels.ToArray();
        Assert.True(atlas.Palettes.Count > 12);
        Assert.Equal(255U, atlas.RenderInfo.ReferenceAlpha);
        var decoded = Ff7FieldRenderer.DecodeTexture(atlas, useColorKey: true, paletteOverride: 12);
        Color[] colors = Ff7NumberWindowPresentation.AtlasColors(atlas);
        int transparent = Array.FindIndex(decoded.Pixels, pixel => pixel.A == 0);
        int marked = Array.FindIndex(decoded.Pixels, pixel => pixel.A == 254);
        Assert.True(transparent >= 0 && marked >= 0);
        Assert.Equal(Color.Transparent, colors[transparent]);
        Assert.Equal(new Color(decoded.Pixels[marked].R, decoded.Pixels[marked].G, decoded.Pixels[marked].B, (byte)255), colors[marked]);
        Assert.All(colors, color => Assert.True(color.A is 0 or 255));
        Assert.Equal(decoded.Pixels.Select(pixel => pixel.A == 0 ? Color.Transparent : new Color(pixel.R, pixel.G, pixel.B, (byte)255)), colors);
        Assert.Equal(original, atlas.Pixels.ToArray());
        Ff7SpecialNumberGlyph negative = Layout(int.MinValue, 8)[0];
        Assert.Equal(-32, negative.SourceX);
        Assert.Equal(224, (negative.SourceX + atlas.Width) % atlas.Width);
        Assert.Equal(160, negative.SourceY);
    }

    private static IReadOnlyList<Ff7SpecialNumberGlyph> Layout(int value, byte digits)
    {
        return Ff7NumberWindowPresentation.Create(new(0, 0, 0, 160, 70) { SpecialType = 2, NativeNumber = value, NativeNumberDigits = digits });
    }
}
