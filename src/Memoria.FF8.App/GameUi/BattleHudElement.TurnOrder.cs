using System.Collections.Immutable;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

/// <summary>FFX-style turn order list in a chosen corner, shown in Turn-Based mode. The Turn order setting hides it, or chooses names only or names with party, GF and mod-supplied enemy portraits.</summary>
internal sealed partial class BattleHudElement
{
    private const int TurnOrderCount = 8;
    private const float TurnOrderWidth = BattleTurnOrderLayout.Width;
    private const float TurnOrderRowHeight = 28;
    private const float TurnOrderNamesRowHeight = 22;
    // Native portraits are 32x48 cells; keep that 2:3 shape.
    private const float TurnOrderPortraitWidth = 18;
    private const float TurnOrderPortraitHeight = 27;
    private const float TurnOrderFontSize = 16;
    private static readonly UiColor TurnOrderEnemyColor = new(255, 140, 140);
    private static readonly UiColor TurnOrderSummonColor = new(255, 220, 100);
    private static readonly UiColor TurnOrderNextHighlight = new(255, 255, 255, 40);
    // Rows of the combatant being targeted: gold tint plus an accent bar on the left edge, as in FFX.
    private static readonly UiColor TurnOrderTargetHighlight = new(255, 220, 100, 56);
    private static readonly UiColor TurnOrderTargetAccent = new(255, 220, 100);

    private readonly List<UiRect> turnOrderWindows = [];
    private bool turnOrderPending;

    private void BeginTurnOrderFrame()
    {
        turnOrderPending = false;
        turnOrderWindows.Clear();
    }

    /// <summary>Records a window drawn this frame, in layout coordinates, for the turn order panel to stay clear of.</summary>
    private void AddTurnOrderWindow(UiRect layoutBounds)
    {
        turnOrderWindows.Add(layoutBounds);
    }

    private void DrawTurnOrder(IUiCanvas canvas, UiTheme theme, BattleSession session)
    {
        if (controller.TurnOrderMode == BattleTurnOrderMode.Off || session.Mode != BattleAtbMode.TurnBased || session.Outcome != BattleOutcome.Active)
        {
            return;
        }
        ImmutableArray<BattleTurnForecastEntry> turns = session.ForecastTurnOrder(TurnOrderCount);
        if (turns.IsEmpty)
        {
            return;
        }
        bool showPortraits = controller.TurnOrderMode == BattleTurnOrderMode.Portraits;
        // Names-only rows keep the original compact height.
        float rowHeight = showPortraits ? TurnOrderRowHeight : TurnOrderNamesRowHeight;
        float captionSize = 14 * Scale * controller.TextScale;
        float contentOffset = Math.Max(14, theme.CaptionContentHeight(captionSize) / Scale);
        float height = contentOffset + turns.Length * rowHeight + 8;
        if (battleMessageBounds is { } message)
        {
            // The message popup is measured in screen space.
            AddTurnOrderWindow(new((message.X - Layout.Left) / Scale, (message.Y - Layout.Top) / Scale, message.Width / Scale, message.Height / Scale));
        }
        (float panelX, float panelTop) = BattleTurnOrderLayout.Place(controller.TurnOrderPosition, height, turnOrderWindows);
        theme.Panel(canvas, Rect(panelX, panelTop, TurnOrderWidth, height), controller.SystemText("battle.hud.turn-order", "ORDER"), captionSize);
        float y = panelTop + contentOffset;
        IReadOnlyDictionary<string, char> letters = BattleEnemyLetters.Assign(session.Combatants.Where(candidate => !candidate.IsPlayer).Select(candidate => (candidate.Id, controller.CombatantDisplayName(candidate))));
        IReadOnlySet<string> targeted = controller.TurnOrderTargetIds;
        for (int index = 0; index < turns.Length; index++)
        {
            BattleTurnForecastEntry turn = turns[index];
            if (index == 0)
            {
                canvas.Fill(Rect(panelX + 6, y, TurnOrderWidth - 12, rowHeight), TurnOrderNextHighlight);
            }
            // A summon row belongs to its summoner, not to the target being chosen.
            if (turn.Kind == BattleTurnForecastKind.Turn && targeted.Contains(turn.ActorId))
            {
                canvas.Fill(Rect(panelX + 6, y, TurnOrderWidth - 12, rowHeight), TurnOrderTargetHighlight);
                canvas.Fill(Rect(panelX + 6, y, 3, rowHeight), TurnOrderTargetAccent);
            }
            (string label, UiColor color, UiImageSource? portrait) = TurnOrderLabel(session, theme, turn, letters);
            if (showPortraits && portrait is { } image)
            {
                canvas.Image(image, Rect(panelX + 12, y + (TurnOrderRowHeight - TurnOrderPortraitHeight) / 2, TurnOrderPortraitWidth, TurnOrderPortraitHeight));
            }
            // Names stay aligned whether or not the row has a portrait.
            float textX = showPortraits ? panelX + 12 + TurnOrderPortraitWidth + 8 : panelX + 14;
            TurnOrderText(canvas, label, textX, showPortraits ? y + 1 : y - 2, panelX + TurnOrderWidth - 10 - textX, color);
            y += rowHeight;
        }
    }

    private (string Label, UiColor Color, UiImageSource? Portrait) TurnOrderLabel(BattleSession session, UiTheme theme, BattleTurnForecastEntry turn, IReadOnlyDictionary<string, char> letters)
    {
        BattleCombatant? actor = session.Combatants.FirstOrDefault(candidate => candidate.Id == turn.ActorId);
        string name = actor is null ? turn.ActorId : controller.CombatantDisplayName(actor);
        if (turn.Kind == BattleTurnForecastKind.GuardianForce)
        {
            if (turn.GuardianForceId is int id)
            {
                UiImageSource? guardianPortrait = id is >= 0 and < 16 ? new UiImageSource(UiImageKind.GuardianForcePortrait, id) : null;
                return (controller.GuardianForceDisplayName(id), TurnOrderSummonColor, guardianPortrait);
            }
            return (name, TurnOrderSummonColor, null);
        }
        if (actor is null)
        {
            return (name, turn.IsPlayer ? theme.Foreground : TurnOrderEnemyColor, null);
        }
        if (actor.IsPlayer)
        {
            // Party members use their menu portrait (native character IDs 0-10).
            UiImageSource? partyPortrait = actor.ModelId is >= 0 and <= 10 ? new UiImageSource(UiImageKind.CharacterPortrait, actor.ModelId) : null;
            return (name, theme.Foreground, partyPortrait);
        }
        // Enemies sharing a name get A, B, C…; a portrait shows only when a mod supplies battle/portraits/c0mNNN.png.
        string label = letters.TryGetValue(actor.Id, out char letter) ? $"{name} {letter}" : name;
        UiImageSource? enemyPortrait = controller.EnemyPortraitAvailable?.Invoke(actor.ModelId) == true ? new UiImageSource(UiImageKind.EnemyPortrait, actor.ModelId) : null;
        return (label, TurnOrderEnemyColor, enemyPortrait);
    }

    private void TurnOrderText(IUiCanvas canvas, string value, float x, float y, float width, UiColor color)
    {
        canvas.Text(value, TurnOrderFontSize * Scale * controller.TextScale, Rect(x, y, width, 26), color, UiAlignment.Start, UiTextFlow.SingleLine);
    }
}
