using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal readonly record struct ChocoboJourneyLayout(Rectangle Display, Rectangle Overlay, int Unit)
{
    internal static ChocoboJourneyLayout Measure(Rectangle viewport)
    {
        int side = Math.Min(viewport.Width, viewport.Height) / ChocoboJourneyLcd.Side * ChocoboJourneyLcd.Side;
        Rectangle display = new(viewport.Center.X - side / 2, viewport.Center.Y - side / 2, side, side);
        int unit = Math.Clamp(viewport.Height / 17, 10, 36);
        unit = Math.Min(unit, Math.Min(viewport.Width / 4, viewport.Height / 6));
        int overlayWidth = Math.Min(viewport.Width - 2 * unit, 430);
        Rectangle overlay = new(viewport.Center.X - overlayWidth / 2, viewport.Center.Y - 3 * unit, overlayWidth, 6 * unit);
        return new(display, overlay, unit);
    }

    internal Rectangle OverlayRow(int row)
    {
        return new(Overlay.Left + Unit / 2, Overlay.Top + 2 * Unit + row * Unit, Overlay.Width - Unit, Unit);
    }
}
