using System.Diagnostics;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private BattleHudOpening? battleHudOpening;
    private bool battleHudOpeningAttempted;

    private void AdvanceBattleHudOpening(long updateStarted)
    {
        if (world is not { Battle: { NativeEntryReady: false, Outcome: BattleOutcome.Active } active, IsDiagnosticBattle: false, IsEffectComponentPreview: false }
            || debugBattle is not null || !ReferenceEquals(active, presentedBattle) || battleHud is not { } hud || uiCanvas is not { UseNativeFonts: false } canvas
            || active.Presentation?.UiState is not { VitalsOpening: true, Paused: false } presentation
            || fieldFaulted || gameMenus?.IsOpen == true || hud.CardSlotsOwnsInput || hud.SelectingTarget || Ff8TargetScan.VisibleActor(active.PreparedPresentation?.Scan) is not null
            || uiPreferences.BattleFps < 60)
        {
            CancelBattleHudOpening();
            return;
        }
        if (battleHudOpeningAttempted && battleHudOpening is null)
        {
            return;
        }
        // Keep the remaining part of the frame available for normal scene and HUD drawing.
        // Skip a busy update and step at most one known texture upload per presentation.
        if (Stopwatch.GetElapsedTime(updateStarted).TotalMilliseconds > 1000d / uiPreferences.BattleFps - 4.5)
        {
            return;
        }

        Rectangle bounds = GraphicsDevice.Viewport.Bounds;
        UiTheme theme = uiTheme;
        var context = new BattleHudOpeningContext(canvas, text, theme, new(0, 0, bounds.Width, bounds.Height), theme.FontFamily ?? text.FontFamily,
            hud.TextScale, theme is VectorUiTheme && hud.ShowBattleHpGauges, resourceHost?.Resources.CatalogGeneration ?? -1, EffectiveUiLanguage());
        if (battleHudOpening is { } opening)
        {
            if (context == opening.Context && opening.RowsMatch(hud.OpeningHud, presentation, active.NativeHostCallbacks))
            {
                if (opening.Advance())
                {
                    CancelBattleHudOpening();
                }
            }
            else
            {
                CancelBattleHudOpening();
            }
            return;
        }

        if (context.Bounds.IsEmpty || hud.OpeningHud.ReadOpeningParty(presentation, out int partyCount) is not { } rows)
        {
            return;
        }
        battleHudOpeningAttempted = true;
        battleHudOpening = new(context, partyCount, rows, hud.OpeningHud.ReadOpeningStatusBadges(rows), active.NativeHostCallbacks);
    }

    private void CancelBattleHudOpening()
    {
        battleHudOpening?.Dispose();
        battleHudOpening = null;
    }

    private readonly record struct BattleHudOpeningContext(MonoGameUiCanvas Canvas, SystemTextRenderer Text, UiTheme Theme, UiRect Bounds, string Family, float TextScale, bool ShowHpGauges, long CatalogGeneration, string Language);

    private sealed class BattleHudOpening : IDisposable
    {
        private readonly int partyCount;
        private readonly BattleHudElement.OpeningPartyMember[] rows;
        private readonly CancellationTokenSource cancellation = new();
        private readonly Task<BattleHudOpeningResources> prepared;
        private long? checkedCallback;
        private bool adoptedMeasurements;
        private int nextText;
        private int nextImage;

        public BattleHudOpening(BattleHudOpeningContext context, int partyCount, BattleHudElement.OpeningPartyMember[] rows, BattleHudElement.StatusBadge[][] badges, long? callback)
        {
            this.partyCount = partyCount;
            this.rows = rows;
            checkedCallback = callback;
            Context = context;
            var resident = context.Text.CaptureTextureKeys();
            CancellationToken token = cancellation.Token;
            prepared = Task.Run(() => BattleHudOpeningResources.Prepare(context.Bounds, context.Theme, context.Family, context.TextScale, context.ShowHpGauges, partyCount, rows, badges, resident, token), token);
        }

        public BattleHudOpeningContext Context { get; }

        public bool RowsMatch(BattleHudElement hud, BattlePresentationUiState presentation, long? callback)
        {
            if (checkedCallback == callback && !prepared.IsCompletedSuccessfully)
            {
                return true;
            }
            checkedCallback = callback;
            return hud.ReadOpeningParty(presentation, out int currentCount) is { } current && currentCount == partyCount && rows.AsSpan().SequenceEqual(current);
        }

        public bool Advance()
        {
            if (!prepared.IsCompleted)
            {
                return false;
            }
            BattleHudOpeningResources resources = prepared.GetAwaiter().GetResult();
            if (!adoptedMeasurements)
            {
                Context.Canvas.AdoptOpeningTextMetrics(resources);
                adoptedMeasurements = true;
                return false;
            }
            if (nextImage < resources.Images.Count)
            {
                Context.Canvas.PreloadBattleIcon(resources.Images[nextImage++]);
                return false;
            }
            if (nextText < resources.Textures.Count)
            {
                Context.Text.Preload(resources.Textures[nextText]!);
                resources.Textures[nextText++] = null;
                return false;
            }
            return true;
        }

        public void Dispose()
        {
            cancellation.Cancel();
            cancellation.Dispose();
        }
    }
}
