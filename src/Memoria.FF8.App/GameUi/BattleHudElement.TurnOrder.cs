using System.Collections.Immutable;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

/// <summary>FFX-style turn order list in a chosen corner, shown in Turn-Based mode. The Turn order setting hides it, or chooses names only or names with party, GF and mod-supplied enemy portraits.</summary>
internal sealed partial class BattleHudElement
{
    private const int TurnOrderCount = 8;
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
        if (controller.TurnOrderMode != BattleTurnOrderMode.Off)
        {
            turnOrderWindows.Add(layoutBounds);
        }
    }

    private void DrawTurnOrder(IUiCanvas canvas, UiTheme theme, BattleSession session)
    {
        if (controller.CommandMenuHidden || controller.TurnOrderMode == BattleTurnOrderMode.Off || session.Mode != BattleAtbMode.TurnBased || session.Outcome != BattleOutcome.Active)
        {
            return;
        }
        ImmutableArray<BattleTurnForecastEntry> turns = session.ForecastTurnOrder(TurnOrderCount);
        if (turns.IsEmpty)
        {
            return;
        }
        List<UiRect> windows = turnOrderWindows.Select(window => Rect(window.X, window.Y, window.Width, window.Height)).ToList();
        if (battleMessageBounds is { } message)
        {
            windows.Add(message);
        }
        UiRect? panel = null;
        int visibleCount = turns.Length;
        while (visibleCount > 0)
        {
            UiSize measured = BattleTurnOrderRenderer.Measure(theme, controller.TurnOrderPreset, controller.TurnOrderMode, visibleCount, controller.TextScale);
            panel = BattleTurnOrderLayout.Place(Bounds, new(measured.Width * Scale, measured.Height * Scale), controller.TurnOrderPosition, controller.TurnOrderX, controller.TurnOrderY, windows, Scale);
            if (panel is not null)
            {
                break;
            }
            visibleCount--;
        }
        if (panel is null)
        {
            return;
        }
        IReadOnlyDictionary<string, char> letters = BattleEnemyLetters.Assign(session.Combatants.Where(candidate => !candidate.IsPlayer).Select(candidate => (candidate.Id, controller.CombatantDisplayName(candidate))));
        IReadOnlySet<string> targeted = controller.TurnOrderTargetIds;
        BattleTurnOrderRow[] rows = new BattleTurnOrderRow[visibleCount];
        for (int index = 0; index < visibleCount; index++)
        {
            BattleTurnForecastEntry turn = turns[index];
            (string label, UiImageSource? portrait, bool guardianForce) = TurnOrderLabel(session, turn, letters);
            string fallback = letters.TryGetValue(turn.ActorId, out char letter) ? letter.ToString() : label.Length > 0 ? label[..1] : "?";
            rows[index] = new(label, turn.IsPlayer, guardianForce, portrait, fallback, turn.Kind == BattleTurnForecastKind.Turn && targeted.Contains(turn.ActorId));
        }
        BattleTurnOrderRenderer.Draw(canvas, theme, panel.Value, rows, controller.TurnOrderPreset, controller.TurnOrderMode, controller.TextScale, controller.SystemText("battle.hud.turn-order", "ORDER"));
    }

    private (string Label, UiImageSource? Portrait, bool GuardianForce) TurnOrderLabel(BattleSession session, BattleTurnForecastEntry turn, IReadOnlyDictionary<string, char> letters)
    {
        BattleCombatant? actor = session.Combatants.FirstOrDefault(candidate => candidate.Id == turn.ActorId);
        string name = actor is null ? turn.ActorId : controller.CombatantDisplayName(actor);
        if (turn.Kind == BattleTurnForecastKind.GuardianForce)
        {
            if (turn.GuardianForceId is int id)
            {
                UiImageSource? guardianPortrait = id is >= 0 and < 32 ? new UiImageSource(UiImageKind.GuardianForcePortrait, controller.GuardianPortrait(id)) : null;
                return (controller.GuardianForceDisplayName(id), guardianPortrait, true);
            }
            return (name, null, true);
        }
        if (actor is null)
        {
            return (name, null, false);
        }
        if (actor.IsPlayer && session.GetGuardianForm(actor.Id) is { } form)
        {
            return (session.ReadGuardianFormDisplayName(actor.Id) ?? controller.GuardianForceDisplayName(form.GuardianForceId), form.GuardianForceId is >= 0 and < 32 ? new UiImageSource(UiImageKind.GuardianForcePortrait, controller.GuardianPortrait(form.GuardianForceId)) : null, true);
        }
        if (actor.IsPlayer)
        {
            // Party members use their menu portrait (native character IDs 0-10).
            UiImageSource? partyPortrait = actor.ModelId is >= 0 and <= 10 ? new UiImageSource(UiImageKind.CharacterPortrait, actor.ModelId) : null;
            return (name, partyPortrait, false);
        }
        // Enemies sharing a name get A, B, C…; a portrait shows only when a mod supplies battle/portraits/c0mNNN.png.
        string label = letters.TryGetValue(actor.Id, out char letter) ? $"{name} {letter}" : name;
        UiImageSource? enemyPortrait = (controller.TurnOrderPreset == BattleTurnOrderPreset.Compact || controller.TurnOrderMode == BattleTurnOrderMode.Portraits) && controller.EnemyPortraitAvailable?.Invoke(actor.ModelId) == true ? new UiImageSource(UiImageKind.EnemyPortrait, actor.ModelId) : null;
        return (label, enemyPortrait, false);
    }

}
