using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Memoria.FF8.Resources;
using System.Collections.Immutable;

namespace Memoria.FF8.GameUi;

/// <summary>Loads original artwork on demand; menu panels remain procedural.</summary>
internal sealed class MenuArtworkProvider(string gameDirectory, ResourceService? resources = null, Func<int, ModFile?>? findItemUseImage = null, Func<int, (CrossoverCardDefinition Definition, PixelImage? Front)?>? readCrossoverCardArt = null, Func<int, ModFile?>? findEnemyPortrait = null)
{
    private NativeMenuArtwork? portraits;
    internal CrossoverAppearance? GuestPortraits { get; set; }
    private CardArtwork? cards;
    private NativeTutorialArtwork? tutorials;
    private NativeMagazineArtwork? magazines;
    private NativeTripleTriadArtwork? tripleTriad;
    private PixelImage? cardBack;
    private ImmutableArray<TripleTriadCard> cardDefinitions;
    private CardFaceComposer? cardComposer;
    private string? cardFontFamily;
    private PixelImage? silverCrest;
    private PixelImage? meteor;
    private PixelImage? moomba;
    private readonly Dictionary<int, PixelImage> guardianPortraits = [];
    private readonly Dictionary<int, PixelImage> timerDigits = [];
    private readonly Dictionary<(int Id, int Owner, int Modifier, bool Grayscale), PixelImage> cardFaces = [];
    private readonly Dictionary<int, PixelImage> hostImages = [];
    private readonly PortraitArtworkTreatmentCache portraitTreatment = new((image, original) => resources?.RegisterTextureImageDependencies(image, [original]) ?? image);

    private long artworkGeneration = -1;

    // Installed menu canvases and localized replacement artwork belong to the catalog.
    public long CatalogGeneration => resources?.CatalogGeneration ?? 0;
    private NativeMenuArtwork Portraits => portraits ??= resources is null ? NativeMenuArtwork.Load(gameDirectory) : NativeMenuArtwork.LoadForCurrentPublication(resources);

    internal void AdoptBattleArtwork(long generation, NativeMenuArtwork battleArtwork)
    {
        if (resources is null || !battleArtwork.OwnsPublication(resources, generation))
        {
            return;
        }
        Refresh();
        if (portraits is null)
        {
            portraits = battleArtwork;
        }
        else
        {
            portraits.AdoptPreparedBattleEntries(battleArtwork);
        }
    }

    internal static bool IsCardImage(UiImageSource source) => source.Kind is UiImageKind.TripleTriadCapture or UiImageKind.TripleTriadOutcome or UiImageKind.Card or UiImageKind.CardElement or UiImageKind.CardFace or UiImageKind.CardFaceGrayscale or UiImageKind.CardBack or UiImageKind.TripleTriadBackground or UiImageKind.TripleTriadBoardBackground;

    internal static bool IsResourceImage(UiImageSource source) => IsCardImage(source) || source.Kind is UiImageKind.CharacterPortrait or UiImageKind.CharacterPortraitGrayscale or UiImageKind.GuardianForcePortrait or UiImageKind.GuardianForcePortraitGrayscale or UiImageKind.AngeloPortrait or UiImageKind.ChocoboPortrait or UiImageKind.GrieverPortrait or UiImageKind.Icon or UiImageKind.NativeTutorialPage or UiImageKind.Magazine or UiImageKind.MagazineButton or UiImageKind.ControllerButton or UiImageKind.ItemUseImage or UiImageKind.EnemyPortrait;

    internal PixelImage? FindPreparedBattleIcon(UiImageSource source)
    {
        Refresh();
        return source.Kind == UiImageKind.Icon && source.RgbModulation == 128 ? portraits?.FindPreparedIcon(source.Id, source.Palette) : null;
    }

    public PixelImage? ReadControllerButton(int nativeIconId)
    {
        if (resources?.Source.Layouts.Contains("classic-ffnx", StringComparer.Ordinal) != true)
        {
            return null;
        }
        Refresh();
        return Portraits.HasControllerArtwork ? Portraits.GetControllerButtonIcon(nativeIconId) : null;
    }

    public (int X, int Y, int Width, int Height) GetIconBounds(int index)
    {
        Refresh();
        return Portraits.GetIconBounds(index);
    }

    public PixelImage Read(UiImageSource source, string? fontFamily = null)
    {
        Refresh();
        PixelImage original = ReadCurrent(source, fontFamily ?? SystemFontCatalog.DefaultFamily);
        original = source.Treatment switch
        {
            UiImageTreatment.None => original,
            UiImageTreatment.FeatheredPortrait => portraitTreatment.Read(original, CatalogGeneration),
            _ => throw new NotSupportedException($"Unsupported menu artwork treatment {source.Treatment}.")
        };
        if (source.RgbModulation == 128)
        {
            return original;
        }
        PixelImage modulated = new(original.Width, original.Height);
        for (int index = 0; index < original.Pixels.Length; index++)
        {
            Rgba32 color = original.Pixels[index];
            modulated.Pixels[index] = new((byte)Math.Min(255, color.R * source.RgbModulation >> 7), (byte)Math.Min(255, color.G * source.RgbModulation >> 7), (byte)Math.Min(255, color.B * source.RgbModulation >> 7), color.A);
        }
        return resources?.RegisterTextureImageDependencies(modulated, [original]) ?? modulated;
    }

    internal PixelImage? FindHostImage(int id) => hostImages.GetValueOrDefault(id);

    internal void RegisterHostImage(int id, PixelImage image)
    {
        portraitTreatment.Invalidate(image);
        hostImages[id] = image;
    }

    internal void UnregisterHostImage(int id)
    {
        hostImages.Remove(id);
    }

    private void Refresh()
    {
        if (artworkGeneration != CatalogGeneration)
        {
            portraits = null;
            magazines = null;
            tutorials = null;
            cards = null;
            guardianPortraits.Clear();
            moomba = null;
            tripleTriad = null;
            cardBack = null;
            cardFaces.Clear();
            artworkGeneration = CatalogGeneration;
        }
    }

    private PixelImage ReadCurrent(UiImageSource source, string fontFamily)
    {
        return source.Kind switch
        {
            UiImageKind.ControllerButton => Portraits.GetControllerButtonIcon(source.Id),
            UiImageKind.SilverCrest => silverCrest ??= ReadSilverCrest(),
            UiImageKind.Meteor => meteor ??= ReadMeteor(),
            UiImageKind.TurnOrderPreview => ReadTurnOrderPreview(),
            UiImageKind.SystemTimerDigit => ReadTimerDigit(source.Id),
            UiImageKind.StatusSymbol => BattleStatusSymbolArtwork.Read((NativeStatusId)source.Id),
            UiImageKind.CharacterPortrait => CharacterPortrait(source),
            UiImageKind.CharacterPortraitGrayscale => TrackGrayscale(CharacterPortrait(source)),
            UiImageKind.HostArtwork => hostImages.GetValueOrDefault(source.Id) ?? throw new InvalidOperationException($"Host artwork {source.Id} is not registered."),
            UiImageKind.GuardianForcePortrait => ReadGuardianPortrait(source.Id),
            UiImageKind.GuardianForcePortraitGrayscale => TrackGrayscale(ReadGuardianPortrait(source.Id)),
            UiImageKind.AngeloPortrait => Portraits.AngeloPortrait,
            UiImageKind.ChocoboPortrait => Portraits.ChocoboPortrait,
            UiImageKind.GrieverPortrait => Portraits.GrieverPortrait,
            UiImageKind.Card when CrossoverCardKey.TryFromMatchId(source.Id, out _) => ReadCardFace(source.Id, 0, fontFamily),
            UiImageKind.Card => (cards ??= CardArtwork.Load(gameDirectory, resources)).GetFront(source.Id),
            UiImageKind.CardElement => (tripleTriad ??= NativeTripleTriadArtwork.Load(gameDirectory, resources)).GetElement((TripleTriadElement)source.Id),
            UiImageKind.CardFace => ReadCardFace(source.Id, source.Palette, fontFamily, modifier: source.RankModifier),
            UiImageKind.CardFaceGrayscale => ReadCardFace(source.Id, source.Palette, fontFamily, grayscale: true, modifier: source.RankModifier),
            UiImageKind.TripleTriadCapture => (tripleTriad ??= NativeTripleTriadArtwork.Load(gameDirectory, resources)).GetCaptureBanner(source.Id),
            UiImageKind.TripleTriadOutcome => (tripleTriad ??= NativeTripleTriadArtwork.Load(gameDirectory, resources)).GetOutcomeBanner(source.Id),
            UiImageKind.CardBack => cardBack ??= tripleTriad?.Back ?? NativeTripleTriadArtwork.LoadBack(gameDirectory, resources),
            UiImageKind.TripleTriadBackground => (tripleTriad ??= NativeTripleTriadArtwork.Load(gameDirectory, resources)).Background,
            UiImageKind.TripleTriadBoardBackground => (tripleTriad ??= NativeTripleTriadArtwork.Load(gameDirectory, resources)).BoardBackground,
            UiImageKind.Icon => Portraits.GetIcon(source.Id, source.Palette),
            UiImageKind.NativeTutorialPage => (tutorials ??= NativeTutorialArtwork.Load(gameDirectory, resources)).Read(source.Id),
            UiImageKind.Magazine => (magazines ??= resources is null ? NativeMagazineArtwork.Load(gameDirectory) : NativeMagazineArtwork.LoadForCurrentPublication(gameDirectory, resources)).GetImage(source.Id),
            UiImageKind.Weapon or UiImageKind.WeaponVariant => WeaponIconAtlas.ReadIcon(source),
            UiImageKind.MagazineButton => Portraits.GetOriginalButtonIcon(source.Id),
            UiImageKind.ItemUseImage => ModImageDecoder.Decode(findItemUseImage?.Invoke(source.Id) ?? throw new NotSupportedException($"Use image is unavailable for inventory item {source.Id}.")).Image,
            UiImageKind.EnemyPortrait => ReadEnemyPortrait(source.Id),
            _ => throw new NotSupportedException($"Unsupported menu artwork kind {source.Kind}.")
        };
    }

    private PixelImage CharacterPortrait(UiImageSource source)
    {
        if (!source.UseSavedIdentity && GuestPortraits?.Portrait(source.Id) is { } portrait)
        {
            return portrait;
        }
        return Portraits.GetCharacterPortrait(source.Id);
    }

    private PixelImage ReadGuardianPortrait(int portrait)
    {
        return portrait switch
        {
            16 => Portraits.AngeloPortrait,
            17 => Portraits.ChocoboPortrait,
            128 => moomba ??= ReadMoombaPortrait(),
            >= 18 => ReadGuardianCardPortrait(portrait - 18),
            _ => Portraits.GetGuardianForcePortrait(portrait)
        };
    }

    private PixelImage ReadMoombaPortrait()
    {
        using GameAssets assets = new(gameDirectory, resources: resources);
        // The prison's Moomba has an upright idle pose in both editions, including standalone Remastered.
        FieldModel model = assets.LoadFieldModelSource(assets.GetFieldModelSource("gpgmn1a", 6));
        ModelPreviewCamera camera = new();
        camera.SetView(1.3f);
        camera.ZoomBy(3.1f);
        camera.PanBy(0.08f, 0.43f);
        PixelImage frame = ModelPreviewRenderer.RenderFieldModel(model, camera, 0, 0, ModelPreviewRenderer.Measure(model, 0), FieldRenderer.Width, FieldRenderer.Height);
        return assets.Resources.RegisterTextureImageDependencies(CenterSquare(frame, frame.Height), model.Textures);
    }

    private static PixelImage CenterSquare(PixelImage source, int size)
    {
        int left = (source.Width - size) / 2;
        int top = (source.Height - size) / 2;
        PixelImage image = new(size, size);
        for (int row = 0; row < size; row++)
        {
            source.Pixels.AsSpan((row + top) * source.Width + left, size).CopyTo(image.Pixels.AsSpan(row * size, size));
        }
        return image;
    }

    private PixelImage ReadGuardianCardPortrait(int cardId)
    {
        if (!guardianPortraits.TryGetValue(cardId, out PixelImage? image))
        {
            PixelImage card = (cards ??= CardArtwork.Load(gameDirectory, resources)).GetFront(cardId);
            // The frame ends at pixel 14 on a 256px Remastered card, and at 3 on a 64px original.
            int border = 14 * card.Width / 256;
            image = CenterSquare(card, card.Width - 2 * border);
            resources?.RegisterTextureImageDependencies(image, [card]);
            guardianPortraits.Add(cardId, image);
        }
        return image;
    }

    private PixelImage ReadEnemyPortrait(int modelId)
    {
        ModFile? file = findEnemyPortrait?.Invoke(modelId);
        if (file is null)
        {
            return new PixelImage(1, 1);
        }
        try
        {
            return ModImageDecoder.Decode(file).Image;
        }
        catch (Exception error) when (error is ModTextureLoadException or IOException)
        {
            // A broken portrait must never stop a battle; the row keeps its name and an empty portrait slot.
            Console.Error.WriteLine($"Enemy portrait {file.PackageId}/{file.RelativePath} could not be decoded: {error.Message}");
            return new PixelImage(1, 1);
        }
    }

    private static PixelImage ReadSilverCrest()
    {
        using var source = TitleScene.TitleArtworkRenderer.CreateSilverCrestImage();
        byte[] pixels = PortableRaster.Rgba(source);
        PixelImage image = new(source.Width, source.Height);
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                int index = (y * image.Width + x) * 4;
                image[x, y] = new Rgba32(pixels[index], pixels[index + 1], pixels[index + 2], pixels[index + 3]);
            }
        }
        return image;
    }

    private static readonly Lazy<PixelImage> TurnOrderPreviewImage = new(DecodeTurnOrderPreview);

    internal static PixelImage ReadTurnOrderPreview() => TurnOrderPreviewImage.Value;

    private static PixelImage DecodeTurnOrderPreview()
    {
        using Stream stream = typeof(MenuArtworkProvider).Assembly.GetManifestResourceStream("Memoria.Artwork.TurnOrderPreview.jpg") ?? throw new InvalidOperationException("The embedded turn order preview is missing.");
        using SkiaSharp.SKBitmap bitmap = SkiaSharp.SKBitmap.Decode(stream) ?? throw new InvalidDataException("The embedded turn order preview is invalid.");
        SkiaSharp.SKColor[] pixels = bitmap.Pixels;
        PixelImage image = new(bitmap.Width, bitmap.Height);
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                SkiaSharp.SKColor color = pixels[y * bitmap.Width + x];
                image[x, y] = new Rgba32(color.Red, color.Green, color.Blue, color.Alpha);
            }
        }
        return image;
    }

    private static PixelImage ReadMeteor()
    {
        using Stream stream = typeof(MenuArtworkProvider).Assembly.GetManifestResourceStream("Memoria.Application.Meteor.png") ?? throw new InvalidOperationException("The embedded meteor emblem is missing.");
        using MemoryStream data = new();
        stream.CopyTo(data);
        return ModImageDecoder.Decode(data.ToArray(), "meteor.png").Image;
    }

    private PixelImage ReadTimerDigit(int digit)
    {
        if (!timerDigits.TryGetValue(digit, out PixelImage? image))
        {
            image = SystemTimerDigitArtwork.Render(digit);
            timerDigits.Add(digit, image);
        }
        return image;
    }

    internal void InvalidateCrossoverCards()
    {
        foreach (var key in cardFaces.Keys.Where(key => CrossoverCardKey.TryFromMatchId(key.Id, out _)).ToArray())
        {
            cardFaces.Remove(key);
        }
    }

    private PixelImage ReadCardFace(int cardId, int owner, string fontFamily, bool grayscale = false, int modifier = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cardId);
        bool crossover = CrossoverCardKey.TryFromMatchId(cardId, out _);
        if (!crossover)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(cardId, CardArtwork.CardCount);
        }
        if (cardFontFamily != fontFamily)
        {
            cardComposer = new CardFaceComposer(fontFamily);
            cardFontFamily = fontFamily;
            cardFaces.Clear();
        }
        if (!cardFaces.TryGetValue((cardId, owner, modifier, grayscale), out PixelImage? image))
        {
            if (grayscale)
            {
                image = TrackGrayscale(ReadCardFace(cardId, owner, fontFamily, modifier: modifier));
                cardFaces.Add((cardId, owner, modifier, true), image);
                return image;
            }
            tripleTriad ??= NativeTripleTriadArtwork.Load(gameDirectory, resources);
            if (crossover)
            {
                if (readCrossoverCardArt?.Invoke(cardId) is not { } guest)
                {
                    return cardBack ??= tripleTriad.Back;
                }
                CrossoverCardKey.TryFromMatchId(cardId, out CrossoverCardKey key);
                TripleTriadCard guestCard = guest.Definition.MatchCard(key);
                PixelImage? guestElement = guestCard.Element == TripleTriadElement.None ? null : tripleTriad.GetElement(guestCard.Element);
                image = cardComposer!.Compose(guest.Front ?? new PixelImage(CardFaceComposer.Size, CardFaceComposer.Size), guestCard, owner, guestElement, modifier);
                if (guestElement is not null)
                {
                    resources?.RegisterTextureImageDependencies(image, [guestElement]);
                }
                cardFaces.Add((cardId, owner, modifier, false), image);
                return image;
            }
            if (cardDefinitions.IsDefault)
            {
                using IResourceSource? source = resources is null ? GameDataSourceFactory.Open(gameDirectory) : null;
                ResourceService active = resources ?? new ResourceService(source!);
                cardDefinitions = TripleTriadCatalog.ReadOriginalCards(GameDataResources.ReadNativeMemory(active));
            }
            TripleTriadCard card = cardDefinitions[cardId];
            PixelImage? element = card.Element == TripleTriadElement.None ? null : tripleTriad.GetElement(card.Element);
            PixelImage front = tripleTriad.GetFront(cardId);
            image = cardComposer!.Compose(front, card, owner, element, modifier);
            resources?.RegisterTextureImageDependencies(image, element is null ? [front] : [front, element]);
            cardFaces.Add((cardId, owner, modifier, false), image);
        }
        return image;
    }

    private PixelImage TrackGrayscale(PixelImage source)
    {
        PixelImage result = ToGrayscale(source);
        return resources?.RegisterTextureImageDependencies(result, [source]) ?? result;
    }

    internal static PixelImage ToGrayscale(PixelImage source)
    {
        PixelImage result = new(source.Width, source.Height);
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                Rgba32 pixel = source[x, y];
                byte luminance = (byte)((299 * pixel.R + 587 * pixel.G + 114 * pixel.B + 500) / 1000);
                result[x, y] = new Rgba32(luminance, luminance, luminance, pixel.A);
            }
        }
        return result;
    }
}
