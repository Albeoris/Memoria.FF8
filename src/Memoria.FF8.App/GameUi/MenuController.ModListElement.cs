using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private sealed class ModListElement : UiElement
    {
        private readonly MenuController menus;
        private readonly ModPackageView[] packages;
        private readonly ModWorkspaceTabs tabs;
        private readonly UiElement search;
        private readonly UiButton filters;
        private readonly ModTable table;
        private readonly UiButton previous;
        private readonly UiButton next;
        private readonly UiLabel page;
        private readonly UiScrollPanel description;
        private readonly UiButton back;
        private readonly UiButton primary;
        private readonly UiButton preview;
        private readonly UiButton actions;
        private readonly UiButton notice;
        private readonly int selected;
        private readonly string[] summaries;
        private readonly string[] covers;
        private UiRect inspector;
        private float rowHeight;
        private int first;

        public ModListElement(MenuController menus)
        {
            this.menus = menus;
            packages = menus.FilteredModViews();
            selected = Math.Max(0, Array.FindIndex(packages, view => view.Package.Id.Equals(menus.selectedModId, StringComparison.OrdinalIgnoreCase)));
            if (packages.Length > 0)
            {
                menus.SelectMod(packages[selected].Package.Id);
            }
            summaries = new string[packages.Length];
            covers = new string[packages.Length];
            for (int index = 0; index < packages.Length; index++)
            {
                ModPackage package = packages[index].Package;
                RemoteModEntry? entry = menus.InstalledCatalogEntry(package);
                summaries[index] = menus.InstalledDescription(package, entry);
                covers[index] = entry?.PreviewUrl ?? "";
            }
            tabs = new ModWorkspaceTabs(menus, "mods");
            Children.Add(tabs);
            search = menus.installedSearchEditing ? menus.installedSearchEditor : Button("mod-search", menus.modSearch.Length == 0 ? menus.SystemText("mods.list.search.mods", "Search mods…") : menus.modSearch, menus.BeginInstalledSearch);
            if (menus.installedSearchEditing)
            {
                menus.installedSearchEditor.FontSize = 17 * menus.TextScale;
                menus.installedSearchEditor.FocusChanged = focused =>
                {
                    if (!focused && menus.installedSearchEditing)
                    {
                        menus.installedSearchEditing = false;
                        menus._view = null;
                    }
                };
                Children.Add(search);
            }
            string filterLabel = menus.SystemText("mods.workspace.filters", "Filters");
            int applied = (menus.modFilter == 0 ? 0 : 1) + (menus.modFormat == 0 ? 0 : 1);
            filters = Button("mod-filter", applied == 0 ? filterLabel : $"{filterLabel} ({applied})", () => menus.Push("mods-installed-filters"));
            table = new ModTable(this) { Id = "commands", Focusable = true };
            TrackFocus(table);
            Children.Add(table);
            previous = Button("mod-prev", "◀", () => menus.MoveModSelection(-1, true));
            page = menus.Label("", 15, UiTextFlow.SingleLine);
            page.VerticalTextAlignment = UiAlignment.Center;
            Children.Add(page);
            next = Button("mod-next", "▶", () => menus.MoveModSelection(1, true));
            description = new UiScrollPanel { Id = "installed-mod-description", MeasureContent = true, OffsetChanged = value => menus.installedModInspectorOffset = value };
            ModPackageView? view = packages.ElementAtOrDefault(selected);
            if (view is not null)
            {
                UiStack cardContent = new() { UseMeasuredSizes = true, Gap = 8 };
                description.Children.Add(cardContent);
                cardContent.Children.Add(menus.Label(view.Package.Name, 26, UiTextFlow.Wrap));
                if (covers[selected].Length > 0)
                {
                    cardContent.Children.Add(new InstalledCover(covers[selected], menus.TextScale));
                }
                cardContent.Children.Add(menus.Label(string.Join("\n", menus.ModDetails().Skip(1)), 17, UiTextFlow.Wrap));
            }
            TrackFocus(description);
            Children.Add(description);
            menus.installedModInspectorScroll = description;
            back = Button("installed-back", menus.CatalogWorkspaceText("back-to-list", "Back to list"), () => menus.Navigate(MenuInput.Cancel));
            bool settings = view is not null && IsMemoriaSettingsPackage(view.Package);
            primary = Button(settings ? "mod-settings" : "mod-selected-toggle", settings ? menus.SystemText("mods.settings.title", "Settings") : view?.Package.RequestedEnabled == true ? menus.SystemText("ui.arrange.text.disable", "Disable") : menus.SystemText("ui.arrange.text.enable", "Enable"), () => menus.Execute(new(settings ? "mod-settings-open" : "mod-selected-toggle")));
            primary.Enabled = settings || view is { CanToggle: true } && menus.modService!.GetPackageLockReason(view.Package.Id) is null;
            preview = Button("mod-preview", menus.SystemText("mods.library.preview", "Preview changes"), () => menus.OpenModPreview(null, view!.Package));
            preview.Enabled = view is not null && menus.HasInstalledModPreview(view.Package);
            actions = Button("mod-actions", menus.SystemText("mods.list.actions", "Actions"), menus.OpenInstalledActions);
            notice = Button("mod-review", menus.HasModReview ? menus.SystemText("mods.list.review.changes", "Review changes") : menus.SystemText("mods.list.view.diagnostics", "View diagnostics"), () => menus.Push(menus.HasModReview ? "gf-mod-review" : "mods-diagnostics"));
            notice.Enabled = menus.HasModReview || menus.OrdinaryModDiagnostics.Any();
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

        private UiButton Button(string id, string label, Action click)
        {
            UiButton button = new() { Id = id, Text = label, Click = click, FontSize = 17 * menus.TextScale, DrawBackground = true, TextInset = 8, TextFlow = UiTextFlow.Wrap };
            TrackFocus(button);
            Children.Add(button);
            return button;
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            const float gap = 6;
            float unit = menus.TextScale;
            float nav = tabs.Measure(new UiSize(bounds.Width, bounds.Height)).Height;
            tabs.Arrange(new(bounds.X, bounds.Y, bounds.Width, nav));
            float top = tabs.Bounds.Bottom + gap;
            menus.installedModNarrow = bounds.Width < 850 * MathF.Sqrt(Math.Max(1, unit));
            bool list = !menus.installedModNarrow || !menus.modInspectorOpen;
            bool card = !menus.installedModNarrow || menus.modInspectorOpen;
            float width = menus.installedModNarrow ? bounds.Width : MathF.Floor(bounds.Width * 0.39f);
            float filterWidth = Math.Min(width * 0.43f, 138 * unit);
            float header = Math.Max(36 * unit, filters.Measure(new UiSize(filterWidth, bounds.Height)).Height);
            search.Visible = filters.Visible = table.Visible = list;
            search.Arrange(new(bounds.X, top, width - gap - filterWidth, header));
            filters.Arrange(new(bounds.X + width - filterWidth, top, filterWidth, header));
            float listTop = top + header + gap;
            rowHeight = 59 * unit;
            float footer = 32 * unit;
            bool paged = packages.Length > Math.Max(1, (int)((bounds.Bottom - listTop) / rowHeight));
            previous.Visible = next.Visible = page.Visible = list && paged;
            table.Arrange(new(bounds.X, listTop, width, Math.Max(0, bounds.Bottom - listTop - (paged ? footer + gap : 0))));
            menus.modTableBounds = list ? table.Bounds : default;
            menus.modPageSize = Math.Max(1, (int)(table.Bounds.Height / rowHeight));
            first = selected / menus.modPageSize * menus.modPageSize;
            float footerY = bounds.Bottom - footer;
            previous.Arrange(new(bounds.X, footerY, footer * 1.5f, footer));
            next.Arrange(new(bounds.X + width - footer * 1.5f, footerY, footer * 1.5f, footer));
            previous.Enabled = first > 0;
            next.Enabled = first + menus.modPageSize < packages.Length;
            page.Text = $"{selected / menus.modPageSize + 1} / {Math.Max(1, (packages.Length + menus.modPageSize - 1) / menus.modPageSize)}";
            page.Arrange(new(previous.Bounds.Right + gap, footerY, width - footer * 3 - gap * 2, footer));

            float left = menus.installedModNarrow ? bounds.X : bounds.X + width + gap;
            inspector = new(left, top, bounds.Right - left, bounds.Bottom - top);
            back.Visible = card && menus.installedModNarrow;
            if (back.Visible)
            {
                back.Arrange(new(left + gap, top, inspector.Width - gap * 2, header));
            }
            description.Visible = card && packages.Length > 0;
            primary.Visible = description.Visible;
            preview.Visible = description.Visible && preview.Enabled;
            actions.Visible = card || packages.Length == 0;
            notice.Visible = card && notice.Enabled;
            UiButton[] buttons = new[] { primary, preview, actions }.Where(button => button.Visible).ToArray();
            float buttonWidth = (inspector.Width - gap * (buttons.Length + 1)) / Math.Max(1, buttons.Length);
            float height = Math.Max(36 * unit, buttons.Select(button => button.Measure(new UiSize(buttonWidth, inspector.Height)).Height).DefaultIfEmpty().Max());
            float y = inspector.Bottom - height - gap;
            for (int index = 0; index < buttons.Length; index++)
            {
                buttons[index].Arrange(new(left + gap + (buttonWidth + gap) * index, y, buttonWidth, height));
            }
            if (notice.Visible)
            {
                y -= height + gap;
                notice.Arrange(new(left + gap, y, inspector.Width - gap * 2, height));
            }
            float offset = menus.installedModInspectorOffset;
            float descriptionTop = back.Visible ? back.Bounds.Bottom + gap : inspector.Y + gap;
            description.Arrange(new(left + gap * 2, descriptionTop, inspector.Width - gap * 4, Math.Max(0, y - descriptionTop - gap)));
            description.Offset = offset;
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            canvas.Fill(Bounds, new UiColor(21, 31, 46));
            if (description.Visible)
            {
                canvas.Fill(inspector, new UiColor(26, 39, 56));
            }
        }

        private sealed class InstalledCover(string url, float scale) : UiElement
        {
            public override UiSize Measure(UiSize available) => new(available.Width, Math.Min(168 * scale, available.Width * 0.4f));
            protected override void DrawSelf(IUiCanvas canvas, UiTheme theme) => canvas.ModPreview(url, Bounds);
        }

        private sealed class ModTable(ModListElement owner) : UiElement
        {
            protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
            {
                canvas.Fill(Bounds, new UiColor(30, 43, 61));
                float scale = owner.menus.TextScale;
                for (int offset = 0; offset < owner.menus.modPageSize && owner.first + offset < owner.packages.Length; offset++)
                {
                    int index = owner.first + offset;
                    ModPackageView view = owner.packages[index];
                    UiRect row = new(Bounds.X, Bounds.Y + offset * owner.rowHeight, Bounds.Width, owner.rowHeight);
                    if (index == owner.selected)
                    {
                        canvas.Fill(row, IsFocused ? new UiColor(67, 93, 122) : new UiColor(47, 65, 87));
                        canvas.Fill(new(row.X, row.Y, 3, row.Height), theme.Foreground);
                    }
                    float x = row.X + 10;
                    float avatar = row.Height - 14;
                    if (owner.covers[index].Length > 0 && canvas.ModPreview(owner.covers[index], new(x, row.Y + 7, avatar, avatar)))
                    {
                        x += avatar + 8;
                    }
                    else if (IsBundledMemoriaMod(view.Package))
                    {
                        float size = Math.Min(26 * scale, avatar);
                        canvas.Image(new(UiImageKind.SilverCrest, 0), new(x, row.Y + (row.Height - size) / 2, size, size));
                        x += size + 8;
                    }
                    float width = Math.Max(0, row.Right - x - 8);
                    canvas.Text(view.Package.Name, 18 * scale, new(x, row.Y, width, row.Height * 0.55f), theme.Foreground, UiAlignment.Center, UiTextFlow.SingleLine);
                    string status = owner.menus.ModStatusText(view);
                    string summary = owner.summaries[index];
                    canvas.Text(summary.Length == 0 ? status + " · " + view.Package.Format : status + " · " + summary, 14 * scale, new(x, row.Y + row.Height * 0.52f, width, row.Height * 0.42f), view.NeedsAttention ? new UiColor(239, 204, 144) : theme.Muted, UiAlignment.Center, UiTextFlow.SingleLine);
                    theme.RowSeparator(canvas, new(row.X, row.Bottom - 1, row.Width, 1));
                }
                if (owner.packages.Length == 0)
                {
                    string empty = owner.menus.modService!.View.Outcome == ModUpdateOutcome.Updating ? owner.menus.SystemText("ui.drawself.empty.loading.installed.mods", "Loading installed mods…") : owner.menus.OrdinaryModViews.Any() ? owner.menus.SystemText("ui.drawself.empty.no.matching.mods.clear.filters", "No matching mods · Clear filters") : owner.menus.SystemText("ui.drawself.empty.no.mods.found", "No mods found");
                    canvas.Text(empty, 17 * scale, new(Bounds.X + 8, Bounds.Y, Bounds.Width - 16, owner.rowHeight), theme.Muted, UiAlignment.Center, UiTextFlow.Wrap);
                }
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
                if (slot < owner.menus.modPageSize && owner.first + slot < owner.packages.Length)
                {
                    owner.menus.SelectMod(owner.packages[owner.first + slot].Package.Id);
                    owner.menus.OpenInstalledCard();
                }
            }
        }
    }
}
