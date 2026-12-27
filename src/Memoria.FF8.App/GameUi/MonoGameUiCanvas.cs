using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;
using Memoria.FF8.Resources.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.GameUi;

/// <summary>Draws retained controls, system text and the original menu pointer.</summary>
internal sealed partial class MonoGameUiCanvas(GraphicsDevice device, SpriteBatch batch, Texture2D pixel, SystemTextRenderer text, string gameDirectory, ResourceService? resources = null, Func<int, ModFile?>? findItemUseImage = null, Func<int, (CrossoverCardDefinition Definition, PixelImage? Front)?>? readCrossoverCardArt = null, Func<int, ModFile?>? findEnemyPortrait = null) : IUiCanvas, IControllerButtonCanvas, IBattleMessageCanvas, IDisposable
{
    private readonly HashSet<Albeoris.Games.FF8.Imaging.PixelImage> presentedTextureImages = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<UiImageSource, Albeoris.Games.FF8.Imaging.PixelImage> imageSources = [];
    private Albeoris.Games.FF8.Imaging.PixelImage? pointerSource;
    private Ff7Installation? pointerInstallation;
    internal Func<Ff7Installation?>? ReadFf7MenuResources { get; set; }
    internal UiImageSource? HostMenuPointer { get; init; }
    private (long Generation, NativeMenuPointer Pointer)? preparedBattlePointer;
    internal IReadOnlyCollection<Albeoris.Games.FF8.Imaging.PixelImage> PresentedTextureImages => presentedTextureImages;
    private readonly Stack<Rectangle> clips = new();
    private SettingsModelPreviewHost? settingsModels;
    private SettingsBattleTexturePreview? settingsBattleTexture;
    private float settingsModelSeconds;
    private Texture2D? menuPointer;
    private Texture2D? weaponIconAtlas;
    private readonly MenuArtworkProvider artwork = new(gameDirectory, resources, findItemUseImage, readCrossoverCardArt, findEnemyPortrait);
    private readonly Dictionary<UiImageSource, Texture2D> images = [];
    private readonly Dictionary<UiImageSource, Texture2D> borrowedImages = [];
    private string? cardFontFamily;
    private readonly UiTextOverflow textOverflow = new();
    private readonly ButtonPromptText.LayoutCache buttonPromptLayouts = new();
    private long artworkGeneration = -1;
    private readonly Dictionary<(int Icon, ControllerPresentation Presentation, int Size), Texture2D> controllerButtons = [];
    private readonly Dictionary<(string Text, float Size, float Width, string Family), UiSize> textMeasurements = [];
    private readonly Dictionary<(string Text, float Size, float Height, string Family), UiTextInkBounds?> textInkBounds = [];

    internal void ClearTextMeasurements()
    {
        textMeasurements.Clear();
        textInkBounds.Clear();
        buttonPromptLayouts.Clear();
        battleMessageLayouts.Clear();
    }

    public void BeginFrame(TimeSpan time)
    {
        settingsModelSeconds = (float)time.TotalSeconds;
        DrainUiPublicationTextures();
        presentedTextureImages.Clear();
        textOverflow.BeginFrame(time);
        PumpModPreview();
        TrimComparisonTextures();
    }

    internal void ConnectSettingsModel(MenuController menu, IModelOverrideSource? modelOverrides = null, Func<Ff7Installation>? readFf7Installation = null)
    {
        menu.IsSettingsModelAvailable = kind => Models().IsAvailable(kind);
        menu.DrawSettingsModel = (canvas, bounds, kind, samples, shadows, closeUp) => DrawSettingsModel(Models(), canvas, bounds, kind, samples, shadows, closeUp);

        SettingsModelPreviewHost Models()
        {
            Ff7Installation? selected = readFf7Installation?.Invoke();
            if (settingsModels is null || !ReferenceEquals(settingsModels.Ff7Installation, selected))
            {
                settingsModels?.Dispose();
                settingsModels = selected is null ? new(device, gameDirectory, resources, modelOverrides) : new(device, selected);
            }
            return settingsModels;
        }
    }

    internal void ConnectSettingsBattleTexture(MenuController menu)
    {
        menu.IsSettingsBattleTextureAvailable = () => (settingsBattleTexture ??= new(device, gameDirectory, resources)).IsAvailable;
        menu.DrawSettingsBattleTexture = DrawSettingsBattleTexture;
    }

    private void DrawSettingsBattleTexture(IUiCanvas canvas, UiRect bounds, bool enabled)
    {
        Rectangle output = FillRectangleFor(canvas.OutputBounds(bounds));
        int size = Math.Min(output.Width, output.Height);
        Rectangle square = new(output.X + (output.Width - size) / 2, output.Y + (output.Height - size) / 2, size, size);
        Rectangle clipped = Rectangle.Intersect(square, CurrentClip);
        if (clipped.Width == 0 || clipped.Height == 0)
        {
            return;
        }

        if (settingsBattleTexture?.Render(size, enabled) is { } preview)
        {
            Rectangle source = new(clipped.X - square.X, clipped.Y - square.Y, clipped.Width, clipped.Height);
            batch.Draw(preview, clipped, source, Color.White);
        }
    }

    private void DrawSettingsModel(SettingsModelPreviewHost models, IUiCanvas canvas, UiRect bounds, SettingsModelKind kind, int samples, bool shadows, bool closeUp)
    {
        Rectangle output = FillRectangleFor(canvas.OutputBounds(bounds));
        Rectangle clipped = Rectangle.Intersect(output, CurrentClip);
        if (clipped.Width == 0 || clipped.Height == 0)
        {
            return;
        }
        // Settings draw inside the host's deferred SpriteBatch. It binds its stream and shaders when submitted.
        if (models.Render(kind, output.Width, output.Height, samples, shadows, closeUp, settingsModelSeconds) is { } preview)
        {
            Rectangle source = new(clipped.X - output.X, clipped.Y - output.Y, clipped.Width, clipped.Height);
            batch.Draw(preview, clipped, source, Color.White);
        }
    }

    public void PrepareTripleTriad(TripleTriadController controller)
    {
        PrepareTripleTriadImages(InitialTripleTriadCards(controller));
        foreach (int id in InitialTripleTriadHistoryCards(controller))
        {
            _ = GetImage(new UiImageSource(UiImageKind.CardFaceGrayscale, id));
        }
        float scale = Math.Min(device.Viewport.Width / 960f, device.Viewport.Height / 672f);
        foreach (int id in controller.Available)
        {
            string name = controller.Name(id);
            text.Preload(name, 27 * scale, 280 * scale);
            for (int selected = 0; selected <= Math.Min(5, controller.Remaining(id)); selected++)
            {
                text.Preload((controller.Remaining(id) - selected).ToString(), 27 * scale, 50 * scale);
            }
        }
    }

    internal static IEnumerable<int> InitialTripleTriadCards(TripleTriadController controller)
    {
        return controller.Match is { } match ? match.InitialHands.SelectMany(hand => hand).Distinct() : InitialTripleTriadHistoryCards(controller);
    }

    private static IEnumerable<int> InitialTripleTriadHistoryCards(TripleTriadController controller)
    {
        return controller.Match is null && !controller.Rules.HasFlag(Memoria.FF8.Runtime.TripleTriadRules.Random) ? controller.RecentDecks.SelectMany(deck => deck).Distinct() : [];
    }

    public void PrepareTripleTriadImages(IEnumerable<int> cardIds)
    {
        _ = GetImage(new UiImageSource(UiImageKind.TripleTriadBackground, 0));
        _ = GetImage(new UiImageSource(UiImageKind.TripleTriadBoardBackground, 0));
        _ = GetImage(new UiImageSource(UiImageKind.Icon, 215));
        foreach (int id in cardIds.Distinct())
        {
            _ = GetImage(new UiImageSource(UiImageKind.CardFace, id, 0));
            _ = GetImage(new UiImageSource(UiImageKind.CardFace, id, 1));
        }
        for (int outcome = 0; outcome < 3; outcome++)
        {
            _ = GetImage(new UiImageSource(UiImageKind.TripleTriadOutcome, outcome));
        }
        _ = GetImage(new UiImageSource(UiImageKind.CardBack, 0));
        foreach (var element in Enum.GetValues<Memoria.FF8.Runtime.TripleTriadElement>().Where(element => element != Memoria.FF8.Runtime.TripleTriadElement.None))
        {
            _ = GetImage(new UiImageSource(UiImageKind.CardElement, (int)element));
        }
    }

    public void PreloadImages(IEnumerable<UiImageSource> sources)
    {
        foreach (UiImageSource source in sources)
        {
            _ = GetImage(source);
        }
    }

    internal void PreloadBattleIcon(UiImageSource source)
    {
        source = source.GetTextureIdentity();
        if (artwork.FindPreparedBattleIcon(source) is { } image && (long)image.Width * image.Height <= 256 * 1024)
        {
            _ = GetImage(source, image);
        }
    }

    public bool TryDrawControllerButton(int nativeIconId, ControllerPresentation presentation, UiRect bounds, float opacity)
    {
        if (!ControllerVectorArtwork.Supports(nativeIconId, presentation))
        {
            return false;
        }
        if (bounds.IsEmpty)
        {
            return true;
        }
        int size = Math.Clamp((int)MathF.Ceiling(Math.Min(bounds.Width, bounds.Height)), 1, 2048);
        var key = (nativeIconId, presentation, size);
        if (!controllerButtons.TryGetValue(key, out Texture2D? texture))
        {
            using SkiaSharp.SKBitmap bitmap = ControllerVectorArtwork.Render(nativeIconId, presentation, size);
            texture = new Texture2D(device, size, size);
            Color[] colors = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    SkiaSharp.SKColor color = bitmap.GetPixel(x, y);
                    colors[y * size + x] = Color.FromNonPremultiplied(color.Red, color.Green, color.Blue, color.Alpha);
                }
            }
            texture.SetData(colors);
            controllerButtons[key] = texture;
        }
        UiRect destination = UiImage.Fit(bounds, size, size);
        Rectangle target = RectangleFor(destination);
        Rectangle clipped = Rectangle.Intersect(target, CurrentClip);
        if (clipped.Width > 0 && clipped.Height > 0)
        {
            Rectangle source = new((clipped.X - target.X) * size / target.Width, (clipped.Y - target.Y) * size / target.Height, Math.Max(1, clipped.Width * size / target.Width), Math.Max(1, clipped.Height * size / target.Height));
            batch.Draw(texture, clipped, source, Color.White * opacity);
        }
        return true;
    }

    public void Image(UiImageSource source, UiRect bounds)
    {
        DrawImage(source, bounds, stretch: false);
    }

    public void ImageStretched(UiImageSource source, UiRect bounds)
    {
        DrawImage(source, bounds, stretch: true);
    }

    internal void RegisterHostImage(int id, Texture2D texture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        UiImageSource source = new(UiImageKind.HostArtwork, id);
        InvalidateHostImages(id);
        borrowedImages.Remove(source);
        images.Add(source, texture);
    }

    internal void UnregisterHostImage(int id)
    {
        InvalidateHostImages(id);
    }

    private void InvalidateHostImages(int id)
    {
        foreach (UiImageSource key in images.Keys.Where(key => key.Kind == UiImageKind.HostArtwork && key.Id == id).ToArray())
        {
            images[key].Dispose();
            images.Remove(key);
            imageSources.Remove(key);
        }
        artwork.UnregisterHostImage(id);
    }

    internal void SetBorrowedHostImage(int id, Texture2D? texture)
    {
        UiImageSource source = new(UiImageKind.HostArtwork, id);
        if (!ReferenceEquals(borrowedImages.GetValueOrDefault(source), texture))
        {
            InvalidateHostImages(id);
        }
        if (texture is null)
        {
            borrowedImages.Remove(source);
        }
        else
        {
            borrowedImages[source] = texture;
        }
    }

    internal void InvalidateCrossoverCardImages()
    {
        artwork.InvalidateCrossoverCards();
        InvalidateImages(key => (key.Kind is UiImageKind.Card or UiImageKind.CardFace or UiImageKind.CardFaceGrayscale) && CrossoverCardKey.TryFromMatchId(key.Id, out _));
    }

    internal void SetCrossoverPortraits(CrossoverAppearance? appearance)
    {
        if (!ReferenceEquals(artwork.GuestPortraits, appearance))
        {
            artwork.GuestPortraits = appearance;
            InvalidateImages(key => !key.UseSavedIdentity && key.Kind is UiImageKind.CharacterPortrait or UiImageKind.CharacterPortraitGrayscale);
        }
    }

    private void InvalidateImages(Func<UiImageSource, bool> predicate)
    {
        foreach (UiImageSource key in images.Keys.Where(predicate).ToArray())
        {
            images[key].Dispose();
            images.Remove(key);
            imageSources.Remove(key);
        }
    }

    private static bool UsesCardFaceFont(UiImageSource source) => source.Kind is UiImageKind.CardFace or UiImageKind.CardFaceGrayscale || source.Kind == UiImageKind.Card && CrossoverCardKey.TryFromMatchId(source.Id, out _);

    private Texture2D GetImage(UiImageSource source, PixelImage? prepared = null)
    {
        source = source.GetTextureIdentity();
        if (source.Kind is UiImageKind.Weapon or UiImageKind.WeaponVariant)
        {
            if (weaponIconAtlas is null)
            {
                weaponIconAtlas = WeaponIconAtlas.Load(device);
                ImageUploadCount++;
            }
            return weaponIconAtlas;
        }
        RefreshItemImageVersion(source);
        if (artworkGeneration != artwork.CatalogGeneration)
        {
            foreach (UiImageSource key in images.Keys.Where(MenuArtworkProvider.IsResourceImage).ToArray())
            {
                images[key].Dispose();
                images.Remove(key);
                imageSources.Remove(key);
            }
            artworkGeneration = artwork.CatalogGeneration;
        }
        if (UsesCardFaceFont(source) && cardFontFamily != text.FontFamily)
        {
            foreach (UiImageSource key in images.Keys.Where(UsesCardFaceFont).ToArray())
            {
                images[key].Dispose();
                images.Remove(key);
                imageSources.Remove(key);
            }
            cardFontFamily = text.FontFamily;
        }
        if (!images.TryGetValue(source, out Texture2D? texture))
        {
            PixelImage image = prepared ?? (source.Kind == UiImageKind.HostArtwork ? ReadHostImage(source) : artwork.Read(source, text.FontFamily));
            texture = CreateTexture(device, image);
            ImageUploadCount++;
            images.Add(source, texture);
            imageSources[source] = image;
        }
        return texture;
    }

    internal static Texture2D CreateTexture(GraphicsDevice device, PixelImage image)
    {
        Texture2D texture = new(device, image.Width, image.Height);
        try
        {
            texture.SetData(image.Pixels.Select(color => Color.FromNonPremultiplied(color.R, color.G, color.B, color.A)).ToArray());
            return texture;
        }
        catch
        {
            texture.Dispose();
            throw;
        }
    }

    private PixelImage ReadHostImage(UiImageSource source)
    {
        if (artwork.FindHostImage(source.Id) is null)
        {
            UiImageSource original = source with { Treatment = UiImageTreatment.None, RgbModulation = 128 };
            Texture2D texture = images.GetValueOrDefault(original) ?? borrowedImages.GetValueOrDefault(original) ?? throw new InvalidOperationException($"Host artwork {source.Id} is not registered.");
            Color[] pixels = new Color[texture.Width * texture.Height];
            texture.GetData(pixels);
            PixelImage image = new(texture.Width, texture.Height);
            for (int index = 0; index < pixels.Length; index++)
            {
                Color color = pixels[index];
                byte Straight(byte value) => color.A == 0 ? (byte)0 : (byte)Math.Min(255, (value * 255 + color.A / 2) / color.A);
                image.Pixels[index] = new(Straight(color.R), Straight(color.G), Straight(color.B), color.A);
            }
            artwork.RegisterHostImage(source.Id, image);
        }
        return artwork.Read(source, text.FontFamily);
    }

    internal float DialogueIconAdvance(int icon, float lineHeight)
    {
        var (x, _, width, _) = artwork.GetIconBounds(icon);
        return (x + width + 1) * lineHeight / 16;
    }

    internal void DrawDialogueIcon(int icon, Vector2 position, float lineHeight, Color color, Rectangle clip)
    {
        UiImageSource source = new(UiImageKind.Icon, icon);
        var (x, y, width, height) = artwork.GetIconBounds(icon);
        float scale = lineHeight / 16;
        PushClip(new UiRect(clip.X, clip.Y, clip.Width, clip.Height));
        try
        {
            DrawImage(source, new UiRect(position.X + x * scale, position.Y + y * scale, width * scale, height * scale), stretch: true, tint: color);
        }
        finally
        {
            PopClip();
        }
    }

    private void DrawImage(UiImageSource source, UiRect bounds, bool stretch, float opacity = 1, Color? tint = null)
    {
        opacity *= source.Opacity / 255f;
        bool flipHorizontal = source.FlipHorizontal;
        UiAlignment horizontalAlignment = source.HorizontalAlignment;
        UiImageFit fit = source.Fit;
        source = source.GetTextureIdentity();
        if (bounds.IsEmpty)
        {
            return;
        }
        Texture2D texture = borrowedImages.TryGetValue(source, out Texture2D? borrowed) ? borrowed : GetImage(source);
        if (imageSources.TryGetValue(source, out var presented))
        {
            presentedTextureImages.Add(presented);
        }
        Rectangle artworkBounds = source.Kind is UiImageKind.Weapon or UiImageKind.WeaponVariant ? WeaponIconAtlas.Bounds(source) : texture.Bounds;
        UiRect destination = stretch || source.Kind == UiImageKind.Magazine ? bounds : fit == UiImageFit.CoverCentered ? UiImage.CoverCentered(bounds, artworkBounds.Width, artworkBounds.Height) : UiImage.Fit(bounds, artworkBounds.Width, artworkBounds.Height, horizontalAlignment);
        Rectangle clip = Rectangle.Intersect(RectangleFor(bounds), CurrentClip);
        Vector2 scale = new(destination.Width / artworkBounds.Width, destination.Height / artworkBounds.Height);
        int left = Math.Clamp((int)MathF.Ceiling((clip.Left - destination.X) / scale.X), 0, artworkBounds.Width);
        int top = Math.Clamp((int)MathF.Ceiling((clip.Top - destination.Y) / scale.Y), 0, artworkBounds.Height);
        int right = Math.Clamp((int)MathF.Floor((clip.Right - destination.X) / scale.X), left, artworkBounds.Width);
        int bottom = Math.Clamp((int)MathF.Floor((clip.Bottom - destination.Y) / scale.Y), top, artworkBounds.Height);
        if (right > left && bottom > top)
        {
            Rectangle sourceBounds = new(artworkBounds.X + (flipHorizontal ? artworkBounds.Width - right : left), artworkBounds.Y + top, right - left, bottom - top);
            Vector2 position = new(destination.X + left * scale.X, destination.Y + top * scale.Y);
            batch.Draw(texture, position, sourceBounds, (tint ?? Color.White) * opacity, 0, Vector2.Zero, scale, flipHorizontal ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0);
        }
    }

    public void MenuPointer(UiRect bounds)
    {
        if (bounds.IsEmpty)
        {
            return;
        }
        if (HostMenuPointer is UiImageSource source)
        {
            Image(source, bounds);
            return;
        }
        Ff7Installation? selected = ReadFf7MenuResources?.Invoke();
        if (menuPointer is null || !ReferenceEquals(pointerInstallation, selected))
        {
            PixelImage image = selected is null ? ReadFf8MenuPointer() : DecodeFf7MenuPointer(selected.ReadTexture("menu/btl_win_b_l.tex"));
            Texture2D texture = new(device, image.Width, image.Height);
            try
            {
                texture.SetData(image.Pixels.Select(color => Color.FromNonPremultiplied(color.R, color.G, color.B, color.A)).ToArray());
            }
            catch
            {
                texture.Dispose();
                throw;
            }
            menuPointer?.Dispose();
            menuPointer = texture;
            pointerInstallation = selected;
            pointerSource = image;
            ImageUploadCount++;
        }
        if (pointerSource is not null)
        {
            presentedTextureImages.Add(pointerSource);
        }
        float scale = Math.Min(bounds.Width / menuPointer.Width, bounds.Height / menuPointer.Height);
        Vector2 position = new(bounds.X + (bounds.Width - menuPointer.Width * scale) / 2, bounds.Y + (bounds.Height - menuPointer.Height * scale) / 2);
        SystemTextRenderer.DrawClipped(batch, menuPointer, position, Color.White, CurrentClip, scale);
    }

    internal static PixelImage DecodeFf7MenuPointer(PcTexture texture)
    {
        PixelImage atlas = Ff7TextureDecoder.Decode(texture, useColorKey: true, paletteOverride: 1);
        if (atlas.Width != atlas.Height || atlas.Width % 256 != 0)
        {
            throw new InvalidDataException("The FFVII menu pointer requires an integral multiple of its 256 by 256 atlas.");
        }
        // The two hands share a row. The right-facing hand starts at (192, 16).
        int scale = atlas.Width / 256;
        PixelImage image = new(48 * scale, 26 * scale);
        for (int row = 0; row < image.Height; row++)
        {
            atlas.Pixels.AsSpan((16 * scale + row) * atlas.Width + 192 * scale, image.Width).CopyTo(image.Pixels.AsSpan(row * image.Width));
        }
        return image;
    }

    private PixelImage ReadFf8MenuPointer()
    {
        NativeMenuPointer pointer = preparedBattlePointer is { } prepared && prepared.Generation == artwork.CatalogGeneration
            ? prepared.Pointer
            : NativeMenuPointer.Read(gameDirectory, resources);
        preparedBattlePointer = null;
        return pointer.Image;
    }

    private bool HasFf8MenuPointer => menuPointer is not null && pointerInstallation is null;

    internal bool NeedsBattlePointer => !HasFf8MenuPointer && (preparedBattlePointer is null || preparedBattlePointer.Value.Generation != artwork.CatalogGeneration);

    internal void AdoptBattlePointer(long generation, NativeMenuPointer pointer)
    {
        if (!HasFf8MenuPointer && generation == artwork.CatalogGeneration)
        {
            preparedBattlePointer = (generation, pointer);
        }
    }

    internal void AdoptBattleArtwork(long generation, NativeMenuArtwork battleArtwork)
    {
        artwork.AdoptBattleArtwork(generation, battleArtwork);
    }

    public void Fill(UiRect bounds, UiColor color)
    {
        Rectangle rectangle = Rectangle.Intersect(FillRectangleFor(bounds), CurrentClip);
        if (rectangle.Width > 0 && rectangle.Height > 0)
        {
            batch.Draw(pixel, rectangle, ColorFor(color));
        }
    }

    public void Text(string value, float size, UiRect bounds, UiColor color)
    {
        Text(value, size, bounds, color, null);
    }

    public UiSize MeasureText(string value, float size, float maximumWidth)
    {
        return MeasureText(value, size, maximumWidth, null);
    }

    public UiSize MeasureText(string value, float size, float maximumWidth, string? fontFamily)
    {
        if (UseNativeFonts)
        {
            if (ButtonPromptText.Contains(value))
            {
                return ButtonPromptText.Measure(value, size, maximumWidth, fontFamily, text => NativeButtonAdvance(text, size), NativeButtonMetrics("", size).Height, text => NativeButtonMetrics(text, size).Width);
            }
            return MeasureNativeText(value, size, maximumWidth);
        }

        return MeasureSystemText(value, size, maximumWidth, fontFamily ?? text.FontFamily, allowPrompts: true);
    }

    private UiSize MeasureSystemText(string value, float size, float maximumWidth, string fontFamily, bool allowPrompts)
    {
        if (!allowPrompts && ButtonPromptText.Contains(value))
        {
            return MeasurePlainText(value, size, maximumWidth, fontFamily);
        }
        var key = (value, size, maximumWidth, fontFamily);
        if (textMeasurements.TryGetValue(key, out UiSize result))
        {
            return result;
        }
        if (allowPrompts && ButtonPromptText.Contains(value))
        {
            result = ButtonPromptText.Measure(value, size, maximumWidth, fontFamily);
        }
        else
        {
            result = MeasurePlainText(value, size, maximumWidth, fontFamily);
        }
        if (textMeasurements.Count >= 1024)
        {
            textMeasurements.Clear();
        }
        textMeasurements[key] = result;
        return result;
    }

    internal static UiSize MeasurePlainText(string value, float size, float maximumWidth, string family)
    {
        Vector2 measured = SystemTextLayout.MeasureWrapped(value, size, maximumWidth, family);
        return new(measured.X, measured.Y);
    }

    internal void AdoptOpeningTextMetrics(BattleHudOpeningResources resources)
    {
        foreach (var measurement in resources.Measurements)
        {
            if (textMeasurements.Count >= 1024)
            {
                break;
            }
            textMeasurements.TryAdd(measurement.Key, measurement.Value);
        }
        foreach (var ink in resources.InkBounds)
        {
            if (textInkBounds.Count >= 128)
            {
                break;
            }
            textInkBounds.TryAdd(ink.Key, ink.Value);
        }
    }

    public UiTextInkBounds? MeasureTextInkBounds(string value, float size, float maximumHeight, string? fontFamily = null)
    {
        if (UseNativeFonts && NativeFont is not null)
        {
            NativeTextContext context = NativeContextFor(value);
            float scale = size / NativeFont.LineHeightFor(context);
            NativeFontLayoutResult layout = NativeFont.Layout(value, context);
            if (layout.Glyphs.Count == 0)
            {
                return null;
            }
            float top = Math.Max(0, layout.Glyphs.Min(glyph => glyph.Y) * scale);
            float bottom = Math.Min(maximumHeight, layout.Glyphs.Max(glyph => glyph.Y + glyph.Image.Height) * scale);
            return bottom > top ? new(top, bottom) : null;
        }
        var key = (value, size, maximumHeight, fontFamily ?? text.FontFamily);
        if (!textInkBounds.TryGetValue(key, out UiTextInkBounds? bounds))
        {
            bounds = SystemTextLayout.MeasureInkBounds(value, size, maximumHeight, key.Item4);
            if (textInkBounds.Count >= 128)
            {
                textInkBounds.Clear();
            }
            textInkBounds.Add(key, bounds);
        }
        return bounds;
    }

    public void OutlinedText(string value, float size, UiRect bounds, UiColor color, UiColor outline, float thickness)
    {
        if (bounds.IsEmpty || size <= 0 || string.IsNullOrEmpty(value))
        {
            return;
        }

        if (UseNativeFonts && ButtonPromptText.Contains(value))
        {
            ButtonPromptText.Draw(this, value, size, bounds, color, text.FontFamily, UiAlignment.Center, textOverflow, UiTextFlow.SingleLine);
            return;
        }
        if (DrawNativeText(value, size, bounds, color, UiAlignment.Center))
        {
            return;
        }
        size = UiTextOverflow.FitFontSize(size, bounds.Height, MeasureText("Mg", size, float.PositiveInfinity).Height);
        UiTextViewport layout = textOverflow.Layout(value, size, bounds, text.FontFamily, width =>
        {
            Vector2 measured = text.MeasureWrapped(value, size, width);
            return new UiSize(measured.X, measured.Y);
        }, UiTextFlow.SingleLine);
        Rectangle clip = Rectangle.Intersect(RectangleFor(new UiRect(bounds.X - thickness, bounds.Y - thickness, bounds.Width + thickness * 2, bounds.Height + thickness * 2)), CurrentClip);
        Inspect(value, new Vector2(bounds.X - layout.OffsetX, bounds.Y + bounds.Height / 2), size, layout.WrapWidth, clip, text.FontFamily, verticallyCentered: true);
        text.DrawOutlinedClipped(batch, value, size, new Vector2(bounds.X - layout.OffsetX, bounds.Y + bounds.Height / 2), layout.WrapWidth, ColorFor(color), ColorFor(outline), thickness, clip);
    }

    public void Text(string value, float size, UiRect bounds, UiColor color, string? fontFamily)
    {
        Text(value, size, bounds, color, fontFamily, UiAlignment.Start);
    }

    public void Text(string value, float size, UiRect bounds, UiColor color, UiAlignment verticalAlignment)
    {
        Text(value, size, bounds, color, null, verticalAlignment);
    }

    public void Text(string value, float size, UiRect bounds, UiColor color, UiAlignment verticalAlignment, UiTextFlow flow)
    {
        Text(value, size, bounds, color, null, verticalAlignment, flow);
    }

    public void Text(string value, float size, UiRect bounds, UiColor color, string? fontFamily, UiAlignment verticalAlignment, UiTextFlow flow = UiTextFlow.Auto)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0 || size <= 0 || string.IsNullOrEmpty(value))
        {
            return;
        }
        if (UseNativeFonts && ButtonPromptText.Contains(value))
        {
            ButtonPromptText.Draw(this, value, size, bounds, color, fontFamily ?? text.FontFamily, verticalAlignment, textOverflow, flow);
            return;
        }
        if (DrawNativeText(value, size, bounds, color, verticalAlignment, flow: flow))
        {
            return;
        }
        float lineHeight = fontFamily == null || fontFamily == text.FontFamily ? MeasureText("Mg", size, float.PositiveInfinity).Height : SystemTextLayout.LineHeight(size, fontFamily);
        size = UiTextOverflow.FitFontSize(size, bounds.Height, lineHeight);
        if (ButtonPromptText.Contains(value))
        {
            ButtonPromptText.Draw(this, value, size, bounds, color, fontFamily ?? text.FontFamily, verticalAlignment, textOverflow, flow, buttonPromptLayouts);
            return;
        }
        DrawSystemFontText(value, size, bounds, color, fontFamily, verticalAlignment, flow);
    }

    public void SystemFontText(string value, float size, UiRect bounds, UiColor color, string fontFamily)
    {
        if (!bounds.IsEmpty && size > 0 && !string.IsNullOrEmpty(value))
        {
            DrawSystemFontText(value, size, bounds, color, fontFamily, UiAlignment.Start, UiTextFlow.Wrap);
        }
    }

    private void DrawSystemFontText(string value, float size, UiRect bounds, UiColor color, string? fontFamily, UiAlignment verticalAlignment, UiTextFlow flow)
    {
        string family = fontFamily ?? text.FontFamily;
        UiTextViewport layout = textOverflow.Layout(value, size, bounds, family, width => MeasureSystemText(value, size, width, family, allowPrompts: false), flow);
        Vector2 position = new(bounds.X - layout.OffsetX, bounds.Y - layout.OffsetY);
        if (verticalAlignment is UiAlignment.Center or UiAlignment.End)
        {
            position.Y += Math.Max(0, bounds.Height - layout.Content.Height) * (verticalAlignment == UiAlignment.Center ? 0.5f : 1);
        }
        Inspect(value, position, size, layout.WrapWidth, Rectangle.Intersect(RectangleFor(bounds), CurrentClip), fontFamily);
        text.DrawWrappedClipped(batch, value, size, position, layout.WrapWidth, ColorFor(color), Rectangle.Intersect(RectangleFor(bounds), CurrentClip), fontFamily);
    }

    public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness)
    {
        Vector2 start = new(x1, y1);
        Vector2 delta = new Vector2(x2, y2) - start;
        if (y1 == y2)
        {
            Fill(new UiRect(Math.Min(x1, x2), y1, Math.Abs(x2 - x1), thickness), color);
            return;
        }
        if (x1 == x2)
        {
            Fill(new UiRect(x1, Math.Min(y1, y2), thickness, Math.Abs(y2 - y1)), color);
            return;
        }
        if (!ClipLine(ref start, ref delta, CurrentClip, thickness))
        {
            return;
        }
        if (delta.LengthSquared() > 0 && thickness > 0)
        {
            batch.Draw(pixel, start, null, ColorFor(color), MathF.Atan2(delta.Y, delta.X), Vector2.Zero, new Vector2(delta.Length(), thickness), SpriteEffects.None, 0);
        }
    }

    public void PushClip(UiRect bounds)
    {
        Rectangle next = Rectangle.Intersect(RectangleFor(bounds), clips.Count == 0 ? device.Viewport.Bounds : clips.Peek());
        clips.Push(next);
    }

    public void PopClip()
    {
        if (clips.Count == 0)
        {
            throw new InvalidOperationException("Unbalanced UI clipping.");
        }
        clips.Pop();
    }

    private Rectangle CurrentClip => clips.Count == 0 ? device.Viewport.Bounds : clips.Peek();

    private static bool ClipLine(ref Vector2 start, ref Vector2 delta, Rectangle clip, float thickness)
    {
        float lower = 0;
        float upper = 1;
        bool Boundary(float p, float q)
        {
            if (p == 0)
            {
                return q >= 0;
            }
            float ratio = q / p;
            if (p < 0)
            {
                lower = Math.Max(lower, ratio);
            }
            else
            {
                upper = Math.Min(upper, ratio);
            }
            return lower <= upper;
        }
        float inset = thickness / 2;
        if (clip.IsEmpty || !Boundary(-delta.X, start.X - clip.Left - inset) || !Boundary(delta.X, clip.Right - inset - start.X) || !Boundary(-delta.Y, start.Y - clip.Top - inset) || !Boundary(delta.Y, clip.Bottom - inset - start.Y))
        {
            return false;
        }
        Vector2 original = delta;
        start += original * lower;
        delta = original * (upper - lower);
        return true;
    }

    internal static Rectangle FillRectangleFor(UiRect bounds)
    {
        int left = (int)MathF.Round(bounds.X);
        int top = (int)MathF.Round(bounds.Y);
        int right = (int)MathF.Round(bounds.Right);
        int bottom = (int)MathF.Round(bounds.Bottom);
        return new Rectangle(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    private static Rectangle RectangleFor(UiRect bounds)
    {
        int left = (int)MathF.Floor(bounds.X);
        int top = (int)MathF.Floor(bounds.Y);
        return new Rectangle(left, top, Math.Max(0, (int)MathF.Ceiling(bounds.X + bounds.Width) - left), Math.Max(0, (int)MathF.Ceiling(bounds.Y + bounds.Height) - top));
    }

    internal static Color ColorFor(UiColor color) => Color.FromNonPremultiplied(color.R, color.G, color.B, color.A);

    public void Dispose()
    {
        battleMessageLayouts.Clear();
        settingsModels?.Dispose();
        settingsBattleTexture?.Dispose();
        DrainUiPublicationTextures();
        DisposeModPreviews();
        paper?.Dispose();
        menuPointer?.Dispose();
        weaponIconAtlas?.Dispose();
        foreach (Texture2D button in controllerButtons.Values)
        {
            button.Dispose();
        }
        controllerButtons.Clear();
        foreach (Texture2D texture in images.Values)
        {
            texture.Dispose();
        }
        images.Clear();
        borrowedImages.Clear();
        imageSources.Clear();
        itemImageVersions.Clear();
        presentedTextureImages.Clear();
    }
}
