using System.Buffers.Binary;
using System.Reflection;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class ChocoboJourneyGraphicsHostTests
{
    private const int Side = ChocoboWorldPresentationResource.FrameSize;

    [Theory]
    [InlineData(GameDataEdition.Classic, true)]
    [InlineData(GameDataEdition.Remastered, true)]
    [InlineData(GameDataEdition.Classic, false)]
    [InlineData(GameDataEdition.Remastered, false)]
    public void Live_menu_opens_the_journey_and_freezes_the_ffviii_clock(GameDataEdition edition, bool world)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "An installed-game graphics host is required.");
        string gameDirectory = PlayerLoadPresentationTests.InstalledDirectory(edition);
        string root = Directory.CreateTempSubdirectory("memoria-chocobo-host-").FullName;
        try
        {
            string save = Path.Combine(root, "fixture.json");
            string settings = Path.Combine(root, "settings");
            string mods = Directory.CreateDirectory(Path.Combine(root, "mods")).FullName;
            string preferencesPath = new GlobalSettingsPaths(isolatedDirectory: settings).UiPreferencesPath;
            UiPreferences preferences = new() { VSync = false, ShowFps = true };
            preferences.Save(preferencesPath);
            LaunchOptions options = new()
            {
                GameDirectory = Path.TrimEndingDirectorySeparator(gameDirectory) + Path.DirectorySeparatorChar,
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
            GameState initial;
            NativePocketStationState pocket;
            // Use the same resource selection as the host, including the selected kernel on a modded installation.
            using (GameResourceHost resources = GameResourceHost.OpenForPlayerLoad(options))
            using (GameAssets assets = new(options.GameDirectory, resources: resources.Resources, modelOverrides: resources))
            {
                GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world);
                using (FileStream destination = File.Create(save))
                {
                    GameplaySaveCodec.Write(destination, document);
                }
                initial = PlayerStateLoader.Load(save, options.GameDirectory, assets, modelOverrides: resources);
                pocket = initial.PocketStation ?? assets.ReadNewGamePocketStation();
            }
            GameSession session = new(initial with
            {
                PocketStation = pocket with { Raw = pocket.Raw.SetItem(0, (byte)(pocket.Flags | 1)) },
                GameplayPreferences = initial.GameplayPreferences with { ChocoboWorldMode = ChocoboWorldMode.Memoria }
            });
            ChocoboPresentationText? requirement = GameAssets.ChocoboWorldRequirementText(gameDirectory);
            if (requirement is not null && world)
            {
                session.StartChocoboWorld();
            }
            KeyboardState keys = default;
            MouseState mouse = default;
            bool focused = true;
            HostPhysicalInput input = new(true, () => focused, () => keys, () => default, () => mouse);
            using RecreateGame game = new(options, session, inputSource: input);
            game.IsFixedTimeStep = true;
            game.MaxElapsedTime = game.TargetElapsedTime;
            void Frame(params Keys[] pressed)
            {
                keys = new KeyboardState(pressed);
                game.RunOneFrame();
            }
            void Click(Point position)
            {
                mouse = default;
                Frame();
                mouse = new(position.X, position.Y, 0, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
                Frame();
            }

            void Tap(Keys key)
            {
                Frame();
                Frame(key);
                Frame();
            }

            Frame();
            MenuController menu = Read<MenuController>(game, "gameMenus");
            var events = Read<GameWorld>(game, "world").Events;
            Tap(Keys.V);
            MenuSceneTransition opening = Read<MenuSceneTransition>(game, "playerMenuTransition");
            for (int frame = 0; frame < 60 && !opening.Complete; frame++)
            {
                Frame();
            }
            Assert.True(opening.Complete);
            Assert.Equal("main", menu.ScreenId);
            Assert.True(menu.IsOpen);
            menu.SelectEntry("main", "chocobo-journey");
            Tap(Keys.X);
            Assert.Equal("chocobo-journey", menu.ScreenId);
            Assert.True(Assert.Single(menu.Entries).Enabled);
            ChocoboWorldPlayState? beforeEntry = session.ChocoboWorldPlay;
            NativePocketStationState? beforePocket = session.State.PocketStation;
            Tap(Keys.X);
            if (requirement is not null)
            {
                Assert.Equal(MenuController.ChocoboWorldRequirementScreen, menu.ScreenId);
                Assert.Contains(requirement.Fallback, menu.CurrentScreen.Details(menu));
                Assert.False(Read<bool>(game, "chocoboJourneyActive"));
                Assert.Equal(beforeEntry, session.ChocoboWorldPlay);
                Assert.Equal(beforePocket, session.State.PocketStation);
                return;
            }
            Assert.True(Read<bool>(game, "chocoboJourneyActive"));
            Assert.IsType<ChocoboJourneyNativeDisplay>(OwnerField("chocoboNativeDisplay").GetValue(game));
            Assert.NotNull(session.ChocoboWorldPlay);
            Assert.Empty(game.GraphicsDevice.GetRenderTargets());
            Assert.False(Read<VisualFrameRate>(game, "visualFrameRate").HasAwaitingPresentation);
            OwnerField("uiPreferences").SetValue(game, preferences with { ShowFps = false });
            for (int frame = 0; frame < 180 && session.ChocoboWorldPlay!.World[47] == 7; frame++)
            {
                Frame();
            }
            ChocoboWorldPlayState travel = session.ChocoboWorldPlay!;
            Assert.Equal(1, travel.World[47]);
            Assert.Equal(2, travel.Facing);

            static uint Revision(ChocoboWorldPlayState play) => BinaryPrimitives.ReadUInt32LittleEndian(play.World.AsSpan(8, 4));

            ChocoboWorldPlayState NextJourneyTick(params Keys[] pressed)
            {
                uint before = Revision(session.ChocoboWorldPlay!);
                for (int frame = 0; frame < 10; frame++)
                {
                    Frame(pressed);
                    ChocoboWorldPlayState current = session.ChocoboWorldPlay!;
                    if (Revision(current) != before)
                    {
                        return current;
                    }
                }
                throw new TimeoutException("The live journey clock did not advance.");
            }

            void CheckScreen(string filename, bool showRouteMap)
            {
                string path = Path.Combine(root, filename);
                OwnerField("pendingCapture").SetValue(game, path);
                Frame();
                Color[] ReadLcd(string field)
                {
                    Color[] pixels = new Color[Side * Side];
                    Read<Texture2D>(game, field).GetData(pixels);
                    return pixels;
                }
                AssertMonochromeViewport(path, ReadLcd("chocoboJourneyTexture"), showRouteMap ? ReadLcd("chocoboJourneyMapTexture") : null);
            }

            ChocoboWorldPlayState firstRun = NextJourneyTick(Keys.Left);
            ChocoboWorldPlayState secondRun = NextJourneyTick(Keys.Left);
            Assert.True(firstRun.TravelAccelerated);
            Assert.True(secondRun.TravelAccelerated);
            Assert.Equal(12 * (int)(Revision(secondRun) - Revision(travel)), travel.Word(16) - secondRun.Word(16));
            Assert.Equal(travel.Word(18), secondRun.Word(18));

            ChocoboWorldPlayState walk = NextJourneyTick();
            Assert.False(walk.TravelAccelerated);
            Assert.Equal(4 * (int)(Revision(walk) - Revision(secondRun)), secondRun.Word(16) - walk.Word(16));
            ChocoboWorldPlayState beforeTurn = NextJourneyTick(Keys.Up);
            Assert.Equal(2, beforeTurn.Facing);
            Assert.False(beforeTurn.TravelAccelerated);
            ChocoboWorldPlayState turned = NextJourneyTick();
            Assert.Equal(1, turned.Facing);
            Assert.Equal(4, beforeTurn.Word(16) - turned.Word(16));
            ChocoboWorldPlayState newRun = NextJourneyTick(Keys.Up);
            Assert.True(newRun.TravelAccelerated);
            Assert.Equal(turned.Word(16), newRun.Word(16));
            Assert.Equal(12 * (int)(Revision(newRun) - Revision(turned)), turned.Word(18) - newRun.Word(18));
            NextJourneyTick();

            Assert.Equal(ChocoboWorldPhase.Travel, NextJourneyTick(Keys.LeftControl).Phase);
            Assert.Equal(ChocoboWorldPhase.Travel, NextJourneyTick(Keys.RightControl).Phase);
            Assert.Equal(ChocoboWorldPhase.Status, NextJourneyTick().Phase);
            CheckScreen("status.png", showRouteMap: false);
            Assert.Equal(ChocoboWorldPhase.Status, NextJourneyTick(Keys.X).Phase);
            Assert.Equal(ChocoboWorldPhase.Travel, NextJourneyTick().Phase);
            ChocoboWorldPlayState confirm = NextJourneyTick(Keys.X, Keys.Up);
            Assert.Equal(ChocoboWorldPhase.Travel, confirm.Phase);
            Assert.False(confirm.TravelAccelerated);
            Assert.Equal(ChocoboWorldPhase.Status, NextJourneyTick().Phase);
            Assert.Equal(ChocoboWorldPhase.Status, NextJourneyTick(Keys.X).Phase);
            Assert.Equal(ChocoboWorldPhase.Travel, NextJourneyTick().Phase);

            KeyboardInput inputManager = Read<KeyboardInput>(game, "keyboard");
            ControlsProfile standard = inputManager.Profile;
            inputManager.Profile = standard.WithBinding(ControlAction.Card, ControlDevice.Keyboard, new InputChord([Keys.LeftControl, Keys.S], []));
            NextJourneyTick();
            Assert.Equal(ChocoboWorldPhase.Travel, NextJourneyTick(Keys.LeftControl).Phase);
            Assert.Equal(ChocoboWorldPhase.Travel, NextJourneyTick(Keys.LeftControl, Keys.S).Phase);
            Assert.Equal(ChocoboWorldPhase.Travel, NextJourneyTick(Keys.LeftControl).Phase);
            Assert.Equal(ChocoboWorldPhase.Travel, NextJourneyTick().Phase);
            inputManager.Profile = standard;

            CheckScreen("journey.png", showRouteMap: true);

            long fieldFrame = events.Frame;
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

            if (world == (edition == GameDataEdition.Classic))
            {
                Rectangle bounds = game.GraphicsDevice.Viewport.Bounds;
                ChocoboJourneyPaletteLayout editor = ChocoboJourneyPaletteLayout.Measure(bounds, 12);
                ChocoboJourneyPaletteLayout rgbLayout = ChocoboJourneyPaletteLayout.Measure(bounds, 5, footer: true);

                ChocoboPaletteSettings ReadPalette() => UiPreferences.Load(preferencesPath).ChocoboPalette;

                void ExpectOverlay(string expected)
                {
                    Assert.Equal(expected, OwnerField("chocoboJourneyOverlay").GetValue(game)?.ToString());
                }

                void ExpectTextureColor(string field, uint rgb)
                {
                    Color[] content = new Color[Side * Side];
                    Read<Texture2D>(game, field).GetData(content);
                    Assert.Contains(new Color((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb), content);
                }

                Tap(Keys.F2);
                ChocoboWorldPlayState palettePause = session.ChocoboWorldPlay!;
                Tap(Keys.Down);
                Tap(Keys.Down);
                Tap(Keys.X);
                ExpectOverlay("PaletteMode");
                Tap(Keys.Down);
                Tap(Keys.X);
                ExpectOverlay("PaletteEditor");
                Assert.True(ReadPalette().Custom);
                Tap(Keys.X);
                Assert.False(ReadPalette().DayNight);

                Click(editor.Row(1).Center);
                ExpectOverlay("PalettePresets");
                Click(ChocoboJourneyPaletteLayout.Measure(bounds, 4).Row(2).Center);
                ExpectOverlay("PaletteEditor");
                ChocoboPaletteSettings seaside = ReadPalette();
                Assert.Equal(ChocoboPalettePreset.Seaside, seaside.Preset);

                uint background = seaside.GetColor(ChocoboPixelRole.Background);
                uint editedBackground = background - (15u << 16);
                Click(editor.Row(2).Center);
                ExpectOverlay("PaletteColor");
                Tap(Keys.PageUp);
                Tap(Keys.Right);
                ExpectTextureColor("chocoboJourneyMapTexture", editedBackground);
                Assert.Equal(background, ReadPalette().GetColor(ChocoboPixelRole.Background));
                Tap(Keys.C);
                ExpectOverlay("PaletteEditor");
                ExpectTextureColor("chocoboJourneyMapTexture", background);

                Click(editor.Row(2).Center);
                Tap(Keys.PageUp);
                Click(rgbLayout.RgbControls(0).Increase.Center);
                Click(rgbLayout.Row(3).Center);
                Assert.Equal(editedBackground, ReadPalette().GetColor(ChocoboPixelRole.Background));

                uint editedSky = seaside.GetColor(ChocoboPixelRole.Sky) - (16u << 16);
                Click(editor.Row(3).Center);
                Tap(Keys.PageUp);
                ExpectTextureColor("chocoboJourneyTexture", editedSky);
                Click(rgbLayout.Row(3).Center);
                Assert.Equal(editedSky, ReadPalette().GetColor(ChocoboPixelRole.Sky));
                Assert.Equal(palettePause, session.ChocoboWorldPlay);

                void CheckPaletteBackground(string capture)
                {
                    OwnerField("pendingCapture").SetValue(game, capture);
                    Frame();
                    using SKBitmap frame = SKBitmap.Decode(capture);
                    var expected = new SKColor((byte)(editedBackground >> 16), (byte)(editedBackground >> 8), (byte)editedBackground);
                    Assert.Equal(expected, frame.GetPixel(frame.Width - 1, 0));
                }

                string editorCapture = Path.Combine(root, "palette-editor.png");
                CheckPaletteBackground(editorCapture);
                string? captureDirectory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_CAPTURE_DIR");
                if (captureDirectory is not null && Directory.Exists(captureDirectory))
                {
                    File.Copy(editorCapture, Path.Combine(captureDirectory, $"chocobo-palette-editor-{edition}.png"), overwrite: true);
                }
                ExpectTextureColor("chocoboJourneyTexture", editedSky);
                ExpectTextureColor("chocoboJourneyMapTexture", editedBackground);
                Tap(Keys.C);
                ExpectOverlay("PaletteMode");
                Tap(Keys.C);
                ExpectOverlay("Debug");
                Tap(Keys.X);
                ExpectOverlay("PaletteMode");
                Tap(Keys.X);
                ExpectOverlay("PaletteEditor");
                Tap(Keys.F2);
                ExpectOverlay("None");
                CheckPaletteBackground(Path.Combine(root, "palette-play.png"));
                ExpectTextureColor("chocoboJourneyTexture", editedSky);
                ExpectTextureColor("chocoboJourneyMapTexture", editedBackground);

                Tap(Keys.F2);
                ChocoboWorldPlayState audioPause = session.ChocoboWorldPlay!;
                Tap(Keys.Down);
                Tap(Keys.Down);
                Tap(Keys.Down);
                Tap(Keys.X);
                ExpectOverlay("Audio");
                ChocoboAudioSettings ReadAudio() => UiPreferences.Load(preferencesPath).ChocoboAudio;
                Assert.Equal(ChocoboAudioPreset.Classic, ReadAudio().Preset);
                Assert.Null(OwnerField("chocoboAudioTracks").GetValue(game));
                Tap(Keys.Right);
                Assert.Equal(ChocoboAudioPreset.Memoria, ReadAudio().Preset);
                Assert.Null(OwnerField("chocoboAudioTracks").GetValue(game));
                Tap(Keys.Right);
                Assert.Equal(ChocoboAudioPreset.Custom, ReadAudio().Preset);
                Tap(Keys.Down);
                Tap(Keys.Right);
                int? track = ReadAudio().Track(ChocoboAudioCue.Travel);
                Assert.NotNull(track);
                Assert.Null(ReadAudio().Track(ChocoboAudioCue.Battle));
                Tap(Keys.Up);
                Tap(Keys.Right);
                Assert.Equal(ChocoboAudioPreset.Classic, ReadAudio().Preset);
                Assert.Null(ReadAudio().Track(ChocoboAudioCue.Travel));
                Tap(Keys.Left);
                Assert.Equal(track, ReadAudio().Track(ChocoboAudioCue.Travel));
                Tap(Keys.Down);
                Tap(Keys.Left);
                Assert.Null(ReadAudio().Track(ChocoboAudioCue.Travel));
                Assert.Equal(audioPause, session.ChocoboWorldPlay);
                Tap(Keys.C);
                ExpectOverlay("Debug");
                Assert.Null(OwnerField("chocoboAudioTracks").GetValue(game));
                Click(ChocoboJourneyLayout.Measure(bounds).OverlayRow(3, 5).Center);
                ExpectOverlay("Audio");
                Tap(Keys.F2);
                ExpectOverlay("None");
            }

            void ShowCheat()
            {
                Tap(Keys.F2);
                Tap(Keys.Down);
                Tap(Keys.X);
                Assert.Equal("chocobo-claim", menu.ScreenId);
            }

            ShowCheat();
            Assert.Equal("no", menu.SelectedEntry?.Id);
            ChocoboWorldPlayState beforeCheat = session.ChocoboWorldPlay!;
            Frame();
            Assert.Equal(beforeCheat, session.ChocoboWorldPlay);
            Tap(Keys.C);
            Assert.True(Read<bool>(game, "chocoboJourneyActive"));
            Assert.Empty(session.State.ChocoboRewards.AcquiredUniqueRewardIds);
            ShowCheat();
            menu.SelectEntry("chocobo-claim", "yes");
            Tap(Keys.X);
            Assert.Equal("chocobo-claim-result", menu.ScreenId);
            Assert.Equal(4, session.State.ChocoboRewards.AcquiredUniqueRewardIds.Count);
            Tap(Keys.C);
            Assert.Equal("chocobo-journey", menu.ScreenId);
            Assert.True(Read<bool>(game, "chocoboJourneyActive"));
            ShowCheat();
            Assert.Equal("close", Assert.Single(menu.Entries).Id);
            Tap(Keys.C);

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
            Tap(Keys.Tab);
            Tap(Keys.Tab);
            Frame();
            Frame(Keys.X);
            Assert.False(Read<bool>(game, "chocoboJourneyActive"));
            Assert.Equal("chocobo-journey", menu.ScreenId);
            Assert.Equal(fieldFrame, events.Frame);
            Assert.Equal(worldFrame, session.State.World?.Frame);
            Assert.Equal(time, Read<PresentationTiming>(game, "presentationTiming").SimulationTotal);
            Assert.Equal(atb, session.State.GameplayPreferences.AtbMode);

            Tap(Keys.X);
            Assert.True(Read<bool>(game, "chocoboJourneyActive"));
            ChocoboJourneyLayout journeyLayout = ChocoboJourneyLayout.Measure(game.GraphicsDevice.Viewport.Bounds, showRouteMap: true);
            Click(journeyLayout.RouteMap.Center);
            Assert.True(Read<bool>(game, "chocoboJourneyActive"));
            Assert.Equal("Actions", OwnerField("chocoboJourneyOverlay").GetValue(game)?.ToString());
            Click(journeyLayout.OverlayRow(2).Center);
            Assert.False(Read<bool>(game, "chocoboJourneyActive"));
            Assert.True(Read<bool>(game, "previousUiMousePressed"));
            Frame();
            Assert.Equal("chocobo-journey", menu.ScreenId);
            mouse = default;

            Tap(Keys.X);
            Assert.True(Read<bool>(game, "chocoboJourneyActive"));
            Tap(Keys.C);
            Tap(Keys.Down);
            Tap(Keys.X);
            Assert.Equal("chocobo-journey-home", menu.ScreenId);
            Assert.Equal("cancel", menu.SelectedEntry?.Id);
            Assert.True(Assert.Single(menu.Entries, entry => entry.Id == "home").Enabled);
            Tap(Keys.V);
            Assert.Equal("chocobo-journey", menu.ScreenId);
            Assert.True(Read<bool>(game, "chocoboJourneyActive"));
            Tap(Keys.C);
            Tap(Keys.Down);
            Tap(Keys.X);
            Assert.Equal("chocobo-journey-home", menu.ScreenId);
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

    private static void AssertMonochromeViewport(string path, Color[] lcd, Color[]? map)
    {
        using SKBitmap frame = SKBitmap.Decode(path);
        Rectangle viewport = new(0, 0, frame.Width, frame.Height);
        ChocoboJourneyLayout layout = ChocoboJourneyLayout.Measure(viewport, showRouteMap: map is not null);
        int scale = layout.Display.Width / Side;
        if (map is not null)
        {
            Assert.Contains(Color.Black, map);
            Assert.Contains(Color.White, map);
            Assert.False(lcd.SequenceEqual(map));
        }
        Assert.True(scale > 0);
        Assert.Contains(Color.Black, lcd);
        Assert.Contains(Color.White, lcd);
        Assert.All(lcd, pixel => Assert.True(pixel == Color.Black || pixel == Color.White));

        for (int y = 0; y < frame.Height; y++)
        {
            for (int x = 0; x < frame.Width; x++)
            {
                SKColor expected = SKColors.White;
                bool insideMap = layout.RouteMap.Contains(x, y);
                Rectangle display = insideMap ? layout.RouteMap : layout.Display;
                if (display.Contains(x, y))
                {
                    int lcdX = (x - display.X) / scale;
                    int lcdY = (y - display.Y) / scale;
                    expected = (insideMap ? map! : lcd)[lcdY * Side + lcdX] == Color.Black ? SKColors.Black : SKColors.White;
                }
                SKColor actual = frame.GetPixel(x, y);
                if (actual != expected)
                {
                    Assert.Fail($"Unexpected viewport pixel at ({x}, {y}). Expected {expected}, found {actual}.");
                }
            }
        }
    }

    private static FieldInfo OwnerField(string name) => typeof(RecreateGame).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static T Read<T>(RecreateGame host, string field) => Assert.IsType<T>(OwnerField(field).GetValue(host));
}
