using System.Reflection;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class ChocoboJourneyGraphicsHostTests
{
    [Theory]
    [InlineData(GameDataEdition.Classic)]
    [InlineData(GameDataEdition.Remastered)]
    public void Live_world_menu_opens_the_journey_and_freezes_the_ffviii_clock(GameDataEdition edition)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "An installed-game graphics host is required.");
        string gameDirectory = PlayerLoadPresentationTests.InstalledDirectory(edition);
        string root = Directory.CreateTempSubdirectory("memoria-chocobo-host-").FullName;
        try
        {
            string save = Path.Combine(root, "fixture.json");
            using GameAssets assets = new(gameDirectory);
            GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: true);
            using (FileStream destination = File.Create(save))
            {
                GameplaySaveCodec.Write(destination, document);
            }
            GameState initial = PlayerStateLoader.Load(save, gameDirectory, assets);
            NativePocketStationState pocket = initial.PocketStation ?? assets.ReadNewGamePocketStation();
            GameSession session = new(initial with
            {
                PocketStation = pocket with { Raw = pocket.Raw.SetItem(0, (byte)(pocket.Flags | 1)) },
                GameplayPreferences = initial.GameplayPreferences with { ChocoboWorldMode = ChocoboWorldMode.Memoria }
            });
            string settings = Path.Combine(root, "settings");
            string mods = Directory.CreateDirectory(Path.Combine(root, "mods")).FullName;
            new UiPreferences { VSync = false }.Save(new GlobalSettingsPaths(isolatedDirectory: settings).UiPreferencesPath);
            LaunchOptions options = new()
            {
                GameDirectory = gameDirectory,
                ResourceLanguage = "en",
                MuteAudio = true,
                AchievementsLocalOnly = true,
                Width = 640,
                Height = 480,
                ResolutionSpecified = true,
                StatePath = save,
                SavePath = Path.Combine(root, "unused.json"),
                SettingsDirectory = settings,
                ModLocations = new(mods, [mods], mods, mods),
                ControlDirectory = Path.Combine(root, "controls"),
                ControlExclusive = true
            };
            KeyboardState keys = default;
            bool focused = true;
            HostPhysicalInput input = new(true, () => focused, () => keys, () => default, () => default);
            using RecreateGame game = new(options, session, inputSource: input);
            game.IsFixedTimeStep = true;
            void Frame(params Keys[] pressed)
            {
                keys = new KeyboardState(pressed);
                game.RunOneFrame();
            }
            void Tap(Keys key)
            {
                Frame();
                Frame(key);
                Frame();
            }

            Frame();
            MenuController menu = Read<MenuController>(game, "gameMenus");
            Tap(Keys.V);
            Assert.Equal("main", menu.ScreenId);
            Assert.True(menu.IsOpen);
            menu.SelectEntry("main", "chocobo-journey");
            Tap(Keys.X);
            Assert.Equal("chocobo-journey", menu.ScreenId);
            Assert.True(Assert.Single(menu.Entries).Enabled);
            Tap(Keys.X);
            Assert.True(Read<bool>(game, "chocoboJourneyActive"));
            Assert.NotNull(session.ChocoboWorldPlay);
            long? worldFrame = session.State.World?.Frame;
            TimeSpan time = Read<PresentationTiming>(game, "presentationTiming").SimulationTotal;
            BattleAtbMode atb = session.State.GameplayPreferences.AtbMode;
            Assert.False(session.State.ChocoboWorldAutoBattle);
            Tap(Keys.F2);
            Assert.False(menu.IsDebugRoomOpen);
            Assert.Equal("Debug", OwnerField("chocoboJourneyOverlay").GetValue(game)?.ToString());
            ChocoboWorldPlayState modal = session.ChocoboWorldPlay!;
            Tap(Keys.X);
            Assert.True(session.State.ChocoboWorldAutoBattle);
            Assert.Equal(modal, session.ChocoboWorldPlay);
            Tap(Keys.F2);
            Assert.Equal("None", OwnerField("chocoboJourneyOverlay").GetValue(game)?.ToString());

            focused = false;
            game.SetWindowActive(false);
            ChocoboWorldPlayState beforeBlur = session.ChocoboWorldPlay!;
            for (int frame = 0; frame < 5; frame++)
            {
                Frame(Keys.Left);
            }
            Assert.Equal(beforeBlur, session.ChocoboWorldPlay);
            focused = true;
            game.SetWindowActive(true);
            Tap(Keys.C);
            Tap(Keys.Down);
            Tap(Keys.Down);
            Frame();
            Frame(Keys.X);
            Assert.False(Read<bool>(game, "chocoboJourneyActive"));
            Assert.Equal("chocobo-journey", menu.ScreenId);
            Assert.Equal(worldFrame, session.State.World?.Frame);
            Assert.Equal(time, Read<PresentationTiming>(game, "presentationTiming").SimulationTotal);
            Assert.Equal(atb, session.State.GameplayPreferences.AtbMode);

            Tap(Keys.X);
            Assert.True(Read<bool>(game, "chocoboJourneyActive"));
            Tap(Keys.C);
            Tap(Keys.Down);
            Tap(Keys.X);
            Assert.Equal("chocobo-journey-home", menu.ScreenId);
            Assert.Equal("cancel", menu.SelectedEntry?.Id);
            Assert.True(Assert.Single(menu.Entries, entry => entry.Id == "home").Enabled);
            menu.SelectEntry("chocobo-journey-home", "home");
            Tap(Keys.X);
            Assert.False(Read<bool>(game, "chocoboJourneyActive"));
            Assert.Equal("chocobo-journey-home-result", menu.ScreenId);
            Assert.Null(session.ChocoboWorldPlay);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static FieldInfo OwnerField(string name) => typeof(RecreateGame).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static T Read<T>(RecreateGame host, string field) => Assert.IsType<T>(OwnerField(field).GetValue(host));
}
