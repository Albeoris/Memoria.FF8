using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private sealed class ModCatalogElement : UiElement
    {
        private readonly MenuController menus;
        private readonly ModLibrarySnapshot snapshot;
        private readonly bool downloads;
        private readonly CatalogRow[] entries;
        private readonly ModLibraryJob[] jobs;
        private readonly Dictionary<string, UiElement> controls = new();
        private readonly CatalogTable table;
        private readonly UiScrollPanel description;
        private readonly UiLabel descriptionText;
        private UiRect inspector;
        private UiRect status;
        private UiRect activity;
        private float descriptionBottom;
        private int selected;
        private int first;
        private int pageSize = 1;
        private float scale;
        private float rowHeight;
        private bool wide;
        private int Count => downloads ? jobs.Length : entries.Length;
        private bool IsMemoriaPackage => !downloads && entries.ElementAtOrDefault(selected)?.Id == CatalogMemoriaId;
        private RemoteModEntry? Entry => downloads ? Job?.Entry : entries.ElementAtOrDefault(selected)?.Entry ?? (Count == 0 && menus.catalogSearch.Length > 0 ? null : menus.SelectedCatalog);
        private bool CanUninstall => Entry is { } entry && menus.ManagedMod(entry) is { CanUninstall: true, Pending: false };
        private ModLibraryJob? Job => downloads ? jobs.ElementAtOrDefault(selected) : Entry is { } entry && menus.EntryJob(entry) is { } job && !(job.Phase == "Installed" && menus.ManagedRepairNeeded(entry)) ? job : null;

        public ModCatalogElement(MenuController menus)
        {
            this.menus = menus;
            snapshot = menus.modLibrarySnapshot!;
            downloads = menus.IsDownloads;
            entries = menus.CatalogRows();
            jobs = menus.OrdinaryJobs.OrderBy(job => JobGroup(job)).ThenBy(job => job.Entry.Name, StringComparer.OrdinalIgnoreCase).ThenBy(job => job.Id).ToArray();
            selected = downloads ? Array.FindIndex(jobs, job => job.Id == menus.selectedDownloadId) : Array.FindIndex(entries, row => row.Id == menus.selectedCatalogId);
            if (selected < 0 && (downloads || menus.selectedCatalogId is null))
            {
                selected = 0;
            }
            if (Count > 0 && selected >= 0)
            {
                Select(selected, false);
            }
            foreach ((string id, string title, string screen) in new[] { ("installed-tab", Caption("installed", "Installed"), "mods"), ("catalog-tab", Caption("catalog", "Catalog"), "mods-catalog"), ("downloads-tab", Caption("downloads", "Downloads"), "mods-downloads"), ("create-tab", Caption("create", "Create"), "mods-create") })
            {
                Button(id, title, () =>
                {
                    if (menus.ScreenId != screen)
                    {
                        menus.Push(screen);
                    }
                });
            }
            Button("library-refresh", snapshot.Catalog.IsRefreshing ? Caption("refreshing", "Refreshing…") : Caption("refresh", "Refresh"), () => menus.modLibrary!.RefreshCatalog());
            controls["library-refresh"].Enabled = !snapshot.Catalog.IsRefreshing;
            if (menus.catalogSearchEditing && !downloads)
            {
                UiMultilineEditor editor = menus.catalogSearchEditor;
                editor.FocusChanged = focused =>
                {
                    if (!focused)
                    {
                        menus.catalogSearchEditing = false;
                        menus._view = null;
                    }
                };
                controls.Add("library-search", editor);
                Children.Add(editor);
            }
            else
            {
                Button("library-search", menus.catalogSearch.Length == 0 ? Caption("search", "Search mods…") : menus.catalogSearch, menus.BeginCatalogSearch);
            }
            string[] categories = menus.CatalogCategories;
            Choice("library-category", categories.Select(category => category == "All categories" ? Caption("all-categories", category) : category).ToArray(), Math.Max(0, Array.IndexOf(categories, menus.catalogCategory)), value => menus.catalogCategory = categories[value]);
            Choice("library-filter", CatalogFilters.Select(filter => Caption("filter." + filter.Replace(' ', '-').ToLowerInvariant(), filter)).ToArray(), menus.catalogFilter, value => menus.catalogFilter = value);
            Button("library-clear", Caption("clear-filters", "Clear filters"), () =>
            {
                menus.catalogSearchEditing = false;
                menus.ChangeCatalogSearch("");
                menus.catalogCategory = "All categories";
                menus.catalogFilter = 0;
                menus._view = null;
            });
            table = new CatalogTable(this) { Id = "commands", Focusable = true };
            Track(table);
            controls.Add("commands", table);
            Children.Add(table);
            description = new() { Id = "library-description", MeasureContent = true, OffsetChanged = offset => menus.catalogInspectorOffset = offset };
            descriptionText = new() { Text = InspectorDescription(), TextFlow = UiTextFlow.Wrap };
            description.Children.Add(descriptionText);
            Track(description);
            Children.Add(description);
            menus.catalogInspectorScroll = description;
            Button("mod-inspector", menus.SettingsText("details", "Details"), OpenInspector);
            Button("library-list", Caption("list", "← List"), () =>
            {
                menus.catalogInspectorOpen = false;
                menus.modFocusedControlId = "commands";
                menus._view = null;
            });
            Button("library-primary", PrimaryLabel(), Primary);
            controls["library-primary"].Enabled = CanPrimary();
            Button("library-secondary", Job?.CanOpenDownloadPage == true ? Caption("open-download-page", "Open download page") : Job?.CanPause == true ? Caption("pause", "Pause") : Job?.CanResume == true ? Caption("resume", "Resume") : CanUninstall ? menus.SystemText("mods.package.uninstall", "Uninstall") : Caption("more-details", "More details"), Secondary);
            Button("library-preview", Caption("preview", "Preview changes"), () => menus.OpenModPreview(Entry!));
            Button("library-cancel", Job?.CanDeleteDownload == true ? Caption("delete-download", "Delete download") : Caption("cancel-job", "Cancel job"), () =>
            {
                if (Job is { CanDeleteDownload: true } download)
                {
                    menus.modLibrary!.DeleteDownload(download.Id);
                }
                else if (Job is { CanCancel: true } job)
                {
                    menus.modLibrary!.Cancel(job.Id);
                }
            });
            Button("library-more", Caption("expand-details", "Expand details"), () => menus.OpenLibraryDetails());
            Button("library-prev", Caption("previous", "← Previous"), () => Move(-1, true));
            Button("library-next", Caption("next", "Next →"), () => Move(1, true));
            Button("library-activity", Caption("downloads", "Downloads"), () => menus.Push("mods-downloads"));
            UiProgressBar progress = new() { Id = "library-progress", Min = 0, Max = 1, Value = Job?.TotalBytes is > 0 ? (float)((double)Job.ReceivedBytes / Job.TotalBytes.Value) : 0 };
            controls.Add("library-progress", progress);
            Children.Add(progress);
        }

        private static int JobGroup(ModLibraryJob job) => job.IsHistory ? 3 : job.Error is not null || job.CanInstall || job.CanResume || job.CanRetry ? 0 : job.Phase == "Queued" ? 2 : 1;
        private string Caption(string id, string fallback) => menus.SystemText("mods.library." + id, fallback);

        private string JobGroupLabel(ModLibraryJob job) => JobGroup(job) switch { 0 => Caption("needs-attention", "Needs attention"), 1 => Caption("active", "Active"), 2 => Caption("queued", "Queued"), _ => Caption("recent", "Recent") };
        private string ActivityLabel()
        {
            ModLibraryJob? active = menus.OrdinaryJobs.FirstOrDefault(job => !job.IsHistory);
            return active is null ? Caption("no-pending-downloads", "No pending downloads") : active.Entry.Name + " · " + menus.LibraryJobPhase(active);
        }

        private string PrimaryLabel()
        {
            if (IsMemoriaPackage)
            {
                return menus.SystemText("mods.settings.title", "Settings");
            }
            if (Job is { } job)
            {
                if (job.CanInstall)
                {
                    return menus.InstallJobLabel(job);
                }
                return job.CanRetry ? Caption("retry", "Retry") : job.CanResume ? Caption("resume", "Resume") : downloads ? Caption("full-details", "Full details") : Caption("view-download", "View download");
            }
            if (Entry is { } missing && menus.CanDownload(missing) && (menus.ManagedRepairNeeded(missing) || menus.ManagedMod(missing) is { Version.Length: 0 }))
            {
                return Caption("repair", "Download & check repair");
            }
            if (Entry is { } installed && menus.ReplacementFor(installed) is { } replacement)
            {
                return menus.ReplacementLabel(replacement);
            }
            if (Entry is { } failed && menus.ManagedMod(failed) is { FailedInitialInstall: true } && menus.CanDownload(failed))
            {
                return Caption("download-and-check", "Download & check");
            }
            return Entry is { } entry && menus.ManagedMod(entry) is { Pending: true } ? Caption("view-pending", "View pending change") : Entry is { } local && (menus.AssociatedMod(local) is not null || menus.ManagedMod(local) is not null) ? Caption("view-installed", "View installed mod") : Caption("download-and-check", "Download & check");
        }

        private bool CanPrimary() => IsMemoriaPackage || Entry is not null && (Job is not null || menus.AssociatedMod(Entry) is not null || menus.ManagedMod(Entry) is not null || menus.CanDownload(Entry) && menus.CatalogEntryListed(Entry) && Entry.Links.Count > 0);
        private void Primary()
        {
            if (!CanPrimary())
            {
                return;
            }
            if (IsMemoriaPackage)
            {
                menus.ExecuteModSettingsAction(new("mod-settings-open", ModRuntime.MemoriaPackageId));
            }
            else if (Job is { } job)
            {
                if (job.CanInstall)
                {
                    menus.modLibrary!.Install(job.Id, job.VersionWarning is not null);
                }
                else if (job.CanRetry)
                {
                    menus.modLibrary!.Retry(job.Id);
                }
                else if (job.CanResume)
                {
                    menus.modLibrary!.Resume(job.Id);
                }
                else if (!downloads)
                {
                    menus.selectedDownloadId = job.Id;
                    menus.Push("mods-downloads");
                }
                else
                {
                    menus.OpenLibraryDetails();
                }
            }
            else if (Entry is { } entry)
            {
                if (menus.ManagedMod(entry) is { Pending: true })
                {
                    menus.OpenLibraryDetails();
                }
                else if ((menus.ManagedRepairNeeded(entry) || menus.ManagedMod(entry) is { Version.Length: 0 }) && menus.CanDownload(entry))
                {
                    menus.modLibrary!.Queue(entry);
                }
                else if (menus.ReplacementFor(entry) is { } replacement)
                {
                    menus.modLibrary!.QueueReplacement(entry, replacement);
                }
                else if (menus.AssociatedMod(entry) is { } local)
                {
                    menus.SelectMod(local.Package.Id);
                    menus.Push("mods");
                }
                else if (menus.ManagedMod(entry) is { FailedInitialInstall: false })
                {
                    menus.OpenLibraryDetails();
                }
                else if (menus.CanDownload(entry))
                {
                    menus.modLibrary!.Queue(entry);
                }
            }
        }

        private void Secondary()
        {
            if (Job is { CanOpenDownloadPage: true } external)
            {
                menus.modLibrary!.OpenDownloadPage(external.Id);
            }
            else if (Job is { CanPause: true } pause)
            {
                menus.modLibrary!.Pause(pause.Id);
            }
            else if (Job is { CanResume: true } resume)
            {
                menus.modLibrary!.Resume(resume.Id);
            }
            else if (CanUninstall && Entry is { } entry)
            {
                menus.modLibrary!.Uninstall(entry);
            }
            else
            {
                menus.OpenLibraryDetails();
            }
        }

        private void OpenInspector()
        {
            menus.catalogInspectorOpen = true;
            menus.modFocusedControlId = CanPrimary() ? "library-primary" : "library-more";
            menus._view = null;
        }

        private void Select(int index, bool invalidate = true)
        {
            int next = Math.Clamp(index, 0, Math.Max(0, Count - 1));
            if (selected != next)
            {
                menus.catalogInspectorOffset = 0;
            }
            selected = next;
            if (downloads && jobs.ElementAtOrDefault(selected) is { } job)
            {
                menus.selectedDownloadId = job.Id;
            }
            else if (entries.ElementAtOrDefault(selected) is { } row)
            {
                menus.selectedCatalogId = row.Id;
                menus.retainedCatalogEntry = row.Entry;
                menus.selectedDownloadId = null;
            }
            if (invalidate)
            {
                menus._view = null;
            }
        }

        private void Move(int direction, bool page)
        {
            if (Count > 0)
            {
                int next = page ? Math.Min(Count - 1, Math.Clamp(selected / pageSize + direction, 0, (Count - 1) / pageSize) * pageSize + selected % pageSize) : selected + direction;
                Select(next);
            }
        }

        private void Track(UiElement element)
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
            UiButton button = new() { Id = id, Text = text, Click = action, DrawBackground = true, TextInset = 8, FontSize = 16 * menus.TextScale, TextFlow = UiTextFlow.Wrap };
            Track(button);
            controls.Add(id, button);
            Children.Add(button);
        }

        private void Choice(string id, string[] items, int index, Action<int> change)
        {
            UiChoiceRow choice = new() { Id = id, Items = items, SelectedIndex = index, LabelWidthRatio = 0, TextInset = 0, RightInset = 0, MaxVisibleItems = 1, FontSize = 16 * menus.TextScale, SelectionChanged = value =>
            {
                change(value);
                menus._view = null;
            } };
            Track(choice);
            controls.Add(id, choice);
            Children.Add(choice);
        }

        private void Place(string id, float x, float y, float width, float height) => controls[id].Arrange(new(x, y, Math.Max(0, width), Math.Max(0, height)));

        private float BarHeight(params (string Id, float Width)[] items)
        {
            return Math.Max(28 * scale, items.Where(item => controls[item.Id].Visible)
                .Select(item => controls[item.Id].Measure(new UiSize(Math.Max(0, item.Width), float.PositiveInfinity)).Height)
                .DefaultIfEmpty().Max());
        }

        public override void Arrange(UiRect bounds)
        {
            bounds = UiSettingsWorkspace.CenteredBounds(bounds);
            Bounds = bounds;
            scale = menus.TextScale;
            if (menus._view is { ViewportWidth: > 0 and < 940 } view)
            {
                scale *= MathF.Sqrt(Math.Max(1, view.DesignWidth / view.ViewportWidth));
            }
            foreach (UiElement element in controls.Values)
            {
                if (element is UiButton button)
                {
                    button.FontSize = 16 * scale;
                }
                else if (element is UiChoiceRow choice)
                {
                    choice.FontSize = 16 * scale;
                }
                else if (element is UiMultilineEditor editor)
                {
                    editor.FontSize = 16 * scale;
                }
            }
            float gap = 8;
            float x = bounds.X + 12;
            float width = Math.Max(0, bounds.Width - 24);
            float right = x + width;
            float top = bounds.Y + 8;
            wide = (menus._view?.ViewportWidth ?? bounds.Width) >= 940 && width >= 920 * MathF.Sqrt(scale);
            menus.catalogNarrow = !wide;
            float tabWidth = Math.Max(0, Math.Min((width - gap * 3) / 4, 176 * scale));
            string[] tabs = ["installed-tab", "catalog-tab", "downloads-tab", "create-tab"];
            float height = BarHeight(tabs.Select(id => (id, tabWidth)).ToArray());
            for (int index = 0; index < tabs.Length; index++)
            {
                Place(tabs[index], x + index * (tabWidth + gap), top, tabWidth, height);
            }
            top += height + gap;
            float refreshWidth = Math.Min(width * 0.28f, 160 * scale);
            height = BarHeight(("library-refresh", refreshWidth));
            Place("library-refresh", right - refreshWidth, top, refreshWidth, height);
            status = new(x, top, Math.Max(0, width - refreshWidth - gap), height);
            top += height + gap;
            bool compact = width < 700 * scale;
            foreach (string id in new[] { "library-search", "library-category", "library-filter", "library-clear" })
            {
                controls[id].Visible = !downloads && (wide || !menus.catalogInspectorOpen);
            }
            if (!downloads && (wide || !menus.catalogInspectorOpen))
            {
                float clearWidth = Math.Min(width * 0.28f, 142 * scale);
                float searchWidth = compact ? width - clearWidth : width * 0.4f;
                float categoryWidth = compact ? (width - gap) / 2 : (width - searchWidth - clearWidth - gap * 2) / 2;
                height = compact ? BarHeight(("library-search", searchWidth - gap), ("library-clear", clearWidth))
                    : BarHeight(("library-search", searchWidth - gap), ("library-clear", clearWidth), ("library-category", categoryWidth), ("library-filter", categoryWidth));
                Place("library-search", x, top, searchWidth - gap, height);
                Place("library-clear", right - clearWidth, top, clearWidth, height);
                if (compact)
                {
                    top += height + gap;
                    height = BarHeight(("library-category", categoryWidth), ("library-filter", categoryWidth));
                }
                float categoryX = compact ? x : x + searchWidth;
                Place("library-category", categoryX, top, categoryWidth, height);
                Place("library-filter", categoryX + categoryWidth + gap, top, categoryWidth, height);
                top += height + gap;
            }
            bool showInspector = wide || menus.catalogInspectorOpen;
            float detailWidth = Math.Min(146 * scale, width * 0.22f);
            float previousWidth = Math.Min(width * 0.2f, 152 * scale);
            float nextWidth = Math.Min(width * 0.2f, 146 * scale);
            controls["library-list"].Visible = !wide && showInspector;
            controls["mod-inspector"].Visible = !wide && !controls["library-list"].Visible;
            float pagerHeight = BarHeight(("mod-inspector", detailWidth), ("library-list", detailWidth), ("library-prev", previousWidth), ("library-next", nextWidth));
            float activityWidth = Math.Min(width * 0.34f, 188 * scale);
            float activityHeight = downloads ? 0 : BarHeight(("library-activity", activityWidth));
            float footer = pagerHeight + activityHeight + gap * 3 + 23 * scale;
            float contentHeight = Math.Max(0, bounds.Bottom - top - footer);
            float listWidth = wide ? (width - gap) * 0.42f : width;
            description.Visible = showInspector;
            inspector = wide ? new(x + listWidth + gap, top, width - listWidth - gap, contentHeight) : new(x, top, width, contentHeight);
            table.Arrange(new(x, top, listWidth, contentHeight));
            menus.modTableBounds = table.Bounds;
            controls["commands"].Visible = wide || !showInspector;
            rowHeight = 46 * scale;
            pageSize = Math.Max(1, (int)(contentHeight / rowHeight));
            first = Math.Max(0, selected) / pageSize * pageSize;
            foreach (string id in new[] { "library-primary", "library-secondary", "library-more", "library-cancel" })
            {
                controls[id].Visible = showInspector;
            }
            controls["library-secondary"].Visible = showInspector && (Job is { CanOpenDownloadPage: true } or { CanPause: true } or { CanResume: true } || CanUninstall);
            controls["library-preview"].Visible = showInspector && Entry is { } entry && menus.HasModPreview(entry);
            controls["library-cancel"].Visible = showInspector && (Job?.CanCancel == true || Job?.CanDeleteDownload == true);
            float actionWidth = Math.Max(0, (inspector.Width - gap) / 2);
            float primaryWidth = controls["library-secondary"].Visible ? actionWidth : inspector.Width;
            float actionHeight = BarHeight(("library-primary", primaryWidth), ("library-secondary", actionWidth));
            float extraWidth = controls["library-cancel"].Visible && controls["library-preview"].Visible ? Math.Max(0, (inspector.Width - 2 * gap) / 3) : actionWidth;
            float extraHeight = BarHeight(("library-more", extraWidth), ("library-preview", extraWidth), ("library-cancel", extraWidth));
            float extraY = inspector.Bottom - extraHeight;
            float actionY = extraY - actionHeight - gap;
            Place("library-primary", inspector.X, actionY, primaryWidth, actionHeight);
            Place("library-secondary", inspector.X + actionWidth + gap, actionY, actionWidth, actionHeight);
            Place("library-more", inspector.X, extraY, extraWidth, extraHeight);
            Place("library-preview", inspector.X + extraWidth + gap, extraY, extraWidth, extraHeight);
            float cancelX = controls["library-preview"].Visible ? inspector.X + 2 * (extraWidth + gap) : inspector.X + extraWidth + gap;
            Place("library-cancel", cancelX, extraY, extraWidth, extraHeight);
            controls["library-progress"].Visible = showInspector && Job is { Phase: "Downloading", TotalBytes: > 0 };
            float progressY = actionY - 10 * scale;
            Place("library-progress", inspector.X, progressY, inspector.Width, 5 * scale);
            descriptionBottom = (controls["library-progress"].Visible ? progressY : actionY) - gap;
            float pagerY = top + contentHeight + gap;
            Place("mod-inspector", x, pagerY, detailWidth, pagerHeight);
            Place("library-list", x, pagerY, detailWidth, pagerHeight);
            Place("library-prev", right - previousWidth - nextWidth - gap, pagerY, previousWidth, pagerHeight);
            Place("library-next", right - nextWidth, pagerY, nextWidth, pagerHeight);
            controls["library-prev"].Enabled = first > 0;
            controls["library-next"].Enabled = first + pageSize < Count;
            activity = new(x, pagerY + pagerHeight + gap, width, activityHeight);
            Place("library-activity", activity.X, activity.Y, activityWidth, activity.Height);
            controls["library-activity"].Visible = !downloads;
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            string freshness = snapshot.Catalog.IsRefreshing ? Caption("refreshing-catalog", "Refreshing catalog…") : snapshot.Catalog.Error is { } sourceError ? sourceError : snapshot.Catalog.FetchedAt is null ? Caption("catalog-not-loaded", "Catalog not loaded · Refresh") : snapshot.Catalog.IsStale ? Caption("saved-catalog", "Saved catalog") : Caption("catalog-current", "Catalog up to date");
            if (snapshot.Catalog.FetchedAt is { } fetched)
            {
                freshness += " · " + fetched.ToLocalTime().ToString("g");
            }
            canvas.Text(snapshot.TargetLabel + " · " + freshness, 14 * scale, status, theme.Muted, UiAlignment.Center, UiTextFlow.SingleLine);
            string activeTab = downloads ? "downloads-tab" : "catalog-tab";
            UiRect tab = controls[activeTab].Bounds;
            canvas.Fill(new(tab.X, tab.Bottom + 1, tab.Width, 2), theme.Foreground);
            if (!downloads)
            {
                UiRect activityText = new(controls["library-activity"].Bounds.Right + 8, activity.Y, Math.Max(0, activity.Right - controls["library-activity"].Bounds.Right - 8), activity.Height);
                canvas.Text(ActivityLabel(), 14 * scale, activityText, theme.Muted, UiAlignment.Start, UiTextFlow.SingleLine);
            }
            if (wide || menus.catalogInspectorOpen)
            {
                canvas.PushClip(inspector);
                try
                {
                    float available = Math.Max(0, descriptionBottom - inspector.Y - 8);
                    float previewHeight = available >= 120 * scale ? Math.Min(80 * scale, available * 0.22f) : 0;
                    UiRect preview = new(inspector.X + 10, inspector.Y + 8, Math.Max(0, inspector.Width - 20), previewHeight);
                    bool hasCover = canvas.ModPreview(previewHeight > 0 ? Entry?.PreviewUrl ?? "" : "", preview);
                    if (!hasCover)
                    {
                        preview = new(preview.X, preview.Y, preview.Width, 0);
                        previewHeight = 0;
                    }
                    UiRect textBounds = new(inspector.X + 10, preview.Bottom + 8, Math.Max(0, inspector.Width - 20), Math.Max(0, available - previewHeight - 8));
                    float offset = menus.catalogInspectorOffset;
                    descriptionText.FontSize = 17 * scale;
                    description.Arrange(textBounds);
                    description.Offset = offset;
                }
                finally
                {
                    canvas.PopClip();
                }
            }
            UiRect previous = controls["library-prev"].Bounds;
            string page = menus.FormatSystemText("mods.library.page", "{0}–{1} of {2} · {3}/{4}", Count == 0 ? 0 : first + 1, Math.Min(Count, first + pageSize), Count, first / pageSize + 1, Math.Max(1, (Count + pageSize - 1) / pageSize));
            canvas.Text(page, 14 * scale, new(Bounds.X + 110 * scale, previous.Y, Math.Max(0, previous.X - Bounds.X - 118 * scale), previous.Height), theme.Muted, UiAlignment.Center, UiTextFlow.SingleLine);
            string commandHints = menus.FormatSystemText("mods.library.hints", "{0} Details · {1} Back · {2} Focus", menus.CurrentBindingText(ControlAction.Confirm), menus.CurrentBindingText(ControlAction.Cancel), menus.CurrentBindingText(ControlAction.UiTab));
            canvas.Text(commandHints, 13 * scale, new(Bounds.X + 12, activity.Bottom + 4, Math.Max(0, Bounds.Width - 24), 23 * scale), theme.Muted, UiAlignment.Center, UiTextFlow.SingleLine);
        }

        private string InspectorDescription()
        {
            if (IsMemoriaPackage)
            {
                return string.Join("\n", menus.LibraryDetails());
            }
            if (Entry is not { } entry)
            {
                return Caption("select-to-inspect", "Select a mod to see its details.");
            }
            List<string> lines = [entry.Name, entry.Author, Job is { } current ? menus.LibraryJobPhase(current) : menus.CatalogStatus(entry), entry.Description, "", menus.FormatSystemText("mods.library.release", "Version {0} · {1}", entry.Version, entry.Category), $"{entry.Edition} · {entry.Language}"];
            if (Job is { } job)
            {
                lines.Add(menus.DownloadProgress(job));
                lines.Add(job.VersionWarning ?? "");
                lines.Add(job.Details ?? "");
                lines.Add(job.Error ?? "");
            }
            if (menus.ManagedMod(entry)?.LastChangeError is { } failure && Job?.Error != failure)
            {
                lines.Add(failure);
            }
            return string.Join("\n", lines);
        }

        private sealed class CatalogTable(ModCatalogElement owner) : UiElement
        {
            protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
            {
                canvas.PushClip(Bounds);
                try
                {
                    for (int offset = 0; offset < owner.pageSize && owner.first + offset < owner.Count; offset++)
                    {
                        int index = owner.first + offset;
                        RemoteModEntry? entry = owner.downloads ? owner.jobs[index].Entry : owner.entries[index].Entry;
                        UiRect row = new(Bounds.X, Bounds.Y + offset * owner.rowHeight, Bounds.Width, owner.rowHeight);
                        if (index == owner.selected)
                        {
                            theme.Selection(canvas, row);
                        }
                        theme.RowSeparator(canvas, new(row.X, row.Bottom - 1, row.Width, 1));
                        canvas.Text(owner.downloads ? entry!.Name : owner.entries[index].Name, 17 * owner.scale, new(row.X + 8, row.Y + 4, Math.Max(0, row.Width - 16), row.Height * 0.45f), theme.Foreground, UiAlignment.Start, UiTextFlow.SingleLine);
                        string caption = owner.downloads ? owner.JobGroupLabel(owner.jobs[index]) + " · " + owner.menus.LibraryJobPhase(owner.jobs[index]) : entry is null ? owner.entries[index].Status : entry.Author + " · " + entry.Category + " · " + owner.menus.CatalogStatus(entry);
                        canvas.Text(caption, 13 * owner.scale, new(row.X + 8, row.Y + row.Height * 0.5f, Math.Max(0, row.Width - 16), row.Height * 0.4f), theme.Muted, UiAlignment.Start, UiTextFlow.SingleLine);
                    }
                    if (owner.Count == 0)
                    {
                        string empty = owner.downloads ? owner.Caption("no-downloads", "No downloads. Browse Catalog to download and check a package.") : owner.menus.OrdinaryCatalogEntries.Any() ? owner.Caption("no-matches", "No matching mods · Clear filters") : owner.Caption("catalog-unavailable", "Catalog unavailable · Refresh to retry. Installed mods remain available.");
                        canvas.Text(empty, 17 * owner.scale, Bounds.Inset(8), theme.Muted, UiAlignment.Start, UiTextFlow.Wrap);
                    }
                }
                finally
                {
                    canvas.PopClip();
                }
            }

            public override bool Key(UiKey key)
            {
                if (key is UiKey.Up or UiKey.Down or UiKey.Left or UiKey.Right or UiKey.PageUp or UiKey.PageDown)
                {
                    owner.Move(key is UiKey.Up or UiKey.Left or UiKey.PageUp ? -1 : 1, key is UiKey.Left or UiKey.Right or UiKey.PageUp or UiKey.PageDown);
                    return true;
                }
                if (key == UiKey.Confirm)
                {
                    owner.OpenInspector();
                    return true;
                }
                return false;
            }

            public override void Pointer(float x, float y)
            {
                if (!Bounds.Contains(x, y))
                {
                    return;
                }
                int offset = (int)((y - Bounds.Y) / owner.rowHeight);
                if (offset < owner.pageSize && owner.first + offset < owner.Count)
                {
                    owner.menus.modFocusedControlId = "commands";
                    owner.Select(owner.first + offset);
                }
            }
        }
    }
}
