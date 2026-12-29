using System.Reflection;
using System.Runtime.CompilerServices;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class Ff7TitleConfigTests
{
    [Theory]
    [InlineData(MenuPresentation.Classic, false)]
    [InlineData(MenuPresentation.Classic, true)]
    [InlineData(MenuPresentation.Vector, false)]
    [InlineData(MenuPresentation.Vector, true)]
    public void TitleAndConfigDownloadApplyAndShareTheCurrentLanguage(MenuPresentation presentation, bool fromConfig)
    {
        using Ff7LanguageFixture fixture = new(useReadGenerations: true);
        string field = Directory.CreateDirectory(Path.Combine(fixture.Directory, "data", "field")).FullName;
        File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
        File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
        Ff7Installation installation = Ff7Installation.Discover(fixture.Directory);
        Ff7Scene scene = CreateTitle(out _, installation, presentation, fixture.Mods);
        scene.ConfigureFf7SystemTextLocalization((_, original) => original, () => null);
        int pumps = 0;
        int connections = 0;
        scene.ResolveMenuModServices = () =>
        {
            connections++;
            return new(fixture.Mods, fixture.Library, installation.Language, () => pumps++);
        };
        CombinedSessionSave? switched = null;
        scene.WorldSwitchRequested += save => switched = save;
        Ff7Scene.TitleCommand language = Ff7Scene.TitleCommands(true, false)[3];
        Assert.Equal("Language", language.Label(scene));
        Press(scene, Keys.Down);
        Press(scene, Keys.Down);
        if (!fromConfig)
        {
            Press(scene, Keys.Down);
        }
        MenuController menu = OpenPicker(fromConfig);
        Assert.Equal("language-group-en", menu.SelectedEntry?.Id);
        WaitFor(() => menu.Entries.Any(entry => entry.Id == "language-group-ru"));
        Assert.Contains(menu.Entries, entry => entry.Id == "language-refresh");
        menu.SelectEntry("language", "language-group-ru");
        Press(scene, Keys.J);
        MenuEntry translation = Assert.Single(menu.Entries, entry => entry.Id.StartsWith("language-provider-ru/", StringComparison.Ordinal));
        menu.SelectEntry("language", translation.Id);
        Press(scene, Keys.J);
        Assert.Equal("language-confirm", menu.ScreenId);
        Assert.Equal("Download and apply", menu.Entries.Single(entry => entry.Id == "apply").Label);
        menu.SelectEntry("language-confirm", "apply");
        Press(scene, Keys.J);
        WaitFor(() => !menu.IsOpen || menu.ScreenId != "language-confirm" || menu.Entries.Any(entry => entry.Id == "apply"));

        Assert.Equal(1, fixture.Downloads);
        Assert.Equal("en", scene.MenuResources.Language);
        Assert.Equal("Титры", scene.MenuResources.Localizer?.Find("ff7.credits.6"));
        Assert.Equal("Язык", language.Label(scene));
        using (ModRuntime shared = new(fixture.Directory, watch: false, modsDirectory: fixture.Mods.PrimaryModsDirectory, edition: "Classic", language: "fr"))
        {
            shared.PreparePending(force: true);
            shared.CommitPending();
            ModPackage active = Assert.Single(shared.Catalog.Packages, package => package.HasFf7Localization);
            Assert.True(shared.Catalog.HasFf7Translation(active.Id));
            GameLanguageProfile profile = new("Classic", "fr");
            GameLanguageInventory inventory = GameLanguageInventory.Create([profile], profile, shared.InstalledPackages, [], fixture.Library.View.LanguageEntries);
            Assert.True(Assert.Single(Assert.Single(inventory.Groups).Offers).IsOriginal);
        }
        ReturnToTitle(fromConfig);

        Press(scene, fromConfig ? Keys.Down : Keys.Up);
        Assert.Same(menu, OpenPicker(!fromConfig));
        Assert.Equal("language-group-ru", menu.SelectedEntry?.Id);
        Assert.Equal(1, connections);
        Assert.Equal(1, fixture.Downloads);
        Press(scene, Keys.K);
        ReturnToTitle(!fromConfig);

        Assert.Null(switched);
        if (!fromConfig)
        {
            Press(scene, Keys.Down);
        }
        Press(scene, Keys.Down);
        Press(scene, Keys.J);
        Assert.Equal(SessionGame.Ff7, switched?.ActiveGame);
        Assert.Null(scene.Error);
        menu.DisconnectMods();

        MenuController OpenPicker(bool config)
        {
            Press(scene, Keys.J);
            MenuController picker = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
            if (config)
            {
                Assert.Equal("config", picker.ScreenId);
                picker.SelectEntry("config", "config-interface");
                Press(scene, Keys.J);
                Assert.Equal("config-interface", picker.ScreenId);
                picker.SelectEntry("config-interface", "language");
                Press(scene, Keys.J);
            }
            Assert.Equal("language", picker.ScreenId);
            Assert.Equal(presentation, picker.Presentation);
            int previousPumps = pumps;
            scene.Update(new GameTime(), default);
            Assert.Equal(previousPumps + 1, pumps);
            return picker;
        }

        void ReturnToTitle(bool config)
        {
            if (config)
            {
                Assert.Equal("config-interface", menu.ScreenId);
                Assert.Equal("language", menu.SelectedEntry?.Id);
                Press(scene, Keys.K);
                Press(scene, Keys.K);
            }
            Assert.False(scene.IsPlayerMenuOpen);
            Assert.True(scene.IsTitle);
            Assert.Null(scene.Error);
        }

        void WaitFor(Func<bool> ready)
        {
            Assert.True(SpinWait.SpinUntil(() =>
            {
                TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
                scene.Update(new GameTime(), default);
                Assert.Null(scene.Error);
                return ready();
            }, TimeSpan.FromSeconds(15)), menu.Message);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OptionalTitleActionsFollowLanguageInTheDisplayedOrder(bool canSwitchWorld, bool canResume)
    {
        List<string> expected = ["title.new-game", "title.continue", "title.config", "title.language"];
        if (canSwitchWorld)
        {
            expected.Add("crossworld.menu");
        }
        if (canResume)
        {
            expected.Add("ff7.title.return-ff8");
        }
        Assert.Equal(expected, Ff7Scene.TitleCommands(canSwitchWorld, canResume).ToArray().Select(command => command.TextId));
    }

    [Fact]
    public void ConfigOpensWithoutStartingAContinuationAndCancelReturnsToItsTitleSelection()
    {
        Ff7Scene scene = CreateTitle(out _);
        int continues = 0;
        scene.ContinueRequested += () => continues++;
        Press(scene, Keys.Down);
        Press(scene, Keys.Down);
        Press(scene, Keys.J);
        Assert.True(scene.IsTitle);
        Assert.Null(scene.Session);
        MenuController menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        Assert.Equal("config", menu.ScreenId);
        Assert.Equal(new[] { "config-graphics", "config-audio", "config-controls", "config-interface", "config-gameplay", "config-saves" }, menu.CurrentScreen.Entries(menu).Select(entry => entry.Id));
        menu.Push("config-saves");
        Assert.Contains(menu.Entries, entry => entry.Id == "Autosaves");
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == "Quick saves");
        menu.Back();
        Press(scene, Keys.K);
        Assert.False(scene.IsPlayerMenuOpen);
        Press(scene, Keys.J);
        Assert.Equal("config", scene.ActivePlayerMenu?.ScreenId);
        Assert.Equal(0, continues);
        Assert.Null(scene.Error);
    }

    [Fact]
    public void AudioSettingPersistsWithoutGameplayAndCancelsThroughConfigToTitle()
    {
        Ff7Scene scene = CreateTitle(out Func<UiPreferences> preferences);
        Press(scene, Keys.Down);
        Press(scene, Keys.Down);
        Press(scene, Keys.J);
        Press(scene, Keys.Down);
        Press(scene, Keys.J);
        Assert.Equal("config-audio", scene.ActivePlayerMenu?.ScreenId);
        Press(scene, Keys.Left);
        Assert.Equal(99, preferences().MusicVolume);
        Assert.Equal("99%", scene.ActivePlayerMenu!.Data.Settings["Music volume"]);
        Assert.Null(scene.Session);
        Press(scene, Keys.K);
        Assert.Equal("config", scene.ActivePlayerMenu?.ScreenId);
        Press(scene, Keys.K);
        Assert.False(scene.IsPlayerMenuOpen);
        Assert.True(scene.IsTitle);
        Assert.Equal(99, preferences().MusicVolume);
        Assert.Null(scene.Error);
    }

    [Fact]
    public void TitlePreferenceWritesPreserveTheRetainedBattleModeAndOtherGlobalPreferences()
    {
        Ff7Scene scene = CreateTitle(out Func<UiPreferences> preferences);
        typeof(Ff7Scene).GetField("envelope", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(scene, new CombinedSessionSave { ActiveGame = SessionGame.Ff7, TurnBasedBattle = false });
        UiPreferences before = preferences();
        Assert.Equal(BattleAtbMode.TurnBased, before.AtbMode);
        Assert.Equal(BattleAtbMode.Normal, scene.PresentationPreferences.AtbMode);
        Press(scene, Keys.Down);
        Press(scene, Keys.Down);
        Press(scene, Keys.J);
        scene.ActivePlayerMenu!.Execute(new("config", "Music volume", Value: "75%"));
        Assert.Equal(before with { MusicVolume = 75 }, preferences());
        Assert.Equal(BattleAtbMode.Normal, scene.PresentationPreferences.AtbMode);
        Assert.Null(scene.Session);
    }

    [Fact]
    public void ContinueKeepsItsExistingTitlePosition()
    {
        Ff7Scene scene = CreateTitle(out _);
        int continues = 0;
        scene.ContinueRequested += () => continues++;
        Press(scene, Keys.Down);
        Press(scene, Keys.J);
        Assert.Equal(1, continues);
        Assert.False(scene.IsPlayerMenuOpen);
        Assert.Null(scene.Error);
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void TitlePointerUsesDisplayedRowsAndRequiresANewPress(MenuPresentation presentation)
    {
        Ff7Scene scene = CreateTitle(out _, presentation: presentation);
        typeof(Ff7Scene).GetField("titleMenuBounds", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(scene, new Ui.UiRect(340, 450, 280, 200));
        int continues = 0;
        scene.ContinueRequested += () => continues++;

        PointAt(410, 525, ButtonState.Pressed, active: false);
        PointAt(410, 525, ButtonState.Pressed);
        PointAt(410, 525, ButtonState.Released);
        PointAt(320, 525, ButtonState.Pressed);
        Assert.Equal(0, continues);
        PointAt(410, 525, ButtonState.Released);
        PointAt(410, 525, ButtonState.Pressed);
        PointAt(410, 525, ButtonState.Pressed);
        Assert.Equal(1, continues);
        PointAt(410, 575, ButtonState.Released);
        Press(scene, Keys.J);
        Assert.Equal("config", scene.ActivePlayerMenu?.ScreenId);
        Assert.Null(scene.Error);

        void PointAt(int x, int y, ButtonState button, bool active = true)
        {
            MouseState mouse = new(x, y, 0, button, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
            scene.Update(new GameTime(), default, mouse: mouse, inputActive: active);
        }
    }

    private static void Press(Ff7Scene scene, Keys key)
    {
        scene.Update(new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(1d / 60)), new KeyboardState());
        scene.Update(new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(1d / 60)), new KeyboardState(key));
    }

    private static Ff7Scene CreateTitle(out Func<UiPreferences> readPreferences, Ff7Installation? installation = null, MenuPresentation presentation = MenuPresentation.Vector, ModRuntime? mods = null)
    {
        Ff7Scene scene = (Ff7Scene)RuntimeHelpers.GetUninitializedObject(typeof(Ff7Scene));
        UiPreferences preferences = new() { MenuPresentation = presentation };
        if (installation is not null)
        {
            Set("installation", installation);
            Set("enemyIntegrationMods", mods!);
        }
        KeyboardInput input = new() { Profile = ControlsProfile.CreateDefault().WithBinding(ControlAction.Confirm, ControlDevice.Keyboard, new([Keys.J], []), replaceConflicts: true).WithBinding(ControlAction.Cancel, ControlDevice.Keyboard, new([Keys.K], []), replaceConflicts: true) };
        Set("sharedInput", input);
        Set("sharedClock", new GameplayClock());
        Set("soundChannels", new Ff7SoundChannels());
        Set("movieSkipGesture", new MovieSkipGesture());
        Set("noticeWindow", new NoticeWindow());
        Set("envelope", new CombinedSessionSave { ActiveGame = SessionGame.Ff7 });
        Set("dialoguePreferences", (Func<UiPreferences>)(() => preferences));
        Set("setDialoguePreferences", (Action<UiPreferences>)(updated => preferences = updated));
        readPreferences = () => preferences;
        return scene;

        void Set(string name, object value)
        {
            typeof(Ff7Scene).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(scene, value);
        }
    }
}
