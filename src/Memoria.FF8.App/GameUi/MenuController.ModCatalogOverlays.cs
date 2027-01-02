using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private void RestoreCatalogOverlayFocus(UiView view)
    {
        UiElement[] controls = FocusableDescendants(view.Root).Where(control => control.Visible && control.Enabled && !control.Bounds.IsEmpty).ToArray();
        view.Focus(controls.FirstOrDefault(control => control.Id == catalogOverlayFocus) ?? controls.FirstOrDefault());
    }

    private float CatalogFontScale => TextScale * MathF.Sqrt(Math.Max(1, (_view?.DesignWidth ?? 1280) / Math.Max(1, _view?.ViewportWidth ?? 1280)));

    private UiButton CatalogOverlayButton(string id, string label, Action click, bool enabled = true) => new()
    {
        Id = id,
        Text = label,
        Enabled = enabled,
        TextFlow = UiTextFlow.Wrap,
        TextInset = 12,
        Click = click,
        FocusChanged = focused =>
        {
            if (focused)
            {
                catalogOverlayFocus = id;
                if (IsInstalledCommandOverlay)
                {
                    int index = Entries.ToList().FindIndex(entry => entry.Id == id);
                    if (index >= 0)
                    {
                        _selections[ScreenId] = index;
                    }
                }
            }
        }
    };

    private sealed class CatalogOverlayElement : UiElement
    {
        private readonly MenuController menus;
        private readonly UiPanel frame;
        private readonly UiLabel title;
        private readonly UiLabel description;
        private readonly UiScrollPanel scroll;
        private readonly UiStack stack;
        private readonly UiButton? back;
        private readonly bool scrollTitle;

        public CatalogOverlayElement(MenuController menus, CatalogActionMenu? page, bool filters = false, bool showBack = true, bool scrollTitle = false)
        {
            this.menus = menus;
            this.scrollTitle = scrollTitle;
            Id = "library-overlay";
            frame = new() { Id = "library-overlay-frame", Padding = 12, CaptionHeight = 0 };
            Children.Add(frame);
            title = new() { Id = "library-overlay-title", Text = page?.Title ?? "", TextFlow = UiTextFlow.Wrap };
            description = new() { Id = "library-overlay-description", Text = page?.Description ?? "", TextFlow = UiTextFlow.Wrap, Muted = true };
            scroll = new() { Id = "library-overlay-scroll", Focusable = false, MeasureContent = true };
            stack = new() { Gap = 6, UseMeasuredSizes = true };
            scroll.Children.Add(stack);
            if (scrollTitle)
            {
                stack.Children.Add(title);
            }
            else
            {
                frame.Children.Add(title);
            }
            frame.Children.Add(scroll);
            if (description.Text.Length > 0)
            {
                stack.Children.Add(description);
            }
            if (filters)
            {
                string[] categories = menus.CatalogCategories;
                AddChoice("library-category", menus.CatalogWorkspaceText("category", "Category"), categories.Select(category => category == "All categories"
                    ? menus.SystemText("mods.library.all-categories", "All categories") : category).ToArray(), Math.Max(0, Array.IndexOf(categories, menus.catalogCategory)),
                    index => menus.catalogCategory = categories[index]);
                AddChoice("library-filter", menus.CatalogWorkspaceText("status", "Status"), CatalogFilters.Select(filter => menus.SystemText("mods.library.filter." + filter.Replace(' ', '-').ToLowerInvariant(), filter)).ToArray(), menus.catalogFilter,
                    index => menus.catalogFilter = index);
                AddChoice("library-sort", menus.CatalogWorkspaceText("sort", "Sort by"),
                    [menus.CatalogWorkspaceText("sort-az", "Name (A–Z)"), menus.CatalogWorkspaceText("sort-za", "Name (Z–A)"), menus.CatalogWorkspaceText("sort-author", "Author"), menus.CatalogWorkspaceText("category", "Category")], menus.catalogSort, index => menus.catalogSort = index);
            }
            foreach (CatalogAction action in page?.Actions ?? [])
            {
                stack.Children.Add(menus.CatalogOverlayButton(action.Id, action.Label, action.Execute, action.Enabled));
            }
            if (showBack)
            {
                back = menus.CatalogOverlayButton("library-back", menus.CatalogWorkspaceText("back", "Back"), menus.Back);
                frame.Children.Add(back);
            }
            menus.catalogOverlayScrolls = [scroll];
        }

        private void AddChoice(string id, string label, string[] items, int current, Action<int> change)
        {
            stack.Children.Add(new UiChoiceRow
            {
                Id = id,
                Text = label,
                Items = items,
                SelectedIndex = current,
                MaxVisibleItems = 1,
                LabelWidthRatio = 0.3f,
                ContentMeasured = true,
                FocusChanged = focused =>
                {
                    if (focused)
                    {
                        menus.catalogOverlayFocus = id;
                    }
                },
                SelectionChanged = change
            });
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float scale = menus.CatalogFontScale;
            const float padding = 12;
            const float gap = 6;
            float width = Math.Min(bounds.Width, 690 * scale);
            float height = Math.Min(bounds.Height, 475 * scale);
            float bodyWidth = Math.Max(0, width - padding * 2);
            float backWidth = Math.Min(bodyWidth, 170 * scale);
            title.FontSize = 24 * scale;
            description.FontSize = 17 * scale;
            foreach (UiElement child in stack.Children)
            {
                if (child is UiButton button)
                {
                    button.FontSize = 17 * scale;
                }
                if (child is UiChoiceRow choice)
                {
                    choice.FontSize = 17 * scale;
                }
            }
            float backHeight = 0;
            if (back is not null)
            {
                back.FontSize = 17 * scale;
                backHeight = back.Measure(new(backWidth, height)).Height;
            }
            if (scrollTitle)
            {
                float footer = back is null ? 0 : backHeight + gap;
                height = Math.Min(height, stack.Measure(new(bodyWidth, height)).Height + padding * 2 + footer);
            }
            UiRect card = new(bounds.X + (bounds.Width - width) / 2, bounds.Y + (bounds.Height - height) / 2, width, height);
            frame.Arrange(card);
            UiRect body = card.Inset(padding);
            float top = body.Y;
            if (!scrollTitle)
            {
                title.Arrange(new(body.X, body.Y, body.Width, Math.Min(body.Height * 0.23f, title.Measure(new(body.Width, body.Height)).Height + 8)));
                top = title.Bounds.Bottom + gap;
            }
            float bottom = body.Bottom;
            if (back is not null)
            {
                back.Arrange(new(body.X, body.Bottom - backHeight, backWidth, backHeight));
                bottom = back.Bounds.Y - gap;
            }
            scroll.Arrange(new(body.X, top, body.Width, Math.Max(0, bottom - top)));
        }
    }

    private sealed class CatalogCompareSelectElement : UiElement
    {
        private readonly MenuController menus;
        private readonly UiLabel title;
        private readonly UiList choices;
        private readonly UiButton back;

        public CatalogCompareSelectElement(MenuController menus)
        {
            this.menus = menus;
            RemoteModEntry[] candidates = menus.CatalogComparisonCandidates;
            title = new() { Text = menus.FormatCatalogWorkspaceText("choose-compare", "Compare {0} with…", menus.catalogCompareFirst?.Name ?? ""), TextFlow = UiTextFlow.Wrap };
            choices = new()
            {
                Id = CatalogChoiceListId,
                Items = candidates.Select(candidate => candidate.Name).ToArray(),
                SecondaryItems = candidates.Select(candidate => string.Join(" · ", new[] { candidate.Author, candidate.Version }.Where(value => value.Length > 0))).ToArray(),
                SelectedIndex = menus.catalogCompareIndex,
                SelectionChanged = index => menus.catalogCompareIndex = index,
                Confirmed = index =>
                {
                    if (candidates.ElementAtOrDefault(index) is { } candidate)
                    {
                        menus.CompareCatalogCards(candidate);
                    }
                },
                FocusChanged = focused =>
                {
                    if (focused)
                    {
                        menus.catalogOverlayFocus = CatalogChoiceListId;
                    }
                }
            };
            back = menus.CatalogOverlayButton("library-back", menus.CatalogWorkspaceText("back", "Back"), menus.Back);
            Children.Add(title);
            Children.Add(choices);
            Children.Add(back);
            menus.catalogOverlayScrolls = [];
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            UiRect body = bounds.Inset(12);
            float scale = menus.CatalogFontScale;
            title.FontSize = 24 * scale;
            choices.FontSize = 18 * scale;
            choices.RowHeight = 38 * scale;
            back.FontSize = 17 * scale;
            float height = title.Measure(new(body.Width, body.Height)).Height + 8;
            title.Arrange(new(body.X, body.Y, body.Width, height));
            float backHeight = back.Measure(new(body.Width, body.Height)).Height;
            back.Arrange(new(body.X, body.Bottom - backHeight, Math.Min(body.Width, 170 * scale), backHeight));
            choices.Arrange(new(body.X, title.Bounds.Bottom + 6, body.Width, Math.Max(0, back.Bounds.Y - title.Bounds.Bottom - 12)));
        }
    }

    private sealed class CatalogCompareCardsElement : UiElement
    {
        private readonly MenuController menus;
        private readonly UiLabel title;
        private readonly UiButton back;
        private readonly CatalogComparisonCard[] cards;

        public CatalogCompareCardsElement(MenuController menus)
        {
            this.menus = menus;
            title = new() { Text = menus.CatalogWorkspaceText("compare-two", "Compare two mods…"), TextFlow = UiTextFlow.SingleLine };
            back = menus.CatalogOverlayButton("library-back", menus.CatalogWorkspaceText("back", "Back"), menus.Back);
            cards = new[] { (menus.catalogCompareFirst, "left"), (menus.catalogCompareSecond, "right") }.Where(item => item.Item1 is not null)
                .Select(item => new CatalogComparisonCard(menus, item.Item1!, item.Item2)).ToArray();
            Children.Add(title);
            foreach (CatalogComparisonCard card in cards)
            {
                Children.Add(card);
            }
            Children.Add(back);
            menus.catalogOverlayScrolls = cards.Select(card => card.Scroll).ToArray();
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            UiRect body = bounds.Inset(8);
            float scale = menus.CatalogFontScale;
            title.FontSize = 23 * scale;
            back.FontSize = 16 * scale;
            float backWidth = Math.Min(body.Width * 0.28f, 160 * scale);
            float header = back.Measure(new(backWidth, body.Height)).Height;
            title.Arrange(new(body.X + backWidth + 12, body.Y, Math.Max(0, body.Width - backWidth - 12), header));
            back.Arrange(new(body.X, body.Y, backWidth, header));
            float gap = 8;
            float width = Math.Max(0, (body.Width - gap) / 2);
            for (int index = 0; index < cards.Length; index++)
            {
                cards[index].Arrange(new(body.X + index * (width + gap), body.Y + header + gap, width, Math.Max(0, body.Height - header - gap)));
            }
        }
    }

    private sealed class CatalogComparisonCard : UiElement
    {
        private readonly MenuController menus;
        private readonly UiLabel title;
        private readonly UiLabel description;
        private readonly UiButton open;
        public UiScrollPanel Scroll { get; }

        public CatalogComparisonCard(MenuController menus, RemoteModEntry entry, string side)
        {
            this.menus = menus;
            string id = "library-card-" + side;
            title = new() { Text = entry.Name, TextFlow = UiTextFlow.Wrap };
            description = new()
            {
                Text = string.Join("\n", new[]
                {
                    menus.FormatSystemText("mods.library.available-version", "Available version: {0}", entry.Version),
                    menus.FormatCatalogWorkspaceText("author", "Author: {0}", entry.Author),
                    menus.FormatSystemText("mods.library.category", "Category: {0}", entry.Category),
                    menus.FormatSystemText("mods.library.source", "Source: {0}", ModCatalogSource.Label(entry.SourceId)),
                    menus.FormatSystemText("mods.library.origin-edition", "Upstream edition: {0}", entry.Edition),
                    menus.FormatSystemText("mods.library.language", "Language: {0}", entry.Language),
                    menus.CatalogStatus(entry), entry.CompatibilityError, "", entry.Description
                }.Where(line => line is not null)),
                TextFlow = UiTextFlow.Wrap
            };
            Scroll = new() { Id = id, MeasureContent = true, FocusChanged = focused =>
            {
                if (focused)
                {
                    menus.catalogOverlayFocus = id;
                }
            } };
            UiStack text = new() { Gap = 12, UseMeasuredSizes = true };
            text.Children.Add(title);
            text.Children.Add(description);
            Scroll.Children.Add(text);
            open = menus.CatalogOverlayButton("library-open-card-" + side, menus.CatalogWorkspaceText("open-card", "Open mod"), () => menus.OpenComparedCatalogCard(entry));
            Children.Add(Scroll);
            Children.Add(open);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            UiRect body = bounds.Inset(12);
            float scale = menus.CatalogFontScale;
            title.FontSize = 23 * scale;
            description.FontSize = 17 * scale;
            open.FontSize = 17 * scale;
            float buttonHeight = open.Measure(new(body.Width, body.Height)).Height;
            Scroll.Arrange(new(body.X, body.Y, body.Width, Math.Max(0, body.Height - buttonHeight - 8)));
            open.Arrange(new(body.X, body.Bottom - buttonHeight, body.Width, buttonHeight));
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            theme.Panel(canvas, Bounds);
        }
    }
}
