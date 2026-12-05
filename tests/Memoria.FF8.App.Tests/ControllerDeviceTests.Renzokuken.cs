using System.Reflection;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using SDL3;

namespace Memoria.FF8.App.Tests;

public sealed partial class ControllerDeviceTests
{
    [Theory]
    [InlineData(false, "PS5")]
    [InlineData(true, "XboxOne")]
    public void Installed_Renzokuken_shoulder_press_on_the_last_visible_callback_reaches_SDL_rumble(bool practice, string controllerType)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "An installed-game graphics host is required.");
        string gameDirectory = TestResources.GameDirectory;
        DirectoryInfo directory = Directory.CreateTempSubdirectory("memoria-renzokuken-host-");
        SynchronizationContext? testContext = SynchronizationContext.Current;
        try
        {
            using SdlSession sdl = new();
            using VirtualGamepad pad = new(controllerType);
            LaunchOptions options = new()
            {
                GameDirectory = gameDirectory,
                ResourceLanguage = "en",
                MuteAudio = true,
                AchievementsLocalOnly = true,
                Width = 640,
                Height = 480,
                ResolutionSpecified = true,
                ControlDirectory = Path.Combine(directory.FullName, "controls"),
                SettingsDirectory = directory.FullName,
                IsolatedMods = true,
                ModsDirectory = Path.Combine(directory.FullName, "mods"),
                SavePath = Path.Combine(directory.FullName, "unused.json")
            };
            GameSession battleSession = GameWorld.CreateColdProcess(options);
            GameSession hostSession = practice ? GameWorld.CreateColdProcess(options) : battleSession;
            ControllerDevice? device = null;
            HostPhysicalInput input = new(true, () => true, () => default, () => device?.Read() ?? default, () => default);
            using RecreateGame host = new(options, hostSession, inputSource: input);
            const BindingFlags hostFlags = BindingFlags.Instance | BindingFlags.NonPublic;
            host.RunOneFrame();
            typeof(RecreateGame).GetMethod("EndStartup", hostFlags)!.Invoke(host, null);
            device = Assert.IsType<ControllerDevice>(typeof(RecreateGame).GetField("controller", hostFlags)!.GetValue(host));
            host.SetWindowActive(true);
            MethodInfo update = typeof(RecreateGame).GetMethod("Update", hostFlags)!;
            TimeSpan step = PresentationTiming.SimulationStep;
            TimeSpan total = TimeSpan.Zero;
            void HostTick()
            {
                total += step;
                update.Invoke(host, [new GameTime(total, step)]);
                Assert.False((bool)typeof(RecreateGame).GetField("fieldFaulted", hostFlags)!.GetValue(host)!, (string?)typeof(RecreateGame).GetField("error", hostFlags)!.GetValue(host));
            }
            HostTick();
            HostTick();

            battleSession.StartNewGame();
            using GameWorld world = new(battleSession, gameDirectory);
            NativeLimitProgress limits = Assert.IsType<NativeLimitProgress>(battleSession.State.LimitProgress);
            battleSession.SetLimitProgress(limits with { Options978 = (ushort)(Assert.IsType<ushort>(limits.Options978) & ~0x8001) });
            const string squall = "party-0";
            DiagnosticCharacterPreparation character = new(0, 0, [], [0]) { HitPoints = 1, Weapon = 0 };
            BattleSession battle = world.StartDiagnosticBattle(new(94, 0, 0x80, 0, 0) { BattleMusic = 5, PrimaryMusicChannel = -1, Fixture = new([new(0, true)], [character], true) });
            battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: squall);
            battle.SetGunbladeMode(BattleGunbladeMode.Manual);
            for (int callback = 0; callback < 480 && !battle.CanChoosePlayerCommand(squall); callback++)
            {
                world.ApplyBattleInput(new(BattleInputKind.Tick));
            }
            Assert.True(battle.CanChoosePlayerCommand(squall));
            Assert.True(battle.SelectDiagnosticLimit(squall, new(1, 4, 256)).Accepted);
            string enemy = battle.Combatants.First(actor => !actor.IsPlayer).Id;
            world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: squall, TargetId: enemy, Ability: BattleAbility.LimitBreak, ActionId: 5 << 16));
            for (int callback = 0; callback < 1000 && !battle.GunbladeTriggerWindowOpen; callback++)
            {
                world.ApplyBattleInput(new(BattleInputKind.Tick));
            }
            Assert.True(battle.GunbladeTriggerWindowOpen);
            if (practice)
            {
                typeof(RecreateGame).GetField("debugBattle", hostFlags)!.SetValue(host, battle);
            }
            else
            {
                typeof(RecreateGame).GetField("world", hostFlags)!.SetValue(host, world);
            }
            try
            {
                // R2/RT is the camera/escape binding even while the trigger hit window is active.
                pad.Axis(SDL.GamepadAxis.RightTrigger, short.MaxValue);
                HostTick();
                Assert.True(battle.GunbladeTriggerWindowOpen);
                Assert.Equal(((ushort)0, (ushort)0), pad.LastRumble);

                pad.Axis(SDL.GamepadAxis.RightTrigger, short.MinValue);
                static bool IsLastWindowCallback(NativeBattleTriggerWidget? widget)
                {
                    return widget is { Input.ContactIndex: 0 } && widget.Input.PoseClock + widget.Input.SubframeClock - widget.Block.Timeline.InputThresholds[0] is >= 24 and <= 27;
                }
                bool NextHostTickClosesWindow()
                {
                    NativeBattleGraphicsState graphics = battle.Presentation!.Graphics;
                    return IsLastWindowCallback(graphics.TriggerWidget) && BattlePresentationTiming.Advance(graphics.PresentationSubticks, graphics.PresentationHalfSubtick, step).Callbacks == 1;
                }
                for (int frame = 0; frame < 24 && !NextHostTickClosesWindow(); frame++)
                {
                    HostTick();
                }
                Assert.True(NextHostTickClosesWindow());
                Assert.True(battle.GunbladeTriggerWindowOpen);
                pad.Button(SDL.GamepadButton.RightShoulder, true);
                HostTick();
                Assert.Equal(((ushort)(240 * 257), ushort.MaxValue), pad.LastRumble);
                Assert.Equal((byte)240, battle.NativeVibrationProcess!.Ports[0].RequestedA);
                pad.Button(SDL.GamepadButton.RightShoulder, false);

                // Both paths retain the authored pattern through its silent terminal publication.
                List<byte> largeMotor = [battle.NativeVibrationProcess.Ports[0].RequestedA];
                long previous = battle.NativeHostCallbacks!.Value;
                for (int frame = 0; frame < 40 && largeMotor.Count < 8; frame++)
                {
                    HostTick();
                    long current = battle.NativeHostCallbacks!.Value;
                    if (current != previous)
                    {
                        Assert.Equal(previous + 1, current);
                        largeMotor.Add(battle.NativeVibrationProcess.Ports[0].RequestedA);
                        previous = current;
                    }
                }
                Assert.Equal(new byte[] { 240, 240, 220, 200, 180, 160, 2, 0 }, largeMotor);
                Assert.Equal(((ushort)0, (ushort)0), pad.LastRumble);
            }
            finally
            {
                typeof(RecreateGame).GetField("world", hostFlags)!.SetValue(host, null);
                typeof(RecreateGame).GetField("debugBattle", hostFlags)!.SetValue(host, null);
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(testContext);
            directory.Delete(recursive: true);
        }
    }
}
