using System.Reflection;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class FieldMenuVibrationHostTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public void Rejected_field_menu_preserves_rumble_and_accepted_menu_stops_it_through_return(bool controllerInput, bool cancelToClose, bool worldMap)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "An installed-game graphics host is required.");
        string gameDirectory = TestResources.GameDirectory;
        DirectoryInfo directory = Directory.CreateTempSubdirectory("memoria-field-menu-rumble-");
        SynchronizationContext? testContext = SynchronizationContext.Current;
        try
        {
            using GameAssets assets = new(gameDirectory);
            GameplaySaveComponentDocument initial = GameplaySaveFieldPartyResumeTests.ThreePartyDocument(assets);
            GameSession session = new(GameplaySaveSessionLoader.Restore(initial, gameDirectory, assets));
            if (worldMap)
            {
                session.Restore(session.State with { Scene = SceneKind.WorldMap, EventState = null, WorldArrival = new WorldTransition(0, 0, 0), WorldEntryMemory = session.State.WorldEntryMemory!.WriteBytes(256, 2, 17) });
                using WorldMapScene initialization = new(session, gameDirectory);
            }

            LaunchOptions options = new()
            {
                GameDirectory = gameDirectory,
                InitialState = session.State,
                ResourceLanguage = "en",
                MuteAudio = true,
                AchievementsLocalOnly = true,
                Width = 640,
                Height = 480,
                ResolutionSpecified = true,
                ControlDirectory = Path.Combine(directory.FullName, "controls"),
                ControlStep = true,
                SettingsDirectory = directory.FullName,
                IsolatedMods = true,
                ModsDirectory = Path.Combine(directory.FullName, "mods"),
                SavePath = Path.Combine(directory.FullName, "unused.sav")
            };
            KeyboardState keys = default;
            GamePadState pad = new(Vector2.Zero, Vector2.Zero, 0, 0, []);
            HostPhysicalInput input = new(true, () => true, () => keys, () => pad, () => default);
            using RecreateGame host = new(options, session, inputSource: input);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            host.RunOneFrame();
            host.SetWindowActive(true);
            typeof(RecreateGame).GetField("uiPreferences", flags)!.SetValue(host, new UiPreferences { MenuPresentation = controllerInput ? MenuPresentation.Vector : MenuPresentation.Classic });
            MenuController menu = Assert.IsType<MenuController>(typeof(RecreateGame).GetField("gameMenus", flags)!.GetValue(host));
            MethodInfo update = typeof(RecreateGame).GetMethod("Update", flags)!;
            MethodInfo draw = typeof(RecreateGame).GetMethod("DrawGameFrame", flags)!;
            MethodInfo beginDraw = typeof(GamePresentationHost).GetMethod("BeginDraw", flags)!;
            MethodInfo endDraw = typeof(GamePresentationHost).GetMethod("EndDraw", flags)!;
            TimeSpan step = PresentationTiming.SimulationStep;
            TimeSpan total = TimeSpan.Zero;
            void Frame(params Keys[] pressed)
            {
                keys = controllerInput ? default : new KeyboardState(pressed);
                pad = controllerInput ? new(Vector2.Zero, Vector2.Zero, 0, 0, pressed.Select(key => key == Keys.V ? Buttons.Y : key == Keys.C ? Buttons.B : Buttons.A).ToArray()) : default;
                total += step;
                update.Invoke(host, [new GameTime(total, step)]);
                Assert.False((bool)typeof(RecreateGame).GetField("fieldFaulted", flags)!.GetValue(host)!, (string?)typeof(RecreateGame).GetField("error", flags)!.GetValue(host));
            }
            double Brightness(bool center = false)
            {
                Assert.True((bool)beginDraw.Invoke(host, [])!);
                draw.Invoke(host, [new GameTime(total, step)]);
                Color[] pixels = new Color[host.GraphicsDevice.PresentationParameters.BackBufferWidth * host.GraphicsDevice.PresentationParameters.BackBufferHeight];
                host.GraphicsDevice.GetBackBufferData(pixels);
                endDraw.Invoke(host, []);
                int width = host.GraphicsDevice.PresentationParameters.BackBufferWidth;
                int height = host.GraphicsDevice.PresentationParameters.BackBufferHeight;
                return center ? Enumerable.Range(height / 4, height / 2).SelectMany(y => pixels.AsSpan(y * width + width / 4, width / 2).ToArray()).Average(color => color.R + color.G + color.B) : pixels.Skip(width * (height / 8)).Average(color => color.R + color.G + color.B);
            }

            (ushort Low, ushort High) output = default;
            ControllerFeedback feedback = new((low, high) =>
            {
                output = (low, high);
                return true;
            });
            typeof(RecreateGame).GetField("controllerFeedback", flags)!.SetValue(host, feedback);
            Frame();
            Frame();
            Assert.False(menu.IsOpen);
            GameWorld world = Assert.IsType<GameWorld>(typeof(RecreateGame).GetField("world", flags)!.GetValue(host));
            if (!worldMap)
            {
                Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);
                Assert.True(world.Events.CanOpenFieldMenu);
                // This isolated menu fixture starts after the field loader, before its scripted fade-in.
                session.SetFieldFade(session.FieldFade!.ResetPhysicalForLoader());
            }
            NativeVibrationEnqueue pulse = session.VibrationProcess!.Enqueue(assets.ReadVibrationProfiles().Field, 32, 1);
            NativeVibrationProcessState playing = pulse.State.Advance(4);
            session.SetVibrationProcess(playing);
            Assert.True(playing.IsPlaying(pulse.Handle));
            Assert.Equal((byte)192, playing.Ports[0].RequestedA);
            Frame();
            Assert.Equal((ushort)(192 * 257), output.Low);

            if (!worldMap)
            {
                PropertyInfo menuEnabled = typeof(SceneEventState).GetProperty(nameof(SceneEventState.MenuEnabled))!;
                menuEnabled.SetValue(world.Events.Scene, false);
                Assert.False(world.Events.CanOpenFieldMenu);
                Frame(Keys.V);
                Assert.False(menu.IsOpen);
                Assert.Same(playing, session.VibrationProcess);
                Assert.Equal((ushort)(192 * 257), output.Low);
                Frame();
                menuEnabled.SetValue(world.Events.Scene, true);
                Assert.True(world.Events.CanOpenFieldMenu);
            }
            Frame(Keys.V);
            Assert.False(menu.IsOpen);
            MenuSceneTransition transition = Assert.IsType<MenuSceneTransition>(typeof(RecreateGame).GetField("playerMenuTransition", flags)!.GetValue(host));
            Assert.Equal(0, transition.BlackOpacity);
            if (!worldMap)
            {
                Assert.All(session.VibrationProcess!.Slots, slot => Assert.Equal(0, slot.Priority));
                Assert.All(session.VibrationProcess.Ports, port => Assert.Equal(new NativeVibrationPort(0, 0, true), port));
            }
            Assert.Equal(((ushort)0, (ushort)0), output);

            GameState paused = session.State;
            double sourceBrightness = Brightness();
            Assert.True(sourceBrightness > 1, $"Outgoing field must be visible ({sourceBrightness}).");
            for (int frame = 0; frame < 8; frame++)
            {
                Frame(Keys.V, Keys.X);
            }
            double outgoingBrightness = Brightness();
            Assert.InRange(outgoingBrightness, 0, sourceBrightness * .8);
            for (int frame = 0; frame < 8; frame++)
            {
                Frame(Keys.V, Keys.X);
            }
            Assert.True(menu.IsOpen);
            Assert.Equal("main", menu.ScreenId);
            Assert.Equal(1, transition.BlackOpacity);
            Assert.InRange(Brightness(center: true), 0, 1);
            Assert.Same(paused, session.State);
            for (int frame = 0; frame < 8; frame++)
            {
                Frame(Keys.V, Keys.X);
            }
            double incomingBrightness = Brightness();
            for (int frame = 0; frame < 8; frame++)
            {
                Frame(Keys.V, Keys.X);
            }
            double menuBrightness = Brightness();
            Assert.True(menuBrightness > incomingBrightness * 1.5, $"Menu reveal brightness must increase: half={incomingBrightness}, full={menuBrightness}.");
            Assert.Null(typeof(RecreateGame).GetField("playerMenuTransition", flags)!.GetValue(host));
            Assert.True(menu.IsOpen);
            Assert.Equal("main", menu.ScreenId);

            Frame();
            Frame(cancelToClose ? Keys.C : Keys.V);
            Assert.True(menu.IsOpen);
            for (int frame = 0; frame < 16; frame++)
            {
                Frame();
            }
            Assert.False(menu.IsOpen);
            Assert.InRange(Brightness(center: true), 0, 1);
            for (int frame = 0; frame < 16; frame++)
            {
                Frame(Keys.X);
            }
            Assert.Same(paused, session.State);
            Frame();
            Assert.Equal(worldMap ? SceneKind.WorldMap : SceneKind.Field, session.State.Scene);
            if (!worldMap)
            {
                Assert.True(world.Events.CanOpenFieldMenu);
                Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);
            }
            Frame();
            if (!worldMap)
            {
                Assert.False(session.VibrationProcess!.IsPlaying(pulse.Handle));
                Assert.Equal(((ushort)0, (ushort)0), output);
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(testContext);
            directory.Delete(recursive: true);
        }
    }
}
