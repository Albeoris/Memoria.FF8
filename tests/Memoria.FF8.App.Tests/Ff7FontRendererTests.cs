using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7FontRendererTests
{
    [Fact]
    public void FieldAndPlainTextSelectScaledPagesByPaletteAndKeepNativeSpacing()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for the field font check.");
        Ff7Installation installation = Ff7Installation.Discover(root, "en");
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            Dictionary<string, string> files = new();
            Dictionary<string, PcTextureImage> images = new();
            Add("usfont_a_l_14", 0, 336, 0xFFFF0000);
            Add("usfont_a_l_00", 0, 336, 0xFF00FF00);
            Add("usfont_b_l_14", 64, 48, 0xFF0000FF);
            List<string> reads = [];
            Ff7FontResources resources = Ff7FontResources.Load(installation.WithReplacements(files, decodeTexture: path =>
            {
                reads.Add(path);
                return images[path];
            }));
            using GpuTestDevice device = new();
            using Ff7FontRenderer font = new(device.Device, resources);
            using SpriteBatch batch = new(device.Device);
            using RenderTarget2D target = device.CreateTarget(64, 24);
            Assert.Empty(reads);
            device.Device.SetRenderTarget(target);
            device.Device.Clear(Color.Black);
            batch.Begin(samplerState: SamplerState.PointClamp);
            Assert.Equal(7f, font.DrawGlyph(batch, 147, Vector2.Zero, Vector2.One));
            Assert.Equal(13f, font.DrawGlyph(batch, 147, new(16, 0), Vector2.One, color: 0, fixedSpacing: true, clip: new(16, 0, 6, 12)));
            float advance = font.DrawPlain(batch, "A", new(32, 0), Vector2.One);
            font.DrawGlyph(batch, 147, new(48, 0), Vector2.One);
            batch.End();
            Color[] pixels = GpuTestDevice.Read(target);
            Assert.Equal(9f, advance);
            Assert.Equal(3, reads.Count);
            Assert.Equal(Color.Red, pixels[11 * 64 + 11]);
            Assert.Equal(Color.Black, pixels[12]);
            Assert.Equal(Color.Lime, pixels[21]);
            Assert.Equal(Color.Black, pixels[22]);
            Assert.Equal(Color.Blue, pixels[32]);
            Assert.Equal(Color.Red, pixels[48]);

            void Add(string name, int left, int top, uint argb)
            {
                string path = Path.Combine(temp.FullName, name + ".dds");
                File.WriteAllBytes(path, [1]);
                files.Add("menu/" + name + ".dds", path);
                uint[] pixels = new uint[512 * 512];
                for (int y = top; y < top + 48; y++)
                {
                    pixels.AsSpan(y * 512 + left, 48).Fill(argb);
                }
                images.Add(path, new(512, 512, pixels));
            }
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }
}
