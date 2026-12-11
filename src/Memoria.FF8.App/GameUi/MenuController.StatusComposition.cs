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
            if (!header.ExpandPortrait)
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
            float headerHeight = Math.Min(header.Measure(new UiSize(inner.Width, availableHeight)).Height, availableHeight * (hero is null ? 0.5f : 0.34f));
            if (header.ExpandPortrait)
            {
                headerHeight = availableHeight;
            }
            else if (hero is null && FindPicker(body) is { FitAllColumns: true })
            {
                float minimumBody = body.Measure(new UiSize(inner.Width, availableHeight)).Height;
                float roomForHeader = Math.Max(availableHeight * 0.34f, availableHeight - minimumBody - gap);
                headerHeight = Math.Min(headerHeight, roomForHeader);
            }
            header.Arrange(new UiRect(inner.X, inner.Y, inner.Width, headerHeight));
            UiRect content = new(inner.X, inner.Y + headerHeight + gap, inner.Width, Math.Max(0, availableHeight - headerHeight - gap));
            if (header.ExpandPortrait)
            {
                body.Arrange(new UiRect(inner.X, header.Bounds.Bottom, inner.Width, 0));
                return;
            }
            if (hero is null)
            {
                body.Arrange(content);
                return;
            }
            if (inner.Width < 680 * scale)
            {
                float identityHeight = Math.Min(content.Height * 0.34f, Math.Max(100 * scale, hero.Measure(new UiSize(content.Width, content.Height)).Height));
                hero.Arrange(new UiRect(content.X, content.Y, content.Width, identityHeight));
                body.Arrange(new UiRect(content.X, content.Y + identityHeight + gap, content.Width, Math.Max(0, content.Height - identityHeight - gap)));
                return;
            }
            float heroWidth = (content.Width - gap) * 0.42f;
            hero.Arrange(new UiRect(content.X, content.Y, heroWidth, content.Height));
            body.Arrange(new UiRect(content.X + heroWidth + gap, content.Y, Math.Max(0, content.Width - heroWidth - gap), content.Height));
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
            bool horizontal = bounds.Width > bounds.Height * 1.65f;
            if (horizontal)
            {
                float portraitWidth = Math.Min(bounds.Width * 0.32f, bounds.Height * 0.8f);
                portrait.Arrange(new UiRect(bounds.X, bounds.Y, portraitWidth, bounds.Height));
                UiRect textSlot = new(bounds.X + portraitWidth + gap, bounds.Y, Math.Max(0, bounds.Width - portraitWidth - gap), bounds.Height);
                float textHeight = Math.Min(textSlot.Height, identity.Measure(new UiSize(textSlot.Width, textSlot.Height)).Height);
                identity.Arrange(new UiRect(textSlot.X, textSlot.Y + (textSlot.Height - textHeight) / 2, textSlot.Width, textHeight));
                UpdateScrollFocus(identity);
                return;
            }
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
        private readonly UiScrollPanel? selectedTitleScroll;
        private readonly UiScrollPanel description;
        private readonly UiElement? identity;
        private readonly float scale;

        public StatusHelpContent(UiLabel? selectedTitle, UiScrollPanel description, UiElement? identity, float scale)
        {
            this.selectedTitle = selectedTitle;
            this.description = description;
            this.identity = identity;
            this.scale = scale;
            if (selectedTitle is not null)
            {
                selectedTitleScroll = new UiScrollPanel { Id = "status-selected-title-scroll", MeasureContent = true };
                selectedTitleScroll.Children.Add(selectedTitle);
                Children.Add(selectedTitleScroll);
            }
            Children.Add(description);
            if (identity is not null)
            {
                Children.Add(identity);
            }
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float gap = 4 * scale;
            float titleHeight = selectedTitle is null ? 0 : Math.Min(bounds.Height * 0.3f, selectedTitle.Measure(new UiSize(bounds.Width, float.PositiveInfinity)).Height);
            float identityHeight = identity is null ? 0 : Math.Min(bounds.Height * 0.32f, identity.Measure(new UiSize(bounds.Width, float.PositiveInfinity)).Height);
            if (selectedTitleScroll is not null)
            {
                selectedTitleScroll.Arrange(new UiRect(bounds.X, bounds.Y, bounds.Width, titleHeight));
                selectedTitleScroll.Focusable = selectedTitleScroll.MaximumOffset > 0;
                titleHeight += gap;
            }
            if (identity is not null)
            {
                identity.Arrange(new UiRect(bounds.X, bounds.Bottom - identityHeight, bounds.Width, identityHeight));
                identityHeight += gap;
            }
            description.Arrange(new UiRect(bounds.X, bounds.Y + titleHeight, bounds.Width, Math.Max(0, bounds.Height - titleHeight - identityHeight)));
            description.Focusable = description.MaximumOffset > 0;
            if (identity is not null)
            {
                UpdateScrollFocus(identity);
            }
        }
    }

    private sealed class StatusHeader : UiElement
    {
        private readonly UiPanel help;
        private readonly UiPanel title;
        private readonly UiLabel titleText;
        private readonly UiLabel[] referenceTitles;
        private readonly UiElement? hero;
        private readonly float scale;

        public StatusHeader(UiPanel help, UiPanel title, UiLabel titleText, UiLabel[] referenceTitles, UiElement? hero, float scale)
        {
            Id = "status-header";
            this.help = help;
            this.title = title;
            this.titleText = titleText;
            this.referenceTitles = referenceTitles;
            this.hero = hero;
            this.scale = scale;
            Children.Add(help);
            Children.Add(title);
            if (hero is not null)
            {
                Children.Add(hero);
            }
            foreach (UiLabel reference in referenceTitles)
            {
                reference.Visible = false;
                Children.Add(reference);
            }
        }

        public bool ExpandPortrait { get; init; }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            theme.Caption(canvas, help.Bounds, help.Caption, help.CaptionFontSize);
        }

        private float Gap => 8 * scale;

        private float TitleWidth(float width)
        {
            float natural = referenceTitles.Append(titleText).Max(label => label.Measure(new UiSize(float.PositiveInfinity, float.PositiveInfinity)).Width);
            float available = Math.Max(0, width - Gap);
            return Math.Clamp(MathF.Ceiling(natural + title.Padding.Horizontal), available * (hero is null ? 0.28f : 0.18f), available * (hero is null ? 0.46f : 0.42f));
        }

        public override UiSize Measure(UiSize available)
        {
            float width = TitleWidth(available.Width);
            float titleHeight = title.Measure(new UiSize(width, float.PositiveInfinity)).Height;
            float minimumHelp = help.Padding.Vertical + help.CaptionHeight + 48 * scale;
            float height = Math.Max(minimumHelp, Math.Max(92 * scale, titleHeight));
            if (hero is not null)
            {
                height = Math.Max(height, 300 * scale);
            }
            return ResolveDesiredSize(available.Width, height, available);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float width = TitleWidth(bounds.Width);
            if (hero is null)
            {
                help.Arrange(new UiRect(bounds.X, bounds.Y, Math.Max(0, bounds.Width - width - Gap), bounds.Height));
                title.Arrange(new UiRect(bounds.Right - width, bounds.Y, width, bounds.Height));
                UpdateScrollFocus(title);
                return;
            }
            float portraitWidth = Math.Min(bounds.Width * (ExpandPortrait ? 0.42f : 0.28f), bounds.Height * 2 / 3);
            float portraitX = bounds.Right - width - Gap - portraitWidth;
            help.Arrange(new UiRect(bounds.X, bounds.Y, Math.Max(0, portraitX - Gap - bounds.X), bounds.Height));
            title.Arrange(new UiRect(bounds.Right - width, bounds.Y, width, bounds.Height));
            UpdateScrollFocus(title);
            hero.Arrange(new UiRect(portraitX, bounds.Y, portraitWidth, bounds.Height));
        }
    }
}
