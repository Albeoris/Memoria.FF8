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
    EnemyPortrait
}

public enum UiImageTreatment
{
    None,
    /// <summary>Removes opaque neutral paper at the artwork boundary and feathers its sides and lower edge without cropping or recoloring.</summary>
    FeatheredPortrait
}

/// <summary>Stable artwork identity, independent of translated or player-assigned display names.</summary>
public readonly record struct UiImageSource(UiImageKind Kind, int Id, int Palette = 0, int RankModifier = 0, byte Opacity = 255, bool FlipHorizontal = false)
{
    public byte RgbModulation { get; init; } = 128;
    public UiImageTreatment Treatment { get; init; }
    /// <summary>Positions contained artwork horizontally without changing its aspect ratio.</summary>
    public UiAlignment HorizontalAlignment { get; init; } = UiAlignment.Center;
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
