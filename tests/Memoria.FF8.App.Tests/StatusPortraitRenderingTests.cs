using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class StatusPortraitRenderingTests
{
    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(3, false, true)]
    [InlineData(3, true, false)]
    [InlineData(0, false, false)]
    [InlineData(0, true, true)]
    [InlineData(null, false, false)]
    public void StatusHostArtworkMirrorsOnlyNativeQuistisAndPaintsAtTheRightEdgeInBothCanvases(int? nativeId, bool authoredFlip, bool mirrored)
    {
        PixelImage artwork = new(40, 80);
        for (int y = 0; y < artwork.Height; y++)
        {
            for (int x = 0; x < artwork.Width; x++)
            {
                artwork.Pixels[y * artwork.Width + x] = x < 20 ? new(220, 30, 40) : new(40, 60, 220);
            }
        }
        artwork.Pixels[0] = new(0, 0, 0, 0);
        MenuData data = new();
        data.Characters.Add(new() { Id = "arbitrary-owner", Name = "Renamed guest", NativeId = nativeId, InParty = true, Portrait = new UiImageSource(UiImageKind.HostArtwork, 123, FlipHorizontal: authoredFlip) });
        MenuController controller = new(() => data);
        controller.Open("status");
        UiElement portrait = controller.BuildStatusPortrait();
        UiRect stage = new(20, 10, 160, 100);
        portrait.Arrange(stage);
        using SKBitmap bitmap = new(200, 120);
        using BattlePreviewCanvas preview = new(bitmap, gameDirectory: string.Empty);
        preview.RegisterHostImage(123, artwork);
        portrait.Draw(preview, controller.CreateTheme());

        using GpuTestDevice graphics = new();
        using SpriteBatch batch = new(graphics.Device);
        using Texture2D pixel = new(graphics.Device, 1, 1);
        pixel.SetData([Color.White]);
        using SystemTextRenderer text = new(graphics.Device);
        using MonoGameUiCanvas canvas = new(graphics.Device, batch, pixel, text, string.Empty);
        Texture2D texture = new(graphics.Device, 40, 80);
        texture.SetData(artwork.Pixels.Select(color => Color.FromNonPremultiplied(color.R, color.G, color.B, color.A)).ToArray());
        canvas.RegisterHostImage(123, texture);
        using RenderTarget2D target = graphics.CreateTarget(200, 120);
        graphics.Device.SetRenderTarget(target);
        graphics.Device.Clear(Color.Black);
        canvas.BeginFrame(TimeSpan.Zero);
        batch.Begin(samplerState: SamplerState.PointClamp);
        portrait.Draw(canvas, controller.CreateTheme());
        batch.End();
        Color[] painted = GpuTestDevice.Read(target);
        Color left = mirrored ? new(40, 60, 220) : new(220, 30, 40);
        Color right = mirrored ? new(220, 30, 40) : new(40, 60, 220);
        Assert.Equal(left, painted[50 * 200 + 140]);
        Assert.Equal(right, painted[50 * 200 + 170]);
        Assert.Equal(new SKColor(left.R, left.G, left.B), bitmap.GetPixel(140, 50));
        Assert.Equal(new SKColor(right.R, right.G, right.B), bitmap.GetPixel(170, 50));
        Assert.Equal(Color.Black, painted[50 * 200 + 129]);
        Assert.NotEqual(Color.Black, painted[50 * 200 + 179]);
        Assert.Equal(Color.Black, painted[50 * 200 + 180]);
        Assert.Equal(SKColors.Black, bitmap.GetPixel(129, 50));
        Assert.NotEqual(SKColors.Black, bitmap.GetPixel(179, 50));
        Assert.Equal(SKColors.Black, bitmap.GetPixel(180, 50));

        long uploads = canvas.ImageUploadCount;
        UiImageSource source = Assert.IsType<UiImage>(Assert.Single(portrait.Children)).Source!.Value;
        graphics.Device.SetRenderTarget(target);
        graphics.Device.Clear(Color.Black);
        batch.Begin(samplerState: SamplerState.PointClamp);
        canvas.Image(source with { HorizontalAlignment = UiAlignment.Center, FlipHorizontal = !source.FlipHorizontal }, stage);
        batch.End();
        Color[] centered = GpuTestDevice.Read(target);
        Assert.Equal(uploads, canvas.ImageUploadCount);
        Assert.NotEqual(Color.Black, centered[50 * 200 + 75]);
        Assert.Equal(Color.Black, centered[50 * 200 + 129]);
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void GpuHostPortraitUploadsOnceAndRefreshesWhenTheRegisteredSourceChanges()
    {
        using GpuTestDevice graphics = new();
        using SpriteBatch batch = new(graphics.Device);
        using Texture2D pixel = new(graphics.Device, 1, 1);
        pixel.SetData([Color.White]);
        using SystemTextRenderer text = new(graphics.Device);
        using MonoGameUiCanvas canvas = new(graphics.Device, batch, pixel, text, string.Empty);
        using RenderTarget2D target = graphics.CreateTarget(100, 100);
        UiImageSource normal = new(UiImageKind.HostArtwork, 123);
        UiImageSource treated = normal with { Treatment = UiImageTreatment.FeatheredPortrait };
        void Register(byte red, byte alpha = 255)
        {
            PixelImage image = StatusPortraitArtworkTests.Portrait();
            image.Pixels[40 * 100 + 50] = new(red, 90, 100, alpha);
            Texture2D texture = new(graphics.Device, 100, 100);
            texture.SetData(image.Pixels.Select(color => Color.FromNonPremultiplied(color.R, color.G, color.B, color.A)).ToArray());
            canvas.RegisterHostImage(123, texture);
        }
        Color[] Draw(UiImageSource source)
        {
            graphics.Device.SetRenderTarget(target);
            graphics.Device.Clear(new Color(10, 20, 30));
            canvas.BeginFrame(TimeSpan.Zero);
            batch.Begin(samplerState: SamplerState.PointClamp);
            try
            {
                canvas.Image(source, new(0, 0, 100, 100));
            }
            finally
            {
                batch.End();
            }
            return GpuTestDevice.Read(target);
        }
        Register(80);
        Assert.Equal(Color.White, Draw(normal)[10 * 100 + 10]);
        Color[] first = Draw(treated);
        Assert.Equal(new Color(10, 20, 30), first[10 * 100 + 10]);
        Assert.Equal(new Color(80, 90, 100), first[40 * 100 + 50]);
        long uploads = canvas.ImageUploadCount;
        Assert.Equal(first, Draw(treated));
        Assert.Equal(uploads, canvas.ImageUploadCount);
        Register(180);
        Assert.Equal(new Color(180, 90, 100), Draw(treated)[40 * 100 + 50]);
        Assert.Equal(uploads + 1, canvas.ImageUploadCount);
        Register(180, 128);
        Color[] authoredAlpha = Draw(treated);
        Assert.Equal(Color.White, authoredAlpha[10 * 100 + 10]);
        Color translucent = authoredAlpha[40 * 100 + 50];
        Assert.InRange(translucent.R, (byte)94, (byte)96);
        Assert.InRange(translucent.G, (byte)54, (byte)56);
        Assert.InRange(translucent.B, (byte)64, (byte)66);
        Assert.Equal(255, translucent.A);
        Assert.Equal(uploads + 2, canvas.ImageUploadCount);
        canvas.UnregisterHostImage(123);
        Assert.Throws<InvalidOperationException>(() => Draw(treated));
    }

    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR", 64, 96)]
    [InlineData("MEMORIA_FF8_REMASTERED_DIR", 256, 384)]
    public void InstalledNativeFacesRetainTheirRealResolutionInBothCanvasesAndPublishReplacements(string variable, int width, int height)
    {
        string? game = Environment.GetEnvironmentVariable(variable);
        Assert.SkipUnless(Directory.Exists(game), $"Configure {variable} for the stock installed edition.");
        using IResourceSource source = GameDataSourceFactory.Open(game!);
        ResourceService resources = new(source);
        MenuArtworkProvider provider = new(game!, resources);
        using GpuTestDevice graphics = new();
        using SpriteBatch batch = new(graphics.Device);
        using Texture2D pixel = new(graphics.Device, 1, 1);
        pixel.SetData([Color.White]);
        using SystemTextRenderer text = new(graphics.Device);
        using MonoGameUiCanvas canvas = new(graphics.Device, batch, pixel, text, game!, resources);
        using RenderTarget2D target = graphics.CreateTarget(width, height);
        using SKBitmap bitmap = new(width, height);
        using BattlePreviewCanvas preview = new(bitmap, game!, resources);
        UiImageSource first = new(UiImageKind.CharacterPortrait, 0) { Treatment = UiImageTreatment.FeatheredPortrait };
        Color[] Draw(UiImageSource image)
        {
            graphics.Device.SetRenderTarget(target);
            graphics.Device.Clear(Color.Black);
            canvas.BeginFrame(TimeSpan.Zero);
            batch.Begin(samplerState: SamplerState.PointClamp);
            canvas.Image(image, new(0, 0, width, height));
            batch.End();
            return GpuTestDevice.Read(target);
        }
        for (int id = 0; id < NativeMenuArtwork.CharacterCount; id++)
        {
            UiImageSource normal = new(UiImageKind.CharacterPortrait, id);
            UiImageSource treated = normal with { Treatment = UiImageTreatment.FeatheredPortrait };
            PixelImage original = provider.Read(normal, "Arial");
            Rgba32[] before = original.Pixels.ToArray();
            PixelImage processed = provider.Read(treated, "Arial");
            Assert.Equal((width, height), (original.Width, original.Height));
            Assert.Equal((width, height), (processed.Width, processed.Height));
            Assert.Equal(before, original.Pixels);
            Assert.Same(processed, provider.Read(treated, "Arial"));
            Assert.Contains(processed.Pixels, color => color.A == 0);
            Assert.Contains(processed.Pixels, color => color.A == 255);
            Draw(treated);
            PixelImage resolved = Assert.Single(canvas.PresentedTextureImages);
            Assert.Equal((width, height), (resolved.Width, resolved.Height));
            preview.Fill(new(0, 0, width, height), new(0, 0, 0));
            preview.Image(treated, new(0, 0, width, height));
            Assert.Equal(SKColors.Black, bitmap.GetPixel(0, height - 1));
            if (id == 3)
            {
                MenuData data = new();
                data.Characters.Add(new() { Id = "renamed-owner", Name = "Renamed", InParty = true, Portrait = normal });
                MenuController controller = new(() => data);
                controller.Open("status");
                UiImageSource status = Assert.IsType<UiImage>(Assert.Single(controller.BuildStatusPortrait().Children)).Source!.Value;
                Color[] normalPixels = Draw(treated);
                long cachedUploads = canvas.ImageUploadCount;
                Color[] mirroredPixels = Draw(status);
                Assert.Equal(cachedUploads, canvas.ImageUploadCount);
                Assert.NotEqual(normalPixels, mirroredPixels);
                Assert.Equal(normalPixels.Select((_, index) => normalPixels[index / width * width + width - 1 - index % width]), mirroredPixels);
                SKColor[] normalPreview = bitmap.Pixels;
                preview.Fill(new(0, 0, width, height), new(0, 0, 0));
                preview.Image(status, new(0, 0, width, height));
                Assert.Equal(normalPreview.Select((_, index) => normalPreview[index / width * width + width - 1 - index % width]), bitmap.Pixels);
            }
        }
        Color[] beforePublication = Draw(first);
        long uploads = canvas.ImageUploadCount;
        Assert.Equal(beforePublication, Draw(first));
        Assert.Equal(uploads, canvas.ImageUploadCount);
        TextureSourceSnapshot snapshot = Assert.Single(resources.CaptureTextureSourcesForImages(canvas.PresentedTextureImages));
        PixelImage replacement = new(snapshot.Original.Width, snapshot.Original.Height, Enumerable.Repeat(new Rgba32(100, 180, 220), snapshot.Original.Width * snapshot.Original.Height).ToArray());
        byte[] png = LocalizationArtworkExporter.EncodePng(replacement);
        ModFile file = new("Memoria/ui-textures", ModFormat.Memoria, snapshot.Target.CanonicalPath(), 1, () => png);
        Assert.True(NativeTextureMods.TryPrepare(new(1, [], [file]), out NativeTextureMods native, out var diagnostics, cancellationToken: TestContext.Current.CancellationToken), string.Join("; ", diagnostics.Select(item => item.Message)));
        ResourceService.PreparedResources candidate = resources.Prepare(native);
        using TexturePublication publication = Assert.IsType<TexturePublication>(canvas.PrepareTexturePublication(candidate, candidate.TextureValues));
        candidate.Commit(beforePublish: publication.Commit);
        long publishedUploads = canvas.ImageUploadCount;
        Color[] after = Draw(first);
        Assert.NotEqual(beforePublication, after);
        Assert.Equal(publishedUploads, canvas.ImageUploadCount);
        PixelImage newlyResolved = provider.Read(first, "Arial");
        Assert.NotSame(newlyResolved, provider.Read(first with { Treatment = UiImageTreatment.None }, "Arial"));
        preview.Fill(new(0, 0, width, height), new(0, 0, 0));
        preview.Image(first, new(0, 0, width, height));
        Assert.Equal(new SKColor(100, 180, 220), bitmap.GetPixel(width / 2, height / 2));
    }
}
