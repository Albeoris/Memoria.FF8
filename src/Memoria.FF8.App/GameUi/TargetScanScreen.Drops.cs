using System.Globalization;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed record TargetScanDrops(double Probability, IReadOnlyList<TargetScanDropBand> Bands);
internal sealed record TargetScanDropBand(string LevelRange, bool Current, IReadOnlyList<TargetScanDrop> Entries);
internal readonly record struct TargetScanDrop(string Name, int Quantity, double Probability, int Slot = 0);

internal static partial class TargetScanScreen
{
    private const float ExpandedWidth = 672 * 16f / 9;

    private static BattleHudLayout FitWithDrops(UiRect bounds)
    {
        // Keep the 960 × 672 HUD at the left of the centered widescreen frame.
        float scale = Math.Min(bounds.Width / ExpandedWidth, bounds.Height / 672);
        float left = bounds.X + (bounds.Width - ExpandedWidth * scale) / 2;
        float top = bounds.Y + (bounds.Height - 672 * scale) / 2;
        return new(new UiRect(left, top, 960 * scale, 672 * scale));
    }

    private static void DrawDrops(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, TargetScanDrops drops, Func<string, string, string>? localize)
    {
        const float left = 960;
        const float width = ExpandedWidth - left - 8;
        const float innerLeft = left + 10;
        const float innerRight = left + width - 10;
        const float bandHeight = (664 - 74 - 2 * 8) / 3f;
        const float headingHeight = 42;
        const float rowHeight = (bandHeight - headingHeight - 6) / 4;
        UiColor aqua = new(106, 228, 255);
        UiColor gold = new(255, 218, 141);
        UiColor rule = new(125, 155, 179, 110);
        UiColor activeRule = new(84, 157, 174);
        string Text(string id, string fallback) => SystemTextCatalog.Translate(localize, id, fallback);

        theme.Panel(canvas, layout.Rect(left, 8, width, 58));
        Cell(Text("battle.scan.drops", "Drops"), 24, innerLeft, innerRight - 86, 8, 58, theme.Foreground);
        Cell(Chance(drops.Probability), 21, innerRight - 80, innerRight, 8, 58, aqua, rightAlign: true);

        for (int index = 0; index < drops.Bands.Count; index++)
        {
            TargetScanDropBand band = drops.Bands[index];
            float top = 74 + index * (bandHeight + 8);
            UiRect panel = layout.Rect(left, top, width, bandHeight);
            theme.Panel(canvas, panel);
            string level = SystemTextCatalog.Format(Text("battle.scan.level", "Lv {0}"), "Lv {0}", band.LevelRange);
            Cell(level, 20, innerLeft, band.Current ? innerRight - 94 : innerRight, top, headingHeight, band.Current ? aqua : theme.Foreground);
            if (band.Current)
            {
                canvas.Line(panel.X, panel.Y, panel.Right, panel.Y, activeRule, 1);
                canvas.Line(panel.X, panel.Y, panel.X, panel.Bottom, activeRule, 1);
                canvas.Line(panel.X, panel.Bottom, panel.Right, panel.Bottom, activeRule, 1);
                canvas.Line(panel.Right, panel.Y, panel.Right, panel.Bottom, activeRule, 1);
                Cell(Text("battle.scan.current", "Current"), 16, innerRight - 88, innerRight, top, headingHeight, aqua, rightAlign: true);
            }
            float firstRow = top + headingHeight;
            Divider(firstRow, band.Current ? activeRule : rule);
            if (band.Entries.Count == 0)
            {
                Cell("—", 17, innerLeft, innerRight, firstRow, rowHeight, theme.Muted);
            }
            for (int row = 0; row < band.Entries.Count; row++)
            {
                TargetScanDrop entry = band.Entries[row];
                float y = firstRow + row * rowHeight;
                if (row > 0)
                {
                    Divider(y, rule);
                }
                Cell(entry.Name, 17, innerLeft, innerRight - 94, y, rowHeight, theme.Foreground);
                Cell($"×{entry.Quantity}", 17, innerRight - 89, innerRight - 60, y, rowHeight, new(186, 202, 224), rightAlign: true);
                Cell(Chance(entry.Probability), 16, innerRight - 55, innerRight, y, rowHeight, entry.Slot >= 2 ? gold : theme.Foreground, rightAlign: true);
            }
        }

        void Divider(float y, UiColor color)
        {
            UiRect line = layout.Rect(innerLeft, y, innerRight - innerLeft, 1);
            canvas.Line(line.X, line.Y, line.Right, line.Y, color, Math.Max(1, layout.Scale));
        }

        void Cell(string text, float size, float x, float right, float y, float height, UiColor color, bool rightAlign = false)
        {
            UiRect cell = layout.Rect(x, y, right - x, height);
            float pixels = Math.Min(size * textScale, height * 0.82f) * layout.Scale;
            if (rightAlign)
            {
                float offset = Math.Max(0, cell.Width - canvas.MeasureText(text, pixels, float.PositiveInfinity).Width);
                cell = cell with { X = cell.X + offset, Width = cell.Width - offset };
            }
            canvas.Text(text, pixels, cell, color, UiAlignment.Center, UiTextFlow.SingleLine);
        }
    }

    private static string Chance(double probability)
    {
        return probability is > 0 and < 0.0005 ? "<" + 0.001.ToString("0.0%", CultureInfo.CurrentCulture) : probability.ToString("0.0%", CultureInfo.CurrentCulture);
    }
}
