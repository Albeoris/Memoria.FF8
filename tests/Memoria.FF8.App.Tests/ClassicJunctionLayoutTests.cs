using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class ClassicJunctionLayoutTests
{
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
            UiRect badge = Find(view, "classic-junction-badge-" + badges[index]).Bounds;
            Assert.InRange(Math.Abs(badge.X + badge.Width / 2 - (704 + index * 40)), 0, .01f);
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
        Check("ability", "command-slots", "ability-slots", "ability-pool");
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
        Check("elemental", "pages", "stats");
        menu.Navigate(MenuInput.Left);
        Assert.Equal("junction-status", menu.ScreenId);
        menu.Navigate(MenuInput.Down);
        Check("status-defense", "pages", "stats");

        menu.ShowTutorialMessage("Tutorial position", 192, 104);
        UiView popupView = Check("tutorial-overlay");
        var popup = Assert.IsAssignableFrom<UiTextPopup>(Find(popupView, "native-tutorial-message"));
        AssertRectNear(stage, popup.Bounds);
        Assert.Equal(.5f, popup.CenterX);
        Assert.Equal(104 / 256f, popup.CenterY);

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
                UiRect buttonOutput = new(offsetX + button.Bounds.X * scale, offsetY + button.Bounds.Y * scale, button.Bounds.Width * scale, button.Bounds.Height * scale);
                bool inCommandStrip = Descendants(current.Root).Where(element => element.Id == "classic-junction-top").SelectMany(Descendants).Contains(button);
                float pointerWidth = MenuController.ClassicJunctionCursorSize * 1.5f;
                float expectedX = inCommandStrip ? buttonOutput.X - (pointerWidth + 6) * scale : buttonOutput.X;
                Assert.InRange(Math.Abs(pointer.Y + pointer.Height / 2 - (buttonOutput.Y + buttonOutput.Height / 2)), 0, .1f);
                Assert.InRange(Math.Abs(pointer.Height - MenuController.ClassicJunctionCursorSize * scale), 0, .1f);
                Assert.InRange(Math.Abs(pointer.X - expectedX), 0, .1f);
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
    public void InstalledPortraitAndSelectionHandResolveThroughOrdinaryArtwork()
    {
        string? directory = InstalledGameDirectory();
        Assert.SkipUnless(directory is not null, "Installed original menu artwork is required.");
        MenuController menu = CreateMenu(100);
        menu.Open("junction");
        UiImage portrait = Assert.IsType<UiImage>(Find(menu.BuildView(), "classic-junction-portrait"));
        var image = new MenuArtworkProvider(directory!).Read(portrait.Source!.Value);
        Assert.NotNull(image);
        Assert.Contains(image.Pixels, pixel => pixel.A > 0);
        NativeMenuPointer pointer = NativeMenuPointer.Read(directory!);
        Assert.Contains(pointer.Image.Pixels, pixel => pixel.A > 0);
    }

    private static MenuController CreateMenu(int textScale)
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
        public List<UiRect> Pointers { get; } = [];
        public void MenuPointer(UiRect bounds) => Pointers.Add(bounds);
        public UiSize MeasureText(string text, float fontSize, float maximumWidth) => new(Math.Min(text.Length * fontSize / 2, maximumWidth), fontSize);
        public void Fill(UiRect bounds, UiColor color) { }
        public void Text(string text, float fontSize, UiRect bounds, UiColor color) { }
        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment) { }
        public void Image(UiImageSource source, UiRect bounds) { }
        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness) { }
        public void PushClip(UiRect bounds) { }
        public void PopClip() { }
    }
}
