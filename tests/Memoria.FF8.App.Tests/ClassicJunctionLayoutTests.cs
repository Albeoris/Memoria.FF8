using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class ClassicJunctionLayoutTests
{
    [Fact]
    public void SignedElementalDefenseDisplaysWeaknessAndAbsorptionAndShowsGuardianRows()
    {
        MenuController menu = CreateMenu(100, signedElementalDefense: true);
        menu.Open("junction");
        menu.Navigate(MenuInput.Confirm);
        menu.SelectEntry("junction-options", "junction-magic");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Left);
        Assert.Equal("junction-element", menu.ScreenId);
        menu.Navigate(MenuInput.Down);
        menu.AdvanceClassicJunctionTransition(TimeSpan.FromSeconds(1));
        UiView defense = menu.BuildView();
        UiLabel weakness = Assert.IsType<UiLabel>(Find(defense, "junction-Elem-defense-0"));
        Assert.Equal("-15%", weakness.Text);
        Assert.NotNull(weakness.Color);
        UiLabel absorption = Assert.IsType<UiLabel>(Find(defense, "junction-Elem-defense-1"));
        Assert.Equal("Absorb 50%", absorption.Text);
        Assert.Equal(0xAF, Assert.IsType<UiImage>(Find(defense, "elemental-defense-absorb")).Source?.Id);

        menu.Open("junction");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-gf", menu.ScreenId);
        UiView guardians = menu.BuildView();
        UiElement stats = Find(guardians, "classic-junction-stats");
        UiElement panel = Find(guardians, "classic-junction-gf-elemental-defense");
        Assert.True(stats.Bounds.Right <= panel.Bounds.X);
        Assert.Equal("-2%", Assert.IsType<UiLabel>(Find(guardians, "gf-elemental-defense-3")).Text);
        menu.Navigate(MenuInput.Alternate);
        Assert.Equal("gf-abilities", menu.ScreenId);
        Assert.Equal("5%", Assert.IsType<UiLabel>(Find(menu.BuildView(), "gf-elemental-defense-2")).Text);
    }

    [Theory]
    [InlineData(960, 720, 100)]
    [InlineData(1920, 1080, 100)]
    [InlineData(720, 1280, 150)]
    public void ClassicPagesFitTheNativeSafeAreaAndKeepTheirPointerTargets(int width, int height, int textScale)
    {
        MenuController menu = CreateMenu(textScale);
        float scale = Math.Min(width / 960f, height / 720f);
        float offsetX = (width - 960 * scale) / 2;
        float offsetY = (height - 720 * scale) / 2;
        var stage = new UiRect(60, 45, 840, 630);
        string? renderDirectory = Environment.GetEnvironmentVariable("MEMORIA_FF8_CLASSIC_JUNCTION_RENDER_DIR");
        string? gameDirectory = InstalledGameDirectory();

        menu.Open("junction");
        UiView view = Check("root", "top", "title", "help", "portrait", "commands", "stats");
        AssertRectNear(new UiRect(60, 57, 610, 54), Find(view, "classic-junction-top").Bounds);
        AssertRectNear(new UiRect(60, 459, 840, 216), Find(view, "classic-junction-stats").Bounds);
        string[] badges = ["ST-Atk", "ST-Def 1", "Elem-Atk", "Elem-Def 1"];
        for (int index = 0; index < badges.Length; index++)
        {
            UiImage badge = Assert.IsType<UiImage>(Find(view, "classic-junction-badge-" + badges[index]));
            Assert.InRange(Math.Abs(badge.Bounds.X - (700 + index * 40)), 0, .01f);
            Assert.InRange(badge.Bounds.Width, 39.99f, 40.01f);
            Assert.Equal(new UiImageSource(UiImageKind.Icon, 296 + index, Palette: 2), badge.Source);
        }
        UiImage portrait = Assert.IsType<UiImage>(Find(view, "classic-junction-portrait"));
        Assert.Equal(new UiImageSource(UiImageKind.CharacterPortrait, 0), portrait.Source);
        menu.Navigate(MenuInput.Right);
        Assert.Equal("junction-off", menu.SelectedEntry?.Id);
        view = Check("root-off", "top");
        UiRect target = Find(view, "classic-junction-choice-0").Bounds;
        view.Pointer(1, 1, true);
        Assert.Equal("junction", menu.ScreenId);
        view.Pointer(1, 1, false);
        view.Pointer(offsetX + (target.X + target.Width / 2) * scale, offsetY + (target.Y + target.Height / 2) * scale, true);
        Assert.Equal("junction-options", menu.ScreenId);
        Assert.Equal(new[] { "junction-gf", "junction-magic" }, menu.Entries.Select(entry => entry.Id));
        Check("options", "mode", "top");

        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-gf", menu.ScreenId);
        Check("gf", "gf", "gf-available", "gf-owner", "stats");
        menu.SelectEntry("junction-gf", "1");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-gf-confirm", menu.ScreenId);
        Check("gf-transfer", "confirmation", "gf-owner");
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("1", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Alternate);
        Assert.Equal("gf-abilities", menu.ScreenId);
        Assert.Equal("Shiva", menu.GuardianForce?.Name);
        UiView inspection = Check("gf-cards");
        Assert.False(Find(inspection, "gf-abilities-panel").Bounds.IsEmpty);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-gf", menu.ScreenId);
        menu.Navigate(MenuInput.Alternate);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("junction-gf", menu.ScreenId);

        menu.Open("junction");
        menu.SelectEntry("junction", "junction-off");
        menu.Navigate(MenuInput.Confirm);
        Check("off", "mode", "top");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-off-confirm", menu.ScreenId);
        Check("off-confirm", "confirmation");

        menu.Open("junction");
        menu.SelectEntry("junction", "junction-auto");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(new[] { "attack", "magic", "defense" }, menu.Entries.Select(entry => entry.Id));
        Check("auto", "mode", "top", "stats");

        menu.Open("junction");
        menu.SelectEntry("junction", "junction-command");
        menu.Navigate(MenuInput.Confirm);
        UiView slots = Check("ability", "command-slots", "ability-slots", "ability-pool");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-command-choice", menu.ScreenId);
        UiView commandPicker = Check("command-picker", "command-slots", "ability-slots", "ability-pool");
        foreach (string section in new[] { "command-slots", "ability-slots", "ability-pool" })
        {
            UiElement[] before = Descendants(Find(slots, "classic-junction-" + section)).Where(element => element is UiLabel or UiImage).ToArray();
            UiElement[] after = Descendants(Find(commandPicker, "classic-junction-" + section)).Where(element => element is UiLabel or UiImage).ToArray();
            Assert.NotEmpty(before);
            Assert.Equal(before.Length, after.Length);
            for (int index = 0; index < before.Length; index++)
            {
                AssertRectNear(before[index].Bounds, after[index].Bounds);
            }
        }
        UiImage commandIcon = Descendants(Find(commandPicker, "classic-junction-command-slots")).OfType<UiImage>().First();
        Assert.InRange(commandIcon.Bounds.Width, 38.99f, 55);
        Assert.InRange(commandIcon.Bounds.Height, 38.99f, 55);
        menu.Navigate(MenuInput.Cancel);
        menu.SelectEntry("junction-command", "3");
        menu.Navigate(MenuInput.Down);
        Assert.Equal("junction-ability", menu.ScreenId);
        menu.Navigate(MenuInput.Confirm);
        Check("passive-picker", "command-slots", "ability-slots", "ability-pool");

        menu.Open("junction");
        menu.Navigate(MenuInput.Confirm);
        menu.SelectEntry("junction-options", "junction-magic");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-magic", menu.ScreenId);
        Check("stats", "pages", "stats");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-stock", menu.ScreenId);
        UiView picker = Check("magic-stock", "stock", "pages", "stats");
        Assert.Equal(4, Descendants(Find(picker, "classic-junction-stock")).OfType<UiButton>().Count(button => button.Id?.StartsWith("classic-junction-choice-", StringComparison.Ordinal) == true));
        menu.Navigate(MenuInput.PageDown);
        Assert.Equal(4, menu.SelectedIndex);
        Check("magic-stock-page-2", "stock");
        menu.Navigate(MenuInput.Cancel);
        menu.Navigate(MenuInput.Left);
        Assert.Equal("junction-element", menu.ScreenId);
        AssertUnobscuredEffects(Check("elemental", "pages", "stats"), 124, 126);
        menu.Navigate(MenuInput.Left);
        Assert.Equal("junction-status", menu.ScreenId);
        AssertUnobscuredEffects(Check("status-attack", "pages", "stats"), 126, 127);
        menu.Navigate(MenuInput.Down);
        AssertUnobscuredEffects(Check("status-defense", "pages", "stats"), 126, 127);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-stock", menu.ScreenId);
        AssertUnobscuredEffects(Check("status-defense-picker", "pages", "stats", "stock"), 126, 127);
        menu.Navigate(MenuInput.Cancel);
        UiView statusView = Check("status-defense-tabs", "pages", "stats");
        UiRect statsTab = Descendants(Find(statusView, "classic-junction-pages")).OfType<UiButton>().Last().Bounds;
        statusView.Pointer(offsetX + (statsTab.X + statsTab.Width / 2) * scale, offsetY + (statsTab.Y + statsTab.Height / 2) * scale, true);
        Assert.Equal("junction-magic", menu.ScreenId);

        menu.ShowTutorialMessage("Tutorial position", 192, 104);
        UiView popupView = Check("tutorial-overlay");
        var popup = Assert.IsAssignableFrom<UiTextPopup>(Find(popupView, "native-tutorial-message"));
        AssertRectNear(stage, popup.Bounds);
        Assert.Equal(.5f, popup.CenterX);
        Assert.Equal(104 / 256f, popup.CenterY);

        static void AssertUnobscuredEffects(UiView view, int firstArrow, int secondArrow)
        {
            UiElement tabs = Find(view, "classic-junction-pages");
            UiElement effects = Find(view, "classic-junction-effect-values");
            UiElement[] drawOrder = Descendants(view.Root).ToArray();
            Assert.True(Array.IndexOf(drawOrder, tabs) < Array.IndexOf(drawOrder, effects));
            Assert.All(Descendants(tabs).OfType<UiButton>(), button => Assert.True(button.Bounds.Right <= effects.Bounds.X + .01f));
            Assert.Equal(new[] { firstArrow, secondArrow }, Descendants(tabs).OfType<UiImage>().Select(image => image.Source?.Id ?? -1));
            Assert.All(Descendants(effects).OfType<UiLabel>(), label => Assert.True(label.Bounds.Width + .01f >= label.Measure(new UiSize(float.PositiveInfinity, label.Bounds.Height)).Width, label.Text));
        }

        UiView Check(string label, params string[] sections)
        {
            menu.AdvanceClassicJunctionTransition(TimeSpan.FromSeconds(1));
            menu.PrepareViewport(width, height);
            UiView current = menu.BuildView();
            current.Resize(width, height);
            Assert.Equal(960, current.DesignWidth);
            Assert.Equal(720, current.DesignHeight);
            Assert.Equal(UiViewportMode.Fit, current.ViewportMode);
            Assert.Equal((0f, 0f), current.ToDesignPoint(offsetX, offsetY));
            Assert.Equal((960f, 720f), current.ToDesignPoint(width - offsetX, height - offsetY));
            AssertRectNear(stage, Find(current, "classic-junction").Bounds);
            foreach (string section in sections)
            {
                UiRect bounds = Find(current, "classic-junction-" + section).Bounds;
                Assert.False(bounds.IsEmpty, section);
                AssertRectNear(bounds, bounds.Intersect(stage));
            }
            if (current.FocusedElement is UiButton button && button.Id?.StartsWith("classic-junction-choice-", StringComparison.Ordinal) == true)
            {
                PointerCanvas canvas = new();
                current.Draw(canvas, menu.CreateTheme());
                UiRect pointer = Assert.Single(canvas.Pointers);
                AssertRectNear(pointer, Assert.Single(canvas.ClippedPointers));
                UiRect buttonOutput = new(offsetX + button.Bounds.X * scale, offsetY + button.Bounds.Y * scale, button.Bounds.Width * scale, button.Bounds.Height * scale);
                UiElement? commandStrip = Descendants(current.Root).FirstOrDefault(element => element.Id == "classic-junction-top")?.Children.Single();
                int headerIndex = commandStrip?.Children.IndexOf(button) ?? -1;
                float pointerWidth = MenuController.ClassicJunctionCursorSize * 1.5f;
                float expectedX = headerIndex >= 0 ? buttonOutput.X - (pointerWidth + 6) * scale : buttonOutput.X;
                Assert.InRange(Math.Abs(pointer.Y + pointer.Height / 2 - (buttonOutput.Y + buttonOutput.Height / 2)), 0, .1f);
                Assert.InRange(Math.Abs(pointer.Height - MenuController.ClassicJunctionCursorSize * scale), 0, .1f);
                Assert.InRange(Math.Abs(pointer.X - expectedX), 0, .1f);
                if (headerIndex > 0)
                {
                    UiElement previousLabel = Assert.Single(commandStrip!.Children[headerIndex - 1].Children);
                    float previousTextWidth = previousLabel.Measure(new UiSize(float.PositiveInfinity, previousLabel.Bounds.Height)).Width;
                    Assert.True(pointer.X >= offsetX + (previousLabel.Bounds.X + previousTextWidth) * scale - .01f);
                }
            }
            if (!string.IsNullOrEmpty(renderDirectory))
            {
                Directory.CreateDirectory(renderDirectory);
                using SKBitmap bitmap = new(width, height);
                using BattlePreviewCanvas canvas = new(bitmap, gameDirectory ?? "");
                canvas.BeginFrame(TimeSpan.Zero);
                current.Draw(canvas, menu.CreateTheme());
                bitmap.SavePng(Path.Combine(renderDirectory, $"classic-junction-{label}-{width}x{height}-text{textScale}.png"));
            }
            return current;
        }
    }

    [Fact]
    public void ClassicHeaderAndMagicTransitionsAdvanceOnTheirNativeCallbackCounts()
    {
        MenuController menu = CreateMenu(100);
        menu.Open("junction");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction", menu.ClassicJunctionPreviousStage);
        menu.AdvanceClassicJunctionTransition(TimeSpan.FromMilliseconds(67));
        Assert.Equal(.5f, menu.ClassicJunctionTransitionProgress);
        menu.AdvanceClassicJunctionTransition(TimeSpan.FromMilliseconds(67));
        Assert.Null(menu.ClassicJunctionPreviousStage);

        menu.SelectEntry("junction-options", "junction-magic");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Left);
        Assert.Equal("junction-magic", menu.ClassicJunctionPreviousMagicPage);
        Assert.Equal("junction-element", menu.ScreenId);
        menu.AdvanceClassicJunctionTransition(TimeSpan.FromMilliseconds(134));
        Assert.Equal(.5f, menu.ClassicJunctionTransitionProgress);
        UiView middle = menu.BuildView();
        UiElement outgoing = Assert.Single(Find(middle, "classic-junction-outgoing-slots").Children);
        UiElement incoming = Assert.Single(Find(middle, "classic-junction-incoming-slots").Children);
        Assert.InRange(outgoing.Bounds.X, 259.99f, 260.01f);
        Assert.InRange(incoming.Bounds.X, -140.01f, -139.99f);
        menu.AdvanceClassicJunctionTransition(TimeSpan.FromMilliseconds(134));
        Assert.Null(menu.ClassicJunctionPreviousMagicPage);
        Assert.InRange(Find(menu.BuildView(), "classic-junction-slots").Bounds.X, 59.99f, 60.01f);
    }

    [Fact]
    public void InstalledJunctionArtworkUsesTheNativePartyIndicatorAndBadgePalettes()
    {
        string? directory = InstalledGameDirectory();
        Assert.SkipUnless(directory is not null, "Installed original menu artwork is required.");
        MenuController menu = CreateMenu(100);
        menu.Open("junction");
        MenuArtworkProvider artwork = new(directory!);
        UiView view = menu.BuildView();
        UiImage portrait = Assert.IsType<UiImage>(Find(view, "classic-junction-portrait"));
        var image = artwork.Read(portrait.Source!.Value);
        Assert.NotNull(image);
        Assert.Contains(image.Pixels, pixel => pixel.A > 0);
        NativeMenuPointer pointer = NativeMenuPointer.Read(directory!);
        Assert.Contains(pointer.Image.Pixels, pixel => pixel.A > 0);
        UiImage party = Assert.IsType<UiImage>(Find(view, "classic-junction-in-party"));
        UiImageSource partySource = Assert.IsType<UiImageSource>(party.Source);
        Assert.Equal(new UiImageSource(UiImageKind.Icon, 214), partySource);
        var indicator = artwork.Read(partySource);
        Assert.NotNull(indicator);
        Assert.Contains(indicator.Pixels, pixel => pixel.A > 0);

        Assert.True(menu.Character!.AvailableJunctionSlots.Remove("ST-Atk"));
        menu.Open("junction");
        view = menu.BuildView();
        UiImage locked = Assert.IsType<UiImage>(Find(view, "classic-junction-badge-ST-Atk"));
        UiImageSource source = Assert.IsType<UiImageSource>(locked.Source);
        Assert.Equal(new UiImageSource(UiImageKind.Icon, 296, Palette: 7), source);
        var dim = artwork.Read(source);
        var bright = artwork.Read(source with { Palette = 2 });
        Assert.NotNull(dim);
        Assert.NotNull(bright);
        Assert.Contains(dim.Pixels, pixel => pixel.A > 0);
        Assert.Contains(bright.Pixels, pixel => pixel.A > 0);
        Assert.False(dim.Pixels.SequenceEqual(bright.Pixels));
    }

    private static MenuController CreateMenu(int textScale, bool signedElementalDefense = false)
    {
        UiPreferences preferences = new()
        {
            MenuPresentation = MenuPresentation.Classic,
            CustomJunctionLayout = JunctionMenuLayout.Classic,
            TextScale = textScale
        };
        MenuData data = MenuDemoData.Create();
        data.SupportedActions.UnionWith(["junction-gf", "junction-gf-reassign", "junction-magic", "junction-magic-reassign", "junction-command", "junction-ability", "junction-auto", "junction-off"]);
        MenuCharacter character = data.Characters[0];
        string[] elements = ["Fire", "Ice", "Thunder", "Earth", "Poison", "Wind", "Water", "Holy"];
        string[] statuses = ["Death", "Poison", "Petrify", "Darkness", "Silence", "Berserk", "Zombie", "Sleep", "Slow", "Stop", "Curse", "Confuse", "Drain"];
        character.JunctionEffects = new(elements.Select(name => new MenuJunctionPercentage(name, 0, 150)).ToArray(), statuses.Select(name => new MenuJunctionPercentage(name, 0, 100)).ToArray());
        if (signedElementalDefense)
        {
            character.JunctionEffects = character.JunctionEffects with
            {
                Elements = elements.Select((name, index) => new MenuJunctionPercentage(name, 0, index == 0 ? -15 : index == 1 ? 150 : 50)).ToArray(),
                UsesSignedElementalDefense = true
            };
            MenuGuardianForce guardian = data.GuardianForces[0];
            data.GuardianForces[0] = new() { Id = guardian.Id, Name = guardian.Name, ElementalDefense = [0, 0, 5, -2, 0, 0, 0, 0] };
        }
        MenuController menu = new(() => data, _ => { }) { Presentation = preferences.MenuPresentation };
        menu.ConnectPreferences(() => preferences);
        return menu;
    }

    private static string? InstalledGameDirectory()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR") ?? Environment.GetEnvironmentVariable("FF8_GAME_DIRECTORY");
        return Directory.Exists(directory) ? directory : null;
    }

    private static UiElement Find(UiView view, string id) => Assert.Single(Descendants(view.Root), element => element.Id == id);

    private static void AssertRectNear(UiRect expected, UiRect actual)
    {
        const float tolerance = .01f;
        Assert.True(Math.Abs(expected.X - actual.X) <= tolerance &&
            Math.Abs(expected.Y - actual.Y) <= tolerance &&
            Math.Abs(expected.Width - actual.Width) <= tolerance &&
            Math.Abs(expected.Height - actual.Height) <= tolerance,
            $"Expected rectangle {expected}, found {actual}.");
    }

    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        yield return element;
        foreach (UiElement descendant in element.Children.SelectMany(Descendants))
        {
            yield return descendant;
        }
    }

    private sealed class PointerCanvas : IUiCanvas
    {
        private readonly Stack<UiRect> clips = new();
        public List<UiRect> Pointers { get; } = [];
        public List<UiRect> ClippedPointers { get; } = [];
        public void MenuPointer(UiRect bounds)
        {
            Pointers.Add(bounds);
            ClippedPointers.Add(clips.TryPeek(out UiRect clip) ? clip.Intersect(bounds) : bounds);
        }
        public UiSize MeasureText(string text, float fontSize, float maximumWidth) => new(Math.Min(text.Length * fontSize / 2, maximumWidth), fontSize);
        public void Fill(UiRect bounds, UiColor color) { }
        public void Text(string text, float fontSize, UiRect bounds, UiColor color) { }
        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment) { }
        public void Image(UiImageSource source, UiRect bounds) { }
        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness) { }
        public void PushClip(UiRect bounds) => clips.Push(clips.TryPeek(out UiRect clip) ? clip.Intersect(bounds) : bounds);
        public void PopClip() => clips.Pop();
    }
}
