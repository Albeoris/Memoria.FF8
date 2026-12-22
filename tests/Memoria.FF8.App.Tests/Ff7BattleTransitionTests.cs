using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7BattleTransitionTests
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "animations")]
    private static extern ref readonly Ff7BattleAnimationResources? Animations(Ff7BattleSession battle);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Encounter_swirl_freezes_battle_and_results_fade_back_to_the_source(bool world, bool victory)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7), "Requires the original FFVII installation.");
        string fixture = TestResources.FixturePath(world ? "App.Tests.Ff7BattleTransitionTests.World" : "App.Tests.Ff7BattleTransitionTests.Field");
        CombinedSessionSave saved = Assert.IsType<CombinedSessionSave>(CrossoverSaveAdapter.ReadEnvelope(fixture));
        Assert.Equal(world, saved.Ff7!.World is not null);
        Assert.True(saved.Ff7.Progress.FullCombatEnabled);

        string directory = TestResources.ArtifactFile(world ? "world" : victory ? "field-victory" : "field");
        Directory.CreateDirectory(directory);
        const int width = 800, height = 600;
        new UiPreferences { WindowWidth = width, WindowHeight = height, WorldFps = 60, FieldFps = 60, BattleFps = 60, VSync = false }.Save(new GlobalSettingsPaths(isolatedDirectory: directory).UiPreferencesPath);
        LaunchOptions options = new() { GameDirectory = TestResources.GameDirectory, Ff7GameDirectory = ff7, SettingsDirectory = directory, SavePath = Path.Combine(directory, "unused"), ControlDirectory = Path.Combine(directory, "control"), ControlExclusive = true, Width = width, Height = height, ResolutionSpecified = true, MuteAudio = true, ExitAfterSeconds = 45 };
        KeyboardState keys = default;
        HostPhysicalInput input = new(true, () => true, () => keys, () => default, () => default);
        using RecreateGame game = new(options, GameSession.CreateColdProcess(), initialCrossover: saved, inputSource: input);
        int frames = 0;
        int heldFrames = 0;
        long sourceTick = -1;
        long initialBattleTick = -1;
        WeakReference? releasedBattle = null;
        WeakReference? releasedAnimations = null;
        bool encounterRequested = false;
        bool exitDarkened = false;
        bool resultFadeDarkened = false;
        bool resultFadeBlack = false;
        bool returnedBlack = false;
        bool finished = false;
        Color[]? captured = null;
        Color[]? feedback = null;
        game.PresentedFrameObserver = (_, _, _, _) =>
        {
            if (finished || game.ActiveFf7Scene is not { Session: { } session } scene)
            {
                return;
            }
            Assert.Null(scene.Error);
            if (!encounterRequested)
            {
                if (++frames != 36)
                {
                    return;
                }
                encounterRequested = true;
                Assert.Null(session.Battle);
                if (session.World is { } source)
                {
                    ushort formation = (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(source.Resources.ReadRequired("enc_w.bin").AsSpan(0xA2)) & 1023);
                    source.Execute(new(source.Process.Vm.NextRequestId, -1, -1, 0, new(WorldOperation.Battle, [formation])));
                }
                else
                {
                    ushort formation = PcFieldEncounterTable.Read(session.Field.Container.GetSection(PcFieldSectionKind.Encounters).Span).Where(table => table.Enabled).SelectMany(table => table.Standard).First(encounter => encounter.Frequency > 0).Formation;
                    session.Host.StartEncounter(new(0x70001, 0, 7, 0, new FieldBattleCommand(formation)), 0);
                }
                return;
            }
            if (session.Battle is { } battle)
            {
                releasedBattle ??= new WeakReference(battle);
                releasedAnimations ??= new WeakReference(Assert.IsType<Ff7BattleAnimationResources>(Animations(battle)));
                long tick = session.World?.PresentationTick ?? session.Host.Process.Tick;
                if (initialBattleTick < 0)
                {
                    initialBattleTick = battle.Tick;
                    sourceTick = tick;
                    if (victory)
                    {
                        scene.ApplyAutoPlayCommand("start");
                    }
                }
                Assert.Equal(sourceTick, tick);
                if (battle.Tick == initialBattleTick)
                {
                    heldFrames++;
                    if (heldFrames == 1)
                    {
                        captured = ReadPixels();
                    }
                    if (heldFrames == 36)
                    {
                        feedback = ReadPixels();
                    }
                }
                else if (battle.ResultReady)
                {
                    Assert.Equal(victory ? Ff7BattleOutcome.Victory : Ff7BattleOutcome.Escaped, battle.Outcome);
                    if (!victory)
                    {
                        keys = new(Keys.Enter);
                    }
                    resultFadeDarkened |= scene.BattleResultsExitAlpha is > 0 and < 255;
                    resultFadeBlack |= scene.BattleResultsExitAlpha == 255;
                }
                else if (!victory && !battle.IntroActive && battle.Outcome == Ff7BattleOutcome.Fighting)
                {
                    Assert.True(battle.CanAttemptEscape, $"Selected formation {battle.Formation.FormationId} must admit the escape used in this test.");
                    keys = scene.KeysForActions([ControlAction.CameraLeft, ControlAction.CameraRight]);
                }
                exitDarkened |= battle.ExitFadeAlpha is > 0 and < 255;
                return;
            }
            if (initialBattleTick < 0)
            {
                return;
            }
            keys = default;
            Assert.True(exitDarkened);
            Assert.Equal(world, session.World is not null);
            byte alpha = world ? (byte)session.World!.Process.FadeDisplayedAlpha : (byte)((session.Host.Process.FadeState?.QuadColorArgb ?? 0) >> 24);
            returnedBlack |= alpha == 255;
            if (alpha != 0 || !session.CanCaptureCheckpoint)
            {
                return;
            }
            Assert.True(returnedBlack);
            Assert.NotNull(releasedBattle);
            Assert.NotNull(releasedAnimations);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.False(releasedBattle.IsAlive, "The active scene still retains the previous battle after field or world return.");
            Assert.False(releasedAnimations.IsAlive, "Decoded models and animation clips survived the return to exploration.");
            Assert.Equal(victory, resultFadeDarkened);
            Assert.Equal(victory, resultFadeBlack);
            Assert.Equal(saved.Ff7.Progress.BattleEscapes + (victory ? 0 : 1), session.Progress.BattleEscapes);
            Assert.Equal(saved.Ff7.Progress.CompletedBattles.Length + (victory ? 1 : 0), session.Progress.CompletedBattles.Length);
            Assert.NotNull(captured);
            Assert.NotNull(feedback);
            Assert.Contains(captured, color => color.R + color.G + color.B > 0);
            Assert.Contains(feedback, color => color.R + color.G + color.B > 0);
            Assert.False(captured.SequenceEqual(feedback));
            string returned = Path.Combine(directory, "ff7-battle-return.ffsave");
            CombinedSessionCodec.Save(returned, scene.Capture());
            using FileStream checkpoint = File.OpenRead(returned);
            using Ff7Session restored = Ff7Session.Restore(Ff7Installation.Discover(ff7!), CombinedSessionCodec.Read(checkpoint).Ff7!);
            Assert.Equal(session.Progress.BattleEscapes, restored.Progress.BattleEscapes);
            Assert.Equal(session.FieldGeneration, restored.FieldGeneration);
            restored.AdvanceTick(advanceClock: false);
            Assert.Null(restored.Battle);
            Assert.Equal(session.Progress.BattleEscapes, restored.Progress.BattleEscapes);
            var formations = (Victory: session.Progress.CompletedBattles.LastOrDefault()?.Formation, World: session.Progress.WorldBattleResults.LastOrDefault()?.Formation, Field: session.Progress.FieldBattleResults?.LastOrDefault()?.Formation);
            TestContext.Current.TestOutputHelper!.WriteLine($"Formation {(victory ? formations.Victory : world ? formations.World : formations.Field)} returned to {session.Field.Name}, field callback {session.Host.Process.Tick}, world callback {session.World?.PresentationTick}.");
            finished = true;
            game.ExitGame();
        };
        game.Run();
        Assert.True(finished, $"Timed out observing the FFVII transition after {heldFrames} frozen battle presents.");

        Color[] ReadPixels()
        {
            Color[] pixels = new Color[width * height];
            game.GraphicsDevice.GetBackBufferData(pixels);
            return pixels;
        }
    }
}
