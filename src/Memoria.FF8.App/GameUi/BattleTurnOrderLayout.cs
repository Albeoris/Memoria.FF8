using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

/// <summary>Places a turn order panel within the complete viewport and outside measured battle controls.</summary>
internal static class BattleTurnOrderLayout
{
    /// <summary>Finds the nearest unobstructed screen-space location. Returns null when no panel fits.</summary>
    public static UiRect? Place(UiRect screen, UiSize size, BattleTurnOrderPosition position, double? normalizedX, double? normalizedY, IReadOnlyList<UiRect> windows, float scale = 1)
    {
        float width = size.Width;
        float height = size.Height;
        if (width > screen.Width || height > screen.Height)
        {
            return null;
        }
        bool right = position is BattleTurnOrderPosition.TopRight or BattleTurnOrderPosition.BottomRight;
        bool bottom = position is BattleTurnOrderPosition.BottomLeft or BattleTurnOrderPosition.BottomRight;
        float x = normalizedX is { } nx ? screen.X + (screen.Width - width) * (float)Math.Clamp(nx, 0, 1) : right ? screen.Right - width - Margin * scale : screen.X + Margin * scale;
        float y = normalizedY is { } ny ? screen.Y + (screen.Height - height) * (float)Math.Clamp(ny, 0, 1) : bottom ? screen.Y + Math.Min(screen.Height - height - Margin * scale, BottomEdge * scale - height) : screen.Y + Margin * scale;
        x = Math.Clamp(x, screen.X, screen.Right - width);
        y = Math.Clamp(y, screen.Y, screen.Bottom - height);
        UiRect requested = new(x, y, width, height);
        bool Clear(UiRect candidate) => !windows.Any(window => !window.IsEmpty && window.X < candidate.Right && window.Right > candidate.X && window.Y < candidate.Bottom && window.Bottom > candidate.Y);
        if (Clear(requested))
        {
            return requested;
        }
        List<float> xs = [x, screen.X, screen.Right - width];
        List<float> ys = [y, screen.Y, screen.Bottom - height];
        foreach (UiRect window in windows)
        {
            xs.Add(window.X - width - Gap * scale);
            xs.Add(window.Right + Gap * scale);
            ys.Add(window.Y - height - Gap * scale);
            ys.Add(window.Bottom + Gap * scale);
        }
        UiRect? best = null;
        float bestDistance = float.PositiveInfinity;
        foreach (float candidateX in xs)
        {
            foreach (float candidateY in ys)
            {
                UiRect candidate = new(candidateX, candidateY, width, height);
                if (candidate.X < screen.X || candidate.Y < screen.Y || candidate.Right > screen.Right || candidate.Bottom > screen.Bottom || !Clear(candidate))
                {
                    continue;
                }
                float distance = (candidateX - x) * (candidateX - x) + (candidateY - y) * (candidateY - y);
                if (distance < bestDistance)
                {
                    best = candidate;
                    bestDistance = distance;
                }
            }
        }
        return best;
    }

    public const float Margin = 12;
    // Bottom corners stack above the Command menu (y 516) and the party list (y 528) and grow upward.
    public const float BottomEdge = 504;
    // Space kept between the panel and a window it moves away from.
    public const float Gap = 6;

}
