using System.Globalization;

namespace Memoria.FF8.Ui;

public sealed record UiAppearanceStyle
{
    public static UiAppearanceStyle Graphite { get; } = new();
    public static UiAppearanceStyle SlateBlue { get; } = new() { WindowColor = "#1A2738", FocusColor = "#C7DBEF", Texture = "Smooth", BorderThickness = 1 };
    public static UiAppearanceStyle Midnight { get; } = new() { WindowColor = "#203A56", FocusColor = "#7EE3EC", Texture = "Smooth", BorderThickness = 1, ComfortableRows = true };

    public string WindowColor { get; init; } = "#414347";
    public string FocusColor { get; init; } = "#EAD39C";
    public string Texture { get; init; } = "Fine grain";
    public int BorderThickness { get; init; } = 2;
    public bool ComfortableRows { get; init; }
    public bool NavigationLeft { get; init; }

    public static bool TryParseColor(string? value, out UiColor color)
    {
        color = default;
        if (value is not { Length: 7 } || value[0] != '#' || !uint.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb))
        {
            return false;
        }
        color = new UiColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return true;
    }
}
