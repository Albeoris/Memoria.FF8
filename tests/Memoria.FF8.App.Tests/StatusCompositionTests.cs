using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class StatusCompositionTests
{
    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(MenuPresentation.Classic, "status", 100)]
    [InlineData(MenuPresentation.Vector, "status-stats", 100)]
    [InlineData(MenuPresentation.Classic, "status-info", 150)]
    [InlineData(MenuPresentation.Vector, "status", 150)]
    public void SummaryRoutesKeepRealIdentityPortraitAndBodyInSeparateMeasuredRegions(MenuPresentation presentation, string screen, int scale)
    {
        MenuController menu = Create(presentation, scale);
        menu.Open(screen);
        UiView view = menu.BuildView();
        view.Resize(1280, 960);
        BattleUiTests.TestCanvas canvas = new();
        view.Draw(canvas, menu.CreateTheme());
        UiElement shell = Find(view, "status-composition");
        UiElement header = Find(view, "status-header");
        UiElement hero = Find(view, "status-hero");
        UiElement body = Find(view, "status-body");
        UiElement identity = Find(view, "status-identity");
        UiElement footer = Find(view, "status-footer");
        Assert.All(Descendants(shell).OfType<UiPanel>(), panel => Assert.False(panel.DrawBackground));
        Assert.Contains(Descendants(footer).OfType<UiLabel>(), label => ButtonPromptText.Contains(label.Text));
        Assert.True(body.Bounds.Bottom <= footer.Bounds.Y);
        Assert.True(hero.Bounds.X > shell.Bounds.X);
        Assert.True(footer.Bounds.X > shell.Bounds.X);
        Assert.True(body.Bounds.Right < shell.Bounds.Right);
        AssertWindowHeading(view, canvas);
        Assert.Equal(header.Bounds.Y, hero.Bounds.Y, 3);
        Assert.True(header.Bounds.Right <= hero.Bounds.X);
        Assert.True(body.Bounds.Right <= hero.Bounds.X);
        Assert.Equal(footer.Bounds.Right, hero.Bounds.Right, 3);
        Assert.True(header.Bounds.Bottom <= body.Bounds.Y);
        Assert.True(hero.Bounds.Intersect(body.Bounds).IsEmpty);
        AssertContained(shell.Bounds, hero.Bounds);
        AssertContained(shell.Bounds, body.Bounds);
        Assert.False(identity.Bounds.IsEmpty);
        Assert.Contains("Renamed guest", canvas.Texts);
        Assert.Contains(canvas.Texts, text => text.Contains("18", StringComparison.Ordinal) && text.Contains("1406", StringComparison.Ordinal));
        UiImage portrait = Assert.Single(Descendants(hero).OfType<UiImage>());
        Assert.Equal(UiImageKind.CharacterPortrait, portrait.Source?.Kind);
        Assert.Equal(3, portrait.Source?.Id);
        Assert.False(portrait.Bounds.IsEmpty);
        UiLabel help = Assert.IsType<UiLabel>(Find(view, "status-help"));
        UiElement context = Find(view, "status-context-scroll");
        Assert.True(help.Bounds.Intersect(context.Bounds).Height >= help.MeasureLineHeight() - 0.01f);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(MenuPresentation.Classic, 100)]
    [InlineData(MenuPresentation.Vector, 125)]
    [InlineData(MenuPresentation.Vector, 150)]
    public void TechniqueHeaderTracksDirectionalAndPointerSelectionWithoutObscuringTheBody(MenuPresentation presentation, int scale)
    {
        MenuController menu = Create(presentation, scale);
        menu.Open("status");
        menu.SelectEntry("status", "status-limit");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("status-blue-magic", menu.ScreenId);
        AssertHeader("First move", "First effect");
        menu.Navigate(MenuInput.Down);
        AssertHeader("Second move", "Second effect");
        UiView view = menu.BuildView();
        UiButton first = Assert.Single(Descendants(view.Root).OfType<UiButton>(), row => row.Id == "first");
        float viewportScale = Math.Min(view.ViewportWidth / view.DesignWidth, view.ViewportHeight / view.DesignHeight);
        float offsetX = view.ViewportMode == UiViewportMode.Fit ? (view.ViewportWidth - view.DesignWidth * viewportScale) / 2 : 0;
        float offsetY = view.ViewportMode == UiViewportMode.Fit ? (view.ViewportHeight - view.DesignHeight * viewportScale) / 2 : 0;
        view.Pointer((first.Bounds.X + first.Bounds.Width / 2) * viewportScale + offsetX, (first.Bounds.Y + first.Bounds.Height / 2) * viewportScale + offsetY, false);
        AssertHeader("First move", "First effect");
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("status-limit", menu.ScreenId);

        void AssertHeader(string title, string description)
        {
            UiView current = menu.BuildView();
            current.Resize(1600, 900);
            BattleUiTests.TestCanvas canvas = new() { WrapMeasuredText = true };
            current.Draw(canvas, menu.CreateTheme());
            Assert.Equal(title, Assert.IsType<UiLabel>(Find(current, "status-selected-title")).Text);
            Assert.Equal(description, Assert.IsType<UiLabel>(Find(current, "status-help")).Text);
            UiElement header = Find(current, "status-header");
            UiElement hero = Find(current, "status-hero");
            UiElement body = Find(current, "status-body");
            UiLabel help = Assert.IsType<UiLabel>(Find(current, "status-help"));
            Assert.True(header.Bounds.Bottom <= body.Bounds.Y);
            Assert.True(hero.Bounds.Intersect(help.Bounds).IsEmpty);
            Assert.False(hero.Bounds.IsEmpty);
            Assert.False(help.Bounds.IsEmpty);
            Assert.False(help.Focusable);
            Assert.True(help.Bounds.Intersect(Find(current, "status-context-scroll").Bounds).Height >= help.MeasureLineHeight() - 0.01f);
            UiImage portrait = Assert.IsType<UiImage>(Find(current, "status-portrait-art"));
            var drawnPortrait = Assert.Single(canvas.Images, image => image.Source == portrait.Source);
            float drawingScale = Math.Min(current.ViewportWidth / current.DesignWidth, current.ViewportHeight / current.DesignHeight);
            Assert.True(UiImage.Fit(drawnPortrait.Bounds, 256, 384).Height >= header.Bounds.Height * drawingScale * 0.95f);
            AssertWindowHeading(current, canvas);
            Assert.Equal(Find(current, "status-footer").Bounds.Right, hero.Bounds.Right, 3);
            Assert.Equal(body.Bounds.Width, header.Bounds.Width, 3);
            if (scale <= 125)
            {
                UiElement footer = Find(current, "status-footer");
                UiLabel characterHint = Assert.Single(Descendants(footer).OfType<UiLabel>(), label => label.Text.Contains("Character", StringComparison.Ordinal));
                Assert.True(characterHint.Measure(new UiSize(characterHint.Bounds.Width, float.PositiveInfinity)).Height <= characterHint.FontSize * 1.5f);
            }
            Assert.Equal(menu.SelectedEntry?.Id, current.FocusedElement?.Id);
        }
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(MenuPresentation.Classic, true, true)]
    [InlineData(MenuPresentation.Vector, true, true)]
    [InlineData(MenuPresentation.Classic, true, false)]
    [InlineData(MenuPresentation.Vector, true, false)]
    [InlineData(MenuPresentation.Classic, false, false)]
    [InlineData(MenuPresentation.Vector, false, false)]
    public void EmptyLimitPagesExtendThePortraitWithoutAnEmptyCollectionBoundary(MenuPresentation presentation, bool hasOwner, bool known)
    {
        MenuData data = new();
        if (hasOwner)
        {
            MenuCharacter owner = new() { Id = "owner", Name = "Selected owner", InParty = true, NativeLimitCommand = 19, LimitBreak = "Combine", Portrait = new UiImageSource(UiImageKind.CharacterPortrait, 4) };
            owner.LimitAvailability["Angel Wing"] = known;
            owner.LimitDescriptions["Angel Wing"] = "Known Angel effect";
            owner.LimitMoves.Add(new MenuLimitMove { Id = "future", Name = "Future ability", Description = "Future effect", Learned = false });
            data.Characters.Add(owner);
        }
        MenuController menu = new(() => data) { Presentation = presentation };
        menu.Open("status-angel-wing");
        Assert.Empty(menu.Entries);
        UiView view = menu.BuildView();
        BattleUiTests.TestCanvas canvas = new();
        view.Draw(canvas, menu.CreateTheme());
        UiElement shell = Find(view, "status-composition");
        UiElement header = Find(view, "status-header");
        UiElement hero = Find(view, "status-hero");
        UiElement body = Find(view, "status-body");
        UiElement footer = Find(view, "status-footer");
        Assert.False(body.Visible);
        Assert.Equal(0, body.Bounds.Height);
        Assert.True(header.Bounds.Height > shell.Bounds.Height * 0.65f);
        Assert.Equal(header.Bounds.Bottom, hero.Bounds.Bottom, 3);
        Assert.Equal(footer.Bounds.Right, hero.Bounds.Right, 3);
        AssertWindowHeading(view, canvas);
        Assert.True(header.Bounds.Bottom < footer.Bounds.Y);
        Assert.DoesNotContain(canvas.Lines, line => Math.Abs(line.X1 - shell.Bounds.X) < 0.01f && Math.Abs(line.X2 - shell.Bounds.Right) < 0.01f && Math.Abs(line.Y1 - header.Bounds.Bottom) < 0.01f && Math.Abs(line.Y2 - header.Bounds.Bottom) < 0.01f);
        string expected = known ? "Known Angel effect" : menu.SystemText("status.limit.no-known-techniques", "No known techniques.");
        Assert.Equal(expected, Assert.IsType<UiLabel>(Find(view, "status-help")).Text);
        Assert.Single(canvas.Texts, text => text == expected);
        Assert.DoesNotContain("Future ability", canvas.Texts);
        Assert.DoesNotContain("Future effect", canvas.Texts);
        if (!known)
        {
            Assert.DoesNotContain(canvas.Texts, text => text.Contains("Angel Wing", StringComparison.Ordinal) || text.Contains("Angelo", StringComparison.Ordinal));
            Assert.DoesNotContain("Known Angel effect", canvas.Texts);
        }
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void AngeloAncillaryPortraitUsesTheSameOptInTreatmentAsTheCharacter(MenuPresentation presentation)
    {
        MenuData data = new();
        MenuCharacter owner = new() { Id = "owner", Name = "Selected owner", InParty = true, NativeLimitCommand = 19, LimitBreak = "Combine", Portrait = new UiImageSource(UiImageKind.CharacterPortrait, 4) };
        owner.LimitMoves.Add(new MenuLimitMove { Id = "limit-0", Name = "Known ability", Description = "Known effect", Learned = true });
        data.Characters.Add(owner);
        MenuController menu = new(() => data) { Presentation = presentation };
        menu.Open("status-angelo");
        UiView view = menu.BuildView();
        BattleUiTests.TestCanvas canvas = new();
        view.Draw(canvas, menu.CreateTheme());
        UiImage dog = Assert.IsType<UiImage>(Find(view, "status-angelo-portrait"));
        Assert.Equal(new UiImageSource(UiImageKind.AngeloPortrait, 0) { Treatment = UiImageTreatment.FeatheredPortrait }, dog.Source);
        Assert.Contains(canvas.Images, image => image.Source == dog.Source && !image.Bounds.IsEmpty);
        UiImage portrait = Assert.IsType<UiImage>(Find(view, "status-portrait-art"));
        Assert.Equal(portrait.Source?.Treatment, dog.Source?.Treatment);
        Assert.True(Find(view, "status-body").Visible);
        Assert.Contains("Known ability", canvas.Texts);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(MenuPresentation.Classic, "status")]
    [InlineData(MenuPresentation.Vector, "status")]
    [InlineData(MenuPresentation.Classic, "status-stats")]
    [InlineData(MenuPresentation.Vector, "status-info")]
    [InlineData(MenuPresentation.Classic, "status-blue-magic")]
    [InlineData(MenuPresentation.Vector, "status-blue-magic")]
    public void MaximumTextSettingsKeepTheRightHeroAndReadableHeaderViewportsSeparate(MenuPresentation presentation, string screen)
    {
        MenuController menu = Create(presentation, 150);
        UiPreferences preferences = new() { TextScale = 150, UiFontSize = 48 };
        menu.ConnectPreferences(() => preferences, _ => { });
        menu.Open(screen);
        UiView view = menu.BuildView();
        view.Resize(1280, 960);
        BattleUiTests.TestCanvas canvas = new() { WrapMeasuredText = true };
        view.Draw(canvas, menu.CreateTheme());
        AssertWindowHeading(view, canvas);
        UiElement hero = Find(view, "status-hero");
        UiElement footer = Find(view, "status-footer");
        UiElement body = Find(view, "status-body");
        Assert.Equal(footer.Bounds.Right, hero.Bounds.Right, 3);
        Assert.True(hero.Bounds.Bottom <= footer.Bounds.Y);
        Assert.True(hero.Bounds.Intersect(body.Bounds).IsEmpty);
        foreach (string id in new[] { "status-title", "status-help", "status-selected-title" })
        {
            UiLabel? label = Descendants(view.Root).OfType<UiLabel>().FirstOrDefault(element => element.Id == id);
            if (label is null)
            {
                continue;
            }
            UiScrollPanel scroll = Assert.IsType<UiScrollPanel>(Find(view, id == "status-title" ? "status-title-scroll" : "status-context-scroll"));
            float lineHeight = label.MeasureLineHeight();
            Assert.True(scroll.Bounds.Height >= lineHeight - 0.01f, id);
            if (id != "status-title")
            {
                UiScrollPanel context = Assert.IsType<UiScrollPanel>(Find(view, "status-context-scroll"));
                context.EnsureVisible(label);
                Assert.True(label.Bounds.Intersect(context.Bounds).Height >= lineHeight - 0.01f, id);
            }
        }
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void LargeMultilineTechniqueHelpHasFullLinesAndScrollsWithoutShrinkingThePortrait(MenuPresentation presentation)
    {
        MenuController menu = Create(presentation, 150);
        string description = string.Join("\n", Enumerable.Repeat("A long recorded technique description that wraps at the selected text size.", 12));
        menu.Data.Characters[0].LimitMoves[0].Description = description;
        menu.ConnectPreferences(() => new UiPreferences { TextScale = 150, UiFontSize = 48 }, _ => { });
        menu.Open("status-blue-magic");
        UiView view = menu.BuildView();
        view.Resize(1280, 960);
        view.Draw(new BattleUiTests.TestCanvas { WrapMeasuredText = true }, menu.CreateTheme());
        UiLabel help = Assert.IsType<UiLabel>(Find(view, "status-help"));
        UiScrollPanel context = Assert.IsType<UiScrollPanel>(Find(view, "status-context-scroll"));
        Assert.Equal(description, help.Text);
        Assert.True(context.MaximumOffset > 0);
        context.EnsureVisible(help);
        Assert.True(help.Bounds.Intersect(context.Bounds).Height >= help.MeasureLineHeight() - 0.01f);
        Assert.True(view.Focus(context));
        float offset = context.Offset;
        Assert.True(view.Key(UiKey.PageDown));
        Assert.True(context.Offset > offset);
        UiElement header = Find(view, "status-header");
        UiElement portrait = Find(view, "status-portrait-art");
        Assert.Equal(header.Bounds.Height, portrait.Bounds.Height, 3);
    }

    private static MenuController Create(MenuPresentation presentation, int scale)
    {
        MenuData data = new();
        data.Settings["Text scale"] = scale + "%";
        MenuCharacter owner = new() { Id = "custom-guest", Name = "Renamed guest", InParty = true, Portrait = new UiImageSource(UiImageKind.CharacterPortrait, 3), Level = 18, CurrentHp = 1406, MaximumHp = 1406, NativeLimitCommand = 15, LimitBreak = "Blue Magic" };
        owner.LimitMoves.AddRange([
            new MenuLimitMove { Id = "first", Name = "First move", Description = "First effect", Learned = true },
            new MenuLimitMove { Id = "second", Name = "Second move", Description = "Second effect", Learned = true }
        ]);
        data.Characters.Add(owner);
        data.Characters.Add(new MenuCharacter { Id = "reserve", Name = "Other", InParty = false });
        return new MenuController(() => data) { Presentation = presentation };
    }

    private static void AssertWindowHeading(UiView view, BattleUiTests.TestCanvas canvas)
    {
        UiLabel title = Assert.IsType<UiLabel>(Find(view, "status-title"));
        UiElement header = Find(view, "status-header");
        Assert.Equal(header.Bounds.X, title.Bounds.X, 3);
        Assert.Equal(header.Bounds.Y, title.Bounds.Y, 3);
        UiElement headingArea = Find(view, "status-title-scroll");
        Assert.Single(Descendants(headingArea).OfType<UiLabel>(), label => label.Text == title.Text);
        Assert.Contains(title.Text, canvas.Texts);
        Assert.DoesNotContain(Descendants(Find(view, "status-hero")).OfType<UiLabel>(), label => label.Text == title.Text && label.Id is not ("status-name" or "status-vitals"));
        Assert.DoesNotContain("HELP", canvas.Texts);
        Assert.DoesNotContain(Descendants(header).OfType<UiPanel>(), panel => panel.Caption is not null);
        UiElement portrait = Find(view, "status-portrait-art");
        UiElement identity = Find(view, "status-identity");
        Assert.True(portrait.Bounds.Intersect(identity.Bounds).IsEmpty);
    }

    private static void AssertContained(UiRect outer, UiRect inner)
    {
        Assert.True(inner.X >= outer.X - 0.01f && inner.Y >= outer.Y - 0.01f);
        Assert.True(inner.Right <= outer.Right + 0.01f && inner.Bottom <= outer.Bottom + 0.01f);
    }

    private static UiElement Find(UiView view, string id)
    {
        return Assert.Single(Descendants(view.Root), element => element.Id == id);
    }

    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children)
        {
            foreach (UiElement descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }
}
