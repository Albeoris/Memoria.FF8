using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed class FpsOverlayLayout
{
    private (string Label, Rectangle Bounds, string FontFamily)? key;
    private FpsLabelPlacement placement;

    internal FpsLabelPlacement Resolve(string label, Rectangle bounds, SystemTextRenderer text)
    {
        var requested = (label, bounds, text.FontFamily);
        if (key is { } current && current == requested)
        {
            return placement;
        }

        float scale = ViewportLayout.UiScale(bounds.Width, bounds.Height);
        float margin = 8 * scale;
        float fontSize = 16 * scale;
        Vector2 size = text.MeasureWrapped(label, fontSize, float.PositiveInfinity);
        Vector2 position = new(bounds.Right - size.X - margin * 2, bounds.Top + margin);
        Rectangle background = new((int)(position.X - margin), (int)position.Y, (int)MathF.Ceiling(size.X + margin * 2), (int)MathF.Ceiling(size.Y));
        placement = new(fontSize, position, background);
        key = requested;
        return placement;
    }
}

internal readonly record struct FpsLabelPlacement(float FontSize, Vector2 Position, Rectangle Background);
