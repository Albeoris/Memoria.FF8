using System.Diagnostics;
using System.Reflection;
using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class FieldBattleAudioHostTests
{
    [Fact]
    public void Ordinary_graphical_host_keeps_the_field_loop_after_natural_victory_and_results()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "An installed-game graphics host is required.");
        string directory = TestResources.GameDirectory;
        string source = TestResources.FixturePath("field-loop-battle-return");
        string temporary = Path.Combine(TestResources.ArtifactDirectory, "field-battle-audio-host");
        using GameResourceHost initialResources = new(directory, applicationBaseDirectory: temporary, watch: false, modsDirectory: Path.Combine(temporary, "Mods"));
        using GameAssets initialAssets = new(directory, resources: initialResources.Resources, modelOverrides: initialResources);
        GameSession session = new(PlayerStateLoader.Load(source, directory, sharedAssets: initialAssets, resources: initialResources.Resources, modelOverrides: initialResources, readGameplayPolicy: () => initialResources.GameplayPolicy));
        session.SetFullBattlePlaythrough(true);
        LaunchOptions options = new()
        {
            GameDirectory = directory,
            InitialState = session.State,
            ResourceLanguage = "en",
            AchievementsLocalOnly = true,
            Width = 640,
            Height = 480,
            ResolutionSpecified = true,
            SettingsDirectory = temporary,
            IsolatedMods = true,
            ModsDirectory = Path.Combine(temporary, "Mods"),
            SavePath = Path.Combine(temporary, "unused.sav")
        };
        Assert.True(options.AudioEnabled);
        HostPhysicalInput input = new(true, () => true, () => default, () => new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, []), () => default);
        SynchronizationContext? context = SynchronizationContext.Current;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        try
        {
            using RecreateGame host = new(options, session, inputSource: input);
            PcmMixer mixer = new();
            FieldInfo sharedOutput = typeof(GamePresentationHost).GetField("audioOutput", flags)!;
            Assert.IsType<PcmAudioOutput>(sharedOutput.GetValue(host)).Dispose();
            PcmAudioOutput output = new(mixer);
            sharedOutput.SetValue(host, output);
            host.RunOneFrame();
            host.SetWindowActive(true);
            MethodInfo update = typeof(RecreateGame).GetMethod("Update", flags)!;
            TimeSpan step = TimeSpan.FromSeconds(1d / 60);
            TimeSpan total = TimeSpan.Zero;
            for (int frame = 0; frame < 3; frame++)
            {
                total += step;
                update.Invoke(host, [new GameTime(total, step)]);
                Assert.False((bool)typeof(RecreateGame).GetField("fieldFaulted", flags)!.GetValue(host)!, (string?)typeof(RecreateGame).GetField("error", flags)!.GetValue(host));
            }
            GameWorld world = Assert.IsType<GameWorld>(typeof(RecreateGame).GetField("world", flags)!.GetValue(host));
            FieldAudioPresentation audio = Assert.IsType<FieldAudioPresentation>(typeof(RecreateGame).GetField("fieldAudio", flags)!.GetValue(host));
            Assert.Same(output, typeof(FieldAudioPresentation).GetProperty("Sound", flags)!.GetValue(audio));
            GameplaySaveFieldLoopSound retained = Assert.Single(world.Events.Scene.GameplayLoopSounds.Values);
            MethodInfo draw = typeof(RecreateGame).GetMethod("DrawGameFrame", flags)!;
            MethodInfo beginDraw = typeof(GamePresentationHost).GetMethod("BeginDraw", flags)!;
            MethodInfo endDraw = typeof(GamePresentationHost).GetMethod("EndDraw", flags)!;
            MethodInfo command = typeof(RecreateGame).GetMethod("ApplyBattleCommand", flags)!;
            short[] samples = new short[1470];
            int draws = 0;
            void Frame()
            {
                host.SetWindowActive(true);
                total += step;
                update.Invoke(host, [new GameTime(total, step)]);
                Assert.False((bool)typeof(RecreateGame).GetField("fieldFaulted", flags)!.GetValue(host)!, (string?)typeof(RecreateGame).GetField("error", flags)!.GetValue(host));
                if ((bool)beginDraw.Invoke(host, [])!)
                {
                    draw.Invoke(host, [new GameTime(total, step)]);
                    endDraw.Invoke(host, []);
                    draws++;
                }
                mixer.Render(samples);
            }
            Frame();
            Assert.Contains(audio.CapturePresentationSounds(0), voice => voice.Voice == retained.Voice);
            ushort formation = world.Field!.RandomEncounters!.Formations[0];
            string hash = world.Events.Capture().GetProperty("ProgramHash").GetString()!;
            session.SetRandomEncounters(new(true, session.State.RandomEncounters!.Native, new(SceneKind.Field, world.Events.FieldId, world.Events.Frame, formation, hash)));
            // Controlled scheduling establishes the occurrence that ordinary field movement normally publishes.
            typeof(GameWorld).GetMethod("ObservePendingBattle", flags)!.Invoke(world, []);
            Stopwatch timeout = Stopwatch.StartNew();
            BattleSession? battle = null;
            int attacks = 0;
            bool returned = false;
            for (int frame = 0; frame < 8000 && !returned && timeout.Elapsed < TimeSpan.FromMinutes(2); frame++)
            {
                Frame();
                if (world.Battle is { } active)
                {
                    battle = active;
                    if (active.ReadyPlayerCommandOrder.FirstOrDefault() is { } actor && active.Combatants.FirstOrDefault(target => !target.IsPlayer && target.IsActive && target.IsAlive && !target.Untargetable) is { } target)
                    {
                        command.Invoke(host, [new BattleInput(BattleInputKind.Attack, ActorId: actor.Id, TargetId: target.Id) { ForcePhysical = true }]);
                        attacks++;
                    }
                    if (active.CanReturnToField && typeof(RecreateGame).GetField("battleHud", flags)!.GetValue(host) is BattleHudController hud)
                    {
                        hud.Navigate(MenuInput.Confirm);
                    }
                }
                returned = battle is not null && world.Battle is null;
            }
            Assert.True(returned, "The ordinary graphical battle did not finish its natural victory and results within the bounded host frames.");
            Assert.True(attacks > 0);
            Assert.True(draws > 0);
            Assert.Equal(BattleOutcome.Victory, battle!.Outcome);
            Assert.Null(battle.DebugOutcome);
            Stopwatch continuation = Stopwatch.StartNew();
            int audible = 0;
            while (continuation.Elapsed < TimeSpan.FromSeconds(10))
            {
                Frame();
                audible += samples.Any(sample => sample != 0) ? 1 : 0;
                Thread.Sleep(10);
            }
            Assert.True(audible > 0);
            Assert.Equal(retained, Assert.Single(world.Events.Scene.GameplayLoopSounds.Values));
            Assert.Contains(audio.CapturePresentationSounds(0), voice => voice.Voice == retained.Voice && voice.SampleIndex == EventEngine.MapGlobalSoundSample(retained.EffectId) && voice.Position.StartPoint == 1);
            audio.SetOutputPreferences(0, 100, 0);
            audio.Update();
            Assert.All(audio.CapturePresentationSounds(0), voice => Assert.Equal(retained.Voice, voice.Voice));
            short[] ambience = new short[8820];
            for (int block = 0; block < 4; block++)
            {
                mixer.Render(ambience);
                Assert.Contains(ambience, sample => sample != 0);
            }
            Assert.Null(audio.Error);
            TestContext.Current.TestOutputHelper!.WriteLine($"Ordinary graphical host: formation {formation}, physical attacks {attacks}, native callbacks {battle.NativeHostCallbacks}, audible output callbacks {audible}; field loop remains in the host's shared mixer.");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }
}
