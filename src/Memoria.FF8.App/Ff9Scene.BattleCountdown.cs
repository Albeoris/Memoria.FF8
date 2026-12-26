using System.Globalization;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private void DrawCountdown(Rectangle bounds, float size)
    {
        foreach (BattleCountdown marker in combat.Countdowns)
        {
            string label = marker.Value.ToString(CultureInfo.InvariantCulture);
            Vector2 dimensions = text.MeasureWrapped(label, size, bounds.Width);
            Vector2 center = new(bounds.Left + marker.Position.X, bounds.Top + marker.Position.Y);
            Vector2 origin = center - dimensions * 0.5f;
            Color color = new(marker.Brightness, marker.Brightness, marker.Brightness);
            text.DrawLine(batch, label, size, origin + new Vector2(2), Color.Black);
            text.DrawLine(batch, label, size, origin, color);
        }
    }
}
