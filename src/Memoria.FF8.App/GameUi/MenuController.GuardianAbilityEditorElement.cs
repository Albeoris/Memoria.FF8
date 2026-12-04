using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private sealed class GuardianAbilityEditorElement(MenuController menus) : UiElement
    {
        private readonly List<(UiRect Bounds, Action Click)> targets = [];

        public override bool Key(UiKey key) => key == UiKey.Confirm && menus.NavigateGuardianEditor(MenuInput.Confirm);

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            targets.Clear();
            menus.guardianControls.Clear();
            theme.Panel(canvas, Bounds);
            if (menus.guardianDraft is null)
            {
                canvas.Text(menus.SystemText("ui.drawself.canvas.choose.a.gf.editing.target", "Choose a GF editing target."), 20, Bounds, theme.Foreground);
                return;
            }

            float scale = menus.TextScale;
            float font = 17 * scale;
            float small = 14 * scale;
            float rowHeight = 26 * scale;
            float gap = 9 * scale;
            float x = Bounds.X + gap;
            float width = Math.Max(0, Bounds.Width - gap * 2);
            bool compact = width < 690 * scale;
            float top = Bounds.Y + 7 * scale;
            float buttonHeight = 27 * scale;
            bool previewing = menus.guardianPreview;
            GuardianForceEditorContext context = menus.readGuardianEditor!();
            GuardianForceAbilityComposition composition = menus.GuardianEditorComposition();
            var rows = composition.Templates[menus.guardianSubject];
            int[] catalog = menus.GuardianCatalog();

            float backWidth = (previewing ? 126 : 54) * scale;
            Button("back", previewing ? menus.SystemText("ui.drawself.button.back.to.editor", "Back to editor") : menus.SystemText("ui.drawself.button.back", "Back"), new(x, top, backWidth, buttonHeight), () => menus.NavigateGuardianEditor(MenuInput.Cancel));
            float actionWidth = 83 * scale;
            float primaryWidth = 112 * scale;
            float right = x + width;
            Button("actions", menus.SystemText("ui.drawself.button.actions", "Actions"), new(right - actionWidth, top, actionWidth, buttonHeight), menus.GuardianOpenActions);
            float titleRight = right - actionWidth - gap;
            if (!previewing)
            {
                Button("save", menus.guardianLocal ? menus.SystemText("ui.drawself.button.apply.changes", "Apply changes") : menus.SystemText("ui.drawself.button.save.mod", "Save mod"), new(titleRight - primaryWidth, top, primaryWidth, buttonHeight), () => menus.GuardianTool(menus.guardianLocal ? 10 : 11), primary: true);
                titleRight -= primaryWidth + gap;
                Button("preview", menus.SystemText("ui.drawself.button.preview", "Preview"), new(titleRight - actionWidth, top, actionWidth, buttonHeight), () => menus.GuardianTool(5));
                titleRight -= actionWidth + gap;
            }
            string title = previewing ? menus.SystemText("ui.drawself.title.preview.read.only", "Preview · Read-only") : menus.FormatSystemText("ui.drawself.title.unsaved.template", "{0}{1}", menus.GuardianTargetTitle(), (menus.guardianDraft.Dirty ? menus.SystemText("ui.drawself.title.unsaved", " · Unsaved") : ""));
            if (compact)
            {
                top += buttonHeight + gap / 2;
                Text(title, new(x, top, width, buttonHeight), theme.Foreground);
            }
            else
            {
                Text(title, new(x + backWidth + gap, top, Math.Max(0, titleRight - x - backWidth - gap), buttonHeight), theme.Foreground);
            }
            top += buttonHeight + gap;

            float catalogWidth = previewing ? 0 : width * (compact ? 0.43f : 0.30f);
            float gfX = x + catalogWidth + (previewing ? 0 : gap);
            float gfWidth = Math.Max(0, width - catalogWidth - (previewing ? 0 : gap));
            float paneHeaderHeight = (compact ? 72 : 80) * scale;
            float footerHeight = (compact ? 94 : 115) * scale;
            float bodyTop = top + paneHeaderHeight;
            float footerTop = Math.Max(bodyTop + rowHeight, Bounds.Bottom - footerHeight);
            int visible = Math.Max(1, (int)((footerTop - bodyTop) / rowHeight));
            menus.guardianRowsPerColumn = visible;
            menus.guardianColumns = gfWidth >= 700 * scale ? 2 : 1;
            menus.guardianCatalogCapacity = visible;
            int capacity = visible * menus.guardianColumns;
            menus.guardianCatalogCursor = Math.Clamp(menus.guardianCatalogCursor, 0, Math.Max(0, catalog.Length - 1));
            menus.guardianRowCursor = Math.Clamp(menus.guardianRowCursor, 0, Math.Max(0, rows.Length - 1));
            menus.guardianCatalogScroll = menus.guardianCatalogCursor / visible * visible;
            menus.guardianRowScroll = menus.guardianRowCursor / capacity * capacity;
            menus.guardianCatalogBounds = previewing ? default : new(x, bodyTop, Math.Max(0, catalogWidth - gap), visible * rowHeight);
            menus.guardianRowsBounds = new(gfX, bodyTop, gfWidth, visible * rowHeight);

            if (!previewing)
            {
                string available = compact
                    ? menus.FormatSystemText("workshop.gf.results", "Abilities · {0}", catalog.Length)
                    : menus.FormatSystemText("ui.drawself.canvas.available.abilities.results", "Available abilities \u00B7 {0} results", catalog.Length);
                Text(available, new(x, top, catalogWidth - gap, 23 * scale), PaneColor("catalog"));
                float categoryWidth = Math.Min(110 * scale, catalogWidth * 0.36f);
                float clearWidth = Math.Min(43 * scale, catalogWidth * 0.19f);
                string searchPrompt = compact ? menus.SystemText("ui.modentries.entry.label.search", "Search") : menus.SystemText("ui.drawself.button.search.abilities", "Search abilities…");
                Button("search", menus.guardianSearchEditing ? menus.guardianSearch.Insert(Math.Clamp(menus.guardianSearchCaret, 0, menus.guardianSearch.Length), "|") : menus.guardianSearch.Length == 0 ? searchPrompt : menus.guardianSearch,
                    new(x, top + 24 * scale, Math.Max(0, catalogWidth - categoryWidth - clearWidth - gap * 3), 26 * scale), menus.GuardianStartSearch);
                Button("clear-search", menus.SystemText("ui.drawself.button.clear", "Clear"), new(x + catalogWidth - categoryWidth - clearWidth - gap * 2, top + 24 * scale, clearWidth, 26 * scale), menus.GuardianClearSearch, enabled: menus.guardianSearch.Length > 0);
                Button("category", menus.GuardianCategoryLabel(menus.guardianCategory), new(x + catalogWidth - categoryWidth - gap, top + 24 * scale, categoryWidth, 26 * scale), () => menus.GuardianTool(9));
                canvas.Line(gfX - gap, top, gfX - gap, footerTop + 55 * scale, theme.BorderLight, 1);
            }
            else
            {
                string[] modes = [menus.SystemText("ui.drawself.modes.source", "Source"), menus.guardianLocal ? menus.SystemText("ui.drawself.modes.these.local.changes.only", "These local changes only") : menus.SystemText("ui.drawself.modes.this.mod.only", "This mod only"), menus.SystemText("ui.drawself.modes.current.setup", "Current setup")];
                float modeWidth = Math.Min(200 * scale, gfWidth / 4);
                for (int mode = 0; mode < modes.Length; mode++)
                {
                    int selectedMode = mode;
                    Button("mode-" + mode, modes[mode], new(gfX + mode * (modeWidth + 4 * scale), top, modeWidth, 25 * scale), () =>
                    {
                        menus.guardianPreviewMode = selectedMode;
                        menus.guardianRowCursor = 0;
                        menus.guardianRowScroll = 0;
                        menus._view = null;
                    }, active: menus.guardianPreviewMode == mode);
                }
                if (menus.guardianPreviewMode == 2)
                {
                    float includeX = gfX + 3 * (modeWidth + 4 * scale);
                    Button("include", menus.FormatSystemText("ui.drawself.button.x.template", "{0}Include selected layer", (menus.guardianWithoutLayer ? "[ ] " : menus.SystemText("ui.drawself.button.x", "[x] "))), new(includeX, top, Math.Max(0, gfX + gfWidth - includeX), 25 * scale), () => menus.GuardianTool(7));
                }
                top += 28 * scale;
                bodyTop += 28 * scale;
                visible = Math.Max(1, (int)((footerTop - bodyTop) / rowHeight));
                menus.guardianRowsPerColumn = visible;
                capacity = visible * menus.guardianColumns;
                menus.guardianRowScroll = menus.guardianRowCursor / capacity * capacity;
                menus.guardianRowsBounds = new(gfX, bodyTop, gfWidth, visible * rowHeight);
            }

            float gfButton = 28 * scale;
            Button("previous-gf", "‹", new(gfX, top, gfButton, 25 * scale), () => menus.NavigateGuardianEditor(MenuInput.PageLeft));
            string acquired = context.Current is null ? "" : (context.Current.GuardianForces[menus.guardianSubject].Flags & 1) != 0 ? menus.SystemText("guardian.ability.acquired", " · Acquired") : menus.SystemText("guardian.ability.not-acquired", " · Not acquired");
            Button("gf", menus.guardianEditorName!(menus.guardianSubject) + acquired + menus.FormatSystemText("ui.drawself.button.entries", " \u00B7 {0} entries", rows.Length), new(gfX + gfButton + 3 * scale, top, gfWidth - gfButton * 2 - 6 * scale, 25 * scale), () => menus.GuardianTool(15), active: menus.guardianFocus == "rows");
            Button("next-gf", "›", new(gfX + gfWidth - gfButton, top, gfButton, 25 * scale), () => menus.NavigateGuardianEditor(MenuInput.PageRight));

            if (previewing)
            {
                Text(menus.GuardianPreviewStatus(), new(gfX, top + 27 * scale, gfWidth, 22 * scale), theme.Muted, small);
            }
            float columnWidth = gfWidth / menus.guardianColumns;
            for (int column = 0; column < menus.guardianColumns; column++)
            {
                float columnX = gfX + column * columnWidth;
                Text("#", new(columnX + 3 * scale, bodyTop - 25 * scale, 28 * scale, 22 * scale), theme.Muted, small);
                Text(menus.SystemText("ui.drawself.canvas.ability", "Ability"), new(columnX + 34 * scale, bodyTop - 25 * scale, Math.Max(0, columnWidth - 138 * scale), 22 * scale), PaneColor("rows"), small);
                Text(menus.SystemText("ui.drawself.canvas.start.learned", "Start learned"), new(columnX + columnWidth - 100 * scale, bodyTop - 25 * scale, 98 * scale, 22 * scale), theme.Muted, small);
                if (column > 0)
                {
                    canvas.Line(columnX - 3 * scale, bodyTop - 25 * scale, columnX - 3 * scale, footerTop, theme.Muted, 0.5f);
                }
            }

            if (!previewing)
            {
                float catalogBodyWidth = Math.Max(0, catalogWidth - gap * 2);
                Text(menus.SystemText("ui.drawself.canvas.ability", "Ability"), new(x + 3 * scale, bodyTop - 25 * scale, Math.Max(0, catalogBodyWidth - 101 * scale), 22 * scale), PaneColor("catalog"), small);
                Text(menus.SystemText("ui.drawself.canvas.ap", "AP"), new(x + catalogBodyWidth - 101 * scale, bodyTop - 25 * scale, 47 * scale, 22 * scale), theme.Muted, small);
                Text(menus.SystemText("ui.drawself.canvas.present", "Present"), new(x + catalogBodyWidth - 54 * scale, bodyTop - 25 * scale, 54 * scale, 22 * scale), theme.Muted, small);
                menus.guardianControls.Add(("catalog", () => menus.NavigateGuardianEditor(MenuInput.Confirm)));
                for (int slot = 0; slot < visible && menus.guardianCatalogScroll + slot < catalog.Length; slot++)
                {
                    int index = menus.guardianCatalogScroll + slot;
                    int ability = catalog[index];
                    bool present = menus.guardianDraft.Preview.Templates[menus.guardianSubject].Any(entry => entry.Ability == ability);
                    UiRect rect = new(x, bodyTop + slot * rowHeight, Math.Max(0, catalogWidth - gap * 2), rowHeight);
                    Row(rect, menus.guardianCatalogCursor == index, "catalog");
                    float apWidth = 47 * scale;
                    float presentWidth = 54 * scale;
                    Text(menus.guardianAbilityName!(ability), new(rect.X + 3 * scale, rect.Y, Math.Max(0, rect.Width - apWidth - presentWidth), rowHeight), present ? theme.Muted : theme.Foreground);
                    Text(menus.FormatSystemText("ui.drawself.canvas.ap.alternate.template", "{0} AP", context.Source.MenuDefinitions.AbilityPoints[ability]), new(rect.Right - apWidth - presentWidth, rect.Y, apWidth, rowHeight), theme.Muted, small);
                    Text(present ? "✓" : "", new(rect.Right - presentWidth, rect.Y, presentWidth, rowHeight), theme.Muted, small);
                    targets.Add((rect, () => menus.GuardianSelectCatalog(index)));
                }
                if (catalog.Length == 0)
                {
                    Text(menus.SystemText("ui.drawself.canvas.no.abilities.match", "No abilities match."), menus.guardianCatalogBounds, theme.Muted);
                }
                Pager(true, x, Math.Max(0, catalogWidth - gap * 2), catalog.Length, visible, menus.guardianCatalogScroll);
                float localY = footerTop + 28 * scale;
                float half = Math.Max(0, (catalogWidth - gap * 2 - 4 * scale) / 2);
                Button("add", menus.SystemText("ui.drawself.button.add", "Add"), new(x, localY, half, 25 * scale), () => menus.GuardianTool(0), enabled: menus.GuardianCatalogCanAdd && menus.guardianPending is null);
                Button("replace", menus.SystemText("ui.drawself.button.replace", "Replace"), new(x + half + 4 * scale, localY, half, 25 * scale), () => menus.GuardianTool(1), enabled: menus.GuardianCatalogCanAdd && rows.Length > 0 && menus.guardianPending is null);
            }

            menus.guardianControls.Add(("rows", () => menus.NavigateGuardianEditor(MenuInput.Confirm)));
            for (int slot = 0; slot < capacity && menus.guardianRowScroll + slot < rows.Length; slot++)
            {
                int index = menus.guardianRowScroll + slot;
                GuardianForceAbilityTemplate entry = rows[index];
                int column = slot / visible;
                int row = slot % visible;
                UiRect rect = new(gfX + column * columnWidth, bodyTop + row * rowHeight, columnWidth - 5 * scale, rowHeight);
                Row(rect, menus.guardianRowCursor == index, "rows");
                bool dirty = !previewing && menus.guardianDraft.RowDirty(menus.guardianSubject, entry.Ability);
                bool anchor = menus.guardianPending?.StartsWith("swap", StringComparison.Ordinal) == true && menus.guardianPendingAbility == entry.Ability;
                UiColor color = dirty ? new(255, 125, 125) : theme.Foreground;
                Text((index + 1).ToString(), new(rect.X + 3 * scale, rect.Y, 28 * scale, rowHeight), theme.Muted, small);
                Text((anchor ? "↔ " : dirty ? "* " : "") + menus.guardianAbilityName!(entry.Ability), new(rect.X + 34 * scale, rect.Y, Math.Max(0, rect.Width - 139 * scale), rowHeight), color);
                UiRect checkbox = new(rect.Right - 83 * scale, rect.Y + 2 * scale, 24 * scale, rowHeight - 4 * scale);
                canvas.Fill(checkbox, new UiColor(30, 34, 43));
                canvas.Line(checkbox.X, checkbox.Y, checkbox.Right, checkbox.Y, theme.Muted, 1);
                Text(entry.InitialLearned ? "✓" : "", checkbox, color);
                if (!previewing && menus.guardianPending is null)
                {
                    targets.Add((checkbox, () => menus.GuardianToggleRow(index)));
                }
                targets.Add((rect, () => menus.GuardianSelectRow(index)));
            }
            if (rows.Length == 0)
            {
                Text(menus.SystemText("ui.drawself.canvas.no.abilities.in.this.gf", "No abilities in this GF."), menus.guardianRowsBounds, theme.Muted);
            }
            Pager(false, gfX, gfWidth, rows.Length, capacity, menus.guardianRowScroll);
            if (!previewing)
            {
                float localY = footerTop + 28 * scale;
                if (menus.guardianPending is not null)
                {
                    float cancelWidth = 73 * scale;
                    float commitWidth = 120 * scale;
                    string operation = menus.guardianPending.StartsWith("swap", StringComparison.Ordinal) ? menus.SystemText("ui.drawself.operation.swap.entries", "Swap entries") : menus.SystemText("ui.drawself.operation.replace.ability", "Replace ability");
                    Text(menus.GuardianOperationText(), new(gfX, localY, Math.Max(0, gfWidth - commitWidth - cancelWidth - gap * 2), 25 * scale), theme.Foreground, small);
                    Button("operation-confirm", operation, new(gfX + gfWidth - commitWidth - cancelWidth - gap, localY, commitWidth, 25 * scale), menus.GuardianConfirmOperation, enabled: menus.GuardianCanCommitOperation);
                    Button("operation-cancel", menus.SystemText("ui.drawself.button.cancel", "Cancel"), new(gfX + gfWidth - cancelWidth, localY, cancelWidth, 25 * scale), menus.GuardianCancelOperation);
                }
                else
                {
                    Button("swap", menus.SystemText("ui.drawself.button.swap", "Swap"), new(gfX, localY, 80 * scale, 25 * scale), () => menus.GuardianTool(2), enabled: rows.Length > 1);
                    Button("undo", menus.GuardianUndoText(), new(gfX + 84 * scale, localY, 130 * scale, 25 * scale), () => menus.GuardianTool(3), enabled: menus.GuardianSelectedRow is { } selected && menus.guardianDraft.RowDirty(menus.guardianSubject, selected.Ability));
                }
            }

            int selectedAbility = menus.guardianPane == 0 && !previewing ? catalog.ElementAtOrDefault(menus.guardianCatalogCursor) : rows.ElementAtOrDefault(menus.guardianRowCursor)?.Ability ?? 0;
            float detailsY = footerTop + 56 * scale;
            string detail = menus.guardianAbilityName!(selectedAbility) + " · " + menus.guardianAbilityDescription!(selectedAbility).Replace('\n', ' ');
            string diagnostics = string.Join(" · ", composition.Outcomes.Where(outcome => outcome.GuardianForce == menus.guardianSubject && outcome.Status is not ("Applied" or "AlreadySatisfied")).Take(1).Select(outcome => outcome.FormatMessage(menus.SystemText)));
            GuardianForceAbilityTemplate? selectedEntry = rows.FirstOrDefault(entry => entry.Ability == selectedAbility);
            NativeGuardianForceAbility? current = context.Current?.GuardianForceAbilities(menus.guardianSubject).FirstOrDefault(entry => entry.Ability == selectedAbility);
            string currentState = current is null ? "" : current.Learned ? menus.SystemText("ui.drawself.currentstate.current.learned", " · Current: Learned") : menus.FormatSystemText("ui.drawself.currentstate.current.ap", " \u00B7 Current: {0}/{1} AP", current.Progress, current.RequiredPoints);
            string condition = selectedEntry is null ? "" : !selectedEntry.SupportedCondition ? menus.SystemText("ui.drawself.condition.unsupported.source.condition.inspect.details", " · Unsupported source condition: inspect Details") : selectedEntry.PrerequisiteAbility is int prerequisite ? menus.FormatSystemText("ui.drawself.condition.requires.template", " \u00B7 Requires {0}", menus.guardianAbilityName!(prerequisite)) : selectedEntry.RequiredLevel > 1 ? menus.FormatSystemText("ui.drawself.condition.requires.gf.level.template", " \u00B7 Requires GF level {0}", selectedEntry.RequiredLevel) : "";
            string secondLine = menus.FormatSystemText("ui.drawself.secondline.start.learned.affects.the.authored.starting.state.current.template", "Start learned affects the authored starting state; current AP stays unchanged.{0}{1}", currentState, condition);
            if (menus.guardianPending is not null)
            {
                secondLine = menus.GuardianOperationText() + currentState;
            }
            else if (diagnostics.Length > 0)
            {
                secondLine = diagnostics;
            }
            else if (!string.IsNullOrWhiteSpace(menus.Message))
            {
                secondLine = menus.Message;
            }
            bool showContextInsteadOfDescription = compact && (menus.guardianPending is not null || diagnostics.Length > 0 || !string.IsNullOrWhiteSpace(menus.Message));
            Text(showContextInsteadOfDescription ? secondLine : detail, new(x, detailsY, Math.Max(0, width - 77 * scale), 22 * scale), theme.Foreground, small);
            if (!compact)
            {
                Text(secondLine, new(x, detailsY + 21 * scale, Math.Max(0, width - 77 * scale), 19 * scale), theme.Muted, small);
            }
            Button("details", menus.SystemText("ui.drawself.button.details", "Details"), new(x + width - 73 * scale, detailsY, 73 * scale, 25 * scale), menus.GuardianDetails);
            string tabBinding = menus.guardianBinding!(ControlAction.UiTab);
            if (string.IsNullOrWhiteSpace(tabBinding) || tabBinding.Equals("Unbound", StringComparison.OrdinalIgnoreCase))
            {
                tabBinding = "Tab / Shift+Tab";
            }
            string confirmHint = menus.GuardianConfirmHint();
            string hints = menus.FormatSystemText("ui.drawself.hints.next.control.template", "{0}: {1} \u00B7 {2}: next control \u00B7 {3}: Actions \u00B7 \u2190/\u2192: page", menus.guardianBinding!(ControlAction.Confirm), confirmHint, tabBinding, menus.guardianBinding!(ControlAction.Menu));
            if (!compact)
            {
                Text(hints, new(x, Bounds.Bottom - 22 * scale, width, 20 * scale), theme.Muted, 13 * scale);
            }

            string[] controlOrder = previewing
                ? ["back", "actions", "mode-0", "mode-1", "mode-2", "include", "previous-gf", "gf", "next-gf", "rows", "gf-prev-page", "gf-next-page", "details"]
                : ["back", "preview", "save", "actions", "search", "clear-search", "category", "catalog", "catalog-previous", "catalog-next", "add", "replace", "previous-gf", "gf", "next-gf", "rows", "gf-prev-page", "gf-next-page", "swap", "undo", "operation-confirm", "operation-cancel", "details"];
            menus.guardianControls.Sort((left, right) => Array.IndexOf(controlOrder, left.Id).CompareTo(Array.IndexOf(controlOrder, right.Id)));

            UiColor PaneColor(string id) => menus.guardianFocus == id ? theme.Foreground : theme.Muted;
            void Text(string value, UiRect rect, UiColor color, float? size = null)
            {
                canvas.Text(value, size ?? font, rect, color, UiAlignment.Center, UiTextFlow.SingleLine);
            }
            void Button(string id, string value, UiRect rect, Action action, bool primary = false, bool active = false, bool enabled = true)
            {
                bool focused = menus.guardianFocus == id;
                canvas.Fill(rect, focused ? theme.Highlight : primary ? new UiColor(62, 78, 105) : active ? new UiColor(58, 62, 75) : new UiColor(30, 34, 43));
                if (focused)
                {
                    canvas.Line(rect.X, rect.Bottom - 1, rect.Right, rect.Bottom - 1, theme.Foreground, 2);
                }
                UiRect textBounds = rect.Inset(3 * scale);
                float fontSize = compact && id == "clear-search" ? 12 * scale : small;
                Text(value, textBounds, enabled ? theme.Foreground : theme.Muted, fontSize);
                if (enabled)
                {
                    menus.guardianControls.Add((id, action));
                    targets.Add((rect, () =>
                    {
                        menus.GuardianFocus(id);
                        action();
                    }));
                }
            }
            void Row(UiRect rect, bool selected, string pane)
            {
                if (selected)
                {
                    canvas.Fill(rect, menus.guardianFocus == pane ? theme.Highlight : new UiColor(55, 58, 66));
                    if (menus.guardianFocus == pane)
                    {
                        canvas.Fill(new(rect.X, rect.Y + 2 * scale, 2 * scale, rect.Height - 4 * scale), theme.Foreground);
                    }
                }
                canvas.Line(rect.X, rect.Bottom - 1, rect.Right, rect.Bottom - 1, new UiColor(95, 95, 102), 0.5f);
            }
            void Pager(bool isCatalog, float left, float paneWidth, int count, int pageCapacity, int start)
            {
                float arrowWidth = 30 * scale;
                Button(isCatalog ? "catalog-previous" : "gf-prev-page", "‹", new(left, footerTop, arrowWidth, 25 * scale), () => menus.GuardianPage(isCatalog, -1), enabled: start > 0);
                string range = count == 0 ? "0 / 0" : $"{start + 1}–{Math.Min(count, start + pageCapacity)} / {count}";
                int pageCount = Math.Max(1, (count + pageCapacity - 1) / pageCapacity);
                string page = compact && isCatalog ? range : range + menus.FormatSystemText("ui.drawself.canvas.page", " \u00B7 Page {0}/{1}", start / pageCapacity + 1, pageCount);
                Text(page, new(left + arrowWidth + 2 * scale, footerTop, Math.Max(0, paneWidth - arrowWidth * 2 - 4 * scale), 25 * scale), theme.Foreground, small);
                Button(isCatalog ? "catalog-next" : "gf-next-page", "›", new(left + paneWidth - arrowWidth, footerTop, arrowWidth, 25 * scale), () => menus.GuardianPage(isCatalog, 1), enabled: start + pageCapacity < count);
            }
        }

        public override void Pointer(float x, float y)
        {
            foreach (var target in targets)
            {
                if (target.Bounds.Contains(x, y))
                {
                    target.Click();
                    return;
                }
            }
        }
    }
}
