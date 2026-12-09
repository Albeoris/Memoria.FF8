using Memoria.FF8.Resources;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal readonly record struct ChocoboJourneyLayout(Rectangle Display, Rectangle RouteMap, Rectangle Overlay, int Unit)
{
    private const int Side = ChocoboWorldPresentationResource.FrameSize;
    private const int RouteMapGap = 2;

    internal static ChocoboJourneyLayout Measure(Rectangle viewport, bool showRouteMap = false)
    {
        int side = Math.Min(viewport.Width, viewport.Height) / Side * Side;
        Rectangle display = new(viewport.Center.X - side / 2, viewport.Center.Y - side / 2, side, side);
        Rectangle routeMap = Rectangle.Empty;
        if (showRouteMap)
        {
            const int minimumPairWidth = 2 * Side;
            int pairWidth = Math.Clamp(viewport.Width, minimumPairWidth, minimumPairWidth + RouteMapGap);
            int scale = Math.Min(viewport.Width / pairWidth, viewport.Height / Side);
            if (scale > 0)
            {
                side = Side * scale;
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

    internal Rectangle OverlayRow(int row, int rowCount = 3)
    {
        int height = (Overlay.Height - 3 * Unit) / rowCount;
        return new(Overlay.Left + Unit / 2, Overlay.Top + 2 * Unit + row * height, Overlay.Width - Unit, height);
    }
}

internal readonly record struct ChocoboJourneyPaletteLayout(Rectangle Panel, Rectangle Preview, int RowHeight, int Inset)
{
    internal static ChocoboJourneyPaletteLayout Measure(Rectangle viewport, int rowCount, bool footer = false)
    {
        int inset = Math.Clamp(Math.Min(viewport.Width, viewport.Height) / 42, 2, 14);
        bool sideBySide = viewport.Width >= 1.15 * viewport.Height;
        int paletteWidth = sideBySide ? Math.Min(viewport.Width * 37 / 100, 440) : viewport.Width;
        int paletteHeight = sideBySide ? viewport.Height : viewport.Height * 58 / 100;
        int slots = rowCount + (footer ? 2 : 1);
        int rowHeight = Math.Clamp((paletteHeight - 4 * inset) / slots, 0, 32);
        int panelHeight = rowHeight * slots + 2 * inset;
        Rectangle panel = new(viewport.Left + inset, viewport.Top + (paletteHeight - panelHeight) / 2, Math.Max(0, paletteWidth - 2 * inset), panelHeight);
        Rectangle preview = sideBySide
            ? new(viewport.Left + paletteWidth, viewport.Top, viewport.Width - paletteWidth, viewport.Height)
            : new(viewport.Left, viewport.Top + paletteHeight, viewport.Width, viewport.Height - paletteHeight);
        return new(panel, preview, rowHeight, inset);
    }

    internal Rectangle Title => Row(-1);

    internal Rectangle Row(int index)
    {
        return new(Panel.Left + Inset, Panel.Top + Inset + (index + 1) * RowHeight, Math.Max(0, Panel.Width - 2 * Inset), RowHeight);
    }

    internal (Rectangle Decrease, Rectangle Track, Rectangle Increase, Rectangle Value) RgbControls(int channel)
    {
        Rectangle row = Row(channel);
        int button = Math.Min(RowHeight, row.Width / 8);
        int labelWidth = row.Width / 4;
        int valueWidth = row.Width / 6;
        Rectangle decrease = new(row.Left + labelWidth, row.Top, button, row.Height);
        Rectangle increase = new(row.Right - valueWidth - button, row.Top, button, row.Height);
        Rectangle track = new(decrease.Right, row.Top, increase.Left - decrease.Right, row.Height);
        Rectangle value = new(increase.Right, row.Top, valueWidth, row.Height);
        return (decrease, track, increase, value);
    }
}
