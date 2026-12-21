using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

/// <summary>A titled column of short sections drawn to the right of the Scan screen, in the space Drops uses in battle.</summary>
internal sealed record TargetScanSide(string Heading, string? Summary, IReadOnlyList<TargetScanSideSection> Sections)
{
    /// <summary>Short control hints, one per line, drawn at the bottom of the column.</summary>
    public IReadOnlyList<string> Hints { get; init; } = [];
    /// <summary>The label of the section that matches the level being shown.</summary>
    public string CurrentLabel { get; init; } = "Current";
}

internal sealed record TargetScanSideSection(string Title, bool Current, IReadOnlyList<TargetScanSideRow> Rows);

/// <param name="Quantity">Shown before <paramref name="Value"/>, for example "×2".</param>
/// <param name="Rare">Draws the value in gold, as Scan does for the rarer drop slots.</param>
internal readonly record struct TargetScanSideRow(string Name, string? Quantity = null, string? Value = null, bool Rare = false, bool Muted = false);

internal static partial class TargetScanScreen
{
    private const int SideSections = 3;

    /// <summary>A chance written the way the Scan screen writes drop chances.</summary>
    internal static string ChanceText(double probability) => Chance(probability);
    private const int SideRows = 4;

    private static void DrawSide(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, TargetScanSide side)
    {
        const float left = 960;
        const float width = ExpandedWidth - left - 8;
        const float innerLeft = left + 10;
        const float innerRight = left + width - 10;
        const float headingHeight = 38;
        const float hintLine = 20;
        UiColor aqua = new(106, 228, 255);
        UiColor gold = new(255, 218, 141);
        UiColor quantity = new(186, 202, 224);
        UiColor rule = new(125, 155, 179, 110);
        UiColor activeRule = new(84, 157, 174);

        theme.Panel(canvas, layout.Rect(left, 8, width, 58));
        Cell(side.Heading, 24, innerLeft, side.Summary is null ? innerRight : innerRight - 86, 8, 58, theme.Foreground);
        if (side.Summary is { } summary)
        {
            Cell(summary, 21, innerRight - 80, innerRight, 8, 58, aqua, rightAlign: true);
        }

        float bottom = 664;
        int hints = Math.Min(side.Hints.Count, 4);
        if (hints > 0)
        {
            float height = 10 + hints * hintLine;
            bottom -= height + 8;
            theme.Panel(canvas, layout.Rect(left, bottom + 8, width, height));
            for (int index = 0; index < hints; index++)
            {
                Cell(side.Hints[index], 15, innerLeft, innerRight, bottom + 13 + index * hintLine, hintLine, theme.Muted);
            }
        }

        int sections = Math.Min(side.Sections.Count, SideSections);
        if (sections == 0)
        {
            return;
        }
        float sectionHeight = (bottom - 74 - (SideSections - 1) * 8) / SideSections;
        float rowHeight = (sectionHeight - headingHeight - 6) / SideRows;
        for (int index = 0; index < sections; index++)
        {
            TargetScanSideSection section = side.Sections[index];
            float top = 74 + index * (sectionHeight + 8);
            UiRect panel = layout.Rect(left, top, width, sectionHeight);
            theme.Panel(canvas, panel);
            Cell(section.Title, 19, innerLeft, section.Current ? innerRight - 94 : innerRight, top, headingHeight, section.Current ? aqua : theme.Foreground);
            if (section.Current)
            {
                canvas.Line(panel.X, panel.Y, panel.Right, panel.Y, activeRule, 1);
                canvas.Line(panel.X, panel.Y, panel.X, panel.Bottom, activeRule, 1);
                canvas.Line(panel.X, panel.Bottom, panel.Right, panel.Bottom, activeRule, 1);
                canvas.Line(panel.Right, panel.Y, panel.Right, panel.Bottom, activeRule, 1);
                Cell(side.CurrentLabel, 16, innerRight - 88, innerRight, top, headingHeight, aqua, rightAlign: true);
            }
            float firstRow = top + headingHeight;
            Divider(firstRow, section.Current ? activeRule : rule);
            if (section.Rows.Count == 0)
            {
                Cell("—", 17, innerLeft, innerRight, firstRow, rowHeight, theme.Muted);
            }
            for (int row = 0; row < Math.Min(section.Rows.Count, SideRows); row++)
            {
                TargetScanSideRow entry = section.Rows[row];
                float y = firstRow + row * rowHeight;
                if (row > 0)
                {
                    Divider(y, rule);
                }
                UiColor color = entry.Muted ? theme.Muted : theme.Foreground;
                float nameRight = entry.Quantity is not null ? innerRight - 94 : entry.Value is not null ? innerRight - 84 : innerRight;
                Cell(entry.Name, 17, innerLeft, nameRight, y, rowHeight, color);
                if (entry.Quantity is { } count)
                {
                    Cell(count, 17, innerRight - 89, innerRight - 60, y, rowHeight, quantity, rightAlign: true);
                }
                if (entry.Value is { } value)
                {
                    Cell(value, 16, entry.Quantity is null ? innerRight - 80 : innerRight - 55, innerRight, y, rowHeight, entry.Rare ? gold : color, rightAlign: true);
                }
            }
        }

        void Divider(float y, UiColor color)
        {
            UiRect line = layout.Rect(innerLeft, y, innerRight - innerLeft, 1);
            canvas.Line(line.X, line.Y, line.Right, line.Y, color, Math.Max(1, layout.Scale));
        }

        // Long names shrink to fit their column rather than spilling into the next one.
        void Cell(string text, float size, float x, float right, float y, float height, UiColor color, bool rightAlign = false)
        {
            UiRect cell = layout.Rect(x, y, right - x, height);
            float pixels = Math.Min(size * textScale, height * 0.82f) * layout.Scale;
            float measured = canvas.MeasureText(text, pixels, float.PositiveInfinity).Width;
            if (measured > cell.Width && measured > 0)
            {
                pixels *= cell.Width / measured;
                measured = cell.Width;
            }
            if (rightAlign)
            {
                float offset = Math.Max(0, cell.Width - measured);
                cell = cell with { X = cell.X + offset, Width = cell.Width - offset };
            }
            canvas.Text(text, pixels, cell, color, UiAlignment.Center, UiTextFlow.SingleLine);
        }
    }
}
