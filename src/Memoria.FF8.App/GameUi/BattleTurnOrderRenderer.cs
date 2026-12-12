using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed record BattleTurnOrderRow(string Label, bool IsPlayer, bool IsGuardianForce, UiImageSource? Portrait, string Fallback, bool Targeted = false);

/// <summary>Shared, resource-neutral battle and settings-preview presentation.</summary>
internal static class BattleTurnOrderRenderer
{
    private static readonly UiColor Gold = new(218, 202, 145);
    private static readonly UiColor Enemy = new(255, 160, 160);

    public static UiSize Measure(UiTheme theme, BattleTurnOrderPreset preset, BattleTurnOrderMode mode, int count, float textScale)
    {
        float row = RowHeight(preset, mode, textScale);
        return preset == BattleTurnOrderPreset.Compact
            ? new(216 * Math.Max(1, textScale), 12 + count * row)
            : new(216 * Math.Max(1, textScale), Math.Max(14, theme.CaptionContentHeight(14 * textScale)) + count * row + 8);
    }

    private static float RowHeight(BattleTurnOrderPreset preset, BattleTurnOrderMode mode, float textScale)
    {
        return Math.Max(preset == BattleTurnOrderPreset.Compact ? 38 : mode == BattleTurnOrderMode.Portraits ? 28 : 22, (preset == BattleTurnOrderPreset.Compact ? 24 : 20) * textScale);
    }

    public static void Draw(IUiCanvas canvas, UiTheme theme, UiRect bounds, IReadOnlyList<BattleTurnOrderRow> rows, BattleTurnOrderPreset preset, BattleTurnOrderMode mode, float textScale, string caption = "ORDER")
    {
        if (mode == BattleTurnOrderMode.Off || rows.Count == 0 || bounds.IsEmpty)
        {
            return;
        }
        UiSize size = Measure(theme, preset, mode, rows.Count, textScale);
        float scale = Math.Min(bounds.Width / size.Width, bounds.Height / size.Height);
        UiRect Rect(float x, float y, float width, float height) => new(bounds.X + x * scale, bounds.Y + y * scale, width * scale, height * scale);
        float rowHeight = RowHeight(preset, mode, textScale);
        float width = size.Width;
        bool compact = preset == BattleTurnOrderPreset.Compact;
        float y = compact ? 6 : Math.Max(14, theme.CaptionContentHeight(14 * textScale));
        canvas.PushClip(bounds);
        try
        {
            if (!compact)
            {
                theme.Panel(canvas, new(bounds.X, bounds.Y, width * scale, size.Height * scale), caption, 14 * textScale * scale);
            }
            else
            {
                float railX = bounds.X + 8 * scale;
                canvas.Line(railX - scale, bounds.Y + 4 * scale, railX - scale, bounds.Y + (size.Height - 4) * scale, new UiColor(61, 58, 52), 3 * scale);
                canvas.Line(railX, bounds.Y + 4 * scale, railX, bounds.Y + (size.Height - 4) * scale, Gold, scale);
                for (int end = 0; end < 2; end++)
                {
                    float endY = bounds.Y + (end == 0 ? 4 : size.Height - 4) * scale;
                    canvas.Line(railX, endY - 4 * scale, railX + 3 * scale, endY, Gold, scale);
                    canvas.Line(railX + 3 * scale, endY, railX, endY + 4 * scale, Gold, scale);
                    canvas.Line(railX, endY + 4 * scale, railX - 3 * scale, endY, Gold, scale);
                    canvas.Line(railX - 3 * scale, endY, railX, endY - 4 * scale, Gold, scale);
                }
            }
            for (int index = 0; index < rows.Count; index++)
            {
                BattleTurnOrderRow row = rows[index];
                UiColor color = row.IsGuardianForce ? Gold : row.IsPlayer ? theme.Foreground : Enemy;
                float contentScale = Math.Max(1, textScale);
                float portraitHeight = compact ? Math.Min(rowHeight - 4, 36 * contentScale) : 27;
                float portraitWidth = compact ? Math.Min(42 * contentScale, portraitHeight * 1.25f) : 18;
                float tileWidth = Math.Max(58, rowHeight * 1.6f);
                float enemyPortraitWidth = tileWidth - Math.Min(18 * contentScale, tileWidth * 0.4f) - 14;
                float rowWidth = compact && index != 0 ? tileWidth : width - (compact ? 20 : 12);
                float x = compact ? 18 : 6;
                if (compact)
                {
                    UiRect card = Rect(x, y, rowWidth, rowHeight - 3);
                    float taper = (index == 0 ? 28 : 6) * scale;
                    UiColor background = row.IsPlayer || row.IsGuardianForce ? new UiColor(20, 32, 90, 235) : new UiColor(100, 25, 38, 235);
                    canvas.Fill(new(card.X + 2 * scale, card.Y + 2 * scale, card.Width - taper, card.Height), new UiColor(0, 0, 0, 100));
                    canvas.Fill(card with { Width = card.Width - taper }, background);
                    for (int segment = 0; segment < 6; segment++)
                    {
                        float height = card.Height * (1 - segment / 6f);
                        canvas.Fill(new(card.Right - taper + segment * taper / 6, card.Y + (card.Height - height) / 2, taper / 6, height), background);
                    }
                    canvas.Fill(new(card.X + scale, card.Y + scale, card.Width - taper - scale, 2 * scale), new UiColor(160, 174, 218, 90));
                    canvas.Fill(new(card.X + scale, card.Bottom - 3 * scale, card.Width - taper - scale, 2 * scale), new UiColor(0, 0, 0, 100));
                    canvas.Line(card.X, card.Y, card.Right - taper, card.Y, Gold, scale);
                    canvas.Line(card.X, card.Bottom, card.Right - taper, card.Bottom, Gold, scale);
                    canvas.Line(card.X, card.Y, card.X, card.Bottom, Gold, scale);
                    canvas.Line(card.Right - taper, card.Y, card.Right, card.Y + card.Height / 2, Gold, scale);
                    canvas.Line(card.Right, card.Y + card.Height / 2, card.Right - taper, card.Bottom, Gold, scale);
                }
                if (index == 0 && !compact)
                {
                    canvas.Fill(Rect(x, y, rowWidth, rowHeight), new UiColor(255, 255, 255, 40));
                }
                if (row.Targeted)
                {
                    canvas.Fill(Rect(x, y, rowWidth, rowHeight - (compact ? 3 : 0)), new UiColor(255, 220, 100, 56));
                    canvas.Fill(Rect(x, y, 3, rowHeight - (compact ? 3 : 0)), Gold);
                }
                bool portraitMode = compact || mode == BattleTurnOrderMode.Portraits;
                if (portraitMode)
                {
                    UiRect portrait = Rect(x + 5, y + (rowHeight - portraitHeight) / 2, portraitWidth, portraitHeight);
                    if (compact && !row.IsPlayer && !row.IsGuardianForce && index != 0)
                    {
                        portrait = portrait with { Width = enemyPortraitWidth * scale };
                    }
                    if (row.Portrait is { } image)
                    {
                        canvas.Image(compact ? image with { Fit = UiImageFit.CoverCentered } : image, portrait);
                    }
                    else if (compact && !row.IsPlayer && !row.IsGuardianForce)
                    {
                        DrawEnemyIcon(canvas, portrait, Gold, scale * contentScale);
                    }
                    else if (compact)
                    {
                        canvas.Text(row.Fallback, 16 * textScale * scale, portrait, color, UiAlignment.Center, UiTextFlow.SingleLine);
                    }
                }
                if (!compact || index == 0)
                {
                    float textX = x + (portraitMode ? portraitWidth + 12 : 8);
                    canvas.Text(row.Label, 16 * textScale * scale, Rect(textX, y, width - textX - (compact ? 42 : 10), rowHeight), color, UiAlignment.Center, UiTextFlow.SingleLine);
                }
                else if (!row.IsPlayer && !row.IsGuardianForce)
                {
                    canvas.Text(row.Fallback, 16 * textScale * scale, Rect(x + enemyPortraitWidth + 8, y, rowWidth - enemyPortraitWidth - 13, rowHeight - 3), color, UiAlignment.Center, UiTextFlow.SingleLine);
                }
                if (index == 0 && compact)
                {
                    theme.Pointer(canvas, bounds.X + 2 * scale, bounds.Y + (y + rowHeight / 2 - 5) * scale, 10 * scale);
                }
                y += rowHeight;
            }
        }
        finally
        {
            canvas.PopClip();
        }
    }

    private static void DrawEnemyIcon(IUiCanvas canvas, UiRect bounds, UiColor color, float scale)
    {
        float x = bounds.X + bounds.Width / 2;
        float y = bounds.Y + bounds.Height / 2;
        float width = Math.Min(bounds.Width / 2 - 2 * scale, 12 * scale);
        float height = Math.Min(bounds.Height / 2 - 2 * scale, 12 * scale);
        // A reusable horned silhouette distinguishes an enemy even without optional portrait artwork.
        canvas.Line(x - width, y - height, x - width / 2, y + height / 2, color, 3 * scale);
        canvas.Line(x + width, y - height, x + width / 2, y + height / 2, color, 3 * scale);
        canvas.Line(x - width / 2, y + height / 2, x, y + height, color, 2 * scale);
        canvas.Line(x + width / 2, y + height / 2, x, y + height, color, 2 * scale);
        canvas.Fill(new(x - width / 2, y - 2 * scale, width, height / 2), new UiColor(28, 17, 26));
        canvas.Fill(new(x - width / 2, y, 3 * scale, 2 * scale), color);
        canvas.Fill(new(x + width / 2 - 3 * scale, y, 3 * scale, 2 * scale), color);
    }

}
