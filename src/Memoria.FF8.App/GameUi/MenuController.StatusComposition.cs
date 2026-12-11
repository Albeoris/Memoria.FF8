using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private static void UpdateScrollFocus(UiElement element)
    {
        if (element is UiScrollPanel scroll)
        {
            scroll.Focusable = scroll.MaximumOffset > 0;
        }
        foreach (UiElement child in element.Children)
        {
            UpdateScrollFocus(child);
        }
    }

    /// <summary>Keeps Status routes in the selected menu theme and the same measured composition.</summary>
    private sealed class StatusComposition : UiElement
    {
        private readonly StatusHeader header;
        private readonly UiElement? hero;
        private readonly UiElement body;
        private readonly UiElement footer;
        private readonly float scale;

        public StatusComposition(StatusHeader header, UiElement? hero, UiElement body, UiElement footer, float scale)
        {
            this.header = header;
            this.hero = hero;
            this.body = body;
            this.footer = footer;
            this.scale = scale;
            body.Visible = !header.ExpandPortrait;
            Children.Add(header);
            if (hero is not null)
            {
                Children.Add(hero);
            }
            Children.Add(body);
            Children.Add(footer);
        }

        private static UiColumnPicker? FindPicker(UiElement element)
        {
            if (element is UiColumnPicker picker)
            {
                return picker;
            }
            foreach (UiElement child in element.Children)
            {
                if (FindPicker(child) is { } found)
                {
                    return found;
                }
            }
            return null;
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            theme.Panel(canvas, Bounds);
            UiColor rule = theme.BorderLight with { A = (byte)Math.Min(128, (int)theme.BorderLight.A) };
            if (!header.ExpandPortrait && hero is null)
            {
                canvas.Line(Bounds.X, header.Bounds.Bottom, Bounds.Right, header.Bounds.Bottom, rule, 1);
            }
            canvas.Line(Bounds.X, footer.Bounds.Y - 6 * scale, Bounds.Right, footer.Bounds.Y - 6 * scale, rule, 1);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float gutter = Math.Min(12 * scale, Math.Min(bounds.Width, bounds.Height) / 24);
            UiRect inner = bounds.Inset(gutter);
            float gap = Math.Min(12 * scale, inner.Width / 24);
            float footerHeight = Math.Min(inner.Height * 0.22f, footer.Measure(new UiSize(inner.Width, inner.Height)).Height + 12 * scale);
            footer.Arrange(new UiRect(inner.X, inner.Bottom - footerHeight + 6 * scale, inner.Width, Math.Max(0, footerHeight - 6 * scale)));
            UpdateScrollFocus(footer);
            float availableHeight = Math.Max(0, inner.Height - footerHeight - gap);
            if (hero is not null)
            {
                float heroWidth = Math.Min(inner.Width * 0.42f, Math.Max(inner.Width * 0.3f, availableHeight * 2 / 3));
                float contentWidth = Math.Max(0, inner.Width - heroWidth - gap);
                float headerHeight = Math.Min(availableHeight, Math.Max(header.MinimumHeight, Math.Min(header.Measure(new UiSize(contentWidth, availableHeight)).Height, availableHeight * 0.4f)));
                header.Arrange(new UiRect(inner.X, inner.Y, contentWidth, headerHeight));
                hero.Arrange(new UiRect(inner.Right - heroWidth, inner.Y, heroWidth, availableHeight));
                body.Arrange(new UiRect(inner.X, inner.Y + headerHeight + gap, contentWidth, Math.Max(0, availableHeight - headerHeight - gap)));
                return;
            }
            float collectionHeaderHeight = Math.Min(header.Measure(new UiSize(inner.Width, availableHeight)).Height, availableHeight * 0.5f);
            if (header.ExpandPortrait)
            {
                collectionHeaderHeight = availableHeight;
            }
            else if (FindPicker(body) is { FitAllColumns: true })
            {
                float minimumBody = body.Measure(new UiSize(inner.Width, availableHeight)).Height;
                float roomForHeader = Math.Max(availableHeight * 0.34f, availableHeight - minimumBody - gap);
                collectionHeaderHeight = Math.Min(collectionHeaderHeight, roomForHeader);
            }
            collectionHeaderHeight = Math.Min(availableHeight, Math.Max(header.MinimumHeight, collectionHeaderHeight));
            header.Arrange(new UiRect(inner.X, inner.Y, inner.Width, collectionHeaderHeight));
            body.Arrange(header.ExpandPortrait
                ? new UiRect(inner.X, header.Bounds.Bottom, inner.Width, 0)
                : new UiRect(inner.X, inner.Y + collectionHeaderHeight + gap, inner.Width, Math.Max(0, availableHeight - collectionHeaderHeight - gap)));
        }
    }

    private sealed class StatusFooter : UiElement
    {
        private readonly UiLabel character;
        private readonly UiLabel actions;
        private readonly float scale;

        public StatusFooter(UiLabel character, UiLabel actions, float scale)
        {
            this.character = character;
            this.actions = actions;
            this.scale = scale;
            Children.Add(character);
            Children.Add(actions);
        }

        private float CharacterWidth(float width)
        {
            if (character.Text.Length == 0)
            {
                return 0;
            }
            float natural = MathF.Ceiling(character.Measure(new UiSize(float.PositiveInfinity, float.PositiveInfinity)).Width + 8 * scale);
            float actionWidth = MathF.Ceiling(actions.Measure(new UiSize(float.PositiveInfinity, float.PositiveInfinity)).Width + 8 * scale);
            float available = Math.Max(0, width - 16 * scale);
            if (natural + actionWidth <= available)
            {
                return natural;
            }
            return Math.Min(natural, available * 0.55f);
        }

        public override UiSize Measure(UiSize available)
        {
            float left = CharacterWidth(available.Width);
            float gap = left > 0 ? 16 * scale : 0;
            float height = Math.Max(character.Measure(new UiSize(left, available.Height)).Height, actions.Measure(new UiSize(Math.Max(0, available.Width - left - gap), available.Height)).Height);
            return ResolveDesiredSize(available.Width, height, available);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float left = CharacterWidth(bounds.Width);
            float gap = left > 0 ? 16 * scale : 0;
            character.Arrange(new UiRect(bounds.X, bounds.Y, left, bounds.Height));
            float width = Math.Max(0, bounds.Width - left - gap);
            float natural = actions.Measure(new UiSize(width, float.PositiveInfinity)).Width;
            float actual = Math.Min(width, MathF.Ceiling(natural + 8 * scale));
            actions.Arrange(new UiRect(bounds.Right - actual, bounds.Y, actual, bounds.Height));
        }
    }

    private sealed class StatusHero : UiElement
    {
        private readonly UiElement portrait;
        private readonly UiElement identity;
        private readonly float scale;

        public StatusHero(UiElement portrait, UiElement identity, float scale)
        {
            Id = "status-hero";
            this.portrait = portrait;
            this.identity = identity;
            this.scale = scale;
            Children.Add(portrait);
            Children.Add(identity);
        }

        public override UiSize Measure(UiSize available)
        {
            UiSize text = identity.Measure(available);
            return ResolveDesiredSize(text.Width, text.Height + 120, available);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float gap = 8 * scale;
            float identityHeight = Math.Min(bounds.Height * 0.45f, identity.Measure(new UiSize(bounds.Width, float.PositiveInfinity)).Height);
            portrait.Arrange(new UiRect(bounds.X, bounds.Y, bounds.Width, Math.Max(0, bounds.Height - identityHeight - gap)));
            identity.Arrange(new UiRect(bounds.X, bounds.Bottom - identityHeight, bounds.Width, identityHeight));
            UpdateScrollFocus(identity);
        }
    }

    private sealed class StatusCompanionIdentity : UiElement
    {
        private readonly UiElement identity;
        private readonly UiElement companion;
        private readonly float scale;

        public StatusCompanionIdentity(UiElement identity, UiElement companion, float scale)
        {
            this.identity = identity;
            this.companion = companion;
            this.scale = scale;
            Children.Add(identity);
            Children.Add(companion);
        }

        public override UiSize Measure(UiSize available)
        {
            float companionWidth = Math.Min(64 * scale, available.Width * 0.22f);
            UiSize text = identity.Measure(new UiSize(Math.Max(0, available.Width - companionWidth - 8 * scale), available.Height));
            return ResolveDesiredSize(available.Width, Math.Max(48 * scale, text.Height), available);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float companionWidth = Math.Min(64 * scale, bounds.Width * 0.22f);
            identity.Arrange(new UiRect(bounds.X, bounds.Y, Math.Max(0, bounds.Width - companionWidth - 8 * scale), bounds.Height));
            companion.Arrange(new UiRect(bounds.Right - companionWidth, bounds.Y, companionWidth, bounds.Height));
        }
    }

    private sealed class StatusHelpContent : UiElement
    {
        private readonly UiLabel? selectedTitle;
        private readonly UiLabel description;
        private readonly UiElement? identity;
        private readonly float scale;

        public StatusHelpContent(UiLabel? selectedTitle, UiLabel description, UiElement? identity, float scale)
        {
            this.selectedTitle = selectedTitle;
            this.description = description;
            this.identity = identity;
            this.scale = scale;
            if (selectedTitle is not null)
            {
                Children.Add(selectedTitle);
            }
            Children.Add(description);
            if (identity is not null)
            {
                Children.Add(identity);
            }
        }

        public float MinimumHeight => Math.Max(selectedTitle?.MeasureLineHeight() ?? 0, description.MeasureLineHeight());

        public override UiSize Measure(UiSize available)
        {
            UiSize space = new(available.Width, float.PositiveInfinity);
            float titleHeight = selectedTitle?.Measure(space).Height ?? 0;
            float descriptionHeight = description.Measure(space).Height;
            float identityHeight = identity?.Measure(space).Height ?? 0;
            float gaps = (selectedTitle is null ? 0 : 4 * scale) + (identity is null ? 0 : 8 * scale);
            return ResolveDesiredSize(available.Width, titleHeight + descriptionHeight + identityHeight + gaps, available);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            UiSize space = new(bounds.Width, float.PositiveInfinity);
            float titleHeight = selectedTitle?.Measure(space).Height ?? 0;
            float identityHeight = identity?.Measure(space).Height ?? 0;
            if (selectedTitle is not null)
            {
                selectedTitle.Arrange(new UiRect(bounds.X, bounds.Y, bounds.Width, titleHeight));
                titleHeight += 4 * scale;
            }
            if (identity is not null)
            {
                identity.Arrange(new UiRect(bounds.X, bounds.Bottom - identityHeight, bounds.Width, identityHeight));
                UpdateScrollFocus(identity);
                identityHeight += 8 * scale;
            }
            description.Arrange(new UiRect(bounds.X, bounds.Y + titleHeight, bounds.Width, Math.Max(0, bounds.Height - titleHeight - identityHeight)));
        }
    }

    private sealed class StatusHeader : UiElement
    {
        private readonly UiLabel title;
        private readonly UiScrollPanel titleScroll;
        private readonly StatusHelpContent content;
        private readonly UiScrollPanel contextScroll;
        private readonly UiElement? hero;
        private readonly float scale;

        public StatusHeader(UiLabel title, StatusHelpContent content, UiElement? hero, float scale)
        {
            Id = "status-header";
            this.title = title;
            this.content = content;
            this.hero = hero;
            this.scale = scale;
            titleScroll = new UiScrollPanel { Id = "status-title-scroll", MeasureContent = true };
            titleScroll.Children.Add(title);
            Children.Add(titleScroll);
            contextScroll = new UiScrollPanel { Id = "status-context-scroll", MeasureContent = true };
            contextScroll.Children.Add(content);
            Children.Add(contextScroll);
            if (hero is not null)
            {
                Children.Add(hero);
            }
        }

        public bool ExpandPortrait { get; init; }
        public float MinimumHeight => title.MeasureLineHeight() + Gap + content.MinimumHeight;

        private float Gap => 8 * scale;

        public override UiSize Measure(UiSize available)
        {
            float leftWidth = hero is null ? available.Width : Math.Max(0, available.Width * 0.58f - Gap);
            float titleHeight = title.Measure(new UiSize(leftWidth, float.PositiveInfinity)).Height;
            float height = Math.Max(92 * scale, titleHeight + Gap + 32 * scale);
            if (hero is not null)
            {
                height = Math.Max(height, 300 * scale);
            }
            return ResolveDesiredSize(available.Width, height, available);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float heroWidth = hero is null ? 0 : Math.Min(bounds.Width * (ExpandPortrait ? 0.42f : 0.36f), bounds.Height);
            float leftWidth = Math.Max(0, bounds.Width - heroWidth - (hero is null ? 0 : Gap));
            float availableTitle = Math.Max(0, bounds.Height - Gap - content.MinimumHeight);
            float titleHeight = Math.Min(availableTitle, title.Measure(new UiSize(leftWidth, float.PositiveInfinity)).Height);
            titleScroll.Arrange(new UiRect(bounds.X, bounds.Y, leftWidth, titleHeight));
            titleScroll.Focusable = titleScroll.MaximumOffset > 0;
            contextScroll.Arrange(new UiRect(bounds.X, bounds.Y + titleHeight + Gap, leftWidth, Math.Max(0, bounds.Height - titleHeight - Gap)));
            contextScroll.Focusable = contextScroll.MaximumOffset > 0;
            if (hero is not null)
            {
                hero.Arrange(new UiRect(bounds.Right - heroWidth, bounds.Y, heroWidth, bounds.Height));
            }
        }
    }
}
