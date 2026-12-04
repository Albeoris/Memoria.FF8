using System.Diagnostics;
using System.Reflection;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class PlayerLoadDifficultyTransactionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedCrossDifficultyLoadKeepsTheLiveProfileAndAllowsAValidRetry(bool combined)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "An installed-game graphics host is required.");
        string gameDirectory = PlayerLoadPresentationTests.InstalledDirectory(GameDataEdition.Classic);
        DirectoryInfo directory = Directory.CreateTempSubdirectory("memoria-player-load-profile-");
        try
        {
            string savePath = Path.Combine(directory.FullName, "host", "unused.json");
            string saves = Directory.CreateDirectory(Path.Combine(directory.FullName, "host", "player-saves")).FullName;
            string mods = Directory.CreateDirectory(Path.Combine(directory.FullName, "mods")).FullName;
            string settings = Path.Combine(directory.FullName, "settings");
            using GameAssets assets = new(gameDirectory);
            GameplaySaveComponentDocument active = GameplaySaveSessionLoaderTests.Document(assets, world: true);
            GameplaySaveComponentDocument invalid = GameplaySaveSessionLoaderTests.Document(assets, world: false, new FieldTransition(ushort.MaxValue, 0, 0, 0, 0));
            GameSession session = new(GameplaySaveSessionLoader.Restore(active, gameDirectory, sharedAssets: assets));
            NativeCharacterVitals characters = session.State.CharacterVitals!;
            WriteSlot(1, WithHardcore(invalid, characters));
            WriteSlot(2, WithHardcore(active, characters));
            LaunchOptions options = new()
            {
                GameDirectory = gameDirectory,
                ResourceLanguage = "en",
                MuteAudio = true,
                AchievementsLocalOnly = true,
                Width = 800,
                Height = 600,
                ResolutionSpecified = true,
                InitialState = session.State,
                SavePath = savePath,
                SettingsDirectory = settings,
                ModLocations = new(mods, [mods], mods, mods),
                ControlDirectory = Path.Combine(directory.FullName, "controls"),
                ControlExclusive = true,
                ControlStep = true
            };
            new UiPreferences { VSync = false }.Save(new GlobalSettingsPaths(isolatedDirectory: settings).UiPreferencesPath);
            KeyboardState keys = default;
            HostPhysicalInput input = new(true, () => true, () => keys, () => default, () => default);
            using RecreateGame game = new(options, session, inputSource: input);
            game.IsFixedTimeStep = true;
            Frame();
            GameResourceHost host = Read<GameResourceHost>(game, "resourceHost");
            GameWorld world = Read<GameWorld>(game, "world");
            KeyboardInput keyboard = Read<KeyboardInput>(game, "keyboard");
            PlayerSaveMenu menu = Read<PlayerSaveMenu>(game, "saveMenu");
            PlayerLoadTransition transition = Read<PlayerLoadTransition>(game, "playerLoadTransition");
            Assert.True(host.HasStableGameplayDifficulty(BattleDifficulty.Normal));
            var oldCatalog = host.Mods.Catalog;

            GameState inspected = Read<PlayerSaveStore>(game, "ff8PlayerSaves").Load(2);
            Assert.Equal(BattleDifficulty.Hardcore, inspected.GameplayPreferences.Difficulty);
            Assert.Same(oldCatalog, host.Mods.Catalog);
            Assert.True(host.HasStableGameplayDifficulty(BattleDifficulty.Normal));

            Frame(Keys.F10);
            Assert.True(menu.IsOpen);
            menu.SelectSlot(1);
            Assert.Contains(menu.Entries, entry => entry.Slot == 1 && entry.CanLoad);
            Frame();
            Frame(Keys.X);
            Assert.True(transition.Active);
            WaitFor(() => !transition.Active);

            Assert.True(menu.IsOpen);
            Assert.Contains("failed", menu.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("fieldId", menu.Message, StringComparison.Ordinal);
            Assert.Same(host, Read<GameResourceHost>(game, "resourceHost"));
            Assert.True(host.HasStableGameplayDifficulty(BattleDifficulty.Normal));
            Assert.Same(oldCatalog, host.Mods.Catalog);
            Assert.Same(session, Read<GameSession>(game, "session"));
            Assert.Same(world, Read<GameWorld>(game, "world"));
            Assert.Same(keyboard, Read<KeyboardInput>(game, "keyboard"));

            Frame();
            Frame(Keys.C);
            Assert.False(menu.IsOpen);
            Frame();
            Frame(Keys.F5);
            Assert.Single(Directory.GetFiles(saves, "quick-*.json"));
            Assert.Same(session, Read<GameSession>(game, "session"));

            Frame();
            Frame(Keys.F10);
            Assert.True(menu.IsOpen);
            menu.SelectSlot(2);
            Frame();
            Frame(Keys.X);
            Assert.True(transition.Active);
            WaitFor(() => !transition.Active);
            Assert.False(menu.IsOpen);
            GameSession replacement = Read<GameSession>(game, "session");
            Assert.NotSame(session, replacement);
            Assert.Equal(BattleDifficulty.Hardcore, replacement.State.GameplayPreferences.Difficulty);
            Assert.True(Read<GameResourceHost>(game, "resourceHost").HasStableGameplayDifficulty(BattleDifficulty.Hardcore));

            void Frame(params Keys[] pressed)
            {
                keys = new KeyboardState(pressed);
                game.RunOneFrame();
            }

            void WaitFor(Func<bool> condition)
            {
                Stopwatch timer = Stopwatch.StartNew();
                while (!condition())
                {
                    Assert.True(timer.Elapsed < TimeSpan.FromSeconds(15), "The load did not return to gameplay or the save menu.");
                    Frame();
                }
            }

            void WriteSlot(int slot, GameplaySaveComponentDocument document)
            {
                using FileStream destination = File.Create(Path.Combine(saves, $"slot-{slot:00}.json"));
                if (combined)
                {
                    CombinedSessionSave envelope = CrossoverSaveAdapter.WithFf8(new() { ActiveGame = SessionGame.Ff8 }, document);
                    CombinedSessionCodec.Write(destination, envelope);
                }
                else
                {
                    GameplaySaveCodec.Write(destination, document);
                }
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static GameplaySaveComponentDocument WithHardcore(GameplaySaveComponentDocument document, NativeCharacterVitals characters)
    {
        GameplaySaveProgression progression = document.Progression!;
        GameplayPreferences preferences = (progression.Rules.Preferences with { Difficulty = BattleDifficulty.Hardcore }).NormalizeForDifficulty();
        return document with
        {
            Characters = GameplaySaveCharacters.Capture(MagicModeCoordinator.Preview(characters, preferences).Vitals),
            Progression = progression with { Rules = progression.Rules with { Preferences = preferences } }
        };
    }

    private static T Read<T>(RecreateGame game, string name)
    {
        return Assert.IsType<T>(typeof(RecreateGame).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(game));
    }
}
