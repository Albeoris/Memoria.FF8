namespace Memoria.FF8.GameUi;

/// <summary>Places the turn order panel in a corner of the 960 x 720 battle layout.</summary>
internal static class BattleTurnOrderLayout
{
    public const float LayoutWidth = 960;
    public const float Margin = 12;
    public const float Width = 216;
    // Bottom corners stack above the Command menu (y 516) and the party list (y 528) and grow upward.
    public const float BottomEdge = 504;

    public static (float X, float Top) Origin(BattleTurnOrderPosition position, float height) => position switch
    {
        BattleTurnOrderPosition.TopLeft => (Margin, Margin),
        BattleTurnOrderPosition.TopRight => (LayoutWidth - Margin - Width, Margin),
        BattleTurnOrderPosition.BottomLeft => (Margin, Math.Max(Margin, BottomEdge - height)),
        BattleTurnOrderPosition.BottomRight => (LayoutWidth - Margin - Width, Math.Max(Margin, BottomEdge - height)),
        _ => throw new ArgumentOutOfRangeException(nameof(position))
    };
}
