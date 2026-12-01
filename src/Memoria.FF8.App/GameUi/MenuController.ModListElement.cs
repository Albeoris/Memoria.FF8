using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private sealed class ModListElement : UiElement
    {
        private readonly MenuController menus;
        private readonly ModServiceView snapshot;
        private readonly ModPackageView[] packages;
        private readonly Dictionary<string, UiElement> controls = new();
        private readonly ModTable table;
        private readonly UiScrollPanel description;
        private readonly UiLabel title;
        private readonly UiLabel noticeLabel;
        private readonly UiLabel pageLabel;
        private readonly UiLabel footerLabel;
        private UiRect inspector;
        private UiRect banner;
        private bool wide;
        private float unit;
        private float rowHeight;
        private int first;
        private int selected;
        private readonly Func<string?> readNotice;
        private readonly bool hasLibraryActivity;
        private string? notice => readNotice();

        public ModListElement(MenuController menus)
        {
            this.menus = menus;
            title = menus.Label(menus.SystemText("ui.drawself.canvas.mods", "Mods"), 25, UiTextFlow.Wrap);
            noticeLabel = menus.Label("", 16, UiTextFlow.Wrap);
            pageLabel = menus.Label("", 15, UiTextFlow.Wrap);
            footerLabel = menus.Label("", 14, UiTextFlow.Wrap);
            pageLabel.Muted = true;
            footerLabel.Muted = true;
            foreach (UiLabel label in new[] { title, noticeLabel, pageLabel, footerLabel })
            {
                label.VerticalTextAlignment = UiAlignment.Center;
                Children.Add(label);
            }
            snapshot = menus.modService!.View;
            packages = menus.FilteredModViews();
            if (!packages.Any(view => view.Package.Id.Equals(menus.selectedModId, StringComparison.OrdinalIgnoreCase)))
            {
                menus.selectedModId = packages.FirstOrDefault()?.Package.Id;
            }
            selected = Math.Max(0, Array.FindIndex(packages, view => view.Package.Id.Equals(menus.selectedModId, StringComparison.OrdinalIgnoreCase)));
            if (packages.Length > 0)
            {
                menus.SelectMod(packages[selected].Package.Id);
            }
            Button("installed-tab", menus.SystemText("mods.list.installed.mods", "Installed Mods"), () => { });
            Button("create-tab", menus.SystemText("mods.list.create.mods", "Create Mods"), () => menus.Push("mods-create"));
            if (menus.modLibrary is not null)
            {
                Button("catalog-tab", menus.SystemText("mods.library.catalog", "Catalog"), () => menus.Push("mods-catalog"));
                Button("downloads-tab", menus.SystemText("mods.library.downloads", "Downloads"), () => menus.Push("mods-downloads"));
            }
            Button("mod-refresh", menus.SystemText("mods.list.refresh", "Refresh"), () => menus.Execute(new("mod-refresh")));
            controls["mod-refresh"].Enabled = snapshot.Outcome != ModUpdateOutcome.Updating;
            Button("mod-actions", menus.SystemText("mods.list.actions", "Actions"), () => menus.Push("mods-actions"));
            Button("mod-search", menus.modSearch.Length == 0 ? menus.SystemText("mods.list.search.mods", "Search mods…") : menus.modSearch, () => menus.Push("mods-search"));
            Choice("mod-filter", menus.ModFilterLabels(), menus.modFilter, value =>
            {
                menus.modFilter = value;
                menus.RestoreModSelection(true);
            });
            Choice("mod-format", menus.ModFormatLabels(), menus.modFormat, value =>
            {
                menus.modFormat = value;
                menus.RestoreModSelection(true);
            });
            Button("mod-clear", menus.SystemText("mods.list.clear", "Clear"), () => menus.Execute(new("mod-clear")));
            controls["mod-clear"].Visible = menus.modSearch.Length != 0 || menus.modFilter != 0 || menus.modFormat != 0;
            readNotice = () => snapshot.Outcome switch
            {
                ModUpdateOutcome.Updating => menus.SystemText("mods.list.updating.mods", "Updating mods…"),
                ModUpdateOutcome.ReviewRequired => menus.SystemText("mods.list.gf.changes.require.review.current.resources.remain.in.use", "GF changes require review. Current resources remain in use."),
                ModUpdateOutcome.Blocked => menus.SystemText("mods.list.changes.blocked.current.resources.remain.in.use", "Changes blocked. Current resources remain in use."),
                ModUpdateOutcome.Failed => menus.SystemText("mods.list.changes.could.not.be.applied.current.resources.remain.in.use", "Changes could not be applied. Current resources remain in use."),
                ModUpdateOutcome.PublishedWithWarnings => snapshot.Diagnostics.Any(diagnostic => diagnostic.Code == "resource-rejected") ? menus.SystemText("mods.list.mods.applied.some.replacement.resources.were.rejected", "Mods applied. Some replacement resources were rejected.") : menus.SystemText("mods.list.mods.applied.a.follow.up.action.reported.a.problem", "Mods applied. A follow-up action reported a problem."),
                _ => snapshot.Diagnostics.Count > 0 ? menus.SystemText("mods.list.mod.diagnostics.are.available", "Mod diagnostics are available.") : null
            };
            Button("mod-review", menus.HasModReview ? menus.SystemText("mods.list.review.changes", "Review changes") : menus.SystemText("mods.list.review.details", "Review details"), () => menus.Push(menus.HasModReview ? "gf-mod-review" : "mods-diagnostics"));
            controls["mod-review"].Visible = notice is not null;
            table = new ModTable(this) { Id = "commands", Focusable = true };
            TrackFocus(table);
            controls.Add("commands", table);
            Children.Add(table);
            description = new UiScrollPanel { Id = "installed-mod-description", MeasureContent = true, OffsetChanged = offset => menus.installedModInspectorOffset = offset };
            description.Children.Add(menus.Label(string.Join("\n", menus.ModDetails()), 17, UiTextFlow.Wrap));
            TrackFocus(description);
            Children.Add(description);
            menus.installedModInspectorScroll = description;
            Button("mod-inspector", menus.SettingsText("details", "Details"), () =>
            {
                if (wide)
                {
                    menus.BuildView().Focus(description);
                    return;
                }
                menus.modInspectorOpen = !menus.modInspectorOpen;
                menus._view = null;
            });
            Button("mod-selected-toggle", menus.SystemText("mods.list.enable.disable", "Enable / Disable"), () => menus.Execute(new("mod-selected-toggle")));
            Button("mod-diagnostics", menus.SystemText("mods.list.view.diagnostics", "View diagnostics"), () => menus.Push("mods-diagnostics"));
            Button("mod-preview", menus.SystemText("mods.library.preview", "Preview changes"), () =>
            {
                if (packages.ElementAtOrDefault(selected) is { Package: { } package } && menus.HasInstalledModPreview(package))
                {
                    menus.OpenModPreview(null, package);
                }
            });
            Button("mod-settings", menus.SystemText("mods.settings.title", "Settings"), () => menus.Execute(new("mod-settings-open")));
            Button("mod-delete-local", menus.SystemText("mods.package.delete", "Delete"), () =>
            {
                if (packages.ElementAtOrDefault(selected) is { Package: { } package })
                {
                    menus.ConfirmLocalModDeletion(package);
                }
            });
            Button("mod-prev", menus.SystemText("mods.list.previous", "← Previous"), () => menus.MoveModSelection(-1, true));
            Button("mod-next", menus.SystemText("mods.list.next", "Next →"), () => menus.MoveModSelection(1, true));
            Button("mod-auto", (snapshot.AutoEnableNewMods ? "☑ " : "☐ ") + menus.SystemText("mods.list.automatically.enable.new.mods", "Automatically enable new mods"), () => menus.Execute(new("mod-auto")));
            if (menus.OrdinaryJobs.FirstOrDefault(job => !job.IsHistory) is { } active)
            {
                hasLibraryActivity = true;
                Button("mod-library-activity", menus.SystemText("mods.library.downloads", "Downloads") + " · " + active.Entry.Name + " · " + menus.LibraryJobPhase(active), () => menus.Push("mods-downloads"));
            }
        }

        private void TrackFocus(UiElement element)
        {
            element.FocusChanged = focused =>
            {
                if (focused)
                {
                    menus.modFocusedControlId = element.Id!;
                }
            };
        }

        private void Button(string id, string text, Action action)
        {
            UiButton button = new() { Id = id, Text = text, Click = action, TextInset = 10, DrawBackground = true, FontSize = 17 * menus.TextScale, TextFlow = UiTextFlow.Wrap };
            TrackFocus(button);
            controls.Add(id, button);
            Children.Add(button);
        }

        private void Choice(string id, string[] items, int selectedIndex, Action<int> changed)
        {
            UiChoiceRow choice = new() { Id = id, Items = items, SelectedIndex = selectedIndex, LabelWidthRatio = 0, TextInset = 0, RightInset = 0, MaxVisibleItems = 1, FontSize = 17 * menus.TextScale, SelectionChanged = changed };
            TrackFocus(choice);
            controls.Add(id, choice);
            Children.Add(choice);
        }

        private void Place(string id, float x, float y, float width, float height)
        {
            controls[id].Arrange(new UiRect(x, y, Math.Max(0, width), Math.Max(0, height)));
        }

        private float BarHeight(params (string Id, float Width)[] items)
        {
            return Math.Max(32 * unit, items.Where(item => controls[item.Id].Visible)
                .Select(item => controls[item.Id].Measure(new UiSize(Math.Max(0, item.Width), float.PositiveInfinity)).Height)
                .DefaultIfEmpty().Max());
        }

        public override void Arrange(UiRect bounds)
        {
            bounds = UiSettingsWorkspace.CenteredBounds(bounds);
            Bounds = bounds;
            unit = menus.TextScale;
            const float gap = 8;
            float x = bounds.X + 14;
            float right = bounds.Right - 14;
            float width = Math.Max(0, right - x);
            bool condensed = bounds.Height < 350 * unit || width < 600 * unit;
            wide = width >= 940 * MathF.Sqrt(Math.Max(1, unit));
            float top = bounds.Y + 10;
            float headerButton = Math.Min(width * 0.24f, 154 * unit);
            string[] tabs = menus.modLibrary is null ? ["installed-tab", "create-tab"] : ["installed-tab", "catalog-tab", "downloads-tab", "create-tab"];
            float tabWidth = Math.Max(0, Math.Min((width - (tabs.Length - 1) * gap) / tabs.Length, 258 * unit));
            float tabStrip = tabs.Length * tabWidth + (tabs.Length - 1) * gap;
            bool combineHeader = width - headerButton * 2 - tabStrip >= 140 * unit + gap * 3;
            float titleWidth = Math.Max(0, width - headerButton * 2 - gap * (combineHeader ? 3 : 2) - (combineHeader ? tabStrip : 0));
            float height = Math.Max(title.Measure(new UiSize(titleWidth, float.PositiveInfinity)).Height, BarHeight(("mod-refresh", headerButton), ("mod-actions", headerButton)));
            float tabHeight = BarHeight(tabs.Select(id => (id, tabWidth)).ToArray());
            if (combineHeader)
            {
                height = Math.Max(height, tabHeight);
                tabHeight = height;
            }
            title.Arrange(new UiRect(x, top, titleWidth, height));
            Place("mod-refresh", right - headerButton * 2 - gap, top, headerButton, height);
            Place("mod-actions", right - headerButton, top, headerButton, height);
            float tabY = combineHeader ? top : top + height + gap;
            float tabX = combineHeader ? x + titleWidth + gap : x;
            for (int index = 0; index < tabs.Length; index++)
            {
                Place(tabs[index], tabX + index * (tabWidth + gap), tabY, tabWidth, tabHeight);
            }
            top = tabY + tabHeight + gap;

            foreach (string id in new[] { "mod-search", "mod-filter", "mod-format", "mod-clear" })
            {
                controls[id].Visible = !condensed && (id != "mod-clear" || menus.modSearch.Length != 0 || menus.modFilter != 0 || menus.modFormat != 0);
            }
            if (!condensed)
            {
                float statusWidth = Math.Min(width * 0.27f, 220 * unit);
                float formatWidth = Math.Min(width * 0.21f, 155 * unit);
                float clearWidth = controls["mod-clear"].Visible ? Math.Min(width * 0.16f, 130 * unit) : 0;
                float searchWidth = Math.Max(0, width - statusWidth - formatWidth - clearWidth - gap * (clearWidth > 0 ? 3 : 2));
                height = BarHeight(("mod-search", searchWidth), ("mod-filter", statusWidth), ("mod-format", formatWidth), ("mod-clear", clearWidth));
                Place("mod-search", x, top, searchWidth, height);
                Place("mod-filter", x + searchWidth + gap, top, statusWidth, height);
                Place("mod-format", x + searchWidth + statusWidth + gap * 2, top, formatWidth, height);
                Place("mod-clear", right - clearWidth, top, clearWidth, height);
                top += height + gap;
            }

            noticeLabel.Text = notice ?? "";
            noticeLabel.Visible = noticeLabel.Text.Length > 0;
            banner = new UiRect(x, top, width, 0);
            if (noticeLabel.Visible)
            {
                float reviewWidth = Math.Min(width * 0.4f, 230 * unit);
                float noticeWidth = Math.Max(0, width - reviewWidth - gap * 3);
                height = Math.Max(noticeLabel.Measure(new UiSize(noticeWidth, float.PositiveInfinity)).Height + gap, BarHeight(("mod-review", reviewWidth)));
                banner = new UiRect(x, top, width, height);
                noticeLabel.Arrange(new UiRect(x + gap, top, noticeWidth, height));
                Place("mod-review", right - reviewWidth, top, reviewWidth, height);
                top += height + gap;
            }

            controls["mod-auto"].Visible = !condensed;
            float pageButtonWidth = Math.Min(width * 0.2f, 152 * unit);
            float detailsWidth = Math.Min(width * 0.22f, 164 * unit);
            float pagerHeight = BarHeight(("mod-inspector", detailsWidth), ("mod-prev", pageButtonWidth), ("mod-next", pageButtonWidth));
            float autoWidth = Math.Min(width * 0.56f, 430 * unit);
            float accessoryHeight = 0;
            footerLabel.Visible = controls["mod-auto"].Visible && !hasLibraryActivity;
            footerLabel.Text = menus.modService?.GetPackageLockReason(menus.selectedModId ?? "") ?? menus.FormatSystemText("mods.library.installed-hints", "Explicit choices are kept · {0} {1} · {2} Details",
                menus.CurrentBindingText(ControlAction.Confirm), SelectedHasComponentSettings ? menus.SystemText("mods.settings.title", "Settings") : SelectedRequestedEnabled ? menus.SystemText("ui.drawself.canvas.disable", "Disable") : menus.SystemText("ui.drawself.canvas.enable", "Enable"), menus.CurrentBindingText(ControlAction.Card));
            if (controls["mod-auto"].Visible || hasLibraryActivity)
            {
                float currentActionWidth = controls["mod-auto"].Visible ? autoWidth : 0;
                float accessoryWidth = Math.Max(0, width - currentActionWidth - (currentActionWidth > 0 ? gap : 0));
                accessoryHeight = hasLibraryActivity ? BarHeight(("mod-auto", currentActionWidth), ("mod-library-activity", accessoryWidth))
                    : Math.Max(BarHeight(("mod-auto", currentActionWidth)), footerLabel.Measure(new UiSize(accessoryWidth, float.PositiveInfinity)).Height);
                float accessoryY = bounds.Bottom - gap - accessoryHeight;
                Place("mod-auto", x, accessoryY, currentActionWidth, accessoryHeight);
                if (hasLibraryActivity)
                {
                    Place("mod-library-activity", right - accessoryWidth, accessoryY, accessoryWidth, accessoryHeight);
                }
                else
                {
                    footerLabel.Arrange(new UiRect(right - accessoryWidth, accessoryY, accessoryWidth, accessoryHeight));
                }
            }

            float pagerY = bounds.Bottom - gap - pagerHeight - (accessoryHeight > 0 ? accessoryHeight + gap : 0);
            float bottom = Math.Max(top, pagerY - gap);
            float tableWidth = wide ? width * 0.64f : width;
            inspector = new UiRect(x + tableWidth + gap, top, Math.Max(0, width - tableWidth - gap), Math.Max(0, bottom - top));
            rowHeight = (tableWidth < 800 * unit ? 44 : width >= 1440 * unit ? 28 : 32) * unit;
            menus.modPageSize = Math.Max(1, (int)((bottom - top - 28 * unit) / rowHeight));
            first = selected / menus.modPageSize * menus.modPageSize;
            menus.modTableBounds = new UiRect(x, top, tableWidth, Math.Max(0, bottom - top));
            table.Arrange(menus.modTableBounds);

            Place("mod-inspector", x, pagerY, detailsWidth, pagerHeight);
            Place("mod-prev", right - pageButtonWidth * 2 - gap, pagerY, pageButtonWidth, pagerHeight);
            Place("mod-next", right - pageButtonWidth, pagerY, pageButtonWidth, pagerHeight);
            controls["mod-prev"].Enabled = first > 0;
            controls["mod-next"].Enabled = first + menus.modPageSize < packages.Length;
            pageLabel.Text = menus.FormatSystemText("mods.library.page", "{0}–{1} of {2} · {3}/{4}", packages.Length == 0 ? 0 : first + 1,
                Math.Min(packages.Length, first + menus.modPageSize), packages.Length, first / menus.modPageSize + 1, Math.Max(1, (packages.Length + menus.modPageSize - 1) / menus.modPageSize));
            pageLabel.Arrange(new UiRect(x + detailsWidth + gap, pagerY, Math.Max(0, width - detailsWidth - pageButtonWidth * 2 - gap * 3), pagerHeight));

            bool showInspector = wide || menus.modInspectorOpen;
            controls["commands"].Visible = wide || !showInspector;
            if (!wide && showInspector)
            {
                inspector = menus.modTableBounds;
            }
            ArrangeInspector(showInspector, gap);
        }

        private void ArrangeInspector(bool showInspector, float gap)
        {
            description.Visible = showInspector;
            controls["mod-selected-toggle"].Visible = showInspector && packages.Length > 0 && !SelectedHasComponentSettings;
            controls["mod-diagnostics"].Visible = showInspector;
            controls["mod-preview"].Visible = showInspector && packages.ElementAtOrDefault(selected) is { Package: { } previewPackage } && menus.HasInstalledModPreview(previewPackage);
            controls["mod-settings"].Visible = showInspector && menus.HasSelectedModSettings;
            controls["mod-delete-local"].Visible = showInspector && menus.localModDeletion is null && packages.ElementAtOrDefault(selected) is { Package: { } localPackage }
                && menus.modService?.CanDeleteLocalPackage(localPackage) == true;
            controls["mod-selected-toggle"].Enabled = packages.ElementAtOrDefault(selected) is { CanToggle: true } selectedPackage && menus.modService?.GetPackageLockReason(selectedPackage.Package.Id) is null;
            if (!showInspector)
            {
                return;
            }

            if (packages.ElementAtOrDefault(selected) is { } package)
            {
                ((UiButton)controls["mod-selected-toggle"]).Text = package.Package.RequestedEnabled ? menus.SystemText("ui.arrange.text.disable", "Disable") : menus.SystemText("ui.arrange.text.enable", "Enable");
            }
            float width = Math.Max(0, inspector.Width - gap * 2);
            float left = inspector.X + gap;
            float half = Math.Max(0, (width - gap) / 2);
            float toggleWidth = controls["mod-selected-toggle"].Visible ? controls["mod-settings"].Visible ? half : width : 0;
            float settingsWidth = controls["mod-settings"].Visible ? toggleWidth > 0 ? half : width : 0;
            string[] lowerActions = new[] { "mod-diagnostics", "mod-preview", "mod-delete-local" }
                .Where(id => controls[id].Visible).ToArray();
            float lowerWidth = Math.Max(0, (width - gap * (lowerActions.Length - 1)) / lowerActions.Length);
            float lowerHeight = BarHeight(lowerActions.Select(id => (id, lowerWidth)).ToArray());
            float lowerY = inspector.Bottom - gap - lowerHeight;
            for (int index = 0; index < lowerActions.Length; index++)
            {
                Place(lowerActions[index], left + index * (lowerWidth + gap), lowerY, lowerWidth, lowerHeight);
            }
            float actionsY = lowerY;
            if (toggleWidth > 0 || settingsWidth > 0)
            {
                float actionHeight = BarHeight(("mod-selected-toggle", toggleWidth), ("mod-settings", settingsWidth));
                actionsY -= actionHeight + gap;
                Place("mod-selected-toggle", left, actionsY, toggleWidth, actionHeight);
                Place("mod-settings", left + (toggleWidth > 0 ? toggleWidth + gap : 0), actionsY, settingsWidth, actionHeight);
            }
            float offset = menus.installedModInspectorOffset;
            description.Arrange(new UiRect(left, inspector.Y + gap, width, Math.Max(0, actionsY - inspector.Y - gap * 2)));
            description.Offset = offset;
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            canvas.Fill(Bounds, new UiColor(21, 31, 46));
            UiRect tab = controls["installed-tab"].Bounds;
            canvas.Fill(new UiRect(tab.X, tab.Bottom + 1, tab.Width, 2), theme.Foreground);
            if (!banner.IsEmpty)
            {
                canvas.Fill(banner, new UiColor(60, 52, 36));
                canvas.Fill(new UiRect(banner.X, banner.Y, 3, banner.Height), new UiColor(230, 198, 135));
            }
            if (description.Visible)
            {
                canvas.Fill(inspector, new UiColor(26, 39, 56));
            }
        }

        private bool SelectedHasComponentSettings => packages.ElementAtOrDefault(selected) is { } view && IsMemoriaSettingsPackage(view.Package);

        private bool SelectedRequestedEnabled => packages.ElementAtOrDefault(selected)?.Package.RequestedEnabled == true;

        private sealed class ModTable(ModListElement owner) : UiElement
        {
            protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
            {
                float scale = owner.unit;
                float check = 38 * scale;
                bool compact = Bounds.Width < 800 * scale;
                float statusWidth = Math.Min(Bounds.Width * 0.32f, 210 * scale);
                float formatWidth = compact ? 0 : 115 * scale;
                float nameWidth = Math.Max(0, Bounds.Width - check - statusWidth - formatWidth);
                float top = Bounds.Y + 28 * scale;
                canvas.Fill(Bounds, new UiColor(30, 43, 61));
                Text(owner.menus.SystemText("ui.drawself.canvas.on", "On"), Bounds.X + 5, Bounds.Y, check, 28 * scale, theme.Muted, 14);
                Text(owner.menus.SystemText("ui.drawself.canvas.mod.name", "Mod name"), Bounds.X + check, Bounds.Y, nameWidth, 28 * scale, theme.Muted, 14);
                if (!compact)
                {
                    Text(owner.menus.SystemText("ui.drawself.canvas.format", "Format"), Bounds.Right - statusWidth - formatWidth, Bounds.Y, formatWidth, 28 * scale, theme.Muted, 14);
                }
                Text(owner.menus.SystemText("ui.drawself.canvas.runtime.status", "Runtime status"), Bounds.Right - statusWidth, Bounds.Y, statusWidth, 28 * scale, theme.Muted, 14);
                for (int offset = 0; offset < owner.menus.modPageSize && owner.first + offset < owner.packages.Length; offset++)
                {
                    ModPackageView view = owner.packages[owner.first + offset];
                    UiRect row = new(Bounds.X, top + offset * owner.rowHeight, Bounds.Width, owner.rowHeight);
                    bool selected = owner.first + offset == owner.selected;
                    if (selected)
                    {
                        canvas.Fill(row, IsFocused ? new UiColor(79, 107, 139) : new UiColor(48, 66, 88));
                    }
                    canvas.Fill(new UiRect(row.X, row.Bottom - 1, row.Width, 1), new UiColor(52, 69, 91));
                    bool hasComponentSettings = IsMemoriaSettingsPackage(view.Package);
                    string control = hasComponentSettings ? "…" : view.Package.RequestedEnabled ? "☑" : "☐";
                    Text(control, row.X + 8, row.Y, check - 8, row.Height, hasComponentSettings || view.CanToggle ? theme.Foreground : theme.Muted, 20);
                    float nameLeft = row.X + check;
                    float nameInset = 0;
                    if (IsBundledMemoriaMod(view.Package))
                    {
                        float crestSize = Math.Min(26 * scale, row.Height - 8 * scale);
                        canvas.Image(new UiImageSource(UiImageKind.SilverCrest, 0), new UiRect(nameLeft, row.Y + (row.Height - crestSize) / 2, crestSize, crestSize));
                        nameInset = crestSize + 6 * scale;
                    }
                    Text(view.Package.Name, nameLeft + nameInset, row.Y, nameWidth - nameInset - 8, compact ? row.Height * 0.6f : row.Height, theme.Foreground, 17);
                    if (compact)
                    {
                        Text(view.Package.Format.ToString(), nameLeft + nameInset, row.Y + row.Height * 0.6f, nameWidth - nameInset - 8, row.Height * 0.4f, theme.Muted, 12);
                    }
                    else
                    {
                        Text(view.Package.Format.ToString(), Bounds.Right - statusWidth - formatWidth, row.Y, formatWidth - 8, row.Height, theme.Muted, 14);
                    }
                    Text(owner.menus.ModStatusText(view), Bounds.Right - statusWidth, row.Y, statusWidth - 6, row.Height, view.NeedsAttention ? new UiColor(239, 204, 144) : theme.Foreground, 14);
                }
                if (owner.packages.Length == 0)
                {
                    string empty = owner.snapshot.Outcome == ModUpdateOutcome.Updating ? owner.menus.SystemText("ui.drawself.empty.loading.installed.mods", "Loading installed mods…") : owner.snapshot.Packages.Count == 0 ? owner.menus.SystemText("ui.drawself.empty.no.mods.found", "No mods found") : owner.menus.SystemText("ui.drawself.empty.no.matching.mods.clear.filters", "No matching mods · Clear filters");
                    Text(empty, Bounds.X + 12, top, Bounds.Width - 24, owner.rowHeight, theme.Muted, 17);
                }

                void Text(string value, float x, float y, float width, float height, UiColor color, float size)
                {
                    canvas.Text(value, size * scale, new UiRect(x, y, Math.Max(0, width), height), color, UiAlignment.Center, UiTextFlow.SingleLine);
                }
            }

            public override bool Key(UiKey key)
            {
                if (key is UiKey.Left or UiKey.Right or UiKey.PageUp or UiKey.PageDown)
                {
                    owner.menus.MoveModSelection(key is UiKey.Left or UiKey.PageUp ? -1 : 1, true);
                    return true;
                }
                if (key is UiKey.Up or UiKey.Down)
                {
                    owner.menus.MoveModSelection(key == UiKey.Up ? -1 : 1, false);
                    return true;
                }
                if (key == UiKey.Confirm)
                {
                    owner.menus.Execute(new(owner.SelectedHasComponentSettings ? "mod-settings-open" : "mod-selected-toggle"));
                    return true;
                }
                return false;
            }

            public override void Pointer(float x, float y)
            {
                float rowTop = Bounds.Y + 28 * owner.unit;
                if (!Bounds.Contains(x, y) || y < rowTop)
                {
                    return;
                }
                int slot = (int)((y - rowTop) / owner.rowHeight);
                int index = owner.first + slot;
                if (slot >= owner.menus.modPageSize || index >= owner.packages.Length)
                {
                    return;
                }
                owner.menus.SelectMod(owner.packages[index].Package.Id);
                owner.menus.modFocusedControlId = "commands";
                if (x < Bounds.X + 38 * owner.unit)
                {
                    owner.menus.Execute(new(owner.SelectedHasComponentSettings ? "mod-settings-open" : "mod-selected-toggle"));
                }
                owner.menus._view = null;
            }
        }
    }
}
