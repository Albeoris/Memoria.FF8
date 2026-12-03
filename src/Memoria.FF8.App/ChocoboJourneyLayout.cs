using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal readonly record struct ChocoboJourneyLayout(Rectangle Body, Rectangle Display, Rectangle Home, Rectangle Exit, Rectangle Overlay, int Unit)
{
    internal Rectangle Controls => new(Body.X, Home.Top - Unit, Body.Width, Unit);
    internal Rectangle Details => new(Body.X, Display.Bottom + Unit / 4, Body.Width, 3 * Unit / 2 + Unit);

    internal static ChocoboJourneyLayout Measure(Rectangle viewport)
    {
        int unit = Math.Clamp(viewport.Height / 17, 10, 36);
        int margin = unit;
        int width = Math.Max(32, Math.Min(viewport.Width - 2 * margin, 690));
        int height = Math.Max(32, viewport.Height - 2 * margin);
        Rectangle body = new(viewport.Center.X - width / 2, viewport.Top + margin, width, height);
        int detailHeight = unit / 4 + 3 * unit / 2 + unit;
        int scale = Math.Max(1, Math.Min(width - 2 * unit, height - 5 * unit - detailHeight) / ChocoboJourneyLcd.Side);
        int side = scale * ChocoboJourneyLcd.Side;
        Rectangle display = new(body.Center.X - side / 2, body.Top + 2 * unit, side, side);
        int buttonWidth = (width - 3 * unit) / 2;
        Rectangle home = new(body.Left + unit, body.Bottom - 2 * unit, buttonWidth, unit);
        Rectangle exit = new(body.Right - unit - buttonWidth, home.Top, buttonWidth, unit);
        int overlayWidth = Math.Min(width - unit, 430);
        Rectangle overlay = new(body.Center.X - overlayWidth / 2, body.Center.Y - 3 * unit, overlayWidth, 6 * unit);
        return new(body, display, home, exit, overlay, unit);
    }

    internal Rectangle OverlayRow(int row)
    {
        return new(Overlay.Left + Unit / 2, Overlay.Top + 2 * Unit + row * Unit, Overlay.Width - Unit, Unit);
    }
}
