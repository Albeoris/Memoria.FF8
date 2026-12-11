using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class StatusPortraitArtworkTests
{
    [Theory]
    [InlineData(3, false, true)]
    [InlineData(3, true, false)]
    [InlineData(0, false, false)]
    [InlineData(0, true, true)]
    [InlineData(null, false, false)]
    public void StatusHostArtworkMirrorsOnlyNativeQuistisAndPaintsAtTheRightEdgeWithoutAGraphicsDevice(int? nativeId, bool authoredFlip, bool mirrored)
    {
        using StatusPortraitComparisonFixture fixture = new(nativeId, authoredFlip);
        MenuController controller = fixture.Controller;
        UiElement portrait = fixture.Portrait;
        UiRect stage = fixture.Stage;
        SKBitmap bitmap = fixture.Bitmap;
        MenuArtworkProvider provider = fixture.Provider;
        BattlePreviewCanvas canvas = fixture.Canvas;

        SKColor left = mirrored ? new(40, 60, 220) : new(220, 30, 40);
        SKColor right = mirrored ? new(220, 30, 40) : new(40, 60, 220);
        Assert.Equal(left, bitmap.GetPixel(140, 50));
        Assert.Equal(right, bitmap.GetPixel(170, 50));
        Assert.Equal(SKColors.Black, bitmap.GetPixel(129, 50));
        Assert.NotEqual(SKColors.Black, bitmap.GetPixel(179, 50));
        Assert.Equal(SKColors.Black, bitmap.GetPixel(180, 50));

        UiImageSource source = Assert.IsType<UiImage>(Assert.Single(portrait.Children)).Source!.Value;
        PixelImage cached = provider.Read(source, "Arial");
        UiImageSource centered = source with { HorizontalAlignment = UiAlignment.Center, FlipHorizontal = !source.FlipHorizontal };
        Assert.Same(cached, provider.Read(centered, "Arial"));
        canvas.Fill(new(0, 0, 200, 120), new(0, 0, 0));
        canvas.Image(centered, stage);
        Assert.Equal(right, bitmap.GetPixel(80, 50));
        Assert.Equal(left, bitmap.GetPixel(110, 50));
        Assert.NotEqual(SKColors.Black, bitmap.GetPixel(75, 50));
        Assert.Equal(SKColors.Black, bitmap.GetPixel(129, 50));
    }

    [Fact]
    public void EdgeConnectedPaperAndTinyPaleFringeClearWhileEnclosedHighlightsAndDarkDetailRemain()
    {
        PixelImage original = Portrait();
        original.Pixels[40 * 100 + 50] = new(255, 255, 255);
        original.Pixels[20 * 100 + 10] = new(230, 230, 230);
        original.Pixels[30 * 100 + 10] = new(30, 30, 30);
        original.Pixels[50 * 100 + 10] = new(230, 230, 230);
        original.Pixels[51 * 100 + 10] = new(230, 230, 230);
        original.Pixels[52 * 100 + 10] = new(230, 230, 230);
        Rgba32[] before = original.Pixels.ToArray();

        PixelImage result = PortraitArtworkTreatment.Apply(original);

        Assert.Equal(0, result.Pixels[0].A);
        Assert.Equal(0, result.Pixels[20 * 100 + 10].A);
        Assert.Equal(255, result.Pixels[30 * 100 + 10].A);
        Assert.Equal(255, result.Pixels[51 * 100 + 10].A);
        Assert.Equal(new Rgba32(255, 255, 255), result.Pixels[40 * 100 + 50]);
        Assert.Equal(before, original.Pixels);
        Assert.Equal(before.Select(pixel => (pixel.R, pixel.G, pixel.B)), result.Pixels.Select(pixel => (pixel.R, pixel.G, pixel.B)));
    }

    [Fact]
    public void PaperFloodFollowsDiagonalConnectionsButRetainsEnclosedWhite()
    {
        PixelImage original = new(100, 100, Enumerable.Repeat(new Rgba32(40, 50, 60), 10000).ToArray());
        for (int position = 0; position <= 30; position++)
        {
            original.Pixels[position * 100 + position] = new(250, 250, 250);
        }
        original.Pixels[40 * 100 + 50] = new(255, 255, 255);
        PixelImage result = PortraitArtworkTreatment.Apply(original);
        Assert.Equal(0, result.Pixels[30 * 100 + 30].A);
        Assert.Equal(255, result.Pixels[40 * 100 + 50].A);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(128)]
    public void AlphaReplacementKeepsWhiteAndPartialAlphaWhileGenericSidesAndNeckFeather(byte edgeAlpha)
    {
        PixelImage original = new(100, 100, Enumerable.Repeat(new Rgba32(255, 255, 255), 10000).ToArray());
        original.Pixels[0] = new(0, 0, 0, edgeAlpha);
        original.Pixels[40 * 100 + 50] = new(200, 150, 100, 128);
        PixelImage result = PortraitArtworkTreatment.Apply(original);
        Assert.Equal(new Rgba32(255, 255, 255), result.Pixels[50 * 100 + 50]);
        Assert.Equal(original.Pixels[40 * 100 + 50], result.Pixels[40 * 100 + 50]);
        Assert.InRange(result.Pixels[40 * 100].A, (byte)1, (byte)254);
        Assert.InRange(result.Pixels[90 * 100 + 50].A, (byte)1, (byte)254);
        Assert.Equal(0, result.Pixels[99 * 100 + 50].A);
    }

    [Fact]
    public void TreatmentCacheReusesContentUntilItsIdentityOrPublicationChanges()
    {
        int bindings = 0;
        PortraitArtworkTreatmentCache cache = new((image, original) =>
        {
            bindings++;
            return image;
        });
        PixelImage original = Portrait();
        PixelImage first = cache.Read(original, 1);
        Assert.Same(first, cache.Read(original, 1));
        Assert.Equal(1, cache.ProcessingCount);
        Assert.NotSame(first, cache.Read(Portrait(), 1));
        Assert.NotSame(first, cache.Read(original, 2));
        Assert.Equal(3, cache.ProcessingCount);
        Assert.Equal(3, bindings);
        PixelImage current = cache.Read(original, 2);
        Assert.Equal(3, cache.ProcessingCount);
        cache.Invalidate(original);
        PixelImage refreshed = cache.Read(original, 2);
        Assert.NotSame(current, refreshed);
        Assert.Same(refreshed, cache.Read(original, 2));
        Assert.Equal(4, cache.ProcessingCount);
        Assert.Equal(4, bindings);
    }

    [Fact]
    public void ProviderKeepsNormalArtworkUnchangedAndRefreshesDerivedHostContent()
    {
        MenuArtworkProvider provider = new(string.Empty);
        UiImageSource normal = new(UiImageKind.HostArtwork, 123);
        UiImageSource treated = normal with { Treatment = UiImageTreatment.FeatheredPortrait };
        PixelImage first = Portrait();
        provider.RegisterHostImage(123, first);
        Assert.Same(first, provider.Read(normal, "Arial"));
        PixelImage derivative = provider.Read(treated, "Arial");
        Assert.Same(derivative, provider.Read(treated, "Arial"));
        Assert.NotSame(first, derivative);
        PixelImage replacement = Portrait();
        provider.RegisterHostImage(123, replacement);
        Assert.NotSame(derivative, provider.Read(treated, "Arial"));
        Assert.Same(replacement, provider.Read(normal, "Arial"));
        PixelImage replacedDerivative = provider.Read(treated, "Arial");
        replacement.Pixels[40 * 100 + 50] = new(180, 90, 100);
        provider.RegisterHostImage(123, replacement);
        Assert.NotSame(replacedDerivative, provider.Read(treated, "Arial"));
        Assert.Equal(new Rgba32(180, 90, 100), provider.Read(treated, "Arial").Pixels[40 * 100 + 50]);
        provider.UnregisterHostImage(123);
        Assert.Throws<InvalidOperationException>(() => provider.Read(treated, "Arial"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(10)]
    public void StatusPortraitResolvesActualOwnerWithoutCharacterSpecificGeometry(int nativeId)
    {
        MenuData data = new();
        MenuCharacter character = new() { Id = "owner", Name = "Owner", NativeId = nativeId, InParty = true };
        data.Characters.Add(character);
        MenuController controller = new(() => data);
        controller.Open("status");
        UiElement portrait = controller.BuildStatusPortrait();
        UiImage image = Assert.IsType<UiImage>(Assert.Single(portrait.Children));
        Assert.Equal(new UiImageSource(UiImageKind.CharacterPortrait, nativeId, FlipHorizontal: nativeId == 3) { Treatment = UiImageTreatment.FeatheredPortrait, HorizontalAlignment = UiAlignment.End }, image.Source);
        Assert.Equal(new UiSize(200, 300), portrait.Measure(new(340, 300)));
        portrait.Arrange(new(0, 0, 340, 300));
        Assert.Equal(portrait.Bounds, image.Bounds);
        UiImageSource replacement = new(UiImageKind.HostArtwork, 9123, 2, 1, 200, true) { RgbModulation = 100 };
        character.Portrait = replacement;
        UiImage replaced = Assert.IsType<UiImage>(Assert.Single(controller.BuildStatusPortrait().Children));
        Assert.Equal(replacement with { Treatment = UiImageTreatment.FeatheredPortrait, HorizontalAlignment = UiAlignment.End, FlipHorizontal = nativeId == 3 ? !replacement.FlipHorizontal : replacement.FlipHorizontal }, replaced.Source);
    }

    [Fact]
    public void QuistisOrientationUsesStableNativeIdentityThenNativeArtworkFallbackOnEveryStatusRoute()
    {
        MenuData data = new();
        MenuCharacter owner = new() { Id = "unrelated-id", Name = "Renamed", InParty = true, Portrait = new UiImageSource(UiImageKind.CharacterPortrait, 3) };
        data.Characters.Add(owner);
        MenuController controller = new(() => data);
        foreach (string screen in new[] { "status", "status-info", "status-limit" })
        {
            controller.Open(screen);
            UiImageSource image = Assert.IsType<UiImage>(Assert.Single(controller.BuildStatusPortrait().Children)).Source!.Value;
            Assert.True(image.FlipHorizontal);
            Assert.Equal(UiAlignment.End, image.HorizontalAlignment);
        }
        owner.Portrait = new(UiImageKind.CharacterPortraitGrayscale, 3, FlipHorizontal: true);
        Assert.False(Assert.IsType<UiImage>(Assert.Single(controller.BuildStatusPortrait().Children)).Source!.Value.FlipHorizontal);
        owner.NativeId = 0;
        owner.Name = "Quistis";
        owner.NativeLimitCommand = 15;
        owner.Portrait = new(UiImageKind.CharacterPortrait, 3);
        Assert.False(Assert.IsType<UiImage>(Assert.Single(controller.BuildStatusPortrait().Children)).Source!.Value.FlipHorizontal);
    }

    [Fact]
    public void MissingPortraitKeepsAnEmptyMeasuredControlRatherThanInventingAnOwner()
    {
        MenuData data = new();
        data.Characters.Add(new() { Id = "owner", Name = "Owner", InParty = true });
        MenuController controller = new(() => data);
        controller.Open("status");
        UiElement portrait = controller.BuildStatusPortrait();
        Assert.Null(Assert.IsType<UiImage>(Assert.Single(portrait.Children)).Source);
        Assert.Equal(new UiSize(200, 300), portrait.Measure(new(340, 300)));
    }

    [Fact]
    public void PreviewCanvasDrawsTheOptInMatteAndReplacesItsCachedHostImage()
    {
        using SKBitmap bitmap = new(100, 100);
        MenuArtworkProvider provider = new(string.Empty);
        using BattlePreviewCanvas canvas = new(bitmap, gameDirectory: string.Empty, artwork: provider);
        UiImageSource normal = new(UiImageKind.HostArtwork, 123);
        UiImageSource treated = normal with { Treatment = UiImageTreatment.FeatheredPortrait };
        canvas.RegisterHostImage(123, Portrait());
        canvas.Image(normal, new(0, 0, 100, 100));
        Assert.Equal(SKColors.White, bitmap.GetPixel(10, 10));
        canvas.Fill(new(0, 0, 100, 100), new(10, 20, 30));
        canvas.Image(treated, new(0, 0, 100, 100));
        Assert.Equal(new SKColor(10, 20, 30), bitmap.GetPixel(10, 10));
        Assert.Equal(new SKColor(80, 90, 100), bitmap.GetPixel(50, 40));
        PixelImage cached = provider.Read(treated, "Arial");
        SKColor[] first = bitmap.Pixels;
        canvas.Fill(new(0, 0, 100, 100), new(10, 20, 30));
        canvas.Image(treated, new(0, 0, 100, 100));
        Assert.Equal(first, bitmap.Pixels);
        Assert.Same(cached, provider.Read(treated, "Arial"));
        PixelImage replacement = Portrait();
        replacement.Pixels[40 * 100 + 50] = new(180, 90, 100);
        canvas.RegisterHostImage(123, replacement);
        Assert.NotSame(cached, provider.Read(treated, "Arial"));
        canvas.Image(treated, new(0, 0, 100, 100));
        Assert.Equal(new SKColor(180, 90, 100), bitmap.GetPixel(50, 40));
        PixelImage replacementDerivative = provider.Read(treated, "Arial");
        replacement.Pixels[40 * 100 + 50] = new(160, 90, 100);
        canvas.RegisterHostImage(123, replacement);
        Assert.NotSame(replacementDerivative, provider.Read(treated, "Arial"));
        canvas.Image(treated, new(0, 0, 100, 100));
        Assert.Equal(new SKColor(160, 90, 100), bitmap.GetPixel(50, 40));
        PixelImage alphaReplacement = Portrait();
        alphaReplacement.Pixels[40 * 100 + 50] = new(180, 90, 100, 128);
        canvas.RegisterHostImage(123, alphaReplacement);
        canvas.Fill(new(0, 0, 100, 100), new(10, 20, 30));
        canvas.Image(treated, new(0, 0, 100, 100));
        Assert.Equal(SKColors.White, bitmap.GetPixel(10, 10));
        SKColor translucent = bitmap.GetPixel(50, 40);
        Assert.InRange(translucent.Red, (byte)94, (byte)96);
        Assert.InRange(translucent.Green, (byte)54, (byte)56);
        Assert.InRange(translucent.Blue, (byte)64, (byte)66);
        Assert.Equal(255, translucent.Alpha);
    }

    internal static PixelImage Portrait()
    {
        PixelImage image = new(100, 100, Enumerable.Repeat(new Rgba32(255, 255, 255), 10000).ToArray());
        for (int y = 20; y < 95; y++)
        {
            for (int x = 30; x < 70; x++)
            {
                image.Pixels[y * 100 + x] = new(80, 90, 100);
            }
        }
        return image;
    }
}


/// <summary>Identical authored input and CPU reference for the headless and graphical portrait comparisons. Owns its bitmap and preview canvas.</summary>
internal sealed class StatusPortraitComparisonFixture : IDisposable
{
    internal StatusPortraitComparisonFixture(int? nativeId, bool authoredFlip)
    {
        Artwork = new(40, 80);
        for (int y = 0; y < Artwork.Height; y++)
        {
            for (int x = 0; x < Artwork.Width; x++)
            {
                Artwork.Pixels[y * Artwork.Width + x] = x < 20 ? new(220, 30, 40) : new(40, 60, 220);
            }
        }
        Artwork.Pixels[0] = new(0, 0, 0, 0);
        MenuData data = new();
        data.Characters.Add(new() { Id = "arbitrary-owner", Name = "Renamed guest", NativeId = nativeId, InParty = true, Portrait = new UiImageSource(UiImageKind.HostArtwork, 123, FlipHorizontal: authoredFlip) });
        Controller = new(() => data);
        Controller.Open("status");
        Portrait = Controller.BuildStatusPortrait();
        Portrait.Arrange(Stage);
        Bitmap = new(200, 120);
        Provider = new(string.Empty);
        Canvas = new(Bitmap, gameDirectory: string.Empty, artwork: Provider);
        Canvas.RegisterHostImage(123, Artwork);
        Portrait.Draw(Canvas, Controller.CreateTheme());
    }

    internal PixelImage Artwork { get; }
    internal MenuController Controller { get; }
    internal UiElement Portrait { get; }
    internal UiRect Stage { get; } = new(20, 10, 160, 100);
    internal SKBitmap Bitmap { get; }
    internal MenuArtworkProvider Provider { get; }
    internal BattlePreviewCanvas Canvas { get; }

    public void Dispose()
    {
        Canvas.Dispose();
        Bitmap.Dispose();
    }
}
