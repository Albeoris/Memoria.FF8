namespace Memoria.FF8.Ui;

public enum UiImageKind
{
    CharacterPortrait,
    GuardianForcePortrait,
    Card,
    Icon,
    CardBack,
    NativeTutorialPage,
    Magazine,
    MagazineButton,
    CardFace,
    CardElement,
    AngeloPortrait,
    TripleTriadBackground,
    TripleTriadBoardBackground,
    CardFaceGrayscale,
    ControllerButton,
    TripleTriadOutcome,
    SilverCrest,
    TripleTriadCapture,
    CharacterPortraitGrayscale,
    HostArtwork,
    ChocoboPortrait,
    GrieverPortrait,
    ItemUseImage,
    SystemTimerDigit,
    GuardianForcePortraitGrayscale,
    Weapon,
    WeaponVariant,
    StatusSymbol,
    Meteor,
    // Mod-supplied battle/portraits/c0mNNN.png; Id is the original monster model.
    EnemyPortrait,
    TurnOrderPreview
}

public enum UiImageTreatment
{
    None,
    /// <summary>Removes opaque neutral paper at the artwork boundary and feathers its sides and lower edge without cropping or recoloring.</summary>
    FeatheredPortrait
}

public enum UiImageFit
{
    Contain,
    /// <summary>Fills the frame proportionally around the center of the artwork.</summary>
    CoverCentered
}

/// <summary>Stable artwork identity, independent of translated or player-assigned display names.</summary>
public readonly record struct UiImageSource(UiImageKind Kind, int Id, int Palette = 0, int RankModifier = 0, byte Opacity = 255, bool FlipHorizontal = false)
{
    public byte RgbModulation { get; init; } = 128;
    public UiImageTreatment Treatment { get; init; }
    /// <summary>A saved roster is independent of the currently loaded party.</summary>
    public bool UseSavedIdentity { get; init; }
    public static UiImageSource SavedPortrait(int character) => new(UiImageKind.CharacterPortrait, character) { UseSavedIdentity = true };
    /// <summary>Positions contained artwork horizontally without changing its aspect ratio.</summary>
    public UiAlignment HorizontalAlignment { get; init; } = UiAlignment.Center;
    public UiImageFit Fit { get; init; }
    /// <summary>Texture identity without placement-only options; shared by preloading and drawing.</summary>
    public UiImageSource GetTextureIdentity() => this with { Opacity = 255, FlipHorizontal = false, HorizontalAlignment = UiAlignment.Center, Fit = UiImageFit.Contain };
}

/// <summary>Fits artwork inside the arranged grid or anchor bounds while preserving its native aspect ratio.</summary>
public sealed class UiImage : UiElement
{
    public UiImageSource? Source { get; set; }

    protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
    {
        if (Source is { } source && !Bounds.IsEmpty)
        {
            canvas.Image(source, Bounds);
        }
    }

    public static UiRect Fit(UiRect bounds, float imageWidth, float imageHeight)
    {
        return Fit(bounds, imageWidth, imageHeight, UiAlignment.Center);
    }

    public static UiRect CoverCentered(UiRect bounds, float imageWidth, float imageHeight)
    {
        if (!float.IsFinite(imageWidth) || !float.IsFinite(imageHeight) || imageWidth <= 0 || imageHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(imageWidth), "Image dimensions must be finite and positive.");
        }
        float scale = Math.Max(bounds.Width / imageWidth, bounds.Height / imageHeight);
        float width = imageWidth * scale;
        float height = imageHeight * scale;
        return new(bounds.X + (bounds.Width - width) / 2, bounds.Y + (bounds.Height - height) / 2, width, height);
    }

    public static UiRect Fit(UiRect bounds, float imageWidth, float imageHeight, UiAlignment horizontalAlignment)
    {
        if (!float.IsFinite(imageWidth) || !float.IsFinite(imageHeight) || imageWidth <= 0 || imageHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(imageWidth), "Image dimensions must be finite and positive.");
        }
        float scale = Math.Min(bounds.Width / imageWidth, bounds.Height / imageHeight);
        float width = imageWidth * scale;
        float height = imageHeight * scale;
        float offset = horizontalAlignment switch
        {
            UiAlignment.Start => 0,
            UiAlignment.End => bounds.Width - width,
            _ => (bounds.Width - width) / 2
        };
        return new UiRect(bounds.X + offset, bounds.Y + (bounds.Height - height) / 2, width, height);
    }
}
