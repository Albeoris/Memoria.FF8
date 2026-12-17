using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class InstalledUiTexturePublicationTests
{
    [Fact]
    public void FrameTextReusesUploadsBeforeThePersistentCacheFills()
    {
        using GpuTestDevice graphics = new();
        using SystemTextRenderer text = new(graphics.Device);
        var cache = (System.Collections.IDictionary)typeof(SystemTextRenderer).GetField("cache", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(text)!;
        PreparedSystemText Line(string value) => new((value, 12f, 64f, text.FontFamily, true), 16, 16, new Color[256]);
        PreparedSystemText stable = Line("HP");
        PreparedSystemText first = Line("Battle frame 1");
        PreparedSystemText second = Line("Battle frame 2");
        text.Preload(stable);
        using (text.UseFrameTextures())
        {
            text.Preload(stable);
            text.Preload(first);
        }
        Texture2D upload = Assert.IsType<Texture2D>(cache[first.Key]);
        Assert.NotSame(cache[stable.Key], upload);
        Assert.Single(text.CaptureTextureKeys());
        text.BeginFrame();
        using (text.UseFrameTextures())
        {
            text.Preload(second);
        }

        Assert.Null(cache[first.Key]);
        Assert.Same(upload, cache[second.Key]);
        Assert.NotNull(cache[stable.Key]);
        PreparedSystemText regular = Line("MP");
        text.Preload(regular);
        text.BeginFrame();
        Assert.Null(cache[second.Key]);
        Assert.NotNull(cache[regular.Key]);
        Assert.NotNull(cache[stable.Key]);
    }

    [Fact]
    public void ChangingTextReusesEvictedTextureOnlyAfterTheFrameAndReplacesThePixels()
    {
        using GpuTestDevice graphics = new();
        using SpriteBatch batch = new(graphics.Device);
        using RenderTarget2D target = graphics.CreateTarget(48, 24);
        using SystemTextRenderer text = new(graphics.Device);
        var cache = (System.Collections.IDictionary)typeof(SystemTextRenderer).GetField("cache", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(text)!;
        PreparedSystemText Line(int number, Color color, int width = 16) => new((number.ToString(), 12f, 64f, text.FontFamily, true), width, 16, Enumerable.Repeat(color, width * 16).ToArray());
        PreparedSystemText first = Line(0, Color.Red);
        text.Preload(first);
        Texture2D original = Assert.IsType<Texture2D>(cache[first.Key]);
        for (int index = 1; index <= 512; index++)
        {
            text.Preload(Line(index, Color.Green, index == 1 ? 24 : 16));
        }
        Assert.Same(original, cache[first.Key]);

        text.BeginFrame();
        Assert.Null(cache[first.Key]);
        PreparedSystemText different = Line(513, Color.Blue, 24);
        PreparedSystemText replacement = Line(514, Color.White);
        text.Preload(different);
        // A varying status width can miss the recycled texture for several frames.
        text.BeginFrame();
        text.BeginFrame();
        text.Preload(replacement);
        Assert.NotSame(original, cache[different.Key]);
        Assert.Same(original, cache[replacement.Key]);
        graphics.Device.SetRenderTarget(target);
        graphics.Device.Clear(Color.Black);
        batch.Begin();
        batch.Draw(original, Vector2.Zero, Color.White);
        batch.Draw(Assert.IsType<Texture2D>(cache[different.Key]), new Vector2(16, 0), Color.White);
        batch.End();
        Color[] pixels = GpuTestDevice.Read(target);
        Assert.Equal(Color.White, pixels[4 * target.Width + 4]);
        Assert.Equal(Color.Blue, pixels[4 * target.Width + 20]);
        text.BeginFrame();
        Texture2D oldest = Assert.IsType<Texture2D>(cache[Line(3, Color.Green).Key]);
        for (int index = 515; index < 524; index++)
        {
            text.Preload(Line(index, Color.Green, 32));
        }
        text.BeginFrame();
        Assert.True(oldest.IsDisposed);
        Assert.False(original.IsDisposed);
        text.Dispose();
        Assert.True(original.IsDisposed);
    }

    [Fact]
    public void Preloaded_compact_portrait_reuses_texture_for_contained_and_cropped_draws_and_borrowed_art()
    {
        byte[] png = LocalizationArtworkExporter.EncodePng(new(16, 24, Enumerable.Repeat(new Rgba32(12, 34, 56), 384).ToArray()));
        ModFile portrait = new("Memoria/portraits", ModFormat.Memoria, EnemyPortraitMods.PathFor(1), 1, () => png);
        using GpuTestDevice graphics = new();
        using SpriteBatch batch = new(graphics.Device);
        using Texture2D pixel = new(graphics.Device, 1, 1);
        pixel.SetData([Color.White]);
        using Texture2D borrowed = new(graphics.Device, 1, 1);
        borrowed.SetData([Color.Red]);
        using SystemTextRenderer text = new(graphics.Device);
        using MonoGameUiCanvas canvas = new(graphics.Device, batch, pixel, text, string.Empty, findEnemyPortrait: _ => portrait);
        UiImageSource contained = new(UiImageKind.EnemyPortrait, 1);
        UiImageSource cropped = contained with { Fit = UiImageFit.CoverCentered };
        canvas.PreloadImages([cropped]);
        Assert.Equal(1, canvas.ImageUploadCount);
        canvas.SetBorrowedHostImage(123, borrowed);
        using RenderTarget2D target = new(graphics.Device, 96, 48);
        graphics.Device.SetRenderTarget(target);
        canvas.BeginFrame(TimeSpan.Zero);
        batch.Begin();
        canvas.Image(contained, new(0, 0, 28, 32));
        canvas.Image(cropped, new(32, 0, 28, 32));
        canvas.Image(new UiImageSource(UiImageKind.HostArtwork, 123) { Fit = UiImageFit.CoverCentered }, new(64, 0, 28, 32));
        batch.End();
        graphics.Device.SetRenderTarget(null);
        Assert.Equal(1, canvas.ImageUploadCount);
        Assert.Equal(16 * 24 * 4, canvas.ResidentImageBytes);
        Assert.False(borrowed.IsDisposed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Retiring_enemy_provider_is_excluded_from_low_publication_budget_only_after_commit(bool removeProvider)
    {
        string game = TestResources.GameDirectory;
        using IResourceSource source = GameDataSourceFactory.Open(game);
        ResourceService resources = new(source);
        byte[] portraitPng = LocalizationArtworkExporter.EncodePng(new(16, 16, Enumerable.Repeat(new Rgba32(12, 34, 56), 256).ToArray()));
        ModFile portrait = new("Memoria/mixed", ModFormat.Memoria, EnemyPortraitMods.PathFor(1), 1, () => portraitPng);
        ModCatalogSnapshot current = new(1, [], [portrait]);
        using GpuTestDevice graphics = new();
        using SpriteBatch batch = new(graphics.Device);
        using Texture2D pixel = new(graphics.Device, 1, 1);
        pixel.SetData([Color.White]);
        using SystemTextRenderer text = new(graphics.Device);
        using MonoGameUiCanvas canvas = new(graphics.Device, batch, pixel, text, game, resources, findEnemyPortrait: id => EnemyPortraitMods.Find(current, id));
        using RenderTarget2D target = new(graphics.Device, 96, 96);

        void Draw(bool enemy)
        {
            graphics.Device.SetRenderTarget(target);
            canvas.BeginFrame(TimeSpan.Zero);
            batch.Begin();
            canvas.Image(new(UiImageKind.CharacterPortrait, 0), new(0, 0, 32, 48));
            if (enemy)
            {
                canvas.Image(new(UiImageKind.EnemyPortrait, 1), new(40, 0, 16, 16));
            }
            batch.End();
            graphics.Device.SetRenderTarget(null);
        }

        // The installed portrait may be a region of a larger atlas. Budget only its resident crop.
        Draw(false);
        long budget = canvas.ResidentImageBytes;
        Assert.True(budget > 0);
        Draw(true);
        PixelImage enemyImage = Assert.Single(canvas.PresentedTextureImages, image => image.Width == 16 && image.Height == 16);
        TextureSourceSnapshot face = Assert.Single(resources.CaptureTextureSourcesForImages(canvas.PresentedTextureImages));
        PixelImage replacement = new(face.Original.Width, face.Original.Height, Enumerable.Repeat(new Rgba32(100, 120, 140), face.Original.Width * face.Original.Height).ToArray());
        byte[] replacementPng = LocalizationArtworkExporter.EncodePng(replacement);
        ModFile nativeFile = new("Memoria/mixed", ModFormat.Memoria, face.Target.CanonicalPath(), 2, () => replacementPng);
        ModCatalogSnapshot next = new(2, [], removeProvider ? [nativeFile] : [nativeFile, new("Memoria/replacement", ModFormat.Memoria, portrait.RelativePath, 2, () => portraitPng)]);
        Assert.True(NativeTextureMods.TryPrepare(next, out NativeTextureMods native, out var diagnostics, cancellationToken: TestContext.Current.CancellationToken), string.Join("; ", diagnostics.Select(item => item.Message)));
        ResourceService.PreparedResources candidate = resources.Prepare(native);
        Assert.Equal(budget + (long)enemyImage.Width * enemyImage.Height * 4, canvas.ResidentImageBytes);
        Assert.Throws<InvalidDataException>(() => canvas.PrepareTexturePublication(candidate, candidate.TextureValues, budget, current));
        using (TexturePublication discarded = Assert.IsType<TexturePublication>(canvas.PrepareTexturePublication(candidate, candidate.TextureValues, budget, next)))
        {
            Assert.Contains(enemyImage, canvas.PresentedTextureImages);
            Assert.True(canvas.ResidentImageBytes > budget);
        }
        Assert.True(canvas.ResidentImageBytes > budget);
        long uploads = canvas.ImageUploadCount;
        Draw(true);
        Assert.Equal(uploads, canvas.ImageUploadCount);
        Assert.Contains(enemyImage, canvas.PresentedTextureImages);
        using TexturePublication publication = Assert.IsType<TexturePublication>(canvas.PrepareTexturePublication(candidate, candidate.TextureValues, budget, next));
        candidate.Commit(beforePublish: publication.Commit);
        current = next;
        Assert.Equal(budget, canvas.ResidentImageBytes);
        uploads = canvas.ImageUploadCount;
        Draw(false);
        Assert.Equal(uploads, canvas.ImageUploadCount);
        Assert.DoesNotContain(enemyImage, canvas.PresentedTextureImages);
    }

    [Fact]
    public void CachedPortraitAndPointerPublishAtomicallyWhileUnrelatedCardsAndHostImagesRetainOwnership()
    {
        string game = TestResources.GameDirectory;
        using IResourceSource source = GameDataSourceFactory.Open(game);
        ResourceService resources = new(source);
        using GpuTestDevice graphics = new();
        using SpriteBatch batch = new(graphics.Device);
        using Texture2D pixel = new(graphics.Device, 1, 1);
        pixel.SetData([Color.White]);
        using SystemTextRenderer text = new(graphics.Device);
        using MonoGameUiCanvas canvas = new(graphics.Device, batch, pixel, text, game, resources);
        Texture2D host = new(graphics.Device, 1, 1);
        host.SetData([Color.Cyan]);
        canvas.RegisterHostImage(90909, host);
        using RenderTarget2D target = new(graphics.Device, 320, 160);

        Color[] Draw()
        {
            graphics.Device.SetRenderTarget(target);
            graphics.Device.Clear(Color.Black);
            canvas.BeginFrame(TimeSpan.Zero);
            batch.Begin(samplerState: SamplerState.PointClamp);
            canvas.Image(new(UiImageKind.CharacterPortrait, 0), new(0, 0, 64, 96));
            canvas.MenuPointer(new(80, 16, 24, 24));
            canvas.Image(new(UiImageKind.Card, 0), new(128, 0, 64, 64));
            canvas.Image(new(UiImageKind.Magazine, 0), new(192, 0, 128, 128));
            canvas.Image(new(UiImageKind.HostArtwork, 90909), new(0, 112, 16, 16));
            canvas.Paper(new(192, 128, 128, 32), new(240, 220, 180));
            batch.End();
            graphics.Device.SetRenderTarget(null);
            return GpuTestDevice.Read(target);
        }

        Color[] before = Draw();
        TextureKey battleTexture = new(new ResourceKey("battle/fixture.tex"), "current-frame");
        long initialUploads = canvas.ImageUploadCount;
        for (int revision = 0; revision <= 18; revision++)
        {
            _ = resources.GetTexture(new(battleTexture, resources.Source, revision, "battle-frame", 1, 1, static () => new PixelImage(1, 1)));
        }
        Assert.Equal(18, resources.Generation);
        Assert.Equal(0, resources.CatalogGeneration);
        Assert.Equal(before, Draw());
        Assert.Equal(initialUploads, canvas.ImageUploadCount);

        TextureSourceSnapshot[] affected = resources.CaptureTextureSourcesForImages(canvas.PresentedTextureImages).Where(snapshot => snapshot.Target.Owner.StartsWith("menu/face_b", StringComparison.Ordinal) || snapshot.Target.Owner == "menu/icon.tex" && snapshot.Target.Palette == NativeMenuPointer.Palette || snapshot.Target.Owner == "menu/magita.tex").ToArray();
        Assert.Equal(3, affected.Length);
        List<ModFile> files = [];
        foreach (TextureSourceSnapshot snapshot in affected)
        {
            int width = snapshot.Original.Width * 2;
            int height = snapshot.Original.Height * 2;
            PixelImage image = new(width, height, Enumerable.Repeat(new Rgba32(255, 0, 255), width * height).ToArray());
            byte[] png = LocalizationArtworkExporter.EncodePng(image);
            files.Add(new("Memoria/ui-textures", ModFormat.Memoria, snapshot.Target.CanonicalPath(), 1, () => png));
        }
        Assert.True(NativeTextureMods.TryPrepare(new(1, [], files), out NativeTextureMods native, out var diagnostics, cancellationToken: TestContext.Current.CancellationToken), string.Join("; ", diagnostics.Select(item => item.Message)));
        ResourceService.PreparedResources candidate = resources.Prepare(native);
        Assert.Throws<InvalidDataException>(() => canvas.PrepareTexturePublication(candidate, candidate.TextureValues, maximumBytes: 1));
        Assert.Equal(before, Draw());
        Assert.False(host.IsDisposed);
        using (TexturePublication discarded = Assert.IsType<TexturePublication>(canvas.PrepareTexturePublication(candidate, candidate.TextureValues)))
        {
            Assert.Equal(before, Draw());
        }
        Assert.Equal(before, Draw());
        Assert.Equal(0, resources.CatalogGeneration);
        using TexturePublication publication = Assert.IsType<TexturePublication>(canvas.PrepareTexturePublication(candidate, candidate.TextureValues));
        long uploaded = canvas.ImageUploadCount;
        candidate.Commit(beforePublish: publication.Commit);
        Color[] after = Draw();
        Assert.Contains(after.Zip(before), pair => pair.First != pair.Second);
        Assert.Equal(uploaded, canvas.ImageUploadCount);
        Assert.False(host.IsDisposed);
        Assert.Equal(Color.Cyan, after[120 * 320 + 8]);
        Assert.NotEqual(before[144 * 320 + 256], after[144 * 320 + 256]);
        Assert.Contains(resources.CaptureTextureSourcesForImages(canvas.PresentedTextureImages), snapshot => snapshot.Target == affected[0].Target);
        Assert.Contains(resources.CaptureTextureSourcesForImages(canvas.PresentedTextureImages), snapshot => snapshot.Target == affected[1].Target);
        Assert.Contains(resources.CaptureTextureSourcesForImages(canvas.PresentedTextureImages), snapshot => snapshot.Target.Owner == "menu/magita.tex");
        ResourceService.PreparedResources unchanged = resources.Prepare(native);
        using TexturePublication unchangedUi = Assert.IsType<TexturePublication>(canvas.PrepareTexturePublication(unchanged, unchanged.TextureValues));
        long retainedUploads = canvas.ImageUploadCount;
        unchanged.Commit(beforePublish: unchangedUi.Commit);
        Assert.Equal(after, Draw());
        Assert.Equal(retainedUploads, canvas.ImageUploadCount);
        Assert.False(host.IsDisposed);
    }
}
