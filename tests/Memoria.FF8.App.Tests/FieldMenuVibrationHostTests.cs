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
    [Fact]
    public void Rejected_field_menu_preserves_rumble_and_accepted_menu_stops_it_through_return()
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
            HostPhysicalInput input = new(true, () => true, () => keys, () => default, () => default);
            using RecreateGame host = new(options, session, inputSource: input);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            host.RunOneFrame();
            host.SetWindowActive(true);
            MenuController menu = Assert.IsType<MenuController>(typeof(RecreateGame).GetField("gameMenus", flags)!.GetValue(host));
            MethodInfo update = typeof(RecreateGame).GetMethod("Update", flags)!;
            TimeSpan step = PresentationTiming.SimulationStep;
            TimeSpan total = TimeSpan.Zero;
            void Frame(params Keys[] pressed)
            {
                keys = new KeyboardState(pressed);
                total += step;
                update.Invoke(host, [new GameTime(total, step)]);
                Assert.False((bool)typeof(RecreateGame).GetField("fieldFaulted", flags)!.GetValue(host)!, (string?)typeof(RecreateGame).GetField("error", flags)!.GetValue(host));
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
            Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);
            Assert.True(world.Events.CanOpenFieldMenu);
            NativeVibrationEnqueue pulse = session.VibrationProcess!.Enqueue(assets.ReadVibrationProfiles().Field, 32, 1);
            NativeVibrationProcessState playing = pulse.State.Advance(4);
            session.SetVibrationProcess(playing);
            Assert.True(playing.IsPlaying(pulse.Handle));
            Assert.Equal((byte)192, playing.Ports[0].RequestedA);
            Frame();
            Assert.Equal((ushort)(192 * 257), output.Low);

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
            Frame(Keys.V);
            Assert.Equal("main", menu.ScreenId);
            Assert.True(menu.IsOpen);
            Assert.All(session.VibrationProcess!.Slots, slot => Assert.Equal(0, slot.Priority));
            Assert.All(session.VibrationProcess.Ports, port => Assert.Equal(new NativeVibrationPort(0, 0, true), port));
            Assert.Equal(((ushort)0, (ushort)0), output);

            Frame();
            Frame(Keys.V);
            Frame();
            Assert.False(menu.IsOpen);
            Assert.Equal(SceneKind.Field, session.State.Scene);
            Assert.True(world.Events.CanOpenFieldMenu);
            Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);
            Frame();
            Assert.False(session.VibrationProcess!.IsPlaying(pulse.Handle));
            Assert.Equal(((ushort)0, (ushort)0), output);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(testContext);
            directory.Delete(recursive: true);
        }
    }
}
