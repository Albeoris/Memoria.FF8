using System.Reflection;
using System.Text.Json;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7MinigameCallbacksTests
{
    [Theory]
    [InlineData(1, "MEMORIA_FF7_CHOCOBO_ENTRY_SAVE")]
    [InlineData(2, "MEMORIA_FF7_SNOWBOARD_MODULE_SAVE")]
    [InlineData(3, "MEMORIA_FF7_CONDOR_HOST_SAVE")]
    [InlineData(4, "MEMORIA_FF7_SUBMARINE_SAVE")]
    public void Scene_matches_native_callbacks_through_held_input_pause_and_autoplay(int game, string variable)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? fixture = Environment.GetEnvironmentVariable(variable);
        Assert.SkipUnless(Directory.Exists(directory) && File.Exists(fixture), "Select installed FFVII resources and the original minigame departure.");
        Ff7Installation installation = Ff7Installation.Discover(directory!);
        using FileStream source = File.OpenRead(fixture!);
        CombinedSessionSave saved = CombinedSessionCodec.Read(source);
        using Ff7Session expected = Ff7Session.Restore(installation, saved.Ff7!);
        using GpuTestDevice device = new();
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        scene.ConfigureSharedControls(new KeyboardInput
        {
            Profile = ControlsProfile.CreateDefault()
                .WithBinding(ControlAction.Confirm, ControlDevice.Keyboard, new([Keys.J], []), replaceConflicts: true)
                .WithBinding(ControlAction.Cancel, ControlDevice.Keyboard, new([Keys.K], []), replaceConflicts: true)
                .WithBinding(ControlAction.MoveRight, ControlDevice.Keyboard, new([Keys.L], []), replaceConflicts: true)
        }, new GameplayClock());
        if (Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR") is { Length: > 0 } ff8)
        {
            Ff7ProfileTestResources.Configure(scene, ff8);
            scene.ConfigureCharacterIdentity(ff8);
        }
        scene.Continue(saved);
        Assert.Null(scene.Error);
        string checkpoint = TestResources.ArtifactFile($"minigame-callback-{game}.ffsave");
        scene.ConfigureAutoPlayCheckpoint(checkpoint);
        Ff7MusicVoicePosition music = new(7, new string('A', 64), 22050, 2, 123, 0, 1000, false);
        typeof(Ff7Scene).GetField("pendingMusic", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(scene, music);
        scene.ApplyAutoPlayCommand("start");
        Assert.Equal(music, ReadCheckpoint().AudioPresentation?.Music);
        scene.ApplyAutoPlayCommand("pause");
        Assert.True(scene.AutoPlayPaused);

        TimeSpan elapsed = TimeSpan.FromTicks(333334);
        int hostFrames = 0;
        Update(default);
        expected.AdvanceTick(advanceClock: false);
        Assert.Equal(NativeState(expected), NativeState(scene.Session!));

        if (game == 3)
        {
            for (int tick = 0; tick < 180 && expected.Condor!.Phase == Ff7CondorPhase.Introduction; tick++)
            {
                Update(default);
                expected.AdvanceTick(advanceClock: false);
            }
            Assert.Equal(Ff7CondorPhase.Deployment, expected.Condor!.Phase);
            Assert.Equal(NativeState(expected), NativeState(scene.Session!));
        }

        Keys button = game == 3 ? Keys.K : game == 4 ? Keys.J : Keys.L;
        ushort held = game == 3 ? (ushort)0x40 : game == 4 ? (ushort)0x20 : (ushort)0x2000;
        object? retained = ReadModuleFrame(expected);
        string? retainedState = retained is null ? null : JsonSerializer.Serialize(retained);
        if (retained is not null)
        {
            Assert.Same(retained, ReadModuleFrame(expected));
        }
        Manual(button, held, held);
        if (retained is not null)
        {
            Assert.NotSame(retained, ReadModuleFrame(expected));
            Assert.Equal(retainedState, JsonSerializer.Serialize(retained));
        }
        Manual(button, held, 0);
        Manual(null, 0, 0);

        scene.SetFocusPaused(true);
        string paused = NativeState(scene.Session!);
        Update(new KeyboardState(button));
        Assert.Equal(paused, NativeState(scene.Session!));
        scene.SetFocusPaused(false);
        scene.ApplyAutoPlayCommand("pause");
        Ff7SessionSave boundary = ReadCheckpoint();
        if (game == 2)
        {
            Assert.Null(boundary.AudioPresentation);
            Assert.Equal(saved.Ff7!.Vm.Tick, boundary.Vm.Tick);
            Assert.Equal(saved.Ff7.Process.GlobalRequestId, boundary.Process.GlobalRequestId);
        }
        else
        {
            Assert.NotNull(boundary.AudioPresentation);
        }

        scene.ApplyAutoPlayCommand("start");
        Ff7AutoPlayController controller = new(expected, _ => throw new InvalidOperationException("The native module used field planning."), advanceTick: () => expected.AdvanceTick(advanceClock: false));
        controller.Start();
        for (int tick = 0; tick < 3; tick++)
        {
            Update(default);
            controller.Advance(1);
            Assert.Null(controller.Error);
            Assert.Equal(NativeState(expected), NativeState(scene.Session!));
        }
        Assert.Equal(3, controller.Steps);

        void Manual(Keys? key, ushort currentHeld, ushort pressed)
        {
            switch (game)
            {
                case 1:
                    expected.SetChocoboInput(currentHeld);
                    break;
                case 2:
                    expected.SetSnowboardInput(currentHeld, pressed);
                    break;
                case 3:
                    expected.SetCondorInput(currentHeld, pressed);
                    break;
                case 4:
                    expected.SetSubmarineInput(currentHeld, pressed);
                    break;
            }
            Update(key is Keys value ? new KeyboardState(value) : default);
            expected.AdvanceTick(advanceClock: false);
            Assert.Equal(NativeState(expected), NativeState(scene.Session!));
        }

        void Update(KeyboardState input)
        {
            hostFrames++;
            scene.Update(new GameTime(elapsed * hostFrames, elapsed), input);
            Assert.Null(scene.Error);
            Assert.Null(scene.AutoPlayError);
        }

        Ff7SessionSave ReadCheckpoint()
        {
            using FileStream stream = File.OpenRead(checkpoint);
            return CombinedSessionCodec.Read(stream).Ff7!;
        }
    }

    private static object? ReadModuleFrame(Ff7Session session)
    {
        if (session.Condor is { } condor)
        {
            return condor.Frame;
        }
        return session.Submarine?.Frame;
    }

    private static string NativeState(Ff7Session session)
    {
        if (session.ChocoboRace is { } race)
        {
            return JsonSerializer.Serialize(race.Capture());
        }
        if (session.Snowboard is { } snowboard)
        {
            return JsonSerializer.Serialize(new { snowboard.Frame.Tick, snowboard.Frame.Speed, snowboard.NativeProgress });
        }
        if (session.Condor is { } condor)
        {
            return JsonSerializer.Serialize(condor.Capture());
        }
        if (session.Submarine is { } submarine)
        {
            return JsonSerializer.Serialize(submarine.Capture());
        }
        throw new InvalidOperationException("The native minigame has no active runtime owner.");
    }
}
