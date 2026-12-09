using Bitmap = SkiaSharp.SKBitmap;
using Color = SkiaSharp.SKColor;

using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class BattlePreviewCanvasTests
{
    [Fact]
    public void RepeatedCardFramesReuseSelectedArtworkAndRefreshOnPublication()
    {
        using IResourceSource source = GameDataSourceFactory.Open(TestResources.GameDirectory);
        using var counted = new CountingArtworkSource(source);
        ResourceService resources = new(counted);
        MenuArtworkProvider artwork = new(string.Empty, resources);
        byte[] first = Draw();
        byte[] second = Draw();
        Assert.Equal(first, second);
        Assert.Equal(1, counted.AuthenticationReads);

        resources.Prepare(new CardBackgroundReplacement()).Commit();
        byte[] updated = Draw();
        Assert.Equal(new byte[] { 23, 101, 201, 255 }, updated[..4]);
        Assert.False(first.SequenceEqual(updated));
        Assert.Equal(2, counted.AuthenticationReads);
        Assert.Equal(updated, Draw());
        Assert.Equal(2, counted.AuthenticationReads);

        byte[] Draw()
        {
            using Bitmap bitmap = new(64, 64, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
            using (BattlePreviewCanvas canvas = new(bitmap, string.Empty, resources, artwork))
            {
                canvas.ImageStretched(new UiImageSource(UiImageKind.TripleTriadBackground, 0), new UiRect(0, 0, bitmap.Width, bitmap.Height));
            }
            return PortableRaster.Rgba(bitmap);
        }
    }

    private sealed class CountingArtworkSource(IResourceSource source) : IResourceSource, IGameNativeMemorySource
    {
        private readonly IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(new ResourceService(source));
        public int AuthenticationReads { get; private set; }
        public ResourceSourceDescriptor Descriptor => source.Descriptor;
        public string SourceHash
        {
            get
            {
                AuthenticationReads++;
                return memory.SourceHash;
            }
        }

        public ResourceContent? Find(ResourceKey key) => source.Find(key);
        public byte[] Read(uint address, int count) => memory.Read(address, count);
        public byte[] ReadLoader(uint address, int count) => memory.ReadLoader(address, count);
        public void Dispose()
        {
        }
    }

    private sealed class CardBackgroundReplacement : ITextureReplacementResolver
    {
        public TextureReplacement? Resolve(TextureBuildContext context)
        {
            if (context.Key.Subresource != "background")
            {
                return null;
            }
            var image = new PixelImage(context.LogicalWidth, context.LogicalHeight);
            Array.Fill(image.Pixels, new Rgba32(23, 101, 201, 255));
            return new TextureReplacement(image, "test:card-background", context.LogicalWidth, context.LogicalHeight);
        }
    }

    [Theory]
    [InlineData(UiImageKind.CharacterPortrait, 4)]
    [InlineData(UiImageKind.GuardianForcePortrait, 0)]
    [InlineData(UiImageKind.Card, 109)]
    [InlineData(UiImageKind.Icon, 192)]
    public void Original_foreground_artwork_is_visible_and_respects_nested_clipping(UiImageKind kind, int id)
    {
        string gameDirectory = TestResources.GameDirectory;
        using Bitmap bitmap = new(180, 160, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
        using (BattlePreviewCanvas canvas = new(bitmap, gameDirectory))
        {
            canvas.PushClip(new UiRect(30, 20, 80, 100));
            canvas.Image(new UiImageSource(kind, id), new UiRect(10, 10, 120, 120));
            canvas.PopClip();
        }
        int colored = 0;
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                Color color = bitmap.GetPixel(x, y);
                if (color.R != 0 || color.G != 0 || color.B != 0)
                {
                    Assert.InRange(x, 30, 109);
                    Assert.InRange(y, 20, 119);
                    colored++;
                }
            }
        }
        Assert.True(colored > 20, $"Original {kind} {id} was not visible.");
    }

    [Fact]
    public void Stretched_card_animation_preserves_height_and_nested_clipping_when_squeezed()
    {
        string gameDirectory = TestResources.GameDirectory;
        using Bitmap bitmap = new(80, 160, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
        using (BattlePreviewCanvas canvas = new(bitmap, gameDirectory))
        {
            canvas.PushClip(new UiRect(14, 20, 8, 100));
            canvas.ImageStretched(new UiImageSource(UiImageKind.CardBack, 0), new UiRect(10, 10, 16, 128));
            canvas.PopClip();
        }
        int upper = 0;
        int lower = 0;
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                Color pixel = bitmap.GetPixel(x, y);
                if (pixel.R == 0 && pixel.G == 0 && pixel.B == 0)
                {
                    continue;
                }
                Assert.InRange(x, 14, 21);
                Assert.InRange(y, 20, 119);
                if (y < 45)
                {
                    upper++;
                }
                if (y > 95)
                {
                    lower++;
                }
            }
        }
        Assert.True(upper > 0);
        Assert.True(lower > 0);
    }

    [Theory]
    [InlineData(14, 240)]
    [InlineData(24, 240)]
    [InlineData(18, 90)]
    public void Centered_text_moves_the_typographic_block_to_the_middle_of_the_row(float size, int width)
    {
        const string text = "Refresh packages";
        UiRect row = new(10, 10, width, 100);
        var start = Rasterize(UiAlignment.Start);
        var centered = Rasterize(UiAlignment.Center);
        float offset = (row.Height - start.LineHeight) / 2;
        Assert.InRange(centered.Center - start.Center, offset - 1, offset + 1);

        (float Center, float LineHeight) Rasterize(UiAlignment alignment)
        {
            using Bitmap bitmap = new(300, 120, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
            using BattlePreviewCanvas canvas = new(bitmap);
            canvas.Text(text, size, row, new UiColor(255, 255, 255), alignment);
            int top = bitmap.Height;
            int bottom = -1;
            for (int y = 0; y < bitmap.Height; y++)
            {
                for (int x = 0; x < bitmap.Width; x++)
                {
                    if (bitmap.GetPixel(x, y).R > 200)
                    {
                        top = Math.Min(top, y);
                        bottom = Math.Max(bottom, y);
                    }
                }
            }
            Assert.True(bottom >= top);
            return ((top + bottom + 1) / 2f, canvas.MeasureText(text, size, row.Width).Height);
        }
    }

    [Fact]
    public void Rich_battle_message_centers_each_line_and_preserves_native_colors()
    {
        using Bitmap bitmap = new(400, 160, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
        using (BattlePreviewCanvas canvas = new(bitmap))
        {
            DialogueDocument message = DialogueTextFormatter.Parse("{Color Red}Ready", new Dictionary<int, string>());
            canvas.BattleMessage(message, 20, new UiRect(50, 20, 300, 100), 0);
        }
        int left = bitmap.Width;
        int right = -1;
        for (int y = 20; y < 120; y++)
        {
            for (int x = 50; x < 350; x++)
            {
                Color color = bitmap.GetPixel(x, y);
                if (color.R > 150 && color.G < 70 && color.B < 70)
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                }
            }
        }
        Assert.True(right > left);
        Assert.InRange((left + right) / 2f, 196, 204);
    }

    [Theory]
    [InlineData("Stole 1 Cura!", 3)]
    [InlineData("Stole 1 Cura!{Line}Ready", 3)]
    [InlineData("Fire", 1)]
    public void Themed_battle_hud_centers_monster_messages_in_the_panel(string message, int mode)
    {
        BattleSession original = new(new BattleDefinition
        {
            Combatants = [new() { Id = "party", Name = "Squall", IsPlayer = true }, new() { Id = "enemy", Name = "Bite Bug" }]
        }, BattleAtbMode.TurnBased);
        BattleEvent notice = new(original.Frame, "NativeText", "enemy", "party", 30, message) { NativeMessageMode = (byte)mode, IsEnemyActionTitle = mode == 1 };
        BattleSession session = BattleSession.Restore(original.Capture() with { Events = [notice] });
        BattleHudController hud = new(session, session.QueueAttack, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible) { ShowEnemySpellNames = true };
        using Bitmap bitmap = new(960, 672, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
        UiRect panel;
        using (BattlePreviewCanvas canvas = new(bitmap))
        {
            UiView view = hud.BuildView();
            view.Resize(bitmap.Width, bitmap.Height);
            UiTheme theme = new VectorUiTheme { FontFamily = SystemFontCatalog.DefaultFamily };
            view.Draw(canvas, theme);
            using Bitmap reference = new(bitmap.Width, bitmap.Height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
            using BattlePreviewCanvas referenceCanvas = new(reference);
            panel = TopMessagePopup.Draw(referenceCanvas, theme, DialogueTextFormatter.Parse(message), new UiRect(0, 0, bitmap.Width, bitmap.Height), 10);
        }

        UiRect content = panel.Inset(DialoguePresentation.Padding * bitmap.Height / 240f);
        int top = (int)content.Bottom;
        int bottom = -1;
        int left = (int)content.Right;
        int right = -1;
        for (int y = (int)content.Y; y < content.Bottom; y++)
        {
            for (int x = (int)content.X; x < content.Right; x++)
            {
                if (bitmap.GetPixel(x, y).R > 200)
                {
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                }
            }
        }

        Assert.True(bottom > top);
        float centerY = panel.Y + panel.Height / 2;
        float centerX = panel.X + panel.Width / 2;
        Assert.InRange((top + bottom + 1) / 2f, centerY - 4, centerY + 4);
        Assert.InRange((left + right + 1) / 2f, centerX - 4, centerX + 4);
    }

    [Fact]
    public void Rgba_conversion_preserves_channel_order_and_transparency()
    {
        using Bitmap bitmap = BattlePreviewCanvas.BitmapFromRgba([17, 45, 93, 128, 201, 151, 101, 255], 2, 1);
        Assert.Equal(Color.FromArgb(128, 17, 45, 93), bitmap.GetPixel(0, 0));
        Assert.Equal(Color.FromArgb(255, 201, 151, 101), bitmap.GetPixel(1, 0));
    }

    [Fact]
    public void Nested_clips_intersect_and_restore_parent_clip()
    {
        using Bitmap bitmap = new(8, 8, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
        using (BattlePreviewCanvas canvas = new(bitmap))
        {
            canvas.PushClip(new UiRect(1, 1, 5, 5));
            canvas.Fill(new UiRect(0, 0, 8, 8), new UiColor(255, 0, 0));
            canvas.PushClip(new UiRect(4, 4, 4, 4));
            canvas.Fill(new UiRect(0, 0, 8, 8), new UiColor(0, 255, 0));
            canvas.PopClip();
            canvas.Fill(new UiRect(2, 2, 1, 1), new UiColor(0, 0, 255));
            canvas.PopClip();
        }
        Assert.Equal(SkiaSharp.SKColors.Black.ToArgb(), bitmap.GetPixel(0, 0).ToArgb());
        Assert.Equal(SkiaSharp.SKColors.Red.ToArgb(), bitmap.GetPixel(1, 1).ToArgb());
        Assert.Equal(SkiaSharp.SKColors.Lime.ToArgb(), bitmap.GetPixel(4, 4).ToArgb());
        Assert.Equal(SkiaSharp.SKColors.Blue.ToArgb(), bitmap.GetPixel(2, 2).ToArgb());
        Assert.Equal(SkiaSharp.SKColors.Black.ToArgb(), bitmap.GetPixel(6, 6).ToArgb());
    }

    [Fact]
    public void Shared_live_hud_renders_to_cpu_bitmap_without_a_graphics_device()
    {
        BattleSession session = new(new BattleDefinition
        {
            Combatants = [new() { Id = "party", Name = "Squall", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum }, new() { Id = "enemy", Name = "Bite Bug" }]
        }, BattleAtbMode.TurnBased);
        BattleHudController hud = new(session, session.QueueAttack, () => { }, () => session.AdvanceTurn(), readPresentationUi: BattleHudTestPresentation.Visible);
        hud.Navigate(MenuInput.Confirm);
        using Bitmap bitmap = new(960, 672, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
        using (BattlePreviewCanvas canvas = new(bitmap))
        {
            UiView view = hud.BuildView();
            view.Resize(bitmap.Width, bitmap.Height);
            view.Draw(canvas, new UiTheme());
        }
        Assert.True(hud.SelectingTarget);
        Assert.Equal(SkiaSharp.SKColors.Black.ToArgb(), bitmap.GetPixel(20, 20).ToArgb());
        Assert.Equal(SkiaSharp.SKColors.Black.ToArgb(), bitmap.GetPixel(450, 550).ToArgb());
        Assert.Equal(SkiaSharp.SKColors.Black.ToArgb(), bitmap.GetPixel(940, 620).ToArgb());
        Assert.NotEqual(SkiaSharp.SKColors.Black.ToArgb(), bitmap.GetPixel(300, 550).ToArgb());
        Assert.Equal(0, session.Frame);
        Assert.Empty(session.QueuedActions);
    }
}
