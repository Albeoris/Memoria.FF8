using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public enum MenuPresentation
{
    Vector,
    Classic
}

internal sealed class MenuTheme(Func<int, int, string>? listPageLabel = null)
{
    private readonly Dictionary<(float FontSize, byte Alpha), UiTheme> sizes = [];

    internal static UiAppearanceStyle? Ff7Appearance(UiPreferences preferences)
    {
        return preferences.AppearanceDraft is null && preferences.SelectedAppearancePresetId == UiPreferences.GraphiteId ? Ff7WindowTheme.DefaultStyle : null;
    }

    private MenuPresentation? activeMode;
    private string? activeFont;
    private UiAppearanceStyle? activeStyle;

    public UiTheme Resolve(UiPreferences preferences, MenuPresentation? presentation = null, float fontSize = 16, byte backgroundAlpha = 255, UiAppearanceStyle? appearance = null)
    {
        MenuPresentation mode = presentation ?? preferences.MenuPresentation;
        string family = preferences.GetUiFontFamily(mode);
        UiAppearanceStyle? style = mode == MenuPresentation.Vector ? null : appearance ?? preferences.ActiveAppearanceStyle;
        if (mode != activeMode || activeFont != family || !ReferenceEquals(activeStyle, style))
        {
            sizes.Clear();
            activeMode = mode;
            activeFont = family;
            activeStyle = style;
        }
        if (!sizes.TryGetValue((fontSize, backgroundAlpha), out UiTheme? theme))
        {
            theme = Create(preferences, mode, fontSize, backgroundAlpha, listPageLabel, style);
            sizes[(fontSize, backgroundAlpha)] = theme;
        }
        return theme;
    }

    internal static UiTheme Create(UiPreferences preferences, MenuPresentation? presentation = null, float fontSize = 16, byte backgroundAlpha = 255, Func<int, int, string>? listPageLabel = null, UiAppearanceStyle? appearance = null)
    {
        MenuPresentation mode = presentation ?? preferences.MenuPresentation;
        string family = preferences.GetUiFontFamily(mode);
        if (mode == MenuPresentation.Classic && ReferenceEquals(appearance, Ff7WindowTheme.DefaultStyle))
        {
            return new Ff7WindowTheme { FontSize = fontSize, PanelBackgroundAlpha = backgroundAlpha, FontFamily = family, ListPageLabel = listPageLabel };
        }
        return mode == MenuPresentation.Vector
            ? new VectorUiTheme { FontSize = fontSize, PanelBackgroundAlpha = backgroundAlpha, FontFamily = family, ListPageLabel = listPageLabel }
            : new UiTheme(appearance ?? preferences.ActiveAppearanceStyle) { FontSize = fontSize, PanelBackgroundAlpha = backgroundAlpha, FontFamily = family, ListPageLabel = listPageLabel };
    }
}

/// <summary>Owns screen composition and drawing style; the controller owns navigation and game actions.</summary>
public interface IMenuPresentation
{
    string PreferredFontFamily => SystemFontCatalog.DefaultFamily;
    UiViewportMode ViewportMode => UiViewportMode.Fit;
    float DesignWidth(MenuController controller) => 960;
    UiThickness Padding(MenuController controller) => new(20);
    float DesignHeight(MenuController controller);
    UiElement Compose(MenuController controller);
    UiTheme CreateTheme(float textScale);
}

public sealed class ClassicMenuPresentation : IMenuPresentation, IMenuViewComposition
{
    public UiThickness Padding(MenuController controller) => controller.ClassicRootPadding;
    public float DesignHeight(MenuController controller) => controller.ScreenId == "magazine" ? 720 : 672;
    public UiElement Compose(MenuController controller) => controller.BuildClassicContent();
    UiElement IMenuViewComposition.Compose(MenuController controller, MenuViewInputs inputs) => controller.BuildClassicContent(inputs);
    public UiTheme CreateTheme(float textScale) => new() { FontSize = 16 * textScale };
}

public sealed class VectorMenuPresentation : IMenuPresentation, IMenuViewComposition
{
    public string PreferredFontFamily => "Georgia";
    public UiViewportMode ViewportMode => UiViewportMode.Expand;
    public UiThickness Padding(MenuController controller) => new(controller.ScreenId == "magazine" ? 0 : 26);
    public float DesignHeight(MenuController controller) => controller.UsesVectorComposition ? 540 : controller.ScreenId == "magazine" ? 720 : 672;
    public UiElement Compose(MenuController controller) => controller.BuildVectorContent();
    UiElement IMenuViewComposition.Compose(MenuController controller, MenuViewInputs inputs) => controller.BuildVectorContent(inputs);
    public UiTheme CreateTheme(float textScale) => new VectorUiTheme { FontSize = 16 * textScale };
}
