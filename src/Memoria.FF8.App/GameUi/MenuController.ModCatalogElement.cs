using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private sealed class ModCatalogElement : UiElement
    {
        private readonly MenuController menus;
        private readonly bool downloads;
        private readonly CatalogRow[] entries;
        private readonly ModLibraryJob[] jobs;
        private readonly ModWorkspaceTabs tabs;
        private readonly Dictionary<string, UiElement> controls = new();
        private readonly CatalogTable table;
        private readonly UiScrollPanel description;
        private readonly UiLabel title;
        private readonly UiLabel text;
        private readonly UiProgressBar progress;
        private UiRect card;
        private UiRect body;
        private UiRect status;
        private UiRect page;
        private int selected;
        private int first;
        private int pageSize = 1;
        private float scale;
        private float rowHeight;
        private bool wide;
        private bool showCard;

        private int Count => downloads ? jobs.Length : entries.Length;
        private bool IsMemoriaPackage => !downloads && entries.ElementAtOrDefault(selected)?.Id == CatalogMemoriaId;
        private RemoteModEntry? Entry => downloads ? jobs.ElementAtOrDefault(selected)?.Entry : entries.ElementAtOrDefault(selected)?.Entry ?? menus.RetainedUnlistedCatalogEntry;
        private ModLibraryJob? Job => downloads ? jobs.ElementAtOrDefault(selected) : Entry is { } entry ? menus.CatalogCardJob(entry) : null;

        public ModCatalogElement(MenuController menus)
        {
            this.menus = menus;
            downloads = menus.IsDownloads;
            entries = downloads ? [] : menus.CatalogRows();
            jobs = downloads ? menus.OrdinaryJobs.OrderBy(JobGroup).ThenBy(job => job.Entry.Name, StringComparer.OrdinalIgnoreCase).ThenBy(job => job.Id).ToArray() : [];
            selected = downloads ? Array.FindIndex(jobs, job => job.Id == menus.selectedDownloadId) : Array.FindIndex(entries, row => row.Id == menus.selectedCatalogId);
            if (selected < 0 && downloads)
            {
                selected = Math.Clamp(menus.selectedDownloadOrdinal, 0, Math.Max(0, jobs.Length - 1));
            }
            else if (selected < 0 && menus.RetainedUnlistedCatalogEntry is null)
            {
                selected = 0;
            }
            if (Count > 0 && selected >= 0)
            {
                Select(selected, invalidate: false);
            }

            tabs = new(menus, menus.ScreenId);
            Children.Add(tabs);
            AddButton("library-list", menus.CatalogWorkspaceText("back-to-list", "Back to list"), menus.CloseCatalogInspector);
            if (!downloads)
            {
                if (menus.catalogSearchEditing)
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
                    Add(editor, trackFocus: false);
                }
                else
                {
                    AddButton("library-search", menus.catalogSearch.Length == 0 ? Caption("search", "Search mods…") : menus.catalogSearch, menus.BeginCatalogSearch);
                }
                AddButton("library-filters", menus.CatalogWorkspaceText("filter-button", "Filters"), menus.OpenCatalogFilters);
                AddButton("library-clear", menus.CatalogWorkspaceText("clear-button", "Clear"), menus.ClearCatalogFilters);
            }
            AddButton("library-refresh", Caption("refresh", "Refresh"), () => menus.MutateCatalog(() => menus.modLibrary!.RefreshCatalog()));
            controls["library-refresh"].Enabled = !menus.IsFixtureContext && !menus.modLibrarySnapshot!.Catalog.IsRefreshing;
            table = new CatalogTable(this) { Id = "commands", Focusable = true };
            Add(table);

            description = new() { Id = "library-description", MeasureContent = true, OffsetChanged = offset => menus.catalogInspectorOffset = offset };
            UiStack reading = new() { Gap = 8, UseMeasuredSizes = true };
            title = new() { Text = IsMemoriaPackage ? ModRuntime.MemoriaPackageId : Entry?.Name ?? "", TextFlow = UiTextFlow.Wrap };
            text = new() { Text = InspectorDescription(), TextFlow = UiTextFlow.Wrap };
            if (title.Text.Length > 0)
            {
                reading.Children.Add(title);
            }
            reading.Children.Add(text);
            description.Children.Add(reading);
            Add(description);
            menus.catalogInspectorScroll = description;

            CatalogAction primary = PrimaryAction();
            AddButton(primary.Id, primary.Label, primary.Execute);
            controls[primary.Id].Enabled = primary.Enabled;
            if (Entry is { } entry && menus.CanCompareOriginal(entry, Job))
            {
                AddButton("library-preview", menus.CatalogWorkspaceText("compare-original", "Compare with original"), () => menus.CompareCatalogWithOriginal(entry, Job));
            }
            AddButton("library-actions", menus.CatalogWorkspaceText("actions", "Actions"), () => menus.OpenCatalogActions(Entry, Job, IsMemoriaPackage));
            AddButton("library-prev", Caption("previous", "← Previous"), () => Move(-1, true));
            AddButton("library-next", Caption("next", "Next →"), () => Move(1, true));
            progress = new() { Id = "library-progress", Min = 0, Max = 1, Value = Job?.TotalBytes is > 0 ? (float)((double)Job.ReceivedBytes / Job.TotalBytes.Value) : 0 };
            Add(progress, trackFocus: false);
        }

        private static int JobGroup(ModLibraryJob job) => job.IsHistory ? 3 : job.Error is not null || job.CanInstall || job.CanResume || job.CanRetry ? 0 : job.Phase == "Queued" ? 2 : 1;
        private string Caption(string id, string fallback) => menus.SystemText("mods.library." + id, fallback);

        private string JobGroupLabel(ModLibraryJob job) => JobGroup(job) switch
        {
            0 => Caption("needs-attention", "Needs attention"),
            1 => Caption("active", "Active"),
            2 => Caption("queued", "Queued"),
            _ => Caption("recent", "Recent")
        };

        private CatalogAction PrimaryAction()
        {
            CatalogAction Action(string label, Action click, bool enabled = true) => new("library-primary", label, click, enabled);
            CatalogAction Mutation(string label, Action click) => Action(label, () => menus.MutateCatalog(click), !menus.IsFixtureContext);
            if (IsMemoriaPackage)
            {
                return Action(menus.CatalogWorkspaceText("components", "Components"), menus.OpenCatalogMemoriaComponents);
            }
            if (Job is { IsHistory: false } job)
            {
                if (job.CanInstall)
                {
                    return Mutation(menus.InstallJobLabel(job), () => menus.ConfirmCheckedInstall(job));
                }
                if (job.CanOpenDownloadPage)
                {
                    return Mutation(Caption("open-download-page", "Open download page"), () => menus.modLibrary!.OpenDownloadPage(job.Id));
                }
                if (job.CanRetry)
                {
                    return Mutation(Caption("retry", "Retry"), () => menus.modLibrary!.Retry(job.Id));
                }
                if (job.CanResume)
                {
                    return Mutation(Caption("resume", "Resume"), () => menus.modLibrary!.Resume(job.Id));
                }
                if (job.CanPause)
                {
                    return Mutation(Caption("pause", "Pause"), () => menus.modLibrary!.Pause(job.Id));
                }
                return Action(menus.LibraryJobPhase(job), menus.OpenLibraryDetails, false);
            }
            if (Entry is { } entry)
            {
                if (menus.ManagedMod(entry) is { Pending: true })
                {
                    return Action(Caption("view-pending", "View pending change"), menus.OpenLibraryDetails);
                }
                if (menus.CanRequestCatalogDownload(entry, null) && (menus.ManagedRepairNeeded(entry) || menus.ManagedMod(entry) is { Version.Length: 0 }))
                {
                    return Mutation(Caption("repair", "Download & check repair"), () => menus.QueueCatalogForReview(entry));
                }
                if (menus.ReplacementFor(entry) is ModPackageReplacement.Update)
                {
                    return Mutation(menus.ReplacementLabel(ModPackageReplacement.Update), () => menus.modLibrary!.QueueReplacementAndInstall(entry, ModPackageReplacement.Update));
                }
                if (menus.AssociatedMod(entry) is { } local)
                {
                    if (local.CanToggle && menus.modService?.GetPackageLockReason(local.Package.Id) is null)
                    {
                        string label = local.Package.RequestedEnabled ? menus.CatalogWorkspaceText("disable", "Disable") : menus.CatalogWorkspaceText("enable", "Enable");
                        return Mutation(label, () => menus.ExecuteModAction(new("mod-toggle", local.Package.Id)));
                    }
                    return Action(Caption("view-installed", "View installed mod"), () => menus.OpenInstalledCatalogMod(local.Package.Id));
                }
                if (menus.ReplacementFor(entry) is ModPackageReplacement.Reinstall)
                {
                    return Mutation(menus.ReplacementLabel(ModPackageReplacement.Reinstall), () => menus.modLibrary!.QueueReplacementAndInstall(entry, ModPackageReplacement.Reinstall));
                }
                if (menus.ManagedMod(entry) is { FailedInitialInstall: false } || downloads)
                {
                    return Action(Caption("full-details", "Full details"), menus.OpenLibraryDetails);
                }
                if (menus.CanRequestCatalogDownload(entry, null))
                {
                    return Mutation(menus.SystemText("mods.package.install", "Install"), () => menus.modLibrary!.DownloadAndInstall(entry));
                }
                return Action(Caption("full-details", "Full details"), menus.OpenLibraryDetails);
            }
            return Action(Caption("full-details", "Full details"), menus.OpenLibraryDetails, false);
        }

        private void OpenInspector()
        {
            if (Entry is null && !IsMemoriaPackage)
            {
                return;
            }
            menus.catalogInspectorOpen = true;
            menus.modFocusedControlId = controls["library-primary"].Enabled ? "library-primary" : "library-actions";
            menus._view = null;
        }

        private void Select(int index, bool invalidate = true)
        {
            int next = Math.Clamp(index, 0, Math.Max(0, Count - 1));
            if (selected != next)
            {
                menus.catalogInspectorOffset = 0;
                menus.CancelPendingCatalogComparison();
            }
            selected = next;
            if (downloads && jobs.ElementAtOrDefault(selected) is { } job)
            {
                menus.selectedDownloadId = job.Id;
                menus.selectedDownloadOrdinal = selected;
            }
            else if (entries.ElementAtOrDefault(selected) is { } row)
            {
                menus.selectedCatalogId = row.Id;
                menus.retainedCatalogEntry = row.Entry;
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
                int next = page ? Math.Min(Count - 1, Math.Clamp(Math.Max(0, selected) / pageSize + direction, 0, (Count - 1) / pageSize) * pageSize + Math.Max(0, selected) % pageSize) : selected + direction;
                Select(next);
            }
        }

        private void Add(UiElement element, bool trackFocus = true)
        {
            if (trackFocus)
            {
                element.FocusChanged = focused =>
                {
                    if (focused)
                    {
                        menus.modFocusedControlId = element.Id!;
                    }
                };
            }
            controls.Add(element.Id!, element);
            Children.Add(element);
        }

        private void AddButton(string id, string label, Action click)
        {
            Add(new UiButton { Id = id, Text = label, Click = click, TextInset = 10, FontSize = 16, TextFlow = UiTextFlow.Wrap });
        }

        private void Place(string id, UiRect bounds, bool visible = true)
        {
            if (controls.TryGetValue(id, out UiElement? element))
            {
                element.Visible = visible;
                element.Arrange(visible ? bounds : default);
            }
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            scale = menus.CatalogFontScale;
            foreach (UiElement element in controls.Values)
            {
                if (element is UiButton button)
                {
                    button.FontSize = 16 * scale;
                }
                if (element is UiMultilineEditor editor)
                {
                    editor.FontSize = 16 * scale;
                }
            }
            title.FontSize = 24 * scale;
            text.FontSize = 17 * scale;
            UiRect content = bounds.Inset(4);
            float gap = 6;
            wide = (menus._view?.ViewportWidth ?? bounds.Width) >= 940 && content.Width >= 860;
            menus.catalogNarrow = !wide;
            showCard = wide || menus.catalogInspectorOpen;
            float height = tabs.Measure(new(content.Width, float.PositiveInfinity)).Height;
            tabs.Arrange(new(content.X, content.Y, content.Width, height));
            float top = tabs.Bounds.Bottom + gap;
            ArrangeToolbar(content, top, out float bottom);

            float available = Math.Max(0, content.Bottom - bottom);
            float listWidth = wide ? (content.Width - gap) * 0.44f : content.Width;
            bool showList = wide || !showCard;
            card = wide ? new(content.X + listWidth + gap, bottom, content.Width - listWidth - gap, available) : new(content.X, bottom, content.Width, available);
            ArrangeList(new(content.X, bottom, listWidth, available), showList);
            ArrangeCard();
        }

        private void ArrangeToolbar(UiRect content, float top, out float bottom)
        {
            float gap = 6;
            float height = 32 * scale;
            float buttonWidth = Math.Min(160 * scale, content.Width * 0.22f);
            bool listVisible = wide || !showCard;
            bool showSearch = !downloads && listVisible;
            float refreshWidth = Math.Min(136 * scale, content.Width * 0.19f);
            Place("library-refresh", new(content.Right - refreshWidth, top, refreshWidth, height), listVisible);
            float filtersX = content.Right - refreshWidth - gap - buttonWidth;
            Place("library-filters", new(filtersX, top, buttonWidth, height), showSearch);
            bool clear = showSearch && Count == 0 && menus.HasCatalogFilters;
            float clearX = filtersX - gap - buttonWidth;
            Place("library-clear", new(clearX, top, buttonWidth, height), clear);
            float available = Math.Max(0, (clear ? clearX : filtersX) - content.X - gap);
            float sourceWidth = menus.CatalogSourceState(compact: true).Length > 0 ? Math.Min(available * 0.42f, 122 * scale) : 0;
            float searchWidth = wide ? Math.Min(available, content.Width * 0.43f) : available - sourceWidth;
            Place("library-search", new(content.X, top, searchWidth, height), showSearch);
            Place("library-list", new(content.X, top, buttonWidth, height), !listVisible);
            float statusX = showSearch ? content.X + searchWidth + 8 : content.X;
            float statusRight = showSearch ? (clear ? clearX : filtersX) - gap : content.Right - refreshWidth - gap;
            status = listVisible ? new(statusX, top, Math.Max(0, statusRight - statusX), height) : default;
            bottom = top + height + gap;
        }

        private void ArrangeList(UiRect bounds, bool visible)
        {
            float pagerHeight = 32 * scale;
            float pagerWidth = Math.Min(bounds.Width * 0.28f, 138 * scale);
            float rowsHeight = Math.Max(0, bounds.Height - pagerHeight - 4);
            rowHeight = 66 * scale;
            pageSize = Math.Max(1, (int)(rowsHeight / rowHeight));
            first = Math.Max(0, selected) / pageSize * pageSize;
            Place("commands", new(bounds.X, bounds.Y, bounds.Width, rowsHeight), visible);
            menus.modTableBounds = table.Bounds;
            float y = bounds.Bottom - pagerHeight;
            Place("library-prev", new(bounds.X, y, pagerWidth, pagerHeight), visible);
            Place("library-next", new(bounds.Right - pagerWidth, y, pagerWidth, pagerHeight), visible);
            controls["library-prev"].Enabled = first > 0;
            controls["library-next"].Enabled = first + pageSize < Count;
            page = visible ? new(bounds.X + pagerWidth + 4, y, Math.Max(0, bounds.Width - 2 * pagerWidth - 8), pagerHeight) : default;
        }

        private void ArrangeCard()
        {
            float gap = 6;
            UiRect inner = card.Inset(8);
            bool hasComparison = controls.ContainsKey("library-preview");
            float actions = Math.Min(inner.Width * 0.28f, 150 * scale);
            float width = Math.Max(0, inner.Width - actions - gap);
            float primary = hasComparison ? width * 0.42f : width;
            float compare = Math.Max(0, width - primary - gap);
            float height = Math.Max(controls["library-primary"].Measure(new(primary, inner.Height)).Height, controls["library-actions"].Measure(new(actions, inner.Height)).Height);
            if (hasComparison)
            {
                height = Math.Max(height, controls["library-preview"].Measure(new(compare, inner.Height)).Height);
            }
            float y = inner.Bottom - height;
            Place("library-primary", new(inner.X, y, primary, height), showCard);
            Place("library-preview", new(inner.X + primary + gap, y, compare, height), showCard && hasComparison);
            Place("library-actions", new(inner.Right - actions, y, actions, height), showCard);
            bool showProgress = showCard && Job is { Phase: "Downloading", TotalBytes: > 0 };
            Place("library-progress", new(inner.X, y - 10 * scale, inner.Width, 4 * scale), showProgress);
            body = new(inner.X, inner.Y, inner.Width, Math.Max(0, y - inner.Y - gap - (showProgress ? 10 * scale : 0)));
            ReadArea(body, showCard);
        }

        private void ReadArea(UiRect bounds, bool visible)
        {
            float offset = menus.catalogInspectorOffset;
            Place("library-description", bounds, visible);
            if (visible)
            {
                description.Offset = offset;
                menus.catalogInspectorOffset = offset;
            }
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            if (!status.IsEmpty)
            {
                string message = downloads ? menus.FormatCatalogWorkspaceText("download-count", "{0} active · {1} in history", jobs.Count(job => !job.IsHistory), jobs.Count(job => job.IsHistory))
                    : menus.CatalogSourceState(compact: !wide);
                canvas.Text(message, 13 * scale, status, theme.Muted, UiAlignment.Center, UiTextFlow.SingleLine);
            }
            if (showCard)
            {
                theme.Panel(canvas, card);
                float coverHeight = Math.Min(172 * scale, body.Height * 0.36f);
                if (coverHeight >= 55 * scale && Entry is { PreviewUrl.Length: > 0 } entry && canvas.ModPreview(entry.PreviewUrl, new(body.X, body.Y, body.Width, coverHeight)))
                {
                    float consumed = coverHeight + 8;
                    ReadArea(new(body.X, body.Y + consumed, body.Width, Math.Max(0, body.Height - consumed)), true);
                }
            }
            if (!page.IsEmpty)
            {
                string label = menus.FormatCatalogWorkspaceText("page", "{0}–{1} of {2}", Count == 0 ? 0 : first + 1, Math.Min(Count, first + pageSize), Count);
                canvas.Text(label, 14 * scale, page, theme.Muted, UiAlignment.Center, UiTextFlow.SingleLine);
            }
        }

        private string InspectorDescription()
        {
            if (IsMemoriaPackage)
            {
                return string.Join("\n", menus.LibraryDetails().Skip(1));
            }
            if (Entry is not { } entry)
            {
                return Caption("select-to-inspect", "Select a mod to see its details.");
            }
            List<string?> lines =
            [
                string.Join(" · ", new[] { entry.Author, entry.Category, Job is { } current ? menus.LibraryJobPhase(current) : menus.CatalogStatus(entry) }.Where(value => value.Length > 0))
            ];
            if (!string.IsNullOrWhiteSpace(entry.Description))
            {
                lines.Add("\n" + entry.Description + "\n");
            }
            lines.AddRange(
            [
                menus.FormatSystemText("mods.library.available-version", "Available version: {0}", entry.Version),
                string.Join(" · ", new[] { entry.Edition, entry.Language }.Where(value => value.Length > 0))
            ]);
            if (menus.ManagedMod(entry)?.Version is { Length: > 0 } installed)
            {
                lines.Add(menus.FormatSystemText("mods.library.installed-version", "Installed {0}", installed));
            }
            if (menus.AssociatedMod(entry) is { } local)
            {
                lines.Add(menus.ModStatusText(local));
                lines.Add(menus.ModProblemText(local));
            }
            lines.Add(entry.CompatibilityError);
            if (Job is { } job)
            {
                lines.Add(menus.DownloadProgress(job));
                lines.Add(job.VersionWarning);
                lines.Add(job.Error);
                lines.Add(job.Details);
            }
            if (menus.ManagedMod(entry)?.LastChangeError is { } failure && Job?.Error != failure)
            {
                lines.Add(failure);
            }
            return string.Join("\n", lines.Where(line => !string.IsNullOrWhiteSpace(line)).Distinct(StringComparer.Ordinal));
        }

        private sealed class CatalogTable(ModCatalogElement owner) : UiElement
        {
            protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
            {
                theme.Panel(canvas, Bounds);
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
                        DrawEntry(canvas, theme, row, index, entry);
                    }
                    if (owner.Count == 0)
                    {
                        string empty = owner.downloads ? owner.Caption("no-downloads", "No downloads. Browse Catalog to download and check a package.")
                            : owner.menus.HasCatalogFilters ? owner.Caption("no-matches", "No matching mods · Clear filters")
                            : owner.Caption("catalog-unavailable", "Catalog unavailable · Refresh to retry. Installed mods remain available.");
                        canvas.Text(empty, 17 * owner.scale, Bounds.Inset(10), theme.Muted, UiAlignment.Start, UiTextFlow.Wrap);
                    }
                }
                finally
                {
                    canvas.PopClip();
                }
            }

            private void DrawEntry(IUiCanvas canvas, UiTheme theme, UiRect row, int index, RemoteModEntry? entry)
            {
                float x = row.X + 12;
                float right = row.Right - 12;
                if (!owner.downloads && entry is { PreviewUrl.Length: > 0 } && canvas.ModPreview(entry.PreviewUrl, new(right - 73 * owner.scale, row.Y + 4, 73 * owner.scale, row.Height - 8)))
                {
                    right -= 79 * owner.scale;
                }
                float width = Math.Max(0, right - x);
                string name = owner.downloads ? entry!.Name : owner.entries[index].Name;
                string caption = owner.downloads ? owner.JobGroupLabel(owner.jobs[index]) + " · " + owner.menus.LibraryJobPhase(owner.jobs[index])
                    : entry is null ? owner.entries[index].Status : string.Join(" · ", new[] { entry.Author, entry.Category, owner.menus.CatalogStatus(entry) }.Where(value => value.Length > 0));
                canvas.Text(name, 18 * owner.scale, new(x, row.Y + 3, width, row.Height * 0.35f), theme.Foreground, UiAlignment.Center, UiTextFlow.SingleLine);
                canvas.Text(caption, 13 * owner.scale, new(x, row.Y + row.Height * 0.37f, width, row.Height * 0.28f), theme.Muted, UiAlignment.Center, UiTextFlow.SingleLine);
                string excerpt = owner.downloads ? owner.menus.DownloadProgress(owner.jobs[index]) : entry is null
                    ? owner.menus.CatalogWorkspaceText("components-description", "Manage Memoria components and their settings.") : entry.Description;
                int newline = excerpt.AsSpan().IndexOfAny('\r', '\n');
                if (newline >= 0)
                {
                    excerpt = excerpt[..newline];
                }
                canvas.Text(excerpt, 14 * owner.scale, new(x, row.Y + row.Height * 0.65f, width, row.Height * 0.31f), theme.Foreground, UiAlignment.Center, UiTextFlow.SingleLine);
            }

            public override bool Key(UiKey key)
            {
                if (key is UiKey.Up or UiKey.Down or UiKey.Left or UiKey.PageUp or UiKey.PageDown)
                {
                    owner.Move(key is UiKey.Up or UiKey.Left or UiKey.PageUp ? -1 : 1, key is UiKey.Left or UiKey.PageUp or UiKey.PageDown);
                    return true;
                }
                if (key is UiKey.Confirm or UiKey.Right)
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
                if (offset >= owner.pageSize || owner.first + offset >= owner.Count)
                {
                    return;
                }
                owner.menus.modFocusedControlId = "commands";
                owner.Select(owner.first + offset);
                if (!owner.wide)
                {
                    owner.menus.catalogInspectorOpen = true;
                    owner.menus.modFocusedControlId = "library-description";
                }
            }
        }
    }

    private bool HasCatalogFilters => catalogSearch.Length > 0 || catalogCategory != "All categories" || catalogFilter != 0;
    private RemoteModEntry? RetainedUnlistedCatalogEntry => retainedCatalogEntry is { } retained && !HasCatalogFilters && !CatalogEntryListed(retained) ? retained : null;
}
