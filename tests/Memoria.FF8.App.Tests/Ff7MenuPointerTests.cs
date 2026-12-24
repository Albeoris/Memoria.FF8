using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.GameUi;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7MenuPointerTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void RightHandUsesItsOwnPaletteAndTransparentBackground()
    {
        byte[] header = new byte[0xEC];
        header[8] = 1;
        header[0x4C] = 1;
        header[0x50] = 8;
        byte[] indices = new byte[256 * 256];
        indices[16 * 256 + 192] = 1;
        indices[41 * 256 + 239] = 2;
        PcTexture texture = new(256, 256, 1, [[0, 0, 0], [0xFFFFFFFF, 0xFF123456, 0xFFABCDEF]], indices, header);

        PixelImage pointer = MonoGameUiCanvas.DecodeFf7MenuPointer(texture);
        Assert.Equal((48, 26), (pointer.Width, pointer.Height));
        Assert.Equal(new Rgba32(0x12, 0x34, 0x56), pointer[0, 0]);
        Assert.Equal(new Rgba32(0xAB, 0xCD, 0xEF), pointer[47, 25]);
        Assert.Equal(0, pointer[1, 0].A);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void ReplacementScalesTheSameAtlasRegionAndRejectsMisalignedPages()
    {
        uint[] pixels = new uint[512 * 512];
        pixels[32 * 512 + 384] = 0xFF123456;
        pixels[83 * 512 + 479] = 0xFFABCDEF;
        PcTexture texture = new(256, 256, 1, [], new byte[256 * 256], new byte[0xEC])
        {
            ExternalImage = palette => palette == 1 ? new PcTextureImage(512, 512, pixels) : null
        };
        PixelImage pointer = MonoGameUiCanvas.DecodeFf7MenuPointer(texture);
        Assert.Equal((96, 52), (pointer.Width, pointer.Height));
        Assert.Equal(new Rgba32(0x12, 0x34, 0x56), pointer[0, 0]);
        Assert.Equal(new Rgba32(0xAB, 0xCD, 0xEF), pointer[95, 51]);
        Assert.Throws<InvalidDataException>(() => MonoGameUiCanvas.DecodeFf7MenuPointer(texture with { ExternalImage = _ => new PcTextureImage(512, 256, new uint[512 * 256]) }));
    }

    [Fact]
    public void SharedCanvasSwitchesBetweenTheInstalledFf7HandAndThePreparedFf8Pointer()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(root), "Select installed FFVII resources.");
        Ff7Installation installation = Ff7Installation.Discover(root!, "en");
        Ff7Installation? selected = null;
        using GpuTestDevice graphics = new();
        using SpriteBatch batch = new(graphics.Device);
        using Texture2D pixel = new(graphics.Device, 1, 1);
        using SystemTextRenderer text = new(graphics.Device);
        using MonoGameUiCanvas canvas = new(graphics.Device, batch, pixel, text, "") { ReadFf7MenuResources = () => selected };
        using RenderTarget2D target = graphics.CreateTarget(48, 26);
        PixelImage ff8 = new(1, 1, [new Rgba32(255, 0, 255)]);
        canvas.AdoptBattlePointer(0, new(ff8, 0, 0, 0, 0));
        Assert.Same(ff8, Draw());
        selected = installation;
        PixelImage hand = Draw();
        Assert.Equal((48, 26), (hand.Width, hand.Height));
        Assert.Contains(hand.Pixels, color => color.A == 0);
        Assert.Contains(hand.Pixels, color => color is { R: 255, G: 255, B: 255, A: 255 });
        Assert.Same(hand, Draw());
        Assert.Equal(2, canvas.ImageUploadCount);
        selected = null;
        Assert.True(canvas.NeedsBattlePointer);
        canvas.AdoptBattlePointer(0, new(ff8, 0, 0, 0, 0));
        Assert.Same(ff8, Draw());

        PixelImage Draw()
        {
            graphics.Device.SetRenderTarget(target);
            canvas.BeginFrame(TimeSpan.Zero);
            batch.Begin();
            canvas.MenuPointer(new(0, 0, 48, 26));
            batch.End();
            graphics.Device.SetRenderTarget(null);
            return Assert.Single(canvas.PresentedTextureImages);
        }
    }
}
