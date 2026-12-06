using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Input;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class PlayerLoadGraphicsHostTests
{
    [Theory]
    [InlineData(GameDataEdition.Classic)]
    [InlineData(GameDataEdition.Remastered)]
    public void ListContinueAndQuickLoadFadeAndManualSaveHasNoProgressWindow(GameDataEdition edition)
    {
        RunPlayerWorkflow(edition, classic: false);
    }

    [Theory]
    [InlineData(GameDataEdition.Classic)]
    [InlineData(GameDataEdition.Remastered)]
    public void ClassicWorkflowFadesTheParentAndLoadsAfterNativeDefeat(GameDataEdition edition)
    {
        RunPlayerWorkflow(edition, classic: true);
    }

    private static void RunPlayerWorkflow(GameDataEdition edition, bool classic)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "An installed-game graphics host is required.");
        string gameDirectory = PlayerLoadPresentationTests.InstalledDirectory(edition);
        DirectoryInfo directory = Directory.CreateTempSubdirectory("memoria-player-load-host-");
        try
        {
            string savePath = Path.Combine(directory.FullName, "host", "unused.json");
            string mods = Directory.CreateDirectory(Path.Combine(directory.FullName, "mods")).FullName;
            string saves = Directory.CreateDirectory(Path.Combine(directory.FullName, "host", "player-saves")).FullName;
            string goodSlot = Path.Combine(saves, "slot-01.json");
            string missingSlot = Path.Combine(saves, "slot-02.json");
            using (GameAssets assets = new(gameDirectory))
            using (FileStream destination = File.Create(goodSlot))
            {
                Assert.Equal(edition, assets.Resources.Source.Edition);
                GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: true);
                GameplaySaveProgression progression = document.Progression!;
                document = document with
                {
                    Progression = progression with
                    {
                        Rules = progression.Rules with { Preferences = progression.Rules.Preferences with { ChocoboWorldMode = ChocoboWorldMode.Memoria } },
                        Collections = progression.Collections with { ChocoboRewards = new() { AcquiredUniqueRewardIds = ChocoboRewardCatalog.Entries.Select(item => item.Id).ToImmutableHashSet() } }
                    }
                };
                GameplaySaveCodec.Write(destination, document);
            }
            File.Copy(goodSlot, missingSlot);
            LaunchOptions options = new()
            {
                GameDirectory = gameDirectory,
                ResourceLanguage = "en",
                MuteAudio = true,
                AchievementsLocalOnly = true,
                Width = edition == GameDataEdition.Classic ? 800 : 960,
                Height = edition == GameDataEdition.Classic ? 600 : 540,
                ResolutionSpecified = true,
                StatePath = goodSlot,
                SavePath = savePath,
                SettingsDirectory = Path.Combine(directory.FullName, "settings"),
                ModLocations = new(mods, [mods], mods, mods),
                ControlDirectory = Path.Combine(directory.FullName, "controls"),
                ControlExclusive = true,
                ControlStep = true
            };
            new UiPreferences
            {
                VSync = false,
                ShowFps = true,
                MenuPresentation = classic ? MenuPresentation.Classic : MenuPresentation.Vector,
                CustomSaveLoadLayout = classic ? SaveLoadMenuLayout.ClassicFull : SaveLoadMenuLayout.Memoria
            }.Save(new GlobalSettingsPaths(isolatedDirectory: options.SettingsDirectory).UiPreferencesPath);
            KeyboardState keys = default;
            HostPhysicalInput input = new(true, () => true, () => keys, () => default, () => default);
            GameSession title = GameWorld.CreateColdProcess(options);
            using RecreateGame game = new(options, title, inputSource: input);
            game.IsFixedTimeStep = true;
            game.MaxElapsedTime = game.TargetElapsedTime;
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
                    Assert.True(timer.Elapsed < TimeSpan.FromSeconds(15), "The player load presentation did not reach the expected state.");
                    Frame();
                }
            }
            Frame();
            PlayerSaveMenu menu = Read<PlayerSaveMenu>(game, "saveMenu");
            PlayerLoadTransition transition = Read<PlayerLoadTransition>(game, "playerLoadTransition");
            List<MenuSound> sounds = [];
            menu.SoundRequested += sounds.Add;
            string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_PLAYER_LOAD_CAPTURE");

            void CaptureParent(string name)
            {
                Assert.True(menu.ClassicDrawParent);
                string path = Path.Combine(directory.FullName, name + ".png");
                Field("pendingCapture").SetValue(game, path);
                Frame();
                using SKBitmap frame = SKBitmap.Decode(path);
                int visible = 0;
                for (int y = frame.Height / 8; y < frame.Height * 7 / 8; y += 6)
                {
                    for (int x = frame.Width / 8; x < frame.Width * 7 / 8; x += 6)
                    {
                        SKColor pixel = frame.GetPixel(x, y);
                        if (Math.Max(pixel.Red, Math.Max(pixel.Green, pixel.Blue)) > 20)
                        {
                            visible++;
                        }
                    }
                }
                Assert.True(visible > 40, $"The {name} frame did not draw the visible parent.");
                if (!string.IsNullOrWhiteSpace(output))
                {
                    Directory.CreateDirectory(output);
                    File.Copy(path, Path.Combine(output, $"{name}-{edition}.png"), overwrite: true);
                }
            }

            void EnterFolder()
            {
                Assert.Equal(classic, menu.UsesClassicFullLayout);
                if (!classic)
                {
                    return;
                }
                Assert.Equal(ClassicSaveStage.Folders, menu.ClassicStage);
                WaitFor(() => menu.ClassicInputReady);
                Frame();
                Frame(Keys.X);
                Assert.Equal(ClassicSaveStage.Checking, menu.ClassicStage);
                WaitFor(() => menu.ClassicStage == ClassicSaveStage.Blocks);
            }

            Frame(Keys.Down);
            Frame();
            Frame(Keys.X);
            Assert.True(menu.IsOpen);
            Assert.Equal(PlayerSaveMenuMode.Load, menu.Mode);
            if (classic)
            {
                CaptureParent("title-fade-out");
            }
            EnterFolder();
            menu.SelectSlot(2);
            Assert.Contains(menu.Entries, entry => entry.Slot == 2 && entry.CanLoad);
            File.Delete(missingSlot);
            sounds.Clear();
            Frame();
            Frame(Keys.X);
            Assert.True(transition.Active);
            WaitFor(() => transition.ShowProgress);
            Assert.Same(title, Read<GameSession>(game, "session"));
            WaitFor(() => !transition.Active);
            Assert.Same(title, Read<GameSession>(game, "session"));
            Assert.True(menu.IsOpen);
            Assert.Contains("failed", menu.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(MenuSound.Error, Assert.Single(sounds));

            menu.SelectSlot(1);
            sounds.Clear();
            Frame();
            Frame(Keys.X);
            WaitFor(() => transition.ShowProgress && transition.Progress >= 0.55f);
            string capture = Path.Combine(directory.FullName, "loading.png");
            Field("pendingCapture").SetValue(game, capture);
            Frame();
            if (classic)
            {
                AssertClassicProgress(capture);
            }
            else
            {
                AssertBlackOutsideProgressWindow(capture);
            }
            if (!string.IsNullOrWhiteSpace(output))
            {
                Directory.CreateDirectory(output);
                File.Copy(capture, Path.Combine(output, $"load-{edition}-{(classic ? "classic" : "list")}.png"), overwrite: true);
            }
            WaitFor(() => transition.ShowProgress && transition.Progress == 1f);
            Assert.False(menu.IsOpen);
            Assert.Equal(MenuSound.SaveLoadComplete, Assert.Single(sounds));
            GameSession first = Read<GameSession>(game, "session");
            Assert.NotSame(title, first);
            Assert.Equal(SceneKind.WorldMap, first.State.Scene);
            Assert.Equal(123456u, first.State.Economy!.Gil);
            Assert.NotNull(Read<GameWorld>(game, "world").WorldScene);
            WaitFor(() => !transition.Active);
            Assert.False(Read<bool>(game, "playerLoadSurfacePending"));
            Frame();
            Assert.Equal(ChocoboWorldMode.Memoria, first.State.GameplayPreferences.ChocoboWorldMode);
            Assert.Equal(4, first.State.ChocoboRewards.AcquiredUniqueRewardIds.Count);
            Assert.False(Read<MenuController>(game, "gameMenus").IsOpen);

            MenuController partyMenu = Read<MenuController>(game, "gameMenus");
            if (classic)
            {
                partyMenu.Open();
                partyMenu.SelectEntry("main", "save");
                Assert.True(partyMenu.SelectedEntry?.Enabled);
                partyMenu.Navigate(MenuInput.Confirm);
                Assert.True(menu.IsOpen);
                CaptureParent("party-fade-out");
            }
            else
            {
                Frame(Keys.F6);
            }
            Assert.True(menu.IsOpen);
            Assert.Equal(PlayerSaveMenuMode.Save, menu.Mode);
            EnterFolder();
            menu.SelectSlot(3);
            sounds.Clear();
            Frame();
            Frame(Keys.X);
            if (classic)
            {
                WaitFor(() => menu.ClassicSavedFrame > 0);
                Assert.True(menu.IsOpen);
                Assert.Equal(3, menu.SelectedSlot);
                Assert.Equal(new[] { MenuSound.Confirm, MenuSound.SaveLoadComplete }, sounds);
                Frame(Keys.C);
                Assert.Equal(ClassicSaveStage.Folders, menu.ClassicStage);
                Frame();
                Frame(Keys.C);
                WaitFor(() => menu.ClassicDrawParent && menu.ClassicParentDarkness < 0.65f);
                CaptureParent("party-fade-in");
            }
            WaitFor(() => !menu.IsOpen);
            Assert.Equal(MenuSound.SaveLoadComplete, sounds.Where(sound => sound == MenuSound.SaveLoadComplete).Single());
            Assert.False(transition.Active);
            Assert.True(File.Exists(Path.Combine(saves, "slot-03.json")));
            if (classic)
            {
                Assert.True(partyMenu.IsOpen);
                Assert.Equal("save", partyMenu.SelectedEntry?.Id);
                partyMenu.Navigate(MenuInput.Cancel);
                Assert.False(partyMenu.IsOpen);
            }

            Frame();
            Frame(Keys.F5);
            Assert.False(transition.Active);
            Assert.Single(Directory.GetFiles(saves, "quick-*.json"));
            Frame();
            Frame(Keys.F9);
            Assert.Equal(PlayerSaveMenuMode.QuickLoad, menu.Mode);
            Assert.True(menu.IsOpen);
            if (classic)
            {
                WaitFor(() => menu.ClassicInputReady);
                Assert.Equal(ClassicSaveStage.Blocks, menu.ClassicStage);
            }
            sounds.Clear();
            Frame();
            Frame(Keys.X);
            WaitFor(() => transition.ShowProgress && transition.Progress == 1f);
            Assert.Equal(MenuSound.SaveLoadComplete, Assert.Single(sounds));
            WaitFor(() => !transition.Active);
            GameSession second = Read<GameSession>(game, "session");
            Assert.NotSame(first, second);
            Assert.Equal(SceneKind.WorldMap, second.State.Scene);
            Assert.Equal(first.State.Economy.Gil, second.State.Economy!.Gil);
            Frame();
            Assert.Equal(4, second.State.ChocoboRewards.AcquiredUniqueRewardIds.Count);
            Assert.False(Read<MenuController>(game, "gameMenus").IsOpen);

            if (classic)
            {
                GameWorld world = Read<GameWorld>(game, "world");
                WorldMapScene scene = Assert.IsType<WorldMapScene>(world.WorldScene);
                var random = second.State.RandomEncounters ?? new(true, NativeRandomEncounterState.FromColdProcess(), null);
                second.SetRandomEncounters(random with { Pending = new(SceneKind.WorldMap, second.State.FieldId, scene.State.Frame, ExpandedBattleInstalledEntry.Formation, scene.AllocationProgramSha256) });
                world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: ExpandedBattleInstalledEntry.Seed));
                BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
                battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
                ExpandedBattleInstalledEntry.WaitForEntry(world, battle);
                for (int callback = 0; callback < 1200 && !battle.CanAdmitDebugOutcome; callback++)
                {
                    world.ApplyBattleInput(new(BattleInputKind.Tick));
                }
                Assert.True(battle.CanAdmitDebugOutcome);
                world.ApplyBattleInput(new(BattleInputKind.InstantDefeat));
                for (int callback = 0; callback < 1200 && world.Battle is not null; callback++)
                {
                    world.ApplyBattleInput(new(BattleInputKind.Tick));
                }
                Assert.Equal(BattleOutcome.Defeat, battle.Outcome);
                Assert.Equal(75, second.State.FieldId);
                for (int callback = 0; callback < 1200 && second.State.NativeGameOver is null; callback++)
                {
                    if (callback % 2 == 0)
                    {
                        Assert.True(world.Apply(new(PlayerActionKind.Confirm)).Accepted);
                    }
                    else
                    {
                        world.Events.Step();
                    }
                    Assert.Null(world.Events.LastFault);
                }
                Assert.NotNull(second.State.NativeGameOver);
                WaitFor(() => Read<GameSession>(game, "session").State.Scene == SceneKind.Title);
                Frame();
                Frame(Keys.Down);
                Frame();
                Frame(Keys.X);
                Assert.True(menu.IsOpen);
                Assert.Equal(PlayerSaveMenuMode.Load, menu.Mode);
                EnterFolder();
                menu.SelectSlot(1);
                Frame();
                Frame(Keys.X);
                WaitFor(() => transition.ShowProgress && transition.Progress == 1f);
                WaitFor(() => !transition.Active);
                GameSession recovered = Read<GameSession>(game, "session");
                Assert.NotSame(second, recovered);
                Assert.Equal(SceneKind.WorldMap, recovered.State.Scene);
                Assert.Equal(123456u, recovered.State.Economy!.Gil);
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static void AssertClassicProgress(string path)
    {
        using SKBitmap frame = SKBitmap.Decode(path);
        float scale = Math.Min(frame.Width / 960f, frame.Height / 720f);
        float left = (frame.Width - 960 * scale) / 2;
        float top = (frame.Height - 720 * scale) / 2;
        SKColor Pixel(float x, float y) => frame.GetPixel((int)(left + x * scale), (int)(top + y * scale));
        Assert.Equal(SKColors.Black, Pixel(35, 360));
        Assert.Equal(SKColors.Black, Pixel(480, 515));
        Assert.NotEqual(SKColors.Black, Pixel(66, 65));
        Assert.NotEqual(SKColors.Black, Pixel(480, 369));
    }

    private static void AssertBlackOutsideProgressWindow(string path)
    {
        using SKBitmap frame = SKBitmap.Decode(path);
        int left = (int)(frame.Width * 0.31);
        int right = (int)(frame.Width * 0.69);
        int top = (int)(frame.Height * 0.4);
        int bottom = (int)(frame.Height * 0.6);
        int amberPixels = 0;
        for (int y = 0; y < frame.Height; y++)
        {
            for (int x = 0; x < frame.Width; x++)
            {
                SKColor pixel = frame.GetPixel(x, y);
                if (x < left || x > right || y < top || y > bottom)
                {
                    Assert.Equal(SKColors.Black, pixel);
                }
                else if (pixel.Red > 150 && pixel.Red > pixel.Green + 20)
                {
                    amberPixels++;
                }
            }
        }
        Assert.True(amberPixels > 200);
    }

    private static FieldInfo Field(string name) => typeof(RecreateGame).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static T Read<T>(RecreateGame game, string name) => Assert.IsType<T>(Field(name).GetValue(game));
}
