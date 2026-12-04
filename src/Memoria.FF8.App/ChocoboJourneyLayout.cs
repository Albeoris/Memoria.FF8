using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal readonly record struct ChocoboJourneyLayout(Rectangle Display, Rectangle RouteMap, Rectangle Overlay, int Unit)
{
    private const int RouteMapGap = 2;

    internal static ChocoboJourneyLayout Measure(Rectangle viewport, bool showRouteMap = false)
    {
        int side = Math.Min(viewport.Width, viewport.Height) / ChocoboJourneyLcd.Side * ChocoboJourneyLcd.Side;
        Rectangle display = new(viewport.Center.X - side / 2, viewport.Center.Y - side / 2, side, side);
        Rectangle routeMap = Rectangle.Empty;
        if (showRouteMap)
        {
            const int minimumPairWidth = 2 * ChocoboJourneyLcd.Side;
            int pairWidth = Math.Clamp(viewport.Width, minimumPairWidth, minimumPairWidth + RouteMapGap);
            int scale = Math.Min(viewport.Width / pairWidth, viewport.Height / ChocoboJourneyLcd.Side);
            if (scale > 0)
            {
                side = ChocoboJourneyLcd.Side * scale;
                display = new(viewport.Center.X - pairWidth * scale / 2, viewport.Center.Y - side / 2, side, side);
                routeMap = new(display.Right + (pairWidth - minimumPairWidth) * scale, display.Top, side, side);
            }
        }

        int unit = Math.Clamp(viewport.Height / 17, 10, 36);
        unit = Math.Min(unit, Math.Min(viewport.Width / 4, viewport.Height / 6));
        int overlayWidth = Math.Min(viewport.Width - 2 * unit, 430);
        Rectangle overlay = new(viewport.Center.X - overlayWidth / 2, viewport.Center.Y - 3 * unit, overlayWidth, 6 * unit);
        return new(display, routeMap, overlay, unit);
    }

    internal Rectangle OverlayRow(int row)
    {
        return new(Overlay.Left + Unit / 2, Overlay.Top + 2 * Unit + row * Unit, Overlay.Width - Unit, Unit);
    }
}
