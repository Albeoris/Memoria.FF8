using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private sealed class ModListElement : UiElement
    {
        private readonly MenuController menus;
        private readonly InstalledModRow[] rows;
        private readonly ModWorkspaceTabs tabs;
        private readonly UiElement search;
        private readonly UiButton filters;
        private readonly ModTable table;
        private readonly UiButton previous;
        private readonly UiButton next;
        private readonly UiLabel page;
        private readonly UiScrollPanel description;
        private readonly UiLabel title;
        private readonly UiLabel body;
        private readonly InstalledCover? cover;
        private readonly UiButton back;
        private readonly UiElement? primary;
        private readonly UiButton? preview;
        private readonly UiButton? actions;
        private readonly UiButton? review;
        private readonly int selected;
        private readonly string[] captions;
        private readonly string[] covers;
        private UiRect card;
        private float scale;
        private float rowHeight;
        private int first;

        public ModListElement(MenuController menus)
        {
            this.menus = menus;
            rows = menus.InstalledModRows();
            selected = Math.Max(0, Array.FindIndex(rows, row => row.Id.Equals(menus.selectedModId, StringComparison.OrdinalIgnoreCase)));
            if (rows.Length > 0 && rows[selected].Id != menus.selectedModId)
            {
                menus.SelectMod(rows[selected].Id);
            }
            captions = new string[rows.Length];
            covers = new string[rows.Length];
            for (int index = 0; index < rows.Length; index++)
            {
                InstalledModRow row = rows[index];
                if (row.View is { } rowView && !IsMemoriaSettingsPackage(rowView.Package))
                {
                    RemoteModEntry? entry = menus.InstalledCatalogEntry(rowView.Package);
                    string? author = entry?.Author is { Length: > 0 } catalogAuthor ? catalogAuthor : rowView.Package.JunctionMetadata?.Author;
                    string? status = rowView.CommittedStatus == ModEffectiveStatus.Active
                        ? rowView.NeedsAttention ? menus.SystemText("mods.state.warning", "Warning") : null
                        : rowView.NeedsAttention || rowView.PresentationKind != ModPackagePresentationKind.Basic ? menus.ModStatusText(rowView) : null;
                    captions[index] = string.Join(" · ", new[] { status, rowView.Package.Format.ToString(), author }.Where(value => !string.IsNullOrWhiteSpace(value)));
                    covers[index] = entry?.PreviewUrl ?? "";
                }
                else
                {
                    captions[index] = menus.InstalledRowStatus(row);
                    covers[index] = "";
                }
            }

            tabs = new(menus, "mods");
            Children.Add(tabs);
            if (menus.installedSearchEditing)
            {
                search = menus.installedSearchEditor;
                search.FocusChanged = focused =>
                {
                    if (!focused && menus.installedSearchEditing)
                    {
                        menus.installedSearchEditing = false;
                        menus._view = null;
                    }
                };
                Children.Add(search);
            }
            else
            {
                search = Button("mod-search", menus.modSearch.Length == 0 ? menus.SystemText("mods.list.search.mods", "Search mods…") : menus.modSearch, menus.BeginInstalledSearch);
            }
            string filterLabel = menus.SystemText("mods.workspace.filters", "Filters");
            int applied = (menus.modFilter == 0 ? 0 : 1) + (menus.modFormat == 0 ? 0 : 1);
            filters = Button("mod-filter", applied == 0 ? filterLabel : $"{filterLabel} ({applied})", () => menus.Push("mods-installed-filters"));
            if (menus.HasModReview)
            {
                review = Button("mod-review", menus.SystemText("mods.list.review.changes", "Review changes"), () => menus.Push("gf-mod-review"));
            }
            back = Button("installed-back", menus.CatalogWorkspaceText("back-to-list", "Back to list"), () => menus.Navigate(MenuInput.Cancel));

            table = new(this) { Id = "commands", Focusable = true };
            Add(table);
            previous = Button("mod-prev", menus.SystemText("mods.library.previous", "← Previous"), () => menus.MoveModSelection(-1, true));
            page = new() { VerticalTextAlignment = UiAlignment.Center, TextFlow = UiTextFlow.SingleLine };
            Children.Add(page);
            next = Button("mod-next", menus.SystemText("mods.library.next", "Next →"), () => menus.MoveModSelection(1, true));

            description = new() { Id = "installed-mod-description", MeasureContent = true, OffsetChanged = value => menus.installedModInspectorOffset = value };
            UiStack reading = new() { UseMeasuredSizes = true, Gap = 8 };
            description.Children.Add(reading);
            InstalledModRow? selectedRow = rows.ElementAtOrDefault(selected);
            ModPackageView? selectedView = selectedRow?.View;
            title = new() { Text = selectedRow?.Name ?? "", TextFlow = UiTextFlow.Wrap };
            if (selectedRow is not null)
            {
                reading.Children.Add(title);
                if (covers[selected].Length > 0)
                {
                    cover = new(covers[selected]);
                    reading.Children.Add(cover);
                }
            }

            body = new() { Text = string.Join("\n\n", menus.ModDetails().Skip(selectedRow is null ? 0 : 1)), TextFlow = UiTextFlow.Wrap };
            reading.Children.Add(body);
            Add(description);
            menus.installedModInspectorScroll = description;
            if (selectedView is { } view)
            {
                bool settings = IsMemoriaSettingsPackage(view.Package);
                primary = settings
                    ? Button("mod-settings", menus.SystemText("mods.settings.title", "Settings"), () => menus.Execute(new("mod-settings-open", view.Package.Id)))
                    : InstalledToggle(view, "mod-card-toggle", menus.SystemText("mods.installed.enabled", "Enabled in settings"), true);
                if (primary is UiToggleSettingRow)
                {
                    Add(primary);
                }
                if (menus.HasInstalledModPreview(view.Package))
                {
                    preview = Button("mod-preview", menus.SystemText("mods.library.preview", "Preview changes"), () => menus.OpenModPreview(null, view.Package));
                }
                if (menus.ModActions(view).Count > 0)
                {
                    actions = Button("mod-actions", menus.SystemText("mods.list.actions", "Actions"), menus.OpenInstalledActions);
                }
            }
        }

        private void Add(UiElement element)
        {
            element.FocusChanged = focused =>
            {
                if (focused)
                {
                    menus.modFocusedControlId = element.Id!;
                }
            };
            Children.Add(element);
        }

        private UiButton Button(string id, string label, Action click)
        {
            UiButton button = new() { Id = id, Text = label, Click = click, TextInset = 10, TextFlow = id == "mod-search" ? UiTextFlow.SingleLine : UiTextFlow.Wrap };
            Add(button);
            return button;
        }

        private UiToggleSettingRow InstalledToggle(ModPackageView view, string id, string label, bool focusCard)
        {
            return new()
            {
                Id = id,
                Text = label,
                Value = view.Package.RequestedEnabled,
                Enabled = menus.CanToggleInstalled(view),
                OnText = focusCard ? menus.SystemText("ui.moddetails.details.on", "On") : "",
                OffText = focusCard ? menus.SystemText("ui.moddetails.details.off", "Off") : "",
                ToggleFromLabel = true,
                TextInset = 14,
                ValueChanged = value =>
                {
                    menus.SelectMod(view.Package.Id);
                    menus.modFocusedControlId = menus.installedModNarrow && !focusCard ? id : "mod-selected-toggle";
                    menus.Execute(new("mod-toggle", view.Package.Id, Value: value ? "1" : "0"));
                }
            };
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            scale = menus.CatalogFontScale;
            foreach (UiButton button in Children.OfType<UiButton>())
            {
                button.FontSize = 16 * scale;
            }
            foreach (UiToggleSettingRow toggle in Children.OfType<UiToggleSettingRow>())
            {
                toggle.FontSize = 16 * scale;
            }
            if (search is UiMultilineEditor editor)
            {
                editor.FontSize = 16 * scale;
            }
            title.FontSize = 24 * scale;
            body.FontSize = 17 * scale;
            page.FontSize = 14 * scale;
            if (cover is not null)
            {
                cover.Scale = scale;
            }

            const float gap = 6;
            UiRect content = bounds.Inset(4);
            float nav = tabs.Measure(new(content.Width, content.Height)).Height;
            tabs.Arrange(new(content.X, content.Y, content.Width, nav));
            float top = tabs.Bounds.Bottom + gap;
            menus.installedModNarrow = (menus._view?.ViewportWidth ?? bounds.Width) < 940 || content.Width < 860;
            bool listVisible = !menus.installedModNarrow || !menus.modInspectorOpen;
            bool cardVisible = !menus.installedModNarrow || menus.modInspectorOpen;
            if (listVisible)
            {
                float filterWidth = Math.Min(160 * scale, content.Width * 0.25f);
                float height = filters.Measure(new(filterWidth, content.Height)).Height;
                float searchWidth = Math.Min(content.Width - filterWidth - gap, menus.installedModNarrow ? content.Width : content.Width * 0.44f);
                float filterX = content.X + searchWidth + gap;
                Place(search, new(content.X, top, searchWidth, height), true);
                Place(filters, new(filterX, top, filterWidth, height), true);
                float reviewX = filterX + filterWidth + gap;
                float reviewWidth = content.Right - reviewX;
                if (review is not null && reviewWidth >= 180 * scale)
                {
                    float reviewHeight = review.Measure(new(reviewWidth, content.Height)).Height;
                    Place(review, new(reviewX, top, reviewWidth, reviewHeight), true);
                    height = Math.Max(height, reviewHeight);
                }
                top += height + gap;
                if (review is not null && reviewWidth < 180 * scale)
                {
                    float reviewHeight = review.Measure(new(content.Width, content.Height)).Height;
                    Place(review, new(content.X, top, content.Width, reviewHeight), true);
                    top += reviewHeight + gap;
                }
            }
            else
            {
                Place(search, default, false);
                Place(filters, default, false);
                Place(review, default, false);
                float height = back.Measure(new(content.Width, content.Height)).Height;
                Place(back, new(content.X, top, content.Width, height), true);
                top += height + gap;
            }
            if (listVisible)
            {
                Place(back, default, false);
            }
            float listWidth = menus.installedModNarrow ? content.Width : (content.Width - gap) * 0.44f;
            float left = menus.installedModNarrow ? content.X : content.X + listWidth + gap;
            card = cardVisible ? new(left, top, content.Right - left, Math.Max(0, content.Bottom - top)) : default;
            ArrangeList(new(content.X, top, listWidth, Math.Max(0, content.Bottom - top)), listVisible);
            ArrangeCard(cardVisible);
        }

        private void ArrangeList(UiRect bounds, bool visible)
        {
            const float gap = 4;
            float pagerWidth = Math.Min(bounds.Width * 0.28f, 138 * scale);
            float pagerHeight = Math.Max(previous.Measure(new(pagerWidth, bounds.Height)).Height, next.Measure(new(pagerWidth, bounds.Height)).Height);
            rowHeight = 60 * scale;
            bool paged = rows.Length > Math.Max(1, (int)(bounds.Height / rowHeight));
            float rowsHeight = Math.Max(0, bounds.Height - (paged ? pagerHeight + gap : 0));
            menus.modPageSize = Math.Max(1, (int)(rowsHeight / rowHeight));
            if (rowsHeight > 0)
            {
                rowHeight = Math.Min(rowHeight, rowsHeight);
            }
            first = selected / menus.modPageSize * menus.modPageSize;
            Place(table, new(bounds.X, bounds.Y, bounds.Width, rowsHeight), visible);
            menus.modTableBounds = table.Bounds;
            float y = bounds.Bottom - pagerHeight;
            Place(previous, new(bounds.X, y, pagerWidth, pagerHeight), visible && paged);
            Place(next, new(bounds.Right - pagerWidth, y, pagerWidth, pagerHeight), visible && paged);
            previous.Enabled = first > 0;
            next.Enabled = first + menus.modPageSize < rows.Length;
            page.Text = menus.FormatCatalogWorkspaceText("page", "{0}–{1} of {2}", first + 1, Math.Min(rows.Length, first + menus.modPageSize), rows.Length);
            Place(page, new(bounds.X + pagerWidth + gap, y, Math.Max(0, bounds.Width - 2 * pagerWidth - gap * 2), pagerHeight), visible && paged);
        }

        private void ArrangeCard(bool visible)
        {
            const float gap = 6;
            UiRect inner = card.Inset(8);
            float y = inner.Bottom;
            UiButton[] buttons = new[] { preview, actions }.OfType<UiButton>().ToArray();
            if (visible && buttons.Length > 0)
            {
                float buttonWidth = Math.Max(0, (inner.Width - (buttons.Length - 1) * gap) / buttons.Length);
                float height = buttons.Max(button => button.Measure(new(buttonWidth, inner.Height)).Height);
                y -= height;
                for (int index = 0; index < buttons.Length; index++)
                {
                    Place(buttons[index], new(inner.X + (buttonWidth + gap) * index, y, buttonWidth, height), true);
                }
                y -= gap;
            }
            else
            {
                Place(preview, default, false);
                Place(actions, default, false);
            }

            if (primary is UiToggleSettingRow toggle)
            {
                toggle.Id = menus.installedModNarrow ? "mod-selected-toggle" : "mod-card-toggle";
            }
            if (visible && primary is not null && (menus.installedModNarrow || primary is not UiToggleSettingRow))
            {
                float height = primary.Measure(new(inner.Width, inner.Height)).Height;
                y -= height;
                Place(primary, new(inner.X, y, inner.Width, height), true);
                y -= gap;
            }
            else
            {
                Place(primary, default, false);
            }

            float offset = menus.installedModInspectorOffset;
            Place(description, new(inner.X, inner.Y, inner.Width, Math.Max(0, y - inner.Y)), visible);
            if (visible)
            {
                description.Offset = offset;
                menus.installedModInspectorOffset = description.Offset;
            }
            else
            {
                menus.installedModInspectorOffset = offset;
            }
        }

        private static void Place(UiElement? element, UiRect bounds, bool visible)
        {
            if (element is not null)
            {
                element.Visible = visible;
                element.Arrange(visible ? bounds : default);
            }
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            if (!card.IsEmpty)
            {
                theme.Panel(canvas, card);
            }
        }

        private sealed class InstalledCover(string url) : UiElement
        {
            public float Scale { get; set; }
            public override UiSize Measure(UiSize available) => new(available.Width, Math.Min(172 * Scale, available.Width * 0.55f));
            protected override void DrawSelf(IUiCanvas canvas, UiTheme theme) => canvas.ModPreview(url, Bounds);
        }

        private sealed class ModTable : UiElement
        {
            private readonly ModListElement owner;
            private readonly ModListText text = new();
            private readonly UiToggleSettingRow?[] toggles;

            public ModTable(ModListElement owner)
            {
                this.owner = owner;
                toggles = new UiToggleSettingRow?[owner.rows.Length];
                for (int index = 0; index < owner.rows.Length; index++)
                {
                    if (owner.rows[index].View is not { } view || IsMemoriaSettingsPackage(view.Package))
                    {
                        continue;
                    }
                    UiToggleSettingRow toggle = owner.InstalledToggle(view, RowToggleId(view.Package.Id), "", false);
                    toggle.FocusChanged = focused =>
                    {
                        if (focused)
                        {
                            MenuController menus = owner.menus;
                            if (!view.Package.Id.Equals(menus.selectedModId, StringComparison.OrdinalIgnoreCase))
                            {
                                menus.SelectMod(view.Package.Id);
                                menus._view = null;
                            }
                            menus.modFocusedControlId = menus.installedModNarrow ? RowToggleId(view.Package.Id) : "mod-selected-toggle";
                        }
                    };
                    Children.Add(toggle);
                    toggles[index] = toggle;
                }
            }

            private static string RowToggleId(string id) => InstalledRowTogglePrefix + id;

            public override void Arrange(UiRect bounds)
            {
                Bounds = bounds;
                float toggleWidth = Math.Min(68 * owner.scale, bounds.Width * 0.24f);
                for (int index = 0; index < owner.rows.Length; index++)
                {
                    if (toggles[index] is not { } toggle)
                    {
                        continue;
                    }
                    int slot = index - owner.first;
                    bool visible = Visible && slot >= 0 && slot < owner.menus.modPageSize;
                    toggle.Id = index == owner.selected && !owner.menus.installedModNarrow ? "mod-selected-toggle" : RowToggleId(owner.rows[index].Id);
                    toggle.FontSize = 14 * owner.scale;
                    Place(toggle, new(bounds.Right - toggleWidth - 8, bounds.Y + slot * owner.rowHeight + 1, toggleWidth, owner.rowHeight - 2), visible);
                }
            }

            protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
            {
                theme.Panel(canvas, Bounds);
                for (int offset = 0; offset < owner.menus.modPageSize && owner.first + offset < owner.rows.Length; offset++)
                {
                    int index = owner.first + offset;
                    InstalledModRow row = owner.rows[index];
                    UiRect bounds = new(Bounds.X, Bounds.Y + offset * owner.rowHeight, Bounds.Width, owner.rowHeight);
                    if (index == owner.selected)
                    {
                        theme.Selection(canvas, bounds);
                    }
                    theme.RowSeparator(canvas, new(bounds.X, bounds.Bottom - 1, bounds.Width, 1));
                    DrawEntry(canvas, theme, row, bounds, index);
                }
                if (owner.rows.Length == 0)
                {
                    string empty = owner.menus.modService!.View.Outcome == ModUpdateOutcome.Updating ? owner.menus.SystemText("ui.drawself.empty.loading.installed.mods", "Loading installed mods…") : owner.menus.OrdinaryModViews.Any() ? owner.menus.SystemText("ui.drawself.empty.no.matching.mods.clear.filters", "No matching mods · Clear filters") : owner.menus.SystemText("ui.drawself.empty.no.mods.found", "No mods found");
                    canvas.Text(empty, 17 * owner.scale, Bounds.Inset(10), theme.Muted, UiAlignment.Start, UiTextFlow.Wrap);
                }
            }

            private void DrawEntry(IUiCanvas canvas, UiTheme theme, InstalledModRow row, UiRect bounds, int index)
            {
                float x = bounds.X + (row.IsGroupMember ? 26 : 12);
                float right = toggles[index] is { } toggle ? toggle.Bounds.X - 8 : bounds.Right - 12;
                float scale = owner.scale;
                if (row.View is null)
                {
                    string chevron = owner.menus.ShowIncompatibleChildren ? "▾" : "▸";
                    canvas.Text(chevron, 16 * scale, new(x, bounds.Y, 20 * scale, bounds.Height), theme.Foreground, UiAlignment.Center, UiTextFlow.SingleLine);
                    x += 22 * scale;
                }
                else if (IsMemoriaSettingsPackage(row.View.Package) || IsBundledMemoriaMod(row.View.Package))
                {
                    float size = Math.Max(0, Math.Min(26 * owner.menus.TextScale, bounds.Height - 8));
                    canvas.Image(new(UiImageKind.SilverCrest, 0), new(x, bounds.Y + (bounds.Height - size) / 2, size, size));
                    x += size + 8;
                }
                else if (owner.covers[index].Length > 0 && canvas.ModPreview(owner.covers[index], new(right - 73 * scale, bounds.Y + 4, 73 * scale, bounds.Height - 8)))
                {
                    right -= 79 * scale;
                }

                float width = Math.Max(0, right - x);
                float titleHeight = bounds.Height * 0.55f;
                string title = text.Fit(canvas, row.Name, 18 * scale, width);
                string caption = text.Fit(canvas, owner.captions[index], 13 * scale, width);
                canvas.Text(title, 18 * scale, new(x, bounds.Y + 3, width, titleHeight), theme.Foreground, UiAlignment.Center, UiTextFlow.SingleLine);
                canvas.Text(caption, 13 * scale, new(x, bounds.Y + titleHeight, width, bounds.Height - titleHeight - 3), theme.Muted, UiAlignment.Center, UiTextFlow.SingleLine);
            }

            public override bool Key(UiKey key)
            {
                switch (key)
                {
                    case UiKey.Confirm:
                    case UiKey.Right:
                        owner.menus.OpenInstalledCard();
                        return true;
                    case UiKey.PageUp:
                    case UiKey.PageDown:
                        owner.menus.MoveModSelection(key == UiKey.PageDown ? 1 : -1, true);
                        return true;
                    case UiKey.Up:
                    case UiKey.Down:
                        owner.menus.MoveModSelection(key == UiKey.Down ? 1 : -1, false);
                        return true;
                    default:
                        return false;
                }
            }

            public override void Pointer(float x, float y)
            {
                if (!Bounds.Contains(x, y))
                {
                    return;
                }
                int slot = (int)((y - Bounds.Y) / owner.rowHeight);
                if (slot < owner.menus.modPageSize && owner.first + slot < owner.rows.Length)
                {
                    owner.menus.SelectMod(owner.rows[owner.first + slot].Id);
                    owner.menus.OpenInstalledCard();
                }
            }
        }
    }
}
