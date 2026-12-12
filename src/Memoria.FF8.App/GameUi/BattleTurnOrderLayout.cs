using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

/// <summary>Places the turn order panel in a corner of the 960 x 720 battle layout.</summary>
internal static class BattleTurnOrderLayout
{
    public const float LayoutWidth = 960;
    public const float Margin = 12;
    public const float Width = 216;
    // Bottom corners stack above the Command menu (y 516) and the party list (y 528) and grow upward.
    public const float BottomEdge = 504;
    // Space kept between the panel and a window it moves away from.
    public const float Gap = 6;

    public static (float X, float Top) Origin(BattleTurnOrderPosition position, float height) => position switch
    {
        BattleTurnOrderPosition.TopLeft => (Margin, Margin),
        BattleTurnOrderPosition.TopRight => (LayoutWidth - Margin - Width, Margin),
        BattleTurnOrderPosition.BottomLeft => (Margin, Math.Max(Margin, BottomEdge - height)),
        BattleTurnOrderPosition.BottomRight => (LayoutWidth - Margin - Width, Math.Max(Margin, BottomEdge - height)),
        _ => throw new ArgumentOutOfRangeException(nameof(position))
    };

    /// <summary>
    /// Places the panel in its corner, then moves it away from the measured battle windows drawn this frame (layout
    /// coordinates): top corners move below a window such as the battle message, bottom corners move above one such as
    /// the target window. When no room is left the panel stops at the layout edge.
    /// </summary>
    public static (float X, float Top) Place(BattleTurnOrderPosition position, float height, IReadOnlyList<UiRect> windows)
    {
        ArgumentNullException.ThrowIfNull(windows);
        (float x, float top) = Origin(position, height);
        bool fromBottom = position is BattleTurnOrderPosition.BottomLeft or BattleTurnOrderPosition.BottomRight;
        // Each move goes one way only, so a window can push the panel at most once.
        for (int pass = 0; pass <= windows.Count; pass++)
        {
            bool moved = false;
            foreach (UiRect window in windows)
            {
                if (window.IsEmpty || window.Right <= x || window.X >= x + Width || window.Bottom <= top || window.Y >= top + height)
                {
                    continue;
                }
                top = fromBottom ? window.Y - Gap - height : window.Bottom + Gap;
                moved = true;
            }
            if (!moved)
            {
                break;
            }
        }
        return (x, Math.Clamp(top, Margin, Math.Max(Margin, BottomEdge - height)));
    }
}
