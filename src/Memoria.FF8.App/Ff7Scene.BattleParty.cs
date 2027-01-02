using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private const float BattlePartyLeft = 350;
    private const float BattlePartyTop = 498;
    private const float BattleMenuWidth = BattlePartyLeft - BattleHudLayout.CommandX - 10;
    private const float BattlePartyRowHeight = 42;

    private readonly record struct BattlePartyColumn(float X, float Width)
    {
        public UiRect Area(BattleHudLayout layout, float y, float height) => layout.Rect(X, y, Width, height);
    }

    private static readonly BattlePartyColumn NameColumn = new(362, 100);
    private static readonly BattlePartyColumn BarrierColumn = new(468, 68);
    private static readonly BattlePartyColumn HpColumn = new(544, 116);
    private static readonly BattlePartyColumn MpColumn = new(668, 76);
    private static readonly BattlePartyColumn LimitColumn = new(752, 80);
    private static readonly BattlePartyColumn TimeColumn = new(840, 82);
    private static readonly Ff7BattleStatusTimers FullBarriers = Ff7NativeBattleStatusClock.Apply(default, 0, Ff7NativeBattleStatuses.Barrier | Ff7NativeBattleStatuses.MagicBarrier);

    internal static UiRect BattlePartyPanel(BattleHudLayout layout) => layout.Rect(BattlePartyLeft, BattlePartyTop, 934 - BattlePartyLeft, 660 - BattlePartyTop);

    private static void DrawBattleLabel(IUiCanvas canvas, string text, float size, UiRect bounds, UiColor color, UiAlignment alignment = UiAlignment.Start)
    {
        float fontSize = UiTextFit.FontSize(canvas, text, size, bounds, wrap: false);
        if (fontSize <= 0)
        {
            return;
        }
        if (alignment is UiAlignment.Center or UiAlignment.End)
        {
            float space = Math.Max(0, bounds.Width - canvas.MeasureText(text, fontSize, float.PositiveInfinity).Width);
            float offset = alignment == UiAlignment.Center ? space / 2 : space;
            bounds = bounds with { X = bounds.X + offset, Width = bounds.Width - offset };
        }
        canvas.Text(text, fontSize, bounds, color, UiAlignment.Center, UiTextFlow.SingleLine);
    }

    internal static void DrawBattlePartyHeader(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, Func<string, string, string>? localize)
    {
        theme.Panel(canvas, BattlePartyPanel(layout));
        UiColor accent = theme.ReadableAccent(new(104, 234, 255));
        Header(NameColumn, "ff7.hud.name", "Name", UiAlignment.Start);
        Header(BarrierColumn, "ff7.hud.barrier", "Barrier");
        Header(HpColumn, "stat.hp", "HP");
        Header(MpColumn, "ff7.hud.mp", "MP");
        Header(LimitColumn, "ff7.hud.limit", "Limit");
        Header(TimeColumn, "ff7.hud.time", "Time");
        canvas.Fill(layout.Rect(NameColumn.X, BattlePartyTop + 26, TimeColumn.X + TimeColumn.Width - NameColumn.X, 1), theme.BorderLight);

        void Header(BattlePartyColumn column, string key, string fallback, UiAlignment alignment = UiAlignment.Center)
        {
            DrawBattleLabel(canvas, SystemTextCatalog.Translate(localize, key, fallback), 16 * layout.Scale * textScale, column.Area(layout, BattlePartyTop + 3, 22), accent, alignment);
        }
    }

    internal static void DrawBattlePartyMember(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, int row, Ff7BattleActorState actor, string name, Ff7PartyHpSample hp, bool showMp, float? guardianGauge, bool ready, double seconds, IFf7TextLocalizer? localizer, PartyHpChange? hpFeedback)
    {
        float y = BattlePartyTop + 30 + row * BattlePartyRowHeight;
        float size = 20 * layout.Scale * textScale;
        if (ready)
        {
            theme.Selection(canvas, layout.Rect(BattlePartyLeft + 4, y, 926 - BattlePartyLeft, BattlePartyRowHeight - 1));
        }

        bool alive = hp.Hp > 0;
        UiColor hpColor = !alive ? theme.ReadableAccent(new(255, 80, 80)) : hp.Hp * 4L <= hp.MaximumHp ? theme.ReadableAccent(new(255, 255, 123)) : theme.Foreground;
        DrawBattleLabel(canvas, name, size, NameColumn.Area(layout, y, 25), alive ? theme.Foreground : theme.Muted);
        DrawBattleLabel(canvas, $"{hp.Hp}/{hp.MaximumHp}", size, HpColumn.Area(layout, y, 25), hpColor, UiAlignment.Center);
        if (showMp)
        {
            DrawBattleLabel(canvas, $"{actor.Actor.MagicPoints}/{actor.Actor.MaxMagicPoints}", size, MpColumn.Area(layout, y, 25), theme.Foreground, UiAlignment.Center);
        }
        if (hpFeedback is { } change && theme is VectorUiTheme vector)
        {
            BattleHudElement.DrawHpGauge(canvas, vector, HpColumn.Area(layout, y + 28, 4), hp.Ratio, change.Read(seconds));
        }

        uint statuses = actor.Actor.Statuses;
        Ff7BattleStatusTimers timers = Ff7NativeBattleStatusClock.Apply(actor.Timers, statuses, statuses);
        DrawMeter(BarrierColumn.Area(layout, y + 4, 8), timers.Barrier.GetValueOrDefault() / (float)FullBarriers.Barrier!.Value, new(255, 179, 80));
        DrawMeter(BarrierColumn.Area(layout, y + 15, 8), timers.MagicBarrier.GetValueOrDefault() / (float)FullBarriers.MagicBarrier!.Value, new(112, 213, 255));
        byte limit = actor.VisitorGauge?.Value ?? actor.LimitGauge;
        bool active = actor.VisitorGauge?.Active ?? limit == byte.MaxValue;
        DrawMeter(LimitColumn.Area(layout, y + 6, 16), limit / (float)byte.MaxValue, active ? new(255, 255, 0) : new(255, 134, 184));
        BattleHudElement.DrawGauge(canvas, TimeColumn.Area(layout, y + 6, 16), guardianGauge ?? actor.Gauge / (float)ushort.MaxValue, guardianGauge is null && actor.AwaitingTurn, alive, guardianGauge is not null, Ff7AtbStatus(statuses));
        BattleHudElement.DrawStatusBadges(canvas, theme, layout, Math.Min(textScale, 1.35f), seconds, Ff7StatusBadges(statuses, localizer), NameColumn.X, y + 25, BarrierColumn.X + BarrierColumn.Width - NameColumn.X);

        void DrawMeter(UiRect bounds, float ratio, UiColor fill)
        {
            canvas.Fill(bounds, theme.BorderLight);
            UiRect track = bounds.Inset(layout.Scale);
            canvas.Fill(track, new(22, 22, 27));
            if (ratio > 0)
            {
                UiRect inner = track.Inset(layout.Scale);
                canvas.Fill(inner with { Width = inner.Width * Math.Min(1, ratio) }, fill);
            }
        }
    }
}
