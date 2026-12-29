using System.Globalization;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    internal readonly record struct BattleChoiceRow(string Name, string Value = "", bool Unsupported = false, BattleResistanceTone Tone = BattleResistanceTone.Normal);
    internal readonly record struct BattleTargetRow(int Slot, string Name, string? UnsupportedReason = null, uint Statuses = 0, IReadOnlyList<BattleResistanceBadge>? ResistanceBadges = null);

    private Ff7BattleSession? hpFeedbackBattle;
    private readonly Ff7PartyHpFeedback[] battleHpFeedback = new Ff7PartyHpFeedback[3];

    private bool IsBattleHudVisible => mixedCombat?.ActiveGuest?.PresentationUi is not { } nativeUi || (nativeUi.Flags942 & 0x841) == 0x40;
    private bool ShowFullMagicScanHints => battleCommandPage is { Command: Ff7BattleCommand.Magic, Name: "Magic" } && PresentationPreferences.BattleScanHints == BattleScanHintMode.Full;

    private string BattleUi(string id, string original) => SystemTextCatalog.Translate(localizeSystemText, "ff7.hud." + id, original);

    private string FormatBattleUi(string id, string original, params object?[] arguments) => SystemTextCatalog.Format(BattleUi(id, original), original, arguments);

    internal void DrawPartyChange(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale)
    {
        BattleChoiceRow[] choices = [new(BattleUi("party.stay", "Keep fighting")), new(BattleUi("party.change", "Switch parties"))];
        DrawBattleChoices(canvas, theme, layout, textScale, BattleUi("party.prompt", "Switch parties?"), choices, partyChangeRow, onRow: (row, area) => battlePointerRows.Add((area, -1, null, row, null)));
    }

    private void DrawBattle(SpriteBatch batch, Rectangle bounds, Rectangle sceneBounds, Ff7BattleSession battle)
    {
        IUiCanvas canvas = dialogueCanvas ?? throw new InvalidOperationException("FFVII battle requires the shared host presentation context.");
        UiTheme theme = Ff7MenuTheme();
        BattleHudLayout layout = new(new(bounds.X, bounds.Y, bounds.Width, bounds.Height));
        UiPreferences preferences = PresentationPreferences;
        float textScale = preferences.TextScale / 100f * preferences.UiFontSize / 24f;
        battlePointerRows.Clear();
        unavailableBattleDismissBounds = default;
        if (mixedCombat?.ActiveGuest is { ScanOwnsPresentation: true } scanGuest)
        {
            if (scanGuest.VisibleScan is { } scan)
            {
                DrawScanResult(canvas, theme, layout, textScale, scan);
            }
            return;
        }
        if (DrawEnemyScan(batch, canvas, theme, layout, textScale))
        {
            return;
        }
        if (battle.PartyChangePending)
        {
            DrawBattleParty(canvas, theme, layout, textScale, battle, preferences);
            DrawPartyChange(canvas, theme, layout, textScale);
            return;
        }
        if (battle.PartyChangeAccepted)
        {
            return;
        }
        if (battle.ResultReady)
        {
            DrawBattleResult(canvas, theme, layout, textScale, battle);
            return;
        }
        if (DrawGuestGuardianBoost(canvas, theme, layout, textScale))
        {
            return;
        }
        if (!IsBattleHudVisible)
        {
            DrawRejectedCommand();
            return;
        }

        DrawBattleParty(canvas, theme, layout, textScale, battle, preferences);
        if (DrawGuestLimitProcess(canvas, theme, layout, textScale))
        {
        }
        else if (battle.CaitSlotsSelecting)
        {
            caitSlotBounds = DrawCaitSlots(canvas, theme, layout, textScale, battle, CaitSlotImages(), BattleLimitName(0xAC), BattleUi("stop", "Confirm to stop"));
        }
        else if (battle.BeatRushSelecting)
        {
            IReadOnlyList<Ff7TifaReelResult> reels = battle.TifaReels;
            BattleChoiceRow[] choices = reels.Select(row => new BattleChoiceRow(BattleLimitName(row.Technique), row.Symbol.ToString())).ToArray();
            DrawBattleChoices(canvas, theme, layout, textScale, BattleUi("stop", "Confirm to stop"), choices, reels.Count(row => row.Stopped));
        }
        else if (battle.ReadyPlayer is int ready)
        {
            if (selectedBattleCommand is null && battle.ControlledEnemySlot(ready) is int controlled)
            {
                DrawBattleActorPointer(canvas, theme, layout, sceneBounds, battle, controlled);
            }
            BattleMenuView menu = ReadBattleMenu(battle, ready);
            if (selectedBattleCommand is { } selected && RefreshBattleTargetOption(menu.Options, selected) is { } current)
            {
                DrawBattleTargets(canvas, theme, layout, textScale, sceneBounds, battle, ready, current);
            }
            else if (DrawGuestScanCommand(canvas, theme, layout, textScale, sceneBounds, battle, ready, menu) ||
                DrawGuestDrawMenu(canvas, theme, layout, textScale, sceneBounds, battle, ready, menu) ||
                DrawGuestMagicMenu(canvas, theme, layout, textScale, sceneBounds, battle, ready, menu) ||
                DrawGuestLimitMenu(canvas, theme, layout, textScale, ready, menu))
            {
            }
            else if (battleCommandPage is { Command: Ff7BattleCommand.Coin } coinPage && menu.OptionsFor(coinPage).SingleOrDefault() is { } coin)
            {
                DrawCoinSelection(canvas, theme, layout, textScale, ready, coinPage, coin);
            }
            else if (battleCommandPage is { } page)
            {
                bool guest = IsMixedBattleSlot(ready);
                Ff7BattleCommandOption[] options = menu.OptionsFor(page);
                int index = Math.Max(0, Array.FindIndex(options, option => option.Argument == highlightedBattleArgument));
                var scans = ShowFullMagicScanHints ? ReadKnownScanTargets(battle, battle.Actors) : null;
                BattleChoiceRow[] actions = options.Select(option => new BattleChoiceRow(CommandName(option, ready), option.CapabilityPending ? BattleUi("checking", "Checking…") : BattleCommandValue(option, guest), option.UnsupportedReason is not null,
                    scans is { Count: > 0 } ? Ff7MagicHintTone(BattleResistanceProfile(battle, ready, option), option.ValidTargets, scans) : BattleResistanceTone.Normal)).ToArray();
                BattleMenuGroup pageGroup = menu.Groups.FirstOrDefault(group => group.Category == page);
                string caption = pageGroup.Name is null ? page.Name : BattleGroupName(installation, pageGroup, guest);
                if (battle.CanUseDoubleCommand(ready, page.Command))
                {
                    caption += firstBattleSelection is null ? " 1/2" : " 2/2";
                    if (actions.Length == 0)
                    {
                        DrawBattleChoices(canvas, theme, layout, textScale, caption.ToUpperInvariant(), [], 0, guestPages: true, localize: localizeSystemText);
                        return;
                    }
                }
                UiRect commandPanel = DrawBattleChoices(canvas, theme, layout, textScale, caption.ToUpperInvariant(), actions, index, menu.Guest is null && page.Command == Ff7BattleCommand.Magic, (row, bounds) => battlePointerRows.Add((bounds, ready, page, options[row].Argument, null)), guestPages: menu.Guest is not null, onPage: (direction, bounds) => battlePointerRows.Add((bounds, ready, page, direction < 0 ? PreviousGuestBattlePagePointer : NextGuestBattlePagePointer, null)), localize: localizeSystemText);
                if (scans is { Count: > 0 } && options.Length > 0)
                {
                    Ff7BattleCommandOption option = options[index];
                    DrawFf7MagicModelHints(canvas, theme, layout, textScale, sceneBounds, commandPanel, BattleResistanceProfile(battle, ready, option), option.ValidTargets, scans);
                }
            }
            else
            {
                BattleMenuGroup[] groups = menu.Groups;
                bool revealLimit = menu.Guest is not null && GuestLimitAvailable(menu);
                BattleChoiceRow[] categories = groups.Select(group => new BattleChoiceRow(group.Category.Command == Ff7BattleCommand.Limit && group.Options.Length == 1 ? CommandName(group.Options[0], ready) : BattleGroupName(installation, group, menu.Guest is not null), Unsupported: group.Category == GuestDrawCategory
                    ? menu.DrawChoices(battle, cast: false).Length == 0 && menu.DrawChoices(battle, cast: true).Length == 0
                    : group.Options.Length == 0 ? !group.OpensSubmenu : group.Options.All(option => option.UnsupportedReason is not null))).ToArray();
                int index = Array.FindIndex(groups, group => group.Category == highlightedBattleCategory);
                string caption = menu.Guest is not null ? $"<  {GuestScanCommandCaption}" : SystemTextCatalog.Translate(localizeSystemText, "battle.hud.command", "COMMAND");
                UiRect commandPanel = DrawBattleChoices(canvas, theme, layout, textScale, caption, categories, Math.Max(0, index), onRow: (row, bounds) => battlePointerRows.Add((bounds, ready, groups[row].Category, null, null)),
                    revealFirst: revealLimit ? (GuestLimitLabel(menu), guestLimitCommandReveal) : null, localize: localizeSystemText);
                if (revealLimit && index <= 0 && battlePointerRows.Count > 0)
                {
                    UiRect first = battlePointerRows[0].Bounds;
                    UiRect reveal = new(first.Right - 24 * layout.Scale, first.Y, 24 * layout.Scale, first.Height);
                    canvas.AlignedText(">", 20 * layout.Scale * textScale, reveal, theme.Foreground, UiAlignment.Center);
                    battlePointerRows.Insert(0, (reveal, ready, GuestLimitCategory, GuestLimitRevealPointer, null));
                }
                if (menu.Guest is not null)
                {
                    AddGuestScanPagePointer(ready, commandPanel);
                }
            }
        }
        DrawBattleMessage(canvas, theme, layout, textScale, battle);
        DrawBattleDamage(canvas, theme, layout.Scale * textScale, sceneBounds, battle);
        DrawRejectedCommand();

        void DrawRejectedCommand()
        {
            if (unavailableBattleCommand is { } unavailable)
            {
                unavailableBattleDismissBounds = DrawBattleUnsupportedAbility(canvas, theme, layout, textScale, unavailable, localizeSystemText);
            }
        }
    }

    internal static string BattleCommandValue(Ff7BattleCommandOption option, bool guest)
    {
        string value = option.Command switch
        {
            Ff7BattleCommand.Summon => $"{option.Cost} MP  ×{option.RemainingUses}",
            Ff7BattleCommand.Technique when option.RemainingUses.HasValue => $"×{option.RemainingUses}",
            Ff7BattleCommand.Technique when option.Cost > 0 => $"{option.Cost} MP",
            Ff7BattleCommand.Magic or Ff7BattleCommand.EnemySkill when !guest => option.Cost > 0 ? $"{option.Cost} MP" : "",
            Ff7BattleCommand.Magic when option.Category is "GF" => $"{option.Cost} HP",
            Ff7BattleCommand.Magic when option.Category is not (null or "Magic") => "",
            Ff7BattleCommand.Magic when option.Cost == int.MaxValue => "∞",
            Ff7BattleCommand.Magic when option.MagicStockCapacity is int capacity => $"{option.Cost}/{capacity}",
            Ff7BattleCommand.Magic or Ff7BattleCommand.Item or Ff7BattleCommand.Throw => option.Cost.ToString(),
            _ => ""
        };
        return !guest && option.QuadraMagicUses > 0 ? $"{value}  ×{option.QuadraMagicCasts} ({option.QuadraMagicUses})" : value;
    }

    private void DrawBattleParty(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, Ff7BattleSession battle, UiPreferences preferences)
    {
        bool showHpGauges = theme is VectorUiTheme && preferences.ShowBattleHpGauges;
        if (!ReferenceEquals(battle, hpFeedbackBattle) || !showHpGauges || !preferences.HighlightBattleHpChanges)
        {
            Array.Clear(battleHpFeedback);
            hpFeedbackBattle = battle;
        }
        DrawBattlePartyHeader(canvas, theme, layout, textScale, localizeSystemText);
        double presentationSeconds = battle.Tick / (double)Ff7BattleSession.LogicUpdatesPerSecond;
        int row = 0;
        int? readySlot = battle.ReadyPlayer;
        IReadOnlyList<Ff7BattleActorState> actors = battle.Actors;
        for (int index = 0; index < actors.Count; index++)
        {
            Ff7BattleActorState actor = actors[index];
            int slot = actor.Actor.Slot;
            if (slot >= 3 || actor.RemovedFromParty)
            {
                continue;
            }
            var guardian = mixedCombat?.GuestAt(slot)?.ReadGuardianChargeVitals();
            Ff7PartyHpSample sample = new(guardian is { } displayed ? 256 + displayed.Id : actor.Identity, guardian?.Hp ?? actor.Actor.HitPoints, guardian?.MaximumHp ?? actor.Actor.MaxHitPoints);
            string name = guardian is { } charge ? mixedCombat!.ReadGuardianName(charge.Id) : battle.Name(slot);
            if (showHpGauges && preferences.HighlightBattleHpChanges)
            {
                battleHpFeedback[slot] = battleHpFeedback[slot].Observe(sample, presentationSeconds);
            }
            DrawBattlePartyMember(canvas, theme, layout, textScale, row, actor, name, sample, !battle.IsGuestVitalsSlot(slot), guardian?.Gauge, readySlot == slot, presentationSeconds, installation.Localizer, showHpGauges ? battleHpFeedback[slot].Change : null);
            row++;
        }
    }

    internal readonly record struct Ff7PartyHpSample(int Identity, uint Hp, uint MaximumHp)
    {
        public float Ratio => MaximumHp == 0 ? 0 : Math.Clamp(Hp / (float)MaximumHp, 0, 1);
    }

    internal readonly record struct Ff7PartyHpFeedback(Ff7PartyHpSample Sample, PartyHpChange Change)
    {
        public Ff7PartyHpFeedback Observe(Ff7PartyHpSample next, double now)
        {
            if (next.MaximumHp == 0 || next.MaximumHp != Sample.MaximumHp || next.Identity != Sample.Identity)
            {
                return new(next, default);
            }

            return next.Hp == Sample.Hp ? this : new(next, new(Sample.Ratio, next.Ratio, now));
        }
    }

    internal static UiRect DrawBattleChoices(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, string caption, IReadOnlyList<BattleChoiceRow> choices, int selected, bool magic = false, Action<int, UiRect>? onRow = null, bool guestPages = false, Action<int, UiRect>? onPage = null, UiColor? captionColor = null, (string Label, float Progress)? revealFirst = null, Func<string, string, string>? localize = null, UiImageSource? background = null)
    {
        if (choices.Count == 0)
        {
            if (!guestPages)
            {
                return default;
            }
            choices = [new(SystemTextCatalog.Translate(localize, "ff7.hud.no-choices", "No choices available"))];
            selected = -1;
            onRow = null;
        }
        selected = Math.Min(selected, choices.Count - 1);
        float scale = layout.Scale;
        float captionSize = UiTheme.DefaultCaptionFontSize * scale * textScale;
        float captionHeight = theme.CaptionContentHeight(captionSize) / scale;
        float fontSize = 20 * textScale;
        float valueWidth = choices.Max(choice => canvas.MeasureText(choice.Value, fontSize * scale, 4096 * scale).Width / scale);
        float valueGap = valueWidth > 0 ? 12 : 0;
        BattleDrawLayout grid = magic ? BattleDrawLayout.Calculate(choices.Count) : default;
        bool expanded = magic && grid.Columns > 1;
        // The guest Draw and Magic menus attach a page arrow to the right of a single column.
        float columnWidth = magic ? BattleMenuWidth - 24 : BattleMenuWidth;
        if (expanded)
        {
            float nameWidth = choices.Max(choice => canvas.MeasureText(choice.Name, fontSize * scale, 4096 * scale).Width / scale);
            float naturalWidth = Math.Max(194, 38 + nameWidth + valueGap + valueWidth);
            columnWidth = Math.Min(naturalWidth, 884f / grid.Columns);
        }
        float contentOffset = Math.Max(14, Math.Max(captionHeight, captionSize * 0.75f / scale));
        float bottom = expanded ? BattlePartyTop - 10 : 660;
        float gridTop = (layout.MessagePanel.Bottom - layout.Top) / scale + 10;
        float rowHeight = magic ? Math.Min(28 * Math.Max(1, textScale), (bottom - gridTop - contentOffset - 6) / grid.Rows) : BattleHudLayout.CommandRowHeight;
        fontSize = Math.Min(fontSize, rowHeight - 2);
        valueWidth = Math.Min(valueWidth, (columnWidth - 38 - valueGap) * 0.45f);
        bool paged = guestPages && choices.Count > BattleHudLayout.VisibleCommandRows && onPage is not null;
        const float pageFooterHeight = 28;
        UiRect panel;
        if (magic)
        {
            float height = contentOffset + grid.Rows * rowHeight + 6;
            panel = new(BattleHudLayout.CommandX, bottom - height, columnWidth * grid.Columns, height);
        }
        else
        {
            panel = BattleHudLayout.CommandPanel(columnWidth, choices.Count, contentOffset, paged ? pageFooterHeight : 0);
            panel = panel with { Y = bottom - panel.Height };
        }
        UiRect panelBounds = layout.Rect(panel.X, panel.Y, panel.Width, panel.Height);
        captionSize = UiTextFit.FontSize(canvas, caption, captionSize, theme.CaptionTextBounds(panelBounds, captionSize), wrap: false);
        theme.Panel(canvas, panelBounds, captionColor is null ? caption : null, captionSize);
        if (background is { } image)
        {
            UiRect content = new(panelBounds.X + scale, panelBounds.Y + contentOffset * scale, panelBounds.Width - 2 * scale, panelBounds.Height - (contentOffset + 1) * scale);
            canvas.ImageStretched(image, content);
        }
        if (captionColor is { } tint)
        {
            theme.Caption(canvas, panelBounds, caption, captionSize, tint);
        }
        if (paged && onPage is not null)
        {
            float footerY = panel.Bottom - pageFooterHeight;
            UiRect previous = layout.Rect(panel.X + 8, footerY, 36, pageFooterHeight);
            UiRect next = layout.Rect(panel.Right - 44, footerY, 36, pageFooterHeight);
            int currentPage = selected / BattleHudLayout.VisibleCommandRows + 1;
            int pageCount = (choices.Count + BattleHudLayout.VisibleCommandRows - 1) / BattleHudLayout.VisibleCommandRows;
            float footerFontSize = Math.Min(captionSize, (pageFooterHeight - 4) * scale);
            canvas.AlignedText("‹", footerFontSize, previous, theme.Foreground, UiAlignment.Center);
            canvas.AlignedText($"{currentPage}/{pageCount}", footerFontSize, layout.Rect(panel.X + 44, footerY, panel.Width - 88, pageFooterHeight), theme.Muted, UiAlignment.Center);
            canvas.AlignedText("›", footerFontSize, next, theme.Foreground, UiAlignment.Center);
            onPage(-1, previous);
            onPage(1, next);
        }
        int start = magic ? 0 : guestPages ? selected / BattleHudLayout.VisibleCommandRows * BattleHudLayout.VisibleCommandRows : BattleHudLayout.CommandStart(selected, choices.Count);
        int end = magic ? choices.Count : Math.Min(choices.Count, start + BattleHudLayout.VisibleCommandRows);
        for (int index = start; index < end; index++)
        {
            (int column, int row) = magic ? grid.GetCell(index) : (0, index - start);
            float x = panel.X + column * columnWidth;
            float y = panel.Y + contentOffset + row * rowHeight;
            UiRect cell = layout.Rect(x, y, columnWidth, rowHeight);
            onRow?.Invoke(index, cell);
            if (index == selected)
            {
                DrawBattleChoicePointer(canvas, theme, cell, scale);
            }
            UiColor color = choices[index].Unsupported ? theme.ReadableAccent(new(255, 80, 80)) : choices[index].Tone.Color(theme);
            float reservedWidth = index == 0 && revealFirst is not null ? 24 : valueWidth + valueGap;
            UiRect name = layout.Rect(x + 30, y, columnWidth - 38 - reservedWidth, rowHeight);
            canvas.PushClip(name);
            try
            {
                if (index == 0 && revealFirst is { Progress: > 0 } first)
                {
                    float ordinaryWidth = name.Width * (1 - first.Progress);
                    DrawPart(choices[index].Name, name with { Width = ordinaryWidth }, name);
                    DrawPart(first.Label, name with { X = name.X + ordinaryWidth, Width = name.Width - ordinaryWidth }, name with { X = name.X + ordinaryWidth });
                }
                else
                {
                    DrawBattleLabel(canvas, choices[index].Name, fontSize * scale, name, color);
                }

                void DrawPart(string label, UiRect clip, UiRect text)
                {
                    if (clip.IsEmpty)
                    {
                        return;
                    }
                    canvas.PushClip(clip);
                    try
                    {
                        DrawBattleLabel(canvas, label, fontSize * scale, text, color);
                    }
                    finally
                    {
                        canvas.PopClip();
                    }
                }
            }
            finally
            {
                canvas.PopClip();
            }
            if (choices[index].Value.Length > 0)
            {
                DrawBattleLabel(canvas, choices[index].Value, fontSize * scale, layout.Rect(x + columnWidth - valueWidth - 8, y, valueWidth, rowHeight), choices[index].Unsupported ? color : theme.Foreground, UiAlignment.End);
            }
        }
        return panelBounds;
    }

    private static void DrawBattleChoicePointer(IUiCanvas canvas, UiTheme theme, UiRect cell, float scale)
    {
        theme.Selection(canvas, cell.Inset(2 * scale));
        float size = Math.Min(14 * scale, cell.Height * 0.75f);
        theme.Pointer(canvas, cell.X + 6 * scale, cell.Y + (cell.Height - size) / 2, size);
    }

    internal static UiRect DrawBattleUnsupportedAbility(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, Ff7BattleCommandOption option, Func<string, string, string>? localize = null)
    {
        string hint = SystemTextCatalog.Translate(localize, "ff7.hud.dismiss", "Confirm or Cancel to return");
        float scale = layout.Scale;
        float fontSize = 22 * scale * textScale;
        float width = 704 * scale;
        string reason = option.UnsupportedReason ?? throw new ArgumentException("An unavailable ability requires a reason.", nameof(option));
        reason = GuardianRosterText.Rejection(reason, localize);
        float reasonHeight = canvas.MeasureText(reason, fontSize, width).Height;
        float hintHeight = canvas.MeasureText(hint, fontSize, width).Height;
        float height = (reasonHeight + hintHeight) / scale + 88;
        float y = (672 - height) / 2;
        canvas.Fill(layout.Bounds, new(0, 0, 0, 160));
        theme.Panel(canvas, layout.Rect(112, y, 736, height), option.DisplayName ?? SystemTextCatalog.Translate(localize, "ff7.hud.unavailable", "Ability unavailable"), UiTheme.DefaultCaptionFontSize * scale * textScale);
        canvas.Text(reason, fontSize, layout.Rect(128, y + 42, 704, reasonHeight / scale), theme.ReadableAccent(new(255, 80, 80)), UiAlignment.Start, UiTextFlow.Wrap);
        UiRect dismiss = layout.Rect(128, y + height - hintHeight / scale - 22, 704, hintHeight / scale + 8);
        theme.Panel(canvas, dismiss);
        canvas.AlignedText(hint, fontSize, dismiss, theme.Foreground, UiAlignment.Center);
        return dismiss;
    }

    private void DrawBattleTargets(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, Rectangle sceneBounds, Ff7BattleSession battle, int ready, Ff7BattleCommandOption action)
    {
        List<Ff7BattleActorState> targets = BattleTargets(battle, action);
        if (targets.Count == 0)
        {
            return;
        }
        int selected = Math.Max(0, targets.FindIndex(target => BattleTargetIdentity(target) == highlightedBattleTarget));
        if (battleTargetRows.Length != targets.Count)
        {
            battleTargetRows = new BattleTargetRow[targets.Count];
        }
        BattleTargetRow[] rows = battleTargetRows;
        var profile = PresentationPreferences.BattleScanHints == BattleScanHintMode.Off ? default : BattleResistanceProfile(battle, ready, action, displayedGuestSmartPreview);
        var scans = profile == default ? null : ReadKnownScanTargets(battle, targets);
        for (int index = 0; index < targets.Count; index++)
        {
            rows[index] = TargetRow(targets[index]);
        }
        bool group = battleTargetGroup && action.GroupUses > 0 || !action.SelectSingle;
        bool enemies = rows[selected].Slot >= 4;
        for (int index = 0; index < rows.Length; index++)
        {
            int slot = rows[index].Slot;
            if (index == selected || group && (action.AllTargets || (slot >= 4) == enemies))
            {
                DrawBattleActorPointer(canvas, theme, layout, sceneBounds, battle, slot);
            }
        }
        UiRect panel = DrawBattleTargetChoices(canvas, theme, layout, textScale, rows, selected, group, action.AllTargets, battle.Tick / (double)Ff7BattleSession.LogicUpdatesPerSecond, (row, bounds) => battlePointerRows.Add((bounds, ready, BattleCategory(action), action.Argument, BattleTargetIdentity(targets[row]))), installation.Localizer, localizeSystemText);
        float scale = layout.Scale;
        string title = battleCommandPage == GuestDrawCategory && CrossoverGuestHostActions.IsDrawCast(action.Argument) && mixedCombat?.GuestAt(ready) is { } guest
            ? guest.DrawSpellName(CrossoverGuestHostActions.DrawMagic(action.Argument))
            : CommandName(action, ready);
        bool multicast = action.Command == Ff7BattleCommand.Magic && battle.GuestMagicCastCounts(ready, action.Argument).LastOrDefault(1) > 1;
        if (multicast)
        {
            title += $" ×{battleMagicCastCount} ({battleMagicTargets.Count + 1}/{battleMagicCastCount})";
        }
        if (displayedGuestSmartPreview is { } smart)
        {
            title = smart.CastCount > 1 ? $"{smart.Name} ×{smart.CastCount}" : smart.Name;
            if (smart.DrawSourceIndex is int source)
            {
                title += $" ({battle.Name(source)})";
            }
        }
        if (action.GroupUses > 0)
        {
            title += "   " + (battleTargetGroup ? BattleUi("all", "All targets") : BattleUi("single", "Single target"));
        }
        float titleSize = 20 * scale * textScale;
        float titleHeight = Math.Min(26, canvas.MeasureText("Mg", titleSize, float.PositiveInfinity).Height / scale);
        float titleY = panel.Y - Math.Max(18, UiTheme.DefaultCaptionFontSize * textScale * 0.75f + 8) - titleHeight - 14;
        bool canConfirmCasts = CanConfirmGuestMagicSelection(action);
        bool checkingSelection = deferredBattleConfirmation is not null;
        bool showPhysicalOverride = displayedGuestSmartPreview?.TargetIndex == rows[selected].Slot && MagicUiText.ShowsPhysicalOverride(displayedGuestSmartPreview);
        float hintHeight = (showPhysicalOverride || multicast ? titleHeight : 0) + (canConfirmCasts ? titleHeight : 0);
        float checkingHeight = checkingSelection ? titleHeight : 0;
        titleY -= hintHeight + checkingHeight;
        theme.Panel(canvas, layout.Rect(panel.X, titleY, panel.Width, titleHeight + hintHeight + checkingHeight + 14));
        DrawTitleLine(title, titleY + 7);
        float hintY = titleY + 7 + titleHeight;
        if (showPhysicalOverride)
        {
            string hint = MagicUiText.Format("PhysicalOverride", sharedInput.BindingPrompt(ControlAction.CameraLeft));
            DrawTitleLine(hint, hintY);
            hintY += titleHeight;
        }
        else if (multicast)
        {
            DrawTitleLine((battle.GetOriginBattleStatuses(ready) & 0x40000) != 0 ? BattleUi("triple", "Triple: 75% damage per cast") : BattleUi("multicast", "Select a target for each cast"), hintY);
            hintY += titleHeight;
        }
        if (canConfirmCasts)
        {
            string hint = MagicUiText.Format("ConfirmCasts", sharedInput.BindingPrompt(ControlAction.Card), battleMagicTargets.Count);
            DrawTitleLine(hint, hintY);
            hintY += titleHeight;
        }
        if (checkingSelection)
        {
            string cancel = sharedInput.BindingPrompt(ControlAction.Cancel);
            DrawTitleLine(FormatBattleUi("pending", "Checking selection…  {0} to cancel", cancel), hintY);
        }

        void DrawTitleLine(string label, float y)
        {
            DrawBattleLabel(canvas, label, titleSize, layout.Rect(panel.X + 12, y, panel.Width - 24, titleHeight), theme.Foreground);
        }

        BattleTargetRow TargetRow(Ff7BattleActorState target)
        {
            int slot = target.Actor.Slot;
            string name = battle.Name(slot);
            if (battle.IsGuestTargetCapabilityPending(ready, action.Command, action.Argument, slot))
            {
                return new(slot, $"{name} ({BattleUi("checking", "Checking…")})", Statuses: target.Actor.Statuses);
            }
            bool matchesPreview = displayedGuestSmartPreview is not { Ability: BattleAbility.Magic or BattleAbility.Draw } preview || preview.TargetIndex == slot;
            BattleResistanceBadge[]? badges = scans is not null && slot >= 4 && (action.ValidTargets & (1 << slot)) != 0 && matchesPreview
                ? Ff7ResistanceBadges(profile, scans.GetValueOrDefault(slot), localizeSystemText, installation.Localizer)
                : null;
            return new(slot, name, battle.GuestAbilityTargetUnsupportedReason(ready, action.Command, action.Argument, slot), target.Actor.Statuses, badges);
        }
    }

    private void DrawBattleActorPointer(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, Rectangle sceneBounds, Ff7BattleSession battle, int slot)
    {
        if (battle.CursorSuppressedByAction || battleRenderer?.TryGetActorBounds(slot, out System.Numerics.Vector4 model) != true)
        {
            return;
        }
        float viewportX = sceneBounds.Width / (float)triangles.Target.Width;
        float viewportY = sceneBounds.Height / (float)triangles.Target.Height;
        UiRect viewport = new(sceneBounds.X, sceneBounds.Y, sceneBounds.Width, sceneBounds.Height);
        UiRect projected = new(viewport.X + model.X * viewportX, viewport.Y + model.Y * viewportY, (model.Z - model.X) * viewportX, (model.W - model.Y) * viewportY);
        BattleHudElement.DrawModelPointer(canvas, theme, viewport, layout.Scale, projected);
    }

    internal static UiRect DrawBattleTargetChoices(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, IReadOnlyList<BattleTargetRow> targets, int selected, bool group, bool allTargets = false, double presentationSeconds = 0, Action<int, UiRect>? onRow = null, IFf7TextLocalizer? localizer = null, Func<string, string, string>? localize = null)
    {
        selected = Math.Clamp(selected, 0, targets.Count - 1);
        bool enemies = targets[selected].Slot >= 4;
        float scale = layout.Scale;
        float fontSize = 24 * scale * textScale;
        float captionSize = UiTheme.DefaultCaptionFontSize * scale * textScale;
        int columns = (targets.Count + 3) / 4;
        float columnWidth = Math.Min(BattleMenuWidth, 884f / columns);
        float contentOffset = Math.Max(16, Math.Max(theme.CaptionContentHeight(captionSize), captionSize * 0.75f) / scale);
        float statusScale = Math.Min(1.5f, textScale);
        float rowHeight = 28 + Math.Max(12, 11 * statusScale);
        float height = contentOffset + Math.Min(targets.Count, 4) * rowHeight + 6;
        float bottom = columns > 1 ? BattlePartyTop - 10 : 660;
        UiRect panel = new(BattleHudLayout.CommandX, bottom - height, columnWidth * columns, height);
        const float inset = 30;
        float labelWidth = columnWidth - inset - 12;
        BattleTargetResistanceRow[]? resistanceRows = null;
        if (targets.Any(target => target.ResistanceBadges is { Count: > 0 }))
        {
            resistanceRows = targets.Select(target => target.ResistanceBadges is { Count: > 0 } badges
                ? new BattleTargetResistanceRow { Badges = badges, Grid = BattleResistanceGrid.Measure(canvas, scale, textScale, badges) }
                : default).ToArray();
            BattleTargetResistanceRow.Arrange(canvas, resistanceRows, targets.Select(target => target.Name).ToArray(), fontSize, scale, labelWidth, 25);
        }
        string caption = group && allTargets ? SystemTextCatalog.Translate(localize, "ff7.hud.target-all", "TARGET  < ALL >")
            : enemies ? SystemTextCatalog.Translate(localize, "ff7.hud.target-enemies", "TARGET  < ENEMIES >")
            : SystemTextCatalog.Translate(localize, "ff7.hud.target-allies", "TARGET  < ALLIES >");
        UiRect bounds = layout.Rect(panel.X, panel.Y, panel.Width, panel.Height);
        theme.Panel(canvas, bounds, caption, UiTextFit.FontSize(canvas, caption, captionSize, theme.CaptionTextBounds(bounds, captionSize), wrap: false));
        for (int index = 0; index < targets.Count; index++)
        {
            BattleTargetRow target = targets[index];
            float x = panel.X + index / 4 * columnWidth;
            float rowY = panel.Y + contentOffset + index % 4 * rowHeight;
            UiRect cell = layout.Rect(x, rowY, columnWidth, rowHeight);
            onRow?.Invoke(index, cell);
            if (index == selected || group && (allTargets || (target.Slot >= 4) == enemies))
            {
                DrawBattleChoicePointer(canvas, theme, cell, scale);
            }
            BattleTargetResistanceRow resistance = resistanceRows?[index] ?? default;
            UiRect label = layout.Rect(x + inset, rowY, resistance.Badges is not null ? Math.Max(1, resistance.BadgeX - BattleTargetResistanceRow.Gap) : labelWidth, 25);
            UiColor color = target.UnsupportedReason is null ? theme.Foreground : theme.ReadableAccent(new(255, 80, 80));
            DrawBattleLabel(canvas, target.Name, fontSize, label, color);
            if (resistance.Badges is { } badges)
            {
                BattleHudElement.DrawResistanceBadges(canvas, theme, scale, resistance.Grid, badges, layout.Rect(x + inset + resistance.BadgeX, rowY, resistance.Grid.Width, resistance.Grid.Height));
            }
            BattleHudElement.DrawStatusBadges(canvas, theme, layout, statusScale, presentationSeconds, Ff7StatusBadges(target.Statuses, localizer), x + inset, rowY + 25, labelWidth);
        }
        return panel;
    }

    private Ff7BattleResultPages? battleResults;

    private void PrepareBattleResult(Ff7Session session)
    {
        if (battleResults is not null)
        {
            return;
        }
        Ff7VictoryProjection result = session.PreviewBattleVictory();
        List<Ff7BattleResultRow> rows = [];
        foreach (Ff7VictoryCharacterGrowth growth in result.Characters)
        {
            uint experience = growth.Experience - growth.PreviousExperience;
            string level = growth.Level == growth.PreviousLevel ? "" : $"   Lv {growth.PreviousLevel} → {growth.Level}";
            Ff7CharacterDisplayIdentity identity = ResultIdentity(growth.CharacterId, growth.Name);
            rows.Add(new(identity.Name, $"+{experience} EXP{level}", identity, growth.Level != growth.PreviousLevel));
        }
        CrossoverGuestBattleRewardPreview? guestRewards = mixedCombat?.PreviewRewards(result.Reward);
        if (guestRewards is not null)
        {
            rows.AddRange(guestRewards.CharacterRows.Select(label => new Ff7BattleResultRow(label)));
        }
        foreach (Ff7VictoryMateriaGrowth growth in result.Materia)
        {
            string learning = growth.Mastered ? "   " + BattleUi("mastered", "Mastered") : growth.LearnedLevels > 0 ? "   " + FormatBattleUi("rank", "+{0} rank", growth.LearnedLevels) : "";
            string offspring = !growth.Mastered ? "" : growth.OffspringAdded ? "   " + BattleUi("offspring", "+1 materia") : "   " + BattleUi("full", "Materia inventory full");
            string owner = ResultIdentity(growth.CharacterId, growth.CharacterName).Name;
            rows.Add(new($"{owner}   {ResultMateriaName(growth.MateriaId)}", $"+{unchecked(growth.EarnedAp - growth.PreviousAp) & 0xFFFFFF} AP{learning}{offspring}", Highlight: growth.Mastered || growth.LearnedLevels > 0));
        }
        foreach (Ff7VictoryItem item in result.Items)
        {
            menuText ??= Ff7KernelTextResources.Load(installation);
            string name = item.ItemId >= 384 ? ResultMateriaName(item.ItemId - 384) : menuText.ItemNames.GetValueOrDefault(item.ItemId, $"Item {item.ItemId}");
            string rejected = item.Rejected > 0 ? "   " + FormatBattleUi("rejected", "{0} could not fit", item.Rejected) : "";
            rows.Add(new(name, $"×{item.Accepted}{rejected}", Highlight: item.Rejected > 0));
        }
        battleResults = new(result.Reward, rows.ToArray(), guestRewards);

        Ff7CharacterDisplayIdentity ResultIdentity(int character, string name)
        {
            return characterIdentity.Resolve(character, Ff7CharacterDisplayName.Localize(installation, character, name));
        }
    }

    private string ResultMateriaName(int id)
    {
        return id < 96 ? MateriaName(id) : $"Materia {id}";
    }

    private void DrawBattleResult(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, Ff7BattleSession battle)
    {
        canvas.Fill(layout.Bounds, new(0, 0, 0));
        if (battle.Outcome == Ff7BattleOutcome.Defeat && !battle.ReturnsAfterDefeat)
        {
            DrawGameOverArtwork(canvas, layout.Bounds);
        }
        float fontSize = 20 * layout.Scale * textScale;
        theme.Panel(canvas, layout.ResultRect(16, 184, 352, 26));
        DrawBattleLabel(canvas, BattleUi("confirm", "Confirm"), fontSize, layout.ResultRect(26, 191, 332, 12), theme.Foreground, UiAlignment.Center);
        if (battleResults is { ShowingGuardians: true } guardians)
        {
            DrawGuardianResults(canvas, theme, layout, textScale, guardians.GuardianAbilityPoints, guardians.GuardianRows, id => EnsureGuestMenuCatalog().AbilityName(id) ?? $"Ability {id}", localizeSystemText);
            return;
        }

        string result = battle.Outcome switch
        {
            Ff7BattleOutcome.Victory => BattleUi("victory", "Victory!"),
            Ff7BattleOutcome.Escaped => BattleUi("escaped", "Escaped"),
            _ => BattleUi("game-over", "Game Over")
        };
        theme.Panel(canvas, layout.ResultRect(16, 8, 352, 26));
        DrawBattleLabel(canvas, result, fontSize * 1.15f, layout.ResultRect(26, 15, 332, 12), theme.Foreground, UiAlignment.Center);
        if (battleResults is not { } pages)
        {
            return;
        }
        DrawBattleRewards(canvas, theme, layout, textScale, pages.Reward, localizeSystemText);
        DrawBattleResultRows(canvas, theme, layout, textScale, pages.PartyRows.ToArray(), PlayerMenuPortrait);
    }

    internal static void DrawBattleResultRows(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, IReadOnlyList<Ff7BattleResultRow> rows, Func<Ff7CharacterDisplayIdentity, UiImageSource> portrait)
    {
        if (rows.Count == 0)
        {
            return;
        }
        float fontSize = 20 * layout.Scale * textScale;
        UiColor accent = theme.ReadableAccent(new(255, 224, 128));
        const int start = 65;
        const int rowHeight = 18;
        theme.Panel(canvas, layout.ResultRect(16, start, 352, rows.Count * rowHeight + 8));
        for (int index = 0; index < rows.Count; index++)
        {
            Ff7BattleResultRow row = rows[index];
            int y = start + 4 + index * rowHeight;
            if (index > 0)
            {
                canvas.Fill(layout.ResultRect(24, y, 336, 0.4f), theme.BorderLight);
            }
            int left = 26;
            if (row.Character is { } character)
            {
                canvas.Image(portrait(character), layout.ResultRect(left, y + 2, 17, 14));
                left += 23;
            }
            if (row.Value.Length == 0)
            {
                DrawBattleLabel(canvas, row.Label, fontSize, layout.ResultRect(left, y + 2, 358 - left, 14), theme.Foreground);
                continue;
            }
            DrawBattleLabel(canvas, row.Label, fontSize, layout.ResultRect(left, y + 2, 164 - left, 14), theme.Foreground);
            DrawBattleLabel(canvas, row.Value, fontSize, layout.ResultRect(170, y + 2, 188, 14), row.Highlight ? accent : theme.Foreground, UiAlignment.End);
        }
    }

    internal static void DrawBattleRewards(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, Ff7BattleReward reward, Func<string, string, string>? localize = null)
    {
        float fontSize = 20 * layout.Scale * textScale;
        theme.Panel(canvas, layout.ResultRect(16, 36, 240, 27));
        theme.Panel(canvas, layout.ResultRect(258, 36, 110, 27));
        const string rewardTemplate = "{0} EXP   {1} Gil";
        string summary = SystemTextCatalog.Format(SystemTextCatalog.Translate(localize, "ff7.hud.rewards", rewardTemplate), rewardTemplate, reward.Experience, reward.Gil);
        DrawBattleLabel(canvas, summary, fontSize, layout.ResultRect(24, 42, 224, 15), theme.Foreground, UiAlignment.Center);
        DrawBattleLabel(canvas, $"{reward.AbilityPoints} AP", fontSize, layout.ResultRect(266, 42, 94, 15), theme.ReadableAccent(new(104, 234, 255)), UiAlignment.Center);
    }

    private void DrawBattleMessage(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, Ff7BattleSession battle)
    {
        string? message = battle.EscapeBlocked ? BattleUi("escape-blocked", "Can't escape!") : battle.Message ?? ActionTitle(battle);
        UiColor highlight = new(255, 255, 0);
        UiColor messageColor = theme.Foreground;
        if (mixedCombat?.ActiveGuest?.RenzokukenTrigger is { } trigger)
        {
            message ??= "Renzokuken";
            if (trigger.Gauge is { } gauge && trigger.Widget is { ClosingPhase: 0, Input.Phase: not 8 })
            {
                message = $"Renzokuken  {gauge.ContactIndex}/{gauge.TotalContacts}";
                if (gauge.TriggerWindowOpen)
                {
                    string binding = sharedInput.BindingHint(ControlAction.RotateRight);
                    message = $"{message}  {binding} Trigger";
                    messageColor = highlight;
                }
            }
        }
        float fontSize = 20 * layout.Scale * textScale;
        if (message is { Length: > 0 })
        {
            theme.Panel(canvas, layout.MessagePanel);
            canvas.Text(message, fontSize, layout.MessageText, messageColor);
        }
    }

    private void DrawBattleDamage(IUiCanvas canvas, UiTheme theme, float scale, Rectangle sceneBounds, Ff7BattleSession battle)
    {
        SceneCameraPlacement? camera = null;
        foreach (Ff7BattleDamagePopup popup in battle.DamagePopups())
        {
            Ff7BattleHit hit = popup.Hit;
            System.Numerics.Vector3 anchor = mixedCombat?.GuestAt(hit.Target)?.Visual is { } guest
                ? CrossoverFf8BattleActorRenderer.EffectAnchor(guest)
                : battle.GuestEffectTargetAnchor(hit.Target);
            DrawBattleDamagePopup(canvas, theme.Foreground, scale, sceneBounds, camera ??= presentedGuardianMotion?.Camera ?? battle.GuestRenderCameraOutput, anchor, hit.Damage, popup.AgeAt(battle.Tick), hit.NativeResultMarker, hit.SuppressNumericPopup, popup.VerticalLane(), localizeSystemText);
        }
    }

    internal static void DrawBattleDamagePopup(IUiCanvas canvas, UiColor foreground, float scale, Rectangle sceneBounds, SceneCameraPlacement camera, System.Numerics.Vector3 anchor, Ff7BattleDamageResult damage, long age, int? nativeResultMarker = null, bool suppressNumericPopup = false, int verticalLane = 0, Func<string, string, string>? localize = null)
    {
        if (suppressNumericPopup)
        {
            return;
        }
        if (Ff7BattleRenderer.ProjectWorldPoint(camera, sceneBounds.Width, sceneBounds.Height, anchor) is not { } position)
        {
            return;
        }
        string value = damage.Missed ? SystemTextCatalog.Translate(localize, "ff7.hud.miss", "Miss") : nativeResultMarker switch
        {
            -3 => SystemTextCatalog.Translate(localize, "ff7.hud.full-cure", "Full Cure"),
            -2 => SystemTextCatalog.Translate(localize, "ff7.hud.death", "Death"),
            _ => Math.Abs(damage.Damage).ToString(CultureInfo.InvariantCulture)
        };
        float fontSize = 20 * scale;
        float risePerTick = sceneBounds.Height / (12f * Ff7BattleSession.LogicUpdatesPerSecond);
        float rise = age * risePerTick;
        UiSize measured = canvas.MeasureText(value, fontSize, float.PositiveInfinity);
        float laneOffset = verticalLane * (measured.Height + 4 * scale + Ff7BattleDamagePopup.StaggerUpdates * risePerTick);
        UiRect text = new(sceneBounds.X + position.X - measured.Width / 2, sceneBounds.Y + position.Y - measured.Height - rise - laneOffset, measured.Width, measured.Height);
        canvas.OutlinedText(value, fontSize, text, damage.Damage < 0 ? new(255, 255, 0) : foreground, new(0, 0, 0), scale);
    }
}
