using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal readonly record struct BattleResistanceGrid(int Count, int Columns, float CellWidth, float IconSize, float FontSize, float TextHeight)
{
    public float Width => Columns * CellWidth;
    public float RowGap { get; init; } = 2;
    public float RowHeight => IconSize + TextHeight + RowGap;
    public float Height => Columns == 0 ? 0 : ((Count + Columns - 1) / Columns) * RowHeight;

    public static BattleResistanceGrid Measure(IUiCanvas canvas, float scale, float textScale, IReadOnlyList<BattleResistanceBadge> badges)
    {
        float iconSize = Math.Clamp(20 * textScale, 16, 28);
        float fontSize = Math.Clamp(13 * textScale, 11, 20);
        float width = iconSize;
        float textHeight = 0;
        for (int index = 0; index < badges.Count; index++)
        {
            BattleResistanceBadge badge = badges[index];
            UiSize value = canvas.MeasureText(badge.Value, fontSize * scale, float.PositiveInfinity);
            textHeight = Math.Max(textHeight, value.Height / scale);
            width = Math.Max(width, value.Width / scale);
            if (badge.Icon is null)
            {
                width = Math.Max(width, canvas.MeasureText(badge.Label, fontSize * scale, float.PositiveInfinity).Width / scale);
            }
        }
        return new(badges.Count, badges.Count, width + 6, iconSize, fontSize, textHeight);
    }

    public BattleResistanceGrid Fit(float width, float height)
    {
        if (Count == 0)
        {
            return this;
        }
        int rows = Math.Max(1, (int)(height / RowHeight));
        int columns = Math.Clamp((int)(width / CellWidth), (Count + rows - 1) / rows, Count);
        return this with { Columns = columns, CellWidth = Math.Min(width / columns, CellWidth) };
    }

    public BattleResistanceGrid Include(BattleResistanceGrid other)
    {
        int count = Math.Max(Count, other.Count);
        return other with { Count = count, Columns = count, CellWidth = Math.Max(CellWidth, other.CellWidth), TextHeight = Math.Max(TextHeight, other.TextHeight) };
    }
}

internal struct BattleTargetResistanceRow
{
    public const float Gap = 8;
    public IReadOnlyList<BattleResistanceBadge>? Badges;
    public BattleResistanceGrid Grid;
    public float BadgeX;

    public static void Arrange(IUiCanvas canvas, BattleTargetResistanceRow[] rows, string[] names, float fontSize, float scale, float availableWidth, float availableHeight)
    {
        BattleResistanceGrid sharedGrid = default;
        float nameWidth = 0;
        for (int index = 0; index < rows.Length; index++)
        {
            if (rows[index].Grid.Count > 0)
            {
                sharedGrid = sharedGrid.Include(rows[index].Grid);
                nameWidth = Math.Max(nameWidth, canvas.MeasureText(names[index], fontSize, float.PositiveInfinity).Width / scale);
            }
        }
        if (sharedGrid.Count == 0 || availableWidth <= Gap)
        {
            return;
        }

        // Keep room beside long names while allowing short names to leave more space for badges.
        float badgeWidth = Math.Min(sharedGrid.Width, Math.Max(availableWidth - nameWidth - Gap, (availableWidth - Gap) / 3));
        float badgeX = Math.Min(nameWidth + Gap, availableWidth - badgeWidth);
        float bestScale = 0;
        int bestColumns = sharedGrid.Count;
        for (int columns = sharedGrid.Count; columns > 0; columns--)
        {
            BattleResistanceGrid candidate = sharedGrid with { Columns = columns };
            float fit = Math.Min(1, Math.Min(badgeWidth / candidate.Width, availableHeight / candidate.Height));
            if (fit > bestScale)
            {
                bestScale = fit;
                bestColumns = columns;
            }
        }
        sharedGrid = sharedGrid with
        {
            Columns = bestColumns,
            CellWidth = sharedGrid.CellWidth * bestScale,
            IconSize = sharedGrid.IconSize * bestScale,
            FontSize = sharedGrid.FontSize * bestScale,
            TextHeight = sharedGrid.TextHeight * bestScale,
            RowGap = sharedGrid.RowGap * bestScale
        };
        for (int index = 0; index < rows.Length; index++)
        {
            ref BattleTargetResistanceRow row = ref rows[index];
            if (row.Grid.Count > 0)
            {
                row.BadgeX = badgeX;
                row.Grid = sharedGrid with { Count = row.Grid.Count };
            }
        }
    }
}

internal sealed partial class BattleHudElement
{
    private BattleTargetResistanceRow[] resistanceRows = [];
    private readonly List<UiRect> modelHintBounds = [];

    private void DrawScanMarker(IUiCanvas canvas, UiTheme theme, BattleCombatant actor, UiRect bounds, float size, UiColor unknownColor)
    {
        if (!controller.Session.IsPartyScanKnown(actor))
        {
            float inset = Math.Max(0, (bounds.Height - size) / 2);
            canvas.AlignedText("?", size, bounds with { Y = bounds.Y + inset, Height = bounds.Height - inset }, unknownColor, UiAlignment.Center);
            return;
        }

        // The checkmark also needs to render with the original game font.
        UiColor color = theme.ReadableAccent(new(190, 200, 212));
        float x = bounds.X + bounds.Width / 2;
        float y = bounds.Y + bounds.Height / 2;
        float thickness = Math.Max(1, size * 0.12f);
        canvas.Line(x - size * 0.28f, y, x - size * 0.08f, y + size * 0.2f, color, thickness);
        canvas.Line(x - size * 0.08f, y + size * 0.2f, x + size * 0.29f, y - size * 0.24f, color, thickness);
    }

    private BattleTargetResistanceRow[]? MeasureResistanceRows(IUiCanvas canvas, IReadOnlyList<BattleCombatant> targets)
    {
        if (controller.ScanHintMode == BattleScanHintMode.Off)
        {
            return null;
        }
        if (resistanceRows.Length != targets.Count)
        {
            resistanceRows = new BattleTargetResistanceRow[targets.Count];
        }
        bool hasBadges = false;
        for (int index = 0; index < targets.Count; index++)
        {
            IReadOnlyList<BattleResistanceBadge> badges = controller.ResistanceBadges(targets[index]);
            resistanceRows[index] = default;
            if (badges.Count > 0)
            {
                resistanceRows[index].Badges = badges;
                resistanceRows[index].Grid = BattleResistanceGrid.Measure(canvas, Scale, controller.TextScale, badges);
                hasBadges = true;
            }
        }
        return hasBadges ? resistanceRows : null;
    }

    private void DrawModelResistanceHints(IUiCanvas canvas, UiTheme theme, UiRect spellMenu)
    {
        if (controller.TargetModelBounds is not { } project || Bounds.IsEmpty)
        {
            return;
        }
        modelHintBounds.Clear();
        modelHintBounds.Add(spellMenu);
        modelHintBounds.Add(drewExpandedParty ? Rect(partyList.Panel.X, partyList.Panel.Y, partyList.Panel.Width, partyList.Panel.Height) : Rect(BattleHudLayout.PartyLeft, BattleHudLayout.PartyTop, 438, 132));
        if (battleMessageBounds is { } message)
        {
            modelHintBounds.Add(message);
        }
        foreach (BattleCombatant target in controller.Session.Combatants)
        {
            if (target.IsPlayer || !target.IsActive || target.Hidden)
            {
                continue;
            }
            IReadOnlyList<BattleResistanceBadge> badges = controller.ResistanceBadges(target);
            if (badges.Count == 0 || project(target.Id) is not { } model || model.Intersect(Bounds).IsEmpty)
            {
                continue;
            }
            DrawModelResistanceHint(canvas, theme, Scale, controller.TextScale, Bounds, model, modelHintBounds, badges);
        }
    }

    internal static void DrawModelResistanceHint(IUiCanvas canvas, UiTheme theme, float scale, float textScale, UiRect viewport, UiRect model, List<UiRect> placed, IReadOnlyList<BattleResistanceBadge> badges)
    {
        float padding = 3 * scale;
        BattleResistanceGrid grid = BattleResistanceGrid.Measure(canvas, scale, textScale, badges).Fit(Math.Min(240, (viewport.Width - 2 * padding) / scale), (viewport.Height - 2 * padding) / scale);
        UiSize size = new(grid.Width * scale + 2 * padding, grid.Height * scale + 2 * padding);
        UiRect panel = PlaceModelHint(viewport, model, size, 4 * scale, placed);
        placed.Add(panel);
        if (theme is VectorUiTheme)
        {
            canvas.Fill(panel, new UiColor(20, 22, 28, 210));
        }
        else
        {
            theme.Panel(canvas, panel);
        }
        DrawResistanceBadges(canvas, theme, scale, grid, badges, panel.Inset(padding));
    }

    internal static UiRect PlaceModelHint(UiRect viewport, UiRect model, UiSize size, float gap, IReadOnlyList<UiRect> placed)
    {
        float centerX = model.X + (model.Width - size.Width) / 2;
        float sideY = model.Y + (model.Height - size.Height) / 2;
        UiRect best = default;
        float leastOverlap = float.PositiveInfinity;
        if (TryPosition(centerX, model.Y - size.Height - gap) || TryPosition(model.Right + gap, sideY) ||
            TryPosition(model.X - size.Width - gap, sideY) || TryPosition(centerX, model.Bottom + gap))
        {
            return best;
        }
        foreach (UiRect other in placed)
        {
            if (TryPosition(centerX, other.Y - size.Height - gap) || TryPosition(centerX, other.Bottom + gap) ||
                TryPosition(other.Right + gap, sideY) || TryPosition(other.X - size.Width - gap, sideY))
            {
                break;
            }
        }
        return best;

        bool TryPosition(float x, float y)
        {
            UiRect panel = new(Math.Clamp(x, viewport.X, Math.Max(viewport.X, viewport.Right - size.Width)), Math.Clamp(y, viewport.Y, Math.Max(viewport.Y, viewport.Bottom - size.Height)), size.Width, size.Height);
            float overlap = Area(panel.Intersect(model));
            for (int index = 0; index < placed.Count; index++)
            {
                overlap += Area(panel.Intersect(placed[index]));
            }
            if (overlap < leastOverlap)
            {
                leastOverlap = overlap;
                best = panel;
            }
            return overlap == 0;
        }

        static float Area(UiRect rect) => rect.Width * rect.Height;
    }

    internal static void DrawResistanceBadges(IUiCanvas canvas, UiTheme theme, float scale, BattleResistanceGrid grid, IReadOnlyList<BattleResistanceBadge> badges, UiRect bounds)
    {
        for (int index = 0; index < badges.Count; index++)
        {
            BattleResistanceBadge badge = badges[index];
            float x = bounds.X + index % grid.Columns * grid.CellWidth * scale;
            float y = bounds.Y + index / grid.Columns * grid.RowHeight * scale;
            UiRect header = new(x, y, grid.CellWidth * scale, grid.IconSize * scale);
            if (badge.Icon is { } icon)
            {
                float iconSize = Math.Min(header.Width, header.Height);
                canvas.Image(icon, new(header.X + (header.Width - iconSize) / 2, header.Y, iconSize, iconSize));
            }
            else
            {
                CenterText(badge.Label, header, theme.Foreground);
            }
            CenterText(badge.Value, new(x, header.Bottom, header.Width, grid.TextHeight * scale), badge.Tone.Color(theme));
        }

        void CenterText(string text, UiRect bounds, UiColor color)
        {
            float font = grid.FontSize * scale;
            UiSize measured = canvas.MeasureText(text, font, float.PositiveInfinity);
            float fit = Math.Min(1, Math.Min(bounds.Width / Math.Max(1, measured.Width), bounds.Height / Math.Max(1, measured.Height)));
            float inset = (bounds.Width - measured.Width * fit) / 2;
            canvas.Text(text, font * fit, bounds with { X = bounds.X + inset, Width = bounds.Width - inset }, color, UiAlignment.Center, UiTextFlow.SingleLine);
        }
    }
}
