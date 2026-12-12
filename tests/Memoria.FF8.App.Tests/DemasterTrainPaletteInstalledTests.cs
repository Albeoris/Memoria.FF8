using System.Text;
using Albeoris.Games.FF8.Imaging;
using Albeoris.Games.FF8.Imaging.Map;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Color = Microsoft.Xna.Framework.Color;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class DemasterTrainPaletteInstalledTests
{
    [Fact]
    public void OriginalTrainLightingUsesItsAllocatedPaletteArtworkOnCpuAndGpu()
    {
        string pagePath = TestResources.FixturePath("field-train-page");
        string directory = Path.GetDirectoryName(pagePath)!;
        using GameAssets assets = new(TestResources.GameDirectory);
        string[] names = Encoding.ASCII.GetString(assets.ReadResource(new("field/mapdata/maplist"))).Replace("\r", "").Split('\n');
        int fieldId = Array.IndexOf(names, "bvtr_1");
        Assert.Equal(263, fieldId);
        FieldAssets field = assets.LoadField(fieldId);
        MapFile map = MapFile.Read(assets.ReadResource(new("field/bvtr_1/bvtr_1.map")));
        const int lightIndex = 1128;
        MapTile light = map.Tiles[lightIndex];
        Assert.Equal((0, 9, 240, 192, MapBlendMode.Add), (light.TextureId, light.PaletteId, light.SourceX, light.SourceY, light.BlendMode));
        Assert.Equal(new Rgba32(8, 8, 8, 128), field.Background[lightIndex].Image[0, 0]);
        ModFile[] files = Directory.GetFiles(directory, "bvtr_1_*.dds").Select(path => new ModFile("Demaster/FieldPages", ModFormat.Demaster, $"textures/field_bg/bv/bvtr_1/{Path.GetFileName(path)}", 1, () => File.ReadAllBytes(path))).ToArray();
        Assert.Contains(files, file => file.RelativePath.EndsWith("bvtr_1_0_2.dds", StringComparison.Ordinal));
        assets.Resources.Prepare(new DemasterTextureResolver(new(1, [], files))).Commit();
        Dictionary<int, int> states = field.Background.Where(tile => tile.AnimationId != 255).GroupBy(tile => tile.AnimationId).ToDictionary(group => group.Key, group => group.First().AnimationState);
        FieldRenderer full = new(field, 640, 448, nativeMovieViewport: true);
        byte[] rendered = full.Render(states, [], TimeSpan.Zero).ToArray();
        FieldAssets withoutLight = field with { Background = field.Background.Where((_, index) => index != lightIndex).ToArray() };
        FieldRenderer backdrop = new(withoutLight, 640, 448, nativeMovieViewport: true);
        byte[] background = backdrop.Render(states, [], TimeSpan.Zero).ToArray();
        const int x = (160 + 24 + 8) * 2;
        const int y = (112 - 104 + 8) * 2;
        int sample = (y * 640 + x) * 4;
        ModFile selected = Assert.Single(files, file => file.RelativePath.EndsWith("bvtr_1_0_2.dds", StringComparison.Ordinal));
        PixelImage artwork = ModImageDecoder.Decode(selected).Image;
        int scale = artwork.Width / 256;
        Rgba32 added = artwork[(light.SourceX + 8) * scale, (light.SourceY + 8) * scale];
        Assert.InRange(added.R, 1, 16);
        Assert.InRange(added.G, 1, 16);
        Assert.InRange(added.B, 1, 16);
        Rgba32 expected = new((byte)Math.Min(255, background[sample] + added.R), (byte)Math.Min(255, background[sample + 1] + added.G), (byte)Math.Min(255, background[sample + 2] + added.B));
        Assert.Equal(expected, new Rgba32(rendered[sample], rendered[sample + 1], rendered[sample + 2], rendered[sample + 3]));
        IReadOnlyList<TextureSourceSnapshot> captured = GameWorld.BindPresentedFieldTextureSources(full, field, assets.Resources.CaptureTextureSources());
        TextureKey key = field.Background[lightIndex].Texture!.TextureKey!.Value;
        TextureSourceSnapshot visible = Assert.Single(captured, snapshot => snapshot.Context.Key == key);
        Assert.Equal(2, visible.Context.NativeAlias!.FieldPaletteSlot);
        Assert.Equal(new TextureTarget("ff8", key.Owner.Path, key.Subresource, key.Palette), visible.Target);
        Assert.Equal("Demaster/FieldPages/textures/field_bg/bv/bvtr_1/bvtr_1_0_2.dds@1", visible.Resolved.Provenance);
        TextureBuildContext normalized = Assert.Single(assets.LoadAuthoringTextures(visible));
        Assert.Equal(2, normalized.NativeAlias!.FieldPaletteSlot);
        Assert.Equal(visible.Target, TextureTarget.FromContext(normalized));
        Assert.Equal(visible.Resolved.Image.Pixels, assets.Resources.ResolveForExport(normalized).Image.Pixels);
        Assert.Equal(new Rgba32(8, 8, 8, 128), assets.Resources.ResolveOriginalForExport(normalized).Image[0, 0]);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        full.TriangleRenderer = gpu;
        full.Render(states, [], TimeSpan.Zero);
        Color actual = GpuTestDevice.Read(gpu.Target)[y * 640 + x];
        Assert.InRange(Math.Abs(expected.R - actual.R), 0, 1);
        Assert.InRange(Math.Abs(expected.G - actual.G), 0, 1);
        Assert.InRange(Math.Abs(expected.B - actual.B), 0, 1);
        Assert.Equal(255, actual.A);
    }
}
