using System.Globalization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

/// <summary>Procedural FF8-style command panels and party ATB gauges.</summary>
internal sealed partial class BattleHudElement : UiElement
{
    private readonly BattleHudController controller;
    private BattleHudLayout Layout => new(Bounds);
    private float Scale => Layout.Scale;
    private float Left => Layout.Left;
    private float CommandWidth { get; set; } = 194;
    private float CommandPanelY { get; set; } = 516;
    private float CommandContentY { get; set; } = 530;
    private float CommandPanelHeight { get; set; } = 132;
    private BattleHudTargetList targetList;
    private string[] drawnTargetIds = [];
    private (UiRect Bounds, float TextScale, BattleScanHintMode HintMode, bool SelectingScanTarget, bool SelectingScanTargets) drawnTargetLayout;
    private int? requestedTargetListStart;
    private string? lastDrawnTargetId;
    private UiRect targetHelpBounds;
    private BattleHudPartyList partyList;
    private string[] drawnPartyIds = [];
    private string? lastDrawnPartySelection;
    private (UiRect Bounds, float TextScale, bool ShowHpGauges) drawnPartyLayout;
    private bool drewPartyHpGauges;
    private int? requestedPartyStart;
    private bool drewExpandedParty;
    private UiRect? battleMessageBounds;
    private readonly List<string> values = [];
    private readonly List<bool> rightArrows = [];
    private string? captionCommand;
    private string commandCaption = string.Empty;
    private string scanCaption = string.Empty;
    private readonly BattleHudVitalText[] vitalText = new BattleHudVitalText[4];
    private float Top => Layout.Top;

    public BattleHudElement(BattleHudController controller)
    {
        this.controller = controller;
        Id = "battle-hud";
        Focusable = true;
    }

    private UiRect Rect(float x, float y, float width, float height)
    {
        return Layout.Rect(x, y, width, height);
    }

    private void Text(IUiCanvas canvas, UiTheme theme, string value, float x, float y, float width, float height, float size = 18, bool muted = false, UiColor? color = null)
    {
        canvas.Text(value, size * Scale * controller.TextScale, Rect(x, y, width, height), color ?? (muted ? theme.Muted : theme.Foreground));
    }

    private void ChoiceText(IUiCanvas canvas, UiTheme theme, string value, float x, float y, float width, float size, bool muted, UiColor? color = null)
    {
        canvas.Text(value, size * Scale * controller.TextScale, Rect(x, y, width, 26), color ?? (muted ? theme.Muted : theme.Foreground), UiAlignment.Start, UiTextFlow.SingleLine);
    }

    internal static UiColor LevelColor(NativeLimitLevelColor palette, double seconds)
    {
        int phase = (int)(seconds * 1000 % 600);
        int weight = Math.Min(phase, 600 - phase);
        byte Channel(int shift)
        {
            int start = (palette.Start >> shift) & 255;
            int end = ((palette.End ?? palette.Start) >> shift) & 255;
            return (byte)(start + (end - start) * weight / 300);
        }
        return new(Channel(16), Channel(8), Channel(0));
    }

    protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
    {
        controller.BeginPresentationDraw();
        try
        {
            DrawPresentation(canvas, theme);
            if (turnOrderPending)
            {
                // Drawn last, once the battle message, command and target windows of this frame are measured.
                DrawTurnOrder(canvas, theme, controller.Session);
            }
        }
        finally
        {
            controller.EndPresentationDraw();
        }
    }

    private void DrawCardSlots(IUiCanvas canvas, UiTheme theme)
    {
        if (controller.SlotsCards is { } cards && controller.Session.PendingSlotsDeal is { } deal)
        {
            SlotsCardView.Draw(canvas, theme, Bounds, cards, index => controller.SlotsCardLabel(deal.Candidates[index]), index => deal.Candidates[index].Repetitions, controller.TextScale, controller.SlotsNavigationHint, controller.SlotsConfirmHint);
        }
    }

    private void DrawPresentation(IUiCanvas canvas, UiTheme theme)
    {
        drewExpandedParty = false;
        battleMessageBounds = null;
        BeginTurnOrderFrame();
        drewPartyHpGauges = theme is VectorUiTheme && controller.ShowBattleHpGauges;
        if (controller.CardSlotsOwnsInput)
        {
            DrawCardSlots(canvas, theme);
            return;
        }
        BattleSession session = controller.Session;
        if (session.Outcome is BattleOutcome.Victory or BattleOutcome.Escaped)
        {
            DrawResults(canvas, theme);
            if (controller.ResultOpacity < 1)
            {
                canvas.Fill(Bounds, new UiColor(0, 0, 0, (byte)(255 * (1 - controller.ResultOpacity))));
            }
            return;
        }
        if (controller.NativeShotState is { } shot)
        {
            DrawNativeShot(canvas, theme, shot);
            return;
        }
        if (controller.NativeDuelState is { } duel)
        {
            DrawNativeDuel(canvas, theme, duel);
            return;
        }
        if (session.NativeRenzokukenGauge is { } renzokuken)
        {
            DrawNativeRenzokuken(canvas, theme, renzokuken);
            return;
        }
        if (session.NativeGuardianBoost is { Enabled: true } boost && controller.PresentationUi.GuardianBoostOwnsInput)
        {
            DrawNativeGuardianBoost(canvas, theme, boost);
        }
        if (controller.BattleMessageVisible && controller.BattleMessageDocument is { } battleMessage && session.Outcome == BattleOutcome.Active)
        {
            battleMessageBounds = TopMessagePopup.Draw(canvas, theme, battleMessage, Bounds, controller.PopupFontSize, controller.PopupFontFamily, controller.BattlePresentationSeconds);
        }
        turnOrderPending = true;
        BattleCombatant? selectedActor = controller.SelectedActor;
        bool canAttack = !controller.CommandMenuHidden && selectedActor is not null && session.Outcome == BattleOutcome.Active;
        bool targetsVisible = !controller.CommandMenuHidden && session.Outcome == BattleOutcome.Active && controller.SelectingTarget;
        IReadOnlyList<BattleCombatant> party = controller.Party;
        bool compactParty = party.Count >= 4;
        if (party.Count > 4 && !controller.CommandMenuHidden)
        {
            DrawExpandedParty(canvas, theme, party, selectedActor, canAttack);
        }
        if (canAttack && (controller.ShowingGuardianFormList || controller.ShowingDrawList || controller.ShowingMagicList))
        {
            DrawNativeParty(canvas, theme, party, compactParty, selectedActor, canAttack);
            DrawActionList(canvas, theme);
            return;
        }
        IReadOnlyList<string> choices = controller.SelectingTarget ? [] : controller.ChoiceLabels;
        string caption = CommandCaption(session);
        IReadOnlyList<BattleActionDefinition> actions = !controller.SelectingTarget && controller.SelectingAction && !controller.SelectingNativeSlots && !controller.SelectingGuardianFormAction && !controller.HasGuardianFormCommands ? controller.ActionChoices : [];
        values.Clear();
        bool hasValues = false;
        for (int i = 0; i < actions.Count; i++)
        {
            string value = controller.ChoiceValue(actions[i]);
            values.Add(value);
            hasValues |= value.Length > 0;
        }
        bool guardianHpColumn = hasValues && controller.SelectedCommand == BattleAbility.GuardianForce;
        rightArrows.Clear();
        bool limitArrow = choices.Count > actions.Count && !controller.ShowingScanCommandPage && !controller.SelectingAction && !controller.HasGuardianFormCommands && controller.NativeLimitAvailable;
        for (int index = 0; index < choices.Count; index++)
        {
            rightArrows.Add(index < actions.Count ? controller.CanOpenGuardianFormActions(actions[index]) : limitArrow && controller.Commands.ElementAtOrDefault(index) == BattleAbility.Attack);
        }
        float arrowWidth = rightArrows.Contains(true) ? 22 : 0;
        float fontSize = 20 * controller.TextScale;
        float valueWidth = 0;
        float maximumWidth = drewExpandedParty ? partyList.Panel.X - BattleHudLayout.CommandX - 12 : 440;
        string? revealingLimit = canAttack && !controller.ShowingScanCommandPage && !controller.SelectingAction && !controller.SelectingTarget && controller.LimitCommandReveal > 0 && controller.NativeLimitAvailable
            ? controller.CommandLabel(BattleAbility.LimitBreak)
            : null;
        string ordinaryFirstCommand = revealingLimit is null ? string.Empty : controller.OrdinaryFirstCommandLabel;
        string? slotsLabel = controller.NativeSlotsLabel;
        BattleLimitLevelChoice? level = controller.SelectedLimitLevel;
        string? levelCaption = controller.LimitLevelCaption(level);
        UiColor? levelColor = level?.Color is { } levelPalette ? LevelColor(levelPalette, controller.BattlePresentationSeconds) : null;
        if (actions.Count > 0)
        {
            float nameWidth = MeasureWidest(canvas, choices, fontSize, 4096);
            valueWidth = MeasureWidest(canvas, values, fontSize, 4096);
            if (guardianHpColumn)
            {
                valueWidth = Math.Max(valueWidth, canvas.MeasureText("9999", fontSize * Scale, 4096 * Scale).Width / Scale);
                float fit = Math.Min(1, Math.Min(24 / fontSize, (440 - 38 - arrowWidth) / Math.Max(1, nameWidth)));
                if (compactParty)
                {
                    float available = BattleHudLayout.PartyLeft - BattleHudLayout.CommandX - 38 - arrowWidth - 12;
                    fit = Math.Min(fit, available / Math.Max(1, nameWidth + valueWidth));
                }
                valueWidth *= fit;
                fontSize *= fit;
                CommandWidth = Math.Clamp(38 + arrowWidth + nameWidth * fit, 194, 440) + 12 + valueWidth;
            }
            else
            {
                float fixedWidth = 38 + arrowWidth + (valueWidth > 0 ? 12 : 0);
                float textWidth = nameWidth + valueWidth;
                float fit = Math.Min(1, Math.Min(24 / fontSize, (440 - fixedWidth) / Math.Max(1, textWidth)));
                fontSize *= fit;
                valueWidth *= fit;
                CommandWidth = Math.Clamp(fixedWidth + textWidth * fit, 194, 440);
            }
        }
        else
        {
            float nameWidth = 0;
            if (canAttack && !controller.ShowingDrawList && !controller.ShowingMagicList)
            {
                nameWidth = MeasureWidest(canvas, choices, fontSize, float.PositiveInfinity);
                nameWidth = Math.Max(nameWidth, MeasureCommand(canvas, revealingLimit, fontSize));
                nameWidth = Math.Max(nameWidth, MeasureCommand(canvas, ordinaryFirstCommand, fontSize));
                nameWidth = Math.Max(nameWidth, MeasureCommand(canvas, slotsLabel, fontSize));
            }
            CommandWidth = Math.Clamp(38 + arrowWidth + nameWidth, 194, Math.Clamp(maximumWidth, 194, 440));
        }
        if (drewExpandedParty)
        {
            float fit = Math.Min(1, Math.Max(0, maximumWidth - 38) / Math.Max(1, CommandWidth - 38));
            CommandWidth = Math.Min(CommandWidth, maximumWidth);
            fontSize *= fit;
            valueWidth *= fit;
        }
        if (levelCaption is not null)
        {
            CommandWidth = Math.Min(maximumWidth, Math.Max(CommandWidth, 38 + MeasureCommand(canvas, levelCaption, fontSize)));
        }
        int rows = controller.SelectingTarget ? controller.VisibleTargets.Count : choices.Count;
        float captionSize = UiTheme.DefaultCaptionFontSize * Scale * controller.TextScale;
        float captionContentHeight = Math.Max(theme.CaptionContentHeight(captionSize), captionSize * 0.75f) / Scale;
        float commandOffset = Math.Max(14, captionContentHeight) - 14;
        CommandPanelHeight = session.Outcome != BattleOutcome.Active ? 76 + commandOffset : BattleHudLayout.CommandPanel(CommandWidth, rows, captionContentHeight, controller.SelectingNativeSlots || levelCaption is not null ? 28 : 0).Height;
        CommandPanelY = Math.Min(516, 660 - CommandPanelHeight);
        CommandContentY = CommandPanelY + 14 + commandOffset;
        if (controller.SelectingNativeSlots || levelCaption is not null)
        {
            CommandContentY += 28;
        }
        if (canAttack && !controller.SelectingTarget || session.Outcome != BattleOutcome.Active)
        {
            theme.Panel(canvas, Rect(30, CommandPanelY, CommandWidth, CommandPanelHeight), caption, captionSize);
            AddTurnOrderWindow(new(30, CommandPanelY, CommandWidth, CommandPanelHeight));
        }
        if (session.Outcome != BattleOutcome.Active)
        {
            theme.Pointer(canvas, Left + 38 * Scale, Top + (CommandContentY + 10) * Scale, 12 * Scale);
            Text(canvas, theme, session.CanReturnToField ? controller.SystemText("battle.hud.continue", "Continue") : controller.SystemText("battle.hud.load-retry", "Load / Retry"), 60, CommandContentY + 2, 156, 30, 21);
        }
        else if (targetsVisible)
        {
            DrawNativeParty(canvas, theme, party, compactParty, selectedActor, canAttack);
            DrawTargets(canvas, theme);
        }
        else if (canAttack)
        {
            if (levelCaption is not null)
            {
                ChoiceText(canvas, theme, levelCaption, 60, CommandContentY - 28, CommandWidth - 38, fontSize / controller.TextScale, false, levelColor);
            }
            if (slotsLabel is not null)
            {
                ChoiceText(canvas, theme, slotsLabel, 60, CommandContentY - 28, CommandWidth - 38, 20, false);
            }
            int start = BattleHudLayout.CommandStart(controller.ChoiceIndex, choices.Count);
            for (int row = 0; row < BattleHudLayout.VisibleCommandRows && start + row < choices.Count; row++)
            {
                float y = CommandContentY + row * BattleHudLayout.CommandRowHeight;
                if (start + row == controller.ChoiceIndex)
                {
                    DrawBattleSelection(canvas, theme, Rect(BattleHudLayout.CommandX + 3, y, CommandWidth - 6, BattleHudLayout.CommandRowHeight));
                    Layout.DrawCommandPointer(canvas, theme, BattleHudLayout.CommandX, y);
                }
                bool unavailable = actions.Count > start + row && (!actions[start + row].Available || controller.SelectedCommand == BattleAbility.Magic && controller.SelectedActor is { } caster && !session.QuoteMagic(caster.Id, actions[start + row].Id).Allowed);
                if (controller.ShowingScanCommandPage)
                {
                    unavailable = !controller.ScanCommandAvailable;
                }
                else
                {
                    unavailable |= controller.IsCommandChoiceSealed(start + row);
                    unavailable |= !controller.SelectingAction && !controller.HasGuardianFormCommands && controller.Commands.ElementAtOrDefault(start + row) == BattleAbility.Draw && !controller.DrawAvailable;
                    unavailable |= !controller.SelectingAction && !controller.HasGuardianFormCommands && controller.Commands.ElementAtOrDefault(start + row) == BattleAbility.Magic && !controller.MagicAvailable;
                    unavailable |= !controller.SelectingAction && !controller.HasGuardianFormCommands && controller.Commands.ElementAtOrDefault(start + row) == BattleAbility.LimitBreak && !controller.NativeLimitAvailable;
                }
                float valueLeft = 30 + CommandWidth - 8 - valueWidth - (guardianHpColumn ? 0 : arrowWidth);
                float ownerLeft = valueLeft - (valueWidth > 0 ? 12 : 0) - (guardianHpColumn ? arrowWidth : 0);
                float labelWidth = Math.Max(0, ownerLeft - 60);
                if (start + row == 0 && revealingLimit is not null)
                {
                    DrawNativeLimitCommandRow(canvas, theme, revealingLimit, ordinaryFirstCommand, y, labelWidth, fontSize / controller.TextScale, unavailable);
                }
                else
                {
                    UiColor? color = controller.IsGuardianForceCommandChoiceBlocked(start + row) ? theme.ReadableAccent(new UiColor(255, 255, 0)) : null;
                    ChoiceText(canvas, theme, choices[start + row], 60, y, labelWidth, fontSize / controller.TextScale, unavailable, color);
                }
                if (rightArrows[start + row])
                {
                    // Native row flag4 uses icon6 and alternates CLUT offsets0/5 every two UI frames.
                    int phase = (int)(controller.BattlePresentationSeconds * controller.BattleCallbackRate);
                    int palette = (phase & 2) != 0 ? 0 : 5;
                    canvas.Image(new UiImageSource(UiImageKind.Icon, 6, palette), Rect(30 + CommandWidth - 24 - (guardianHpColumn ? 12 + valueWidth : 0), y + 1, 12, 24));
                }
                if (values.Count > start + row)
                {
                    float width = canvas.MeasureText(values[start + row], fontSize * Scale, 4096 * Scale).Width / Scale;
                    ChoiceText(canvas, theme, values[start + row], valueLeft + Math.Max(0, valueWidth - width), y, Math.Min(valueWidth, width), fontSize / controller.TextScale, unavailable, start + row == controller.ChoiceIndex ? levelColor : null);
                }
            }
        }

        if (!targetsVisible)
        {
            DrawNativeParty(canvas, theme, party, compactParty, selectedActor, canAttack);
        }
    }

    private string CommandCaption(BattleSession session)
    {
        if (session.Outcome != BattleOutcome.Active)
        {
            return controller.SystemText("battle.hud.result", "RESULT");
        }
        if (controller.SelectingTarget)
        {
            return controller.SystemText("battle.hud.target", "TARGET");
        }
        if (controller.SelectingGuardianFormAction)
        {
            return controller.SystemText("battle.hud.guardian-action", "GF ACTION");
        }
        if (controller.SelectingNativeSlots)
        {
            return controller.SystemText("battle.hud.slots", "SLOTS");
        }
        if (controller.SelectingAction)
        {
            return controller.CommandLabel(controller.SelectedCommand);
        }
        string command = controller.SystemText("battle.hud.command", "COMMAND");
        if (captionCommand != command)
        {
            captionCommand = command;
            commandCaption = $"<  {command}";
            scanCaption = $"{command}  >";
        }
        return controller.ShowingScanCommandPage ? scanCaption : commandCaption;
    }

    private float MeasureWidest(IUiCanvas canvas, IReadOnlyList<string> labels, float size, float width)
    {
        float widest = 0;
        for (int i = 0; i < labels.Count; i++)
        {
            widest = Math.Max(widest, MeasureCommand(canvas, labels[i], size, width));
        }
        return widest;
    }

    private float MeasureCommand(IUiCanvas canvas, string? label, float size, float width = float.PositiveInfinity)
    {
        return label is null ? 0 : canvas.MeasureText(label, size * Scale, width * Scale).Width / Scale;
    }

    private void DrawNativeParty(IUiCanvas canvas, UiTheme theme, IReadOnlyList<BattleCombatant> party, bool compactParty, BattleCombatant? selectedActor, bool canAttack)
    {
        if (party.Count <= 4)
        {
            AddTurnOrderWindow(new(500, 516, 448, 156));
            for (int index = 0; index < party.Count; index++)
            {
                BattleCombatant actor = party[index];
                if (VisiblePartyRow(actor, index, party.Count) is { } row)
                {
                    DrawPartyMember(canvas, theme, actor, row, compactParty, selectedActor, canAttack, ReadPartyMemberDisplay(actor), index);
                }
            }
        }
    }

    private void DrawPartyMember(IUiCanvas canvas, UiTheme theme, BattleCombatant actor, BattleHudPartyRow row, bool compactParty, BattleCombatant? selectedActor, bool canAttack, PartyMemberDisplay display, int index, UiRect expandedRow = default)
    {
        BattleSession session = controller.Session;
        BattleGuardianForceCast? cast = display.Cast;
        BattleGuardianFormState? form = display.Form;
        string label = display.Name;
        BattlePresentedVital presented = display.Vital;
        var (hp, gauge) = controller.ReadAnimatedVitals(actor, cast, form, presented);
        int maximumHp = presented.MaximumHitPoints;
        bool shownAlive = presented.HitPoints > 0;
        BattleVitalAppearance appearance = session.ReadVitalAppearance(actor.Id, cast?.Command.ActionId);
        UiColor nameColor = appearance.NameKnockedOut ? new(148, 148, 164) : new(238, 238, 238);
        UiColor hpColor = appearance.HitPointsKnockedOut ? new(255, 41, 24) : appearance.Critical ? new(255, 255, 123) : new(255, 255, 255);
        if (canAttack && selectedActor?.Id == actor.Id)
        {
            int phase = (int)(controller.BattlePresentationSeconds * controller.BattleCallbackRate % 16);
            int shade = ((phase < 8 ? phase : 15 - phase) + 2) << 4;
            // Native name/HP glyphs share a 16-frame triangle; 128 is neutral texture modulation.
            nameColor = BattleHudLayout.Modulate(nameColor, shade);
            hpColor = BattleHudLayout.Modulate(hpColor, shade);
        }
        BattleStatusPresentation statuses = display.Statuses;
        bool showTimer = form is { Phase: BattleGuardianFormPhase.Active };
        bool ready = cast is null && session.IsCommandReady(actor.Id);
        AtbVisualStatus gaugeStatus = (AtbVisualStatus)((statuses.Battle >> 1) & 7);
        UiRect atbBounds;
        UiRect hpBounds;
        if (expandedRow.IsEmpty)
        {
            if (vitalText[index].HitPoints != hp || vitalText[index].Maximum != maximumHp || vitalText[index].CurrentText is null)
            {
                vitalText[index] = new(hp, maximumHp);
            }
            (atbBounds, hpBounds) = DrawPartyVitals(canvas, theme, Layout, row, compactParty, drewPartyHpGauges, controller.TextScale, label, vitalText[index], nameColor, hpColor);
        }
        else
        {
            (atbBounds, hpBounds) = DrawExpandedVitals(canvas, theme, expandedRow, label, hp, maximumHp, nameColor, hpColor);
        }
        // The ATB gauges setting can hide the party gauge; a charging GF gauge stays visible because Boost timing reads it.
        bool hideAtb = controller.AtbGaugeMode == BattleAtbGaugeMode.Off || controller.AtbGaugeMode == BattleAtbGaugeMode.HiddenInTurnBased && session.Mode == BattleAtbMode.TurnBased;
        if (cast is not null || !hideAtb)
        {
            DrawGauge(canvas, atbBounds, gauge, ready, shownAlive, cast is not null, gaugeStatus);
        }
        if (actor.Gauge is { } special)
        {
            UiRect bar = new(atbBounds.X, atbBounds.Y + atbBounds.Height - 2, atbBounds.Width, 2);
            canvas.Fill(bar, new UiColor(28, 24, 38));
            canvas.Fill(bar with { Width = bar.Width * special.Value / byte.MaxValue }, special.Active ? new UiColor(255, 195, 86) : new UiColor(190, 122, 240));
        }
        if (drewPartyHpGauges && theme is VectorUiTheme vector)
        {
            DrawHpGauge(canvas, vector, hpBounds, actor, cast, form, presented, hp);
        }
        if (expandedRow.IsEmpty)
        {
            DrawPartyStatuses(canvas, theme, Layout, row, compactParty, showTimer, controller.BattlePresentationSeconds, ReadStatusBadges(statuses));
        }
        else
        {
            DrawStatuses(canvas, theme, statuses, expandedRow.X + 8, row.Top + row.StatusOffset, expandedRow.Width - (showTimer ? 68 : 16), row.StatusTextScale);
        }
        if (showTimer)
        {
            string timer = controller.FormatSystemText("battle.hud.remaining-seconds", "{0}s", controller.GuardianFormSeconds(form!.RemainingTicks));
            if (!expandedRow.IsEmpty)
            {
                canvas.AlignedText(timer, 11 * row.StatusTextScale * Scale, Rect(expandedRow.Right - 60, row.Top + row.StatusOffset, 52, row.Height - row.StatusOffset), theme.Foreground, UiAlignment.End);
            }
            else if (compactParty)
            {
                canvas.Text(timer, 11 * row.StatusTextScale * Scale, Rect(906, row.Top + row.StatusOffset, 28, row.Height - row.StatusOffset), theme.Foreground);
            }
            else
            {
                Text(canvas, theme, timer, 906, row.Top - 5, 42, 18, 12);
            }
        }
    }

    internal static (UiRect Atb, UiRect Hp) DrawPartyVitals(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, BattleHudPartyRow row, bool compactParty, bool showHpGauges, float textScale, string name, BattleHudVitalText hp, UiColor nameColor, UiColor hpColor)
    {
        float? compactHeight = compactParty ? row.VitalHeight : null;
        BattleHudVitalColumns? columns = showHpGauges ? layout.MeasureHpGaugeColumns(canvas, textScale, compactHeight, hp.Maximum) : null;
        UiRect hpBounds = layout.PartyHpGauge(row, columns);
        UiRect atbBounds = columns is { } measured
            ? layout.CenterAtbOnHp(canvas, layout.AtbGauge(row.Top), hpBounds, row.Top, row.VitalHeight, measured.FontSize)
            : layout.PartyAtbGauge(canvas, theme, row, textScale, compactParty);
        float? nameCenterY = showHpGauges ? atbBounds.Y + atbBounds.Height / 2 : null;
        layout.DrawVitals(canvas, name, hp, row.Top, textScale, nameColor, hpColor, compactHeight: compactHeight, columns: columns, nameCenterY: nameCenterY);
        return (atbBounds, hpBounds);
    }

    internal static void DrawPartyStatuses(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, BattleHudPartyRow row, bool compactParty, bool showTimer, double seconds, ReadOnlySpan<StatusBadge> badges)
    {
        if (compactParty)
        {
            canvas.PushClip(layout.Rect(520, row.Top + row.StatusOffset, 414, row.Height - row.StatusOffset));
        }
        DrawStatusBadges(canvas, theme, layout, row.StatusTextScale, seconds, badges, 520, row.Top + row.StatusOffset, compactParty && showTimer ? 382 : 414);
        if (compactParty)
        {
            canvas.PopClip();
        }
    }

    private void DrawHpGauge(IUiCanvas canvas, VectorUiTheme theme, UiRect bounds, BattleCombatant actor, BattleGuardianForceCast? cast, BattleGuardianFormState? form, BattlePresentedVital vital, int hp)
    {
        float ratio = vital.MaximumHitPoints > 0 ? Math.Clamp(hp / (float)vital.MaximumHitPoints, 0, 1) : 0;
        DrawHpGauge(canvas, theme, bounds, ratio, controller.ReadHpChangeFeedback(actor, cast, form, vital));
    }

    internal static void DrawHpGauge(IUiCanvas canvas, VectorUiTheme theme, UiRect bounds, float ratio, (float FromRatio, float ToRatio, float Strength, bool Healing) change)
    {
        float fromRatio = ratio;
        float toRatio = ratio;
        UiColor changeColor = default;
        if (change.Strength > 0)
        {
            fromRatio = change.FromRatio;
            toRatio = change.ToRatio;
            byte alpha = (byte)MathF.Round(Math.Clamp(change.Strength, 0, 1) * 224);
            changeColor = change.Healing ? new(80, 240, 118, alpha) : new(255, 88, 85, alpha);
        }
        theme.ThinProgress(canvas, bounds, ratio, fromRatio, toRatio, changeColor);
    }

    private readonly record struct PartyMemberDisplay(BattleGuardianForceCast? Cast, BattleGuardianFormState? Form, string Name, BattlePresentedVital Vital, BattleStatusPresentation Statuses);

    internal readonly record struct OpeningPartyMember(int Index, string Id, string Name, int HitPoints, int MaximumHitPoints, BattleStatusPresentation Statuses);

    internal OpeningPartyMember[]? ReadOpeningParty(BattlePresentationUiState presentation, out int partyCount)
    {
        IReadOnlyList<BattleCombatant> party = controller.Party;
        partyCount = party.Count;
        if (partyCount is 0 or > 4 || controller.Session.GuardianForceCasts.Count != 0)
        {
            return null;
        }
        List<OpeningPartyMember> rows = new(partyCount);
        for (int index = 0; index < party.Count; index++)
        {
            BattleCombatant actor = party[index];
            if (!presentation.AllowsOpeningVitalsRow(actor.Id))
            {
                continue;
            }
            if (controller.Session.GetGuardianForm(actor.Id) is not null)
            {
                return null;
            }
            BattlePresentedVital vital = controller.Session.ReadDisplayedVital(actor.Id);
            string name = controller.Session.ReadGuardianFormDisplayName(actor.Id) ?? actor.Name;
            rows.Add(new(index, actor.Id, name, vital.HitPoints, vital.MaximumHitPoints, controller.Session.ReadStatusPresentation(actor.Id)));
        }
        return rows.Count == 0 ? null : rows.ToArray();
    }

    internal StatusBadge[][] ReadOpeningStatusBadges(OpeningPartyMember[] rows)
    {
        StatusBadge[][] badges = new StatusBadge[rows.Length][];
        for (int index = 0; index < rows.Length; index++)
        {
            badges[index] = ReadStatusBadges(rows[index].Statuses).ToArray();
        }
        return badges;
    }

    private PartyMemberDisplay ReadPartyMemberDisplay(BattleCombatant actor)
    {
        BattleSession session = controller.Session;
        BattleGuardianForceCast? cast = session.GetGuardianForceCast(actor.Id);
        BattleGuardianFormState? form = session.GetGuardianForm(actor.Id);
        int? guardian = cast?.Command.ActionId ?? form?.GuardianForceId;
        string name = guardian is int id ? session.ReadGuardianFormDisplayName(actor.Id) ?? controller.GuardianForceDisplayName(id) : actor.Name;
        return new(cast, form, name, session.ReadDisplayedVital(actor.Id, cast?.Command.ActionId), session.ReadStatusPresentation(actor.Id));
    }

    private void DrawExpandedParty(IUiCanvas canvas, UiTheme theme, IReadOnlyList<BattleCombatant> party, BattleCombatant? selectedActor, bool canAttack)
    {
        string[] ids = party.Select(actor => actor.Id).ToArray();
        bool sameParty = drawnPartyIds.SequenceEqual(ids);
        string? selectedId = selectedActor?.Id;
        var layout = (Bounds, controller.TextScale, drewPartyHpGauges);
        bool sameLayout = drawnPartyLayout == layout;
        int selectedIndex = sameParty && sameLayout && lastDrawnPartySelection == selectedId ? -1 : Array.IndexOf(ids, selectedId);
        PartyMemberDisplay[] displays = party.Select(ReadPartyMemberDisplay).ToArray();
        BattleHudPartyContent[] content = displays.Select(display => new BattleHudPartyContent(display.Name, display.Vital.HitPoints.ToString(CultureInfo.InvariantCulture), display.Vital.MaximumHitPoints.ToString(CultureInfo.InvariantCulture), MeasureStatusWidth(canvas, Scale, ReadStatusBadges(display.Statuses), controller.TextScale))).ToArray();
        partyList = BattleHudPartyList.Measure(canvas, Layout, content, controller.TextScale, sameParty ? requestedPartyStart ?? partyList.StartRow : 0, selectedIndex, drewPartyHpGauges);
        requestedPartyStart = null;
        lastDrawnPartySelection = selectedId;
        drawnPartyIds = ids;
        drawnPartyLayout = layout;
        drewExpandedParty = true;
        AddTurnOrderWindow(partyList.Panel);

        foreach (int index in partyList.VisibleIndices())
        {
            UiRect bounds = partyList.Row(index);
            BattleHudPartyRow row = new(bounds.Y, bounds.Height, partyList.VitalHeight, partyList.VitalHeight, controller.TextScale, 5);
            DrawPartyMember(canvas, theme, party[index], row, true, selectedActor, canAttack, displays[index], index, bounds);
        }
        if (partyList.Scrolls)
        {
            UiRect previous = partyList.PreviousPage;
            UiRect next = partyList.NextPage;
            canvas.AlignedText("▲", 16 * Scale, ScaleRect(previous), partyList.StartRow == 0 ? theme.Muted : theme.Foreground, UiAlignment.Center);
            canvas.AlignedText("▼", 16 * Scale, ScaleRect(next), partyList.EndRow >= partyList.Rows ? theme.Muted : theme.Foreground, UiAlignment.Center);
            string range = controller.FormatSystemText("battle.hud.party-range", "{0}–{1} / {2}", partyList.StartRow + 1, partyList.EndRow, partyList.Rows);
            canvas.AlignedText(range, 16 * Scale, Rect(previous.Right, previous.Y, next.X - previous.Right, previous.Height), theme.Foreground, UiAlignment.Center);
        }
    }

    private (UiRect Atb, UiRect Hp) DrawExpandedVitals(IUiCanvas canvas, UiTheme theme, UiRect row, string name, int hp, int maximumHp, UiColor nameColor, UiColor hpColor)
    {
        float height = partyList.VitalLineHeight;
        float font = partyList.FontSize * Scale;
        float hpFont = font;
        float gaugeWidth = partyList.GaugeWidth;
        float gaugeX = row.Right - 8 - gaugeWidth;
        float hpRight = partyList.StackedVitals ? row.Right - 8 : gaugeX - 10;
        const float minimumSeparatorWidth = 14;
        const float nameGap = 6;
        float separatorWidth = minimumSeparatorWidth;
        float hpHeight = height;
        string current = hp.ToString(CultureInfo.InvariantCulture);
        string maximum = maximumHp.ToString(CultureInfo.InvariantCulture);
        float currentWidth;
        float maximumWidth;
        if (drewPartyHpGauges)
        {
            float digitsWidth = BattleHudLayout.MeasureHpDigitsWidth(canvas, font, maximum.Length) / Scale;
            float slashWidth = canvas.MeasureText("/", font, float.PositiveInfinity).Width / Scale;
            float nameWidth = Math.Min(canvas.MeasureText(name, font, float.PositiveInfinity).Width / Scale, 2 * partyList.FontSize);
            float availableWidth = hpRight - (row.X + 8) - nameGap - 4;
            float textWidth = 2 * digitsWidth * 1.05f + nameWidth;
            if (textWidth + Math.Max(minimumSeparatorWidth, slashWidth + 4) > availableWidth)
            {
                hpFont *= Math.Min((availableWidth - minimumSeparatorWidth) / textWidth, (availableWidth - 4) / (textWidth + slashWidth));
                digitsWidth = BattleHudLayout.MeasureHpDigitsWidth(canvas, hpFont, maximum.Length) / Scale;
                slashWidth = canvas.MeasureText("/", hpFont, float.PositiveInfinity).Width / Scale;
                hpHeight = Math.Min(height, canvas.MeasureText("Mg", hpFont, float.PositiveInfinity).Height / Scale + 2);
            }
            separatorWidth = Math.Max(minimumSeparatorWidth, slashWidth + 4);
            currentWidth = maximumWidth = digitsWidth * 1.05f + 2;
        }
        else
        {
            currentWidth = canvas.MeasureText(current, hpFont, float.PositiveInfinity).Width / Scale * 1.05f + 2;
            maximumWidth = canvas.MeasureText(maximum, hpFont, float.PositiveInfinity).Width / Scale * 1.05f + 2;
        }
        float availableRowWidth = Math.Max(0, hpRight - row.X - 8);
        float reservedNameWidth = partyList.StackedVitals ? 0 : Math.Min(availableRowWidth / 3, nameGap + Math.Min(canvas.MeasureText(name, font, float.PositiveInfinity).Width / Scale, 2 * partyList.FontSize));
        float numericWidth = currentWidth + separatorWidth + maximumWidth;
        float availableNumericWidth = availableRowWidth - reservedNameWidth;
        if (numericWidth > availableNumericWidth)
        {
            float fit = availableNumericWidth / numericWidth;
            currentWidth *= fit;
            maximumWidth *= fit;
            separatorWidth *= fit;
            hpFont *= fit;
        }
        float maximumX = hpRight - maximumWidth;
        float separatorX = maximumX - separatorWidth;
        float currentX = separatorX - currentWidth;
        float textRight = partyList.StackedVitals ? gaugeX : currentX;
        float nameFont = partyList.StackedVitals ? font : hpFont;
        float vitalY = partyList.StackedVitals ? row.Y + height : row.Y;
        float hpLeft = Math.Max(row.X + 8, currentX);
        UiRect hpBounds = Layout.HpGauge(hpLeft, vitalY + hpHeight, hpRight - hpLeft);
        UiRect atbBounds = drewPartyHpGauges
            ? Layout.CenterAtbOnHp(canvas, Rect(gaugeX, vitalY, gaugeWidth, 12), hpBounds, vitalY, hpHeight, hpFont)
            : Rect(gaugeX, row.Y + Layout.VitalsGaugeOffset(canvas, theme, height, nameFont, (height - 12) / 2), gaugeWidth, 12);
        UiRect nameBounds = Rect(row.X + 8, row.Y, Math.Max(0, textRight - row.X - 8 - nameGap), height);
        string label = FitLabel(canvas, name, nameFont, nameBounds.Width);
        if (drewPartyHpGauges)
        {
            nameBounds = BattleHudLayout.CenterName(canvas, label, nameFont, nameBounds, atbBounds.Y + atbBounds.Height / 2);
        }
        canvas.Text(label, nameFont, nameBounds, nameColor, UiAlignment.Start, UiTextFlow.SingleLine);

        UiRect currentBounds = Rect(currentX, vitalY, currentWidth, hpHeight);
        BattleHudLayout.DrawVitalNumber(canvas, current, hpFont, currentBounds, hpColor, drewPartyHpGauges ? UiAlignment.End : UiAlignment.Start);
        BattleHudLayout.DrawVitalNumber(canvas, "/", hpFont, Rect(separatorX, vitalY, separatorWidth, hpHeight), new UiColor(255, 255, 255), UiAlignment.Center);
        BattleHudLayout.DrawVitalNumber(canvas, maximum, hpFont, Rect(maximumX, vitalY, maximumWidth, hpHeight), new UiColor(255, 255, 255));
        return (atbBounds, hpBounds);
    }

    private static string FitLabel(IUiCanvas canvas, string name, float font, float width)
    {
        if (canvas.MeasureText(name, font, float.PositiveInfinity).Width <= width)
        {
            return name;
        }
        int[] characters = StringInfo.ParseCombiningCharacters(name);
        for (int index = characters.Length - 1; index > 0; index--)
        {
            string shortened = name[..characters[index]] + "…";
            if (canvas.MeasureText(shortened, font, float.PositiveInfinity).Width <= width)
            {
                return shortened;
            }
        }
        return "…";
    }

    private UiRect ScaleRect(UiRect rectangle) => Rect(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height);

    private BattleHudPartyRow? VisiblePartyRow(BattleCombatant actor, int index, int count)
    {
        BattlePresentationUiState presentation = controller.PresentationUi;
        return !controller.CommandMenuHidden && presentation.VitalsVisible && presentation.AllowsVitalsRow(actor.Id)
            ? BattleHudLayout.PartyRow(index, count, controller.TextScale, drewPartyHpGauges)
            : null;
    }

    private void DrawTargets(IUiCanvas canvas, UiTheme theme)
    {
        IReadOnlyList<BattleCombatant> targets = controller.VisibleTargets;
        bool group = controller.SelectingTargetGroup;
        string? selectedTargetId = controller.SelectedTarget?.Id;
        DrawTargetModelPointers(canvas, theme, targets, group, selectedTargetId);
        string action = controller.SelectingScanTargets ? controller.ScanCommandLabel : controller.TargetActionCaption;
        string help = controller.SelectingScanTargets ? controller.SystemText("battle.hud.scan.targets-help", "Review known data or cast Scan.") : controller.CanConfirmMagicTargets ? controller.MagicConfirmCaption : controller.GroupMagicHint ?? (group ? controller.TargetGroupDescription : controller.PhysicalOverrideCaption);
        bool expanded = targets.Count > 4;
        float maximumWidth = expanded ? Layout.ViewportRight - 54 - 26 : 442;
        float actionFont = 20 * Scale * controller.TextScale;
        float helpFont = 15 * Scale * controller.TextScale;
        float helpPanelWidth = 440;
        if (expanded)
        {
            float naturalWidth = Math.Max(canvas.MeasureText(action, actionFont, float.PositiveInfinity).Width, canvas.MeasureText(help, helpFont, float.PositiveInfinity).Width) / Scale;
            helpPanelWidth = Math.Clamp(naturalWidth + 28, 440, maximumWidth);
        }
        float measuredWidth = expanded ? (helpPanelWidth - 28) * Scale : float.PositiveInfinity;
        float actionHeight = canvas.MeasureText(expanded ? action : "Mg", actionFont, measuredWidth).Height / Scale;
        float helpHeight = string.IsNullOrEmpty(help) ? 0 : canvas.MeasureText(expanded ? help : "Mg", helpFont, measuredWidth).Height / Scale + 4;
        float helpPanelHeight = 14 + actionHeight + helpHeight;
        float helpGap = Math.Max(18, UiTheme.DefaultCaptionFontSize * controller.TextScale * 0.75f + 8);
        string[] ids = targets.Select(actor => actor.Id).ToArray();
        string[] names = targets.Select(controller.CombatantDisplayName).ToArray();
        BattleTargetResistanceRow[]? hintRows = MeasureResistanceRows(canvas, targets);
        bool selectingScanTarget = controller.SelectingScanTarget;
        bool showScanStatus = selectingScanTarget && targets.Any(actor => !actor.IsPlayer);
        float scanMarkerSize = Math.Min(16 * controller.TextScale, 24);
        float scanMarkerWidth = showScanStatus ? scanMarkerSize + 4 : 0;
        bool sameTargets = drawnTargetIds.SequenceEqual(ids);
        int previousStart = sameTargets ? requestedTargetListStart ?? targetList.StartRow : 0;
        bool revealSelection = !group || !sameTargets || requestedTargetListStart is null && lastDrawnTargetId != selectedTargetId;
        targetList = Layout.MeasureTargetList(canvas, theme, names, controller.TextScale, helpPanelHeight + helpGap, maximumWidth, previousStart, revealSelection ? Array.IndexOf(ids, selectedTargetId) : -1, hintRows, scanMarkerWidth, singleColumn: controller.SelectingScanTargets);
        requestedTargetListStart = null;
        lastDrawnTargetId = selectedTargetId;
        drawnTargetIds = ids;
        drawnTargetLayout = (Bounds, controller.TextScale, controller.ScanHintMode, selectingScanTarget, controller.SelectingScanTargets);
        UiRect panel = targetList.Panel;
        float captionSize = UiTheme.DefaultCaptionFontSize * Scale * controller.TextScale;
        string caption = controller.CanChangeTargetSide ? controller.SelectedTarget?.IsPlayer == true ? controller.SystemText("battle.hud.target-allies", "TARGET  < ALLIES >") : controller.SystemText("battle.hud.target-enemies", "TARGET  < ENEMIES >") : controller.SystemText("battle.hud.target", "TARGET");
        theme.Panel(canvas, Rect(panel.X, panel.Y, panel.Width, panel.Height), caption, captionSize);
        foreach (int index in targetList.VisibleIndices())
        {
            BattleCombatant actor = targets[index];
            bool unavailable = controller.IsTargetUnavailable(actor);
            UiRect row = targetList.Cell(index);
            bool measured = targetList.Expanded;
            float statusOffset = measured ? row.Height - targetList.StatusHeight : BattleHudLayout.CompactTargetStatusOffset;
            BattleTargetResistanceRow hints = hintRows?[index] ?? default;
            float nameX = row.X + 30 + scanMarkerWidth;
            float textWidth = hints.BadgeX > 0 ? hints.BadgeX - BattleTargetResistanceRow.Gap : row.Width - 42 - scanMarkerWidth;
            UiRect text = Rect(nameX, row.Y, textWidth, measured ? statusOffset : row.Height);
            if (group || selectedTargetId == actor.Id)
            {
                DrawBattleSelection(canvas, theme, Rect(row.X + 2, row.Y, row.Width - 4, row.Height));
                if (targetList.Expanded)
                {
                    Layout.DrawCommandPointer(canvas, theme, row.X, row.Y);
                }
                else
                {
                    theme.Pointer(canvas, Left + (row.X - 48) * Scale, Top + (row.Y + 5) * Scale, 24 * Scale);
                }
            }
            if (showScanStatus && !actor.IsPlayer)
            {
                DrawScanMarker(canvas, theme, actor, Rect(row.X + 30, row.Y, scanMarkerSize, Math.Min(statusOffset, 24 * controller.TextScale)), scanMarkerSize * Scale, unavailable ? theme.Muted : theme.ReadableAccent(new(255, 200, 87)));
            }
            canvas.PushClip(text);
            try
            {
                float font = 24 * Scale * controller.TextScale;
                UiTextFlow flow = measured ? UiTextFlow.Wrap : UiTextFlow.SingleLine;
                if (hints.BadgeX > 0 && (!measured || canvas.MeasureText(names[index], font, text.Width).Height > text.Height))
                {
                    float nameWidth = canvas.MeasureText(names[index], font, float.PositiveInfinity).Width;
                    font *= Math.Min(1, text.Width / Math.Max(1, nameWidth));
                    flow = UiTextFlow.SingleLine;
                }
                canvas.Text(names[index], font, text, unavailable ? theme.Muted : theme.Foreground, UiAlignment.Start, flow);
            }
            finally
            {
                canvas.PopClip();
            }
            if (hints.BadgeX > 0 && hints.Badges is { Count: > 0 } badges)
            {
                DrawResistanceBadges(canvas, theme, Scale, hints.Grid, badges, Rect(nameX + hints.BadgeX, row.Y, hints.Grid.Width, hints.Grid.Height));
            }
            if (measured)
            {
                canvas.PushClip(Rect(row.X, row.Y, row.Width, row.Height));
            }
            try
            {
                DrawStatuses(canvas, theme, controller.Session.ReadStatusPresentation(actor.Id), row.X + 30, row.Y + statusOffset, row.Width - 42);
            }
            finally
            {
                if (measured)
                {
                    canvas.PopClip();
                }
            }
        }
        if (targetList.Scrolls)
        {
            UiRect previous = targetList.PreviousPage;
            UiRect next = targetList.NextPage;
            Text(canvas, theme, "▲", previous.X + 8, previous.Y, previous.Width - 8, previous.Height, 16, targetList.StartRow == 0);
            Text(canvas, theme, "▼", next.X + 8, next.Y, next.Width - 8, next.Height, 16, targetList.EndRow >= targetList.ContentRows);
            string range = controller.FormatSystemText("battle.hud.target-range", "{0}–{1} / {2}", targetList.StartRow + 1, targetList.EndRow, targetList.ContentRows);
            canvas.AlignedText(range, 16 * Scale, Rect(previous.Right, previous.Y, next.X - previous.Right, previous.Height), theme.Foreground, UiAlignment.Center);
        }
        float helpY = panel.Y - helpGap - helpPanelHeight;
        if (expanded)
        {
            helpPanelWidth = Math.Max(helpPanelWidth, panel.Width);
        }
        targetHelpBounds = Rect(54, helpY, helpPanelWidth, helpPanelHeight);
        theme.Panel(canvas, targetHelpBounds);
        AddTurnOrderWindow(new(54, helpY, helpPanelWidth, helpPanelHeight));
        AddTurnOrderWindow(panel);
        Text(canvas, theme, action, 68, helpY + 7, helpPanelWidth - 28, actionHeight, 20);
        Text(canvas, theme, help, 68, helpY + 7 + actionHeight + 4, helpPanelWidth - 28, helpHeight, 15, true);
    }

    private static void DrawBattleSelection(IUiCanvas canvas, UiTheme theme, UiRect bounds)
    {
        if (theme is not VectorUiTheme)
        {
            theme.Selection(canvas, bounds);
        }
    }

    private void DrawTargetModelPointers(IUiCanvas canvas, UiTheme theme, IReadOnlyList<BattleCombatant> targets, bool group, string? selectedTargetId)
    {
        foreach (BattleCombatant target in targets)
        {
            if (!target.IsActive || target.Hidden || !group && selectedTargetId != target.Id)
            {
                continue;
            }
            DrawModelPointer(canvas, theme, Bounds, Scale, controller.TargetModelBounds?.Invoke(target.Id));
        }
    }

    internal static void DrawModelPointer(IUiCanvas canvas, UiTheme theme, UiRect viewport, float scale, UiRect? modelBounds)
    {
        if (modelBounds is not { IsEmpty: false } model || model.Right <= viewport.X || model.X >= viewport.Right || model.Bottom <= viewport.Y || model.Y >= viewport.Bottom)
        {
            return;
        }
        float size = 24 * scale;
        float width = size * 1.5f;
        float x = Math.Clamp(model.X - width - 4 * scale, viewport.X, Math.Max(viewport.X, viewport.Right - width));
        float y = Math.Clamp(model.Y + model.Height * 0.35f - size / 2, viewport.Y, Math.Max(viewport.Y, viewport.Bottom - size));
        theme.Pointer(canvas, x, y, size);
    }

    internal static void DrawGauge(IUiCanvas canvas, UiRect bounds, float ratio, bool ready, bool alive, bool summoning, AtbVisualStatus statuses)
    {
        canvas.Fill(bounds, new UiColor(22, 22, 27));
        UiRect inner = bounds.Inset(2);
        UiRect fill = new(inner.X, inner.Y, inner.Width * Math.Clamp(ratio, 0, 1), inner.Height);
        if (!alive || summoning)
        {
            canvas.Fill(fill, !alive ? new UiColor(75, 75, 80) : new UiColor(64, 128, 255));
            return;
        }
        (UiColor left, UiColor right) = AtbStatusColors(statuses, ready);
        const int bands = 16;
        for (int index = 0; index < bands; index++)
        {
            float amount = index / (float)(bands - 1);
            UiColor color = new((byte)(left.R + (right.R - left.R) * amount), (byte)(left.G + (right.G - left.G) * amount), (byte)(left.B + (right.B - left.B) * amount));
            float x = fill.X + fill.Width * index / bands;
            float next = fill.X + fill.Width * (index + 1) / bands;
            canvas.Fill(new UiRect(x, fill.Y, next - x, fill.Height), color);
        }
    }

    public override bool Key(UiKey key)
    {
        if (key is UiKey.PageUp or UiKey.PageDown && controller.SelectingTarget && targetList.Scrolls && TargetListIsCurrent())
        {
            ScrollTargetPage(key == UiKey.PageUp ? -1 : 1);
            return true;
        }
        MenuInput? input = key switch
        {
            UiKey.Up => MenuInput.Up,
            UiKey.Down => MenuInput.Down,
            UiKey.Left => MenuInput.Left,
            UiKey.Right => MenuInput.Right,
            UiKey.Confirm => MenuInput.Confirm,
            _ => null
        };
        if (input is null)
        {
            return false;
        }
        controller.Navigate(input.Value);
        return true;
    }

    private bool TargetContains(UiRect bounds, float x, float y)
    {
        return Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height).Contains(x, y);
    }

    private void PointAtTarget(float x, float y, bool confirm)
    {
        if (!TargetListIsCurrent())
        {
            return;
        }
        int index = targetList.HitIndex(Layout, x, y);
        if (index >= 0 && index < drawnTargetIds.Length)
        {
            controller.SelectTarget(drawnTargetIds[index], confirm);
        }
    }

    private bool ClickTargetPage(float x, float y)
    {
        if (!targetList.Scrolls || !TargetListIsCurrent())
        {
            return false;
        }
        if (TargetContains(targetList.PreviousPage, x, y))
        {
            ScrollTargetPage(-1);
            return true;
        }
        if (TargetContains(targetList.NextPage, x, y))
        {
            ScrollTargetPage(1);
            return true;
        }
        return false;
    }

    private bool TargetListIsCurrent()
    {
        return drawnTargetLayout == (Bounds, controller.TextScale, controller.ScanHintMode, controller.SelectingScanTarget, controller.SelectingScanTargets) && drawnTargetIds.SequenceEqual(controller.VisibleTargets.Select(target => target.Id));
    }

    private void ScrollTargetPage(int direction)
    {
        int row = Math.Clamp(targetList.StartRow + direction * targetList.VisibleRows, 0, targetList.ContentRows - targetList.VisibleRows);
        if (row == targetList.StartRow)
        {
            return;
        }
        requestedTargetListStart = row;
        if (!controller.SelectingTargetGroup)
        {
            int selected = Array.IndexOf(drawnTargetIds, controller.SelectedTarget?.Id);
            int column = targetList.Grid.GetCell(selected).Column;
            while (column > 0 && targetList.Grid.ColumnRows(column) <= row)
            {
                column--;
            }
            int index = targetList.Grid.GetIndex(column, row);
            if (index >= 0)
            {
                controller.SelectTarget(drawnTargetIds[index], false);
            }
        }
    }

    public override void PointerHover(float x, float y)
    {
        if (controller.CardSlotsOwnsInput)
        {
            controller.SlotsPointer(x, y, Bounds, false);
            return;
        }
        if (!controller.CommandMenuHidden && controller.ShowingDrawList)
        {
            HoverDrawList(x, y);
            return;
        }
        if (!controller.CommandMenuHidden && controller.ShowingGuardianFormList)
        {
            controller.HoverGuardianFormChoice(DrawChoiceAt(x, y));
            return;
        }
        if (!controller.CommandMenuHidden && controller.ShowingMagicList)
        {
            HoverMagicList(x, y);
            return;
        }
        if (controller.CommandMenuHidden || !controller.SelectingTarget)
        {
            return;
        }
        PointAtTarget(x, y, false);
    }

    public override void Pointer(float x, float y)
    {
        if (controller.CardSlotsOwnsInput)
        {
            controller.SlotsPointer(x, y, Bounds, true);
            return;
        }
        if (controller.NativeShotState is not null)
        {
            if (Rect(36, 570, 354, 70).Contains(x, y))
            {
                controller.FireNativeShot();
            }
            else if (Rect(408, 570, 354, 70).Contains(x, y))
            {
                controller.Navigate(MenuInput.Cancel);
            }
            return;
        }
        if (controller.CommandMenuHidden)
        {
            return;
        }
        if (controller.Session.Outcome is BattleOutcome.Victory or BattleOutcome.Escaped)
        {
            if (ResultRect(16, 184, 352, 26).Contains(x, y))
            {
                controller.ConfirmResult();
            }
            return;
        }
        if (controller.ShowingDrawList)
        {
            ClickDrawList(x, y);
            return;
        }
        if (controller.ShowingMagicList)
        {
            ClickMagicList(x, y);
            return;
        }
        if (controller.ShowingGuardianFormList && Rect(30, CommandPanelY, CommandWidth, CommandPanelHeight).Contains(x, y))
        {
            int index = DrawChoiceAt(x, y);
            if (index >= 0)
            {
                controller.Choose(index);
            }
            return;
        }
        if (controller.CanChangeTargetSide && TargetListIsCurrent() && TargetContains(targetList.Caption, x, y))
        {
            controller.ChangeTargetSide();
            return;
        }
        if (controller.SelectingTarget && TargetContains(targetList.Panel, x, y) || !controller.SelectingTarget && Rect(30, CommandPanelY, CommandWidth, Math.Max(132, CommandPanelHeight)).Contains(x, y))
        {
            if (controller.Session.Outcome != BattleOutcome.Active)
            {
                controller.Complete();
            }
            else if (controller.SelectingTarget)
            {
                if (!ClickTargetPage(x, y))
                {
                    PointAtTarget(x, y, true);
                }
            }
            else
            {
                int index = (int)Math.Floor((y - Rect(0, CommandContentY, 0, 0).Y) / (28 * Scale)) + controller.ChoiceStart;
                if (index >= 0 && index < controller.ChoiceLabels.Count)
                {
                    if (x >= Rect(194, 0, 0, 0).X && controller.SelectingAction && !controller.SelectingGuardianFormAction && controller.ActionChoices.ElementAtOrDefault(index) is { } action && controller.CanOpenGuardianFormActions(action))
                    {
                        controller.OpenGuardianFormActions(index);
                    }
                    else
                    {
                        controller.Choose(index);
                    }
                }
            }
        }
        else if (controller.Session.Outcome == BattleOutcome.Active && controller.NativeDuelState is null)
        {
            IReadOnlyList<BattleCombatant> party = controller.Party;
            if (party.Count > 4)
            {
                ClickExpandedParty(x, y);
                return;
            }
            for (int index = 0; index < party.Count; index++)
            {
                BattleCombatant actor = party[index];
                if (VisiblePartyRow(actor, index, party.Count) is { } row && Layout.PartyRowBounds(row).Contains(x, y))
                {
                    controller.SelectParty(actor.Id);
                    return;
                }
            }
        }
    }

    private void ClickExpandedParty(float x, float y)
    {
        if (!drewExpandedParty || drawnPartyLayout != (Bounds, controller.TextScale, drewPartyHpGauges) || controller.SelectingTarget && targetHelpBounds.Contains(x, y))
        {
            return;
        }
        BattlePresentationUiState presentation = controller.PresentationUi;
        if (!presentation.VitalsVisible)
        {
            return;
        }
        if (partyList.Scrolls)
        {
            if (ScaleRect(partyList.PreviousPage).Contains(x, y))
            {
                requestedPartyStart = Math.Max(0, partyList.StartRow - partyList.VisibleRows);
                return;
            }
            if (ScaleRect(partyList.NextPage).Contains(x, y))
            {
                requestedPartyStart = Math.Min(partyList.Rows - partyList.VisibleRows, partyList.StartRow + partyList.VisibleRows);
                return;
            }
        }
        foreach (int index in partyList.VisibleIndices())
        {
            if (ScaleRect(partyList.Row(index)).Contains(x, y))
            {
                string actorId = drawnPartyIds[index];
                if (presentation.AllowsVitalsRow(actorId))
                {
                    controller.SelectParty(actorId);
                }
                return;
            }
        }
    }
}
