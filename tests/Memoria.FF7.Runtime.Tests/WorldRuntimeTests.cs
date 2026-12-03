using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class WorldRuntimeTests
{
    public static void Run()
    {
        NativeModuleAudio();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed world execution: MEMORIA_FF7_GAME_DIR is not configured.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        byte[] persistent = new byte[1280];
        persistent[0] = 152;
        persistent[29] = 255;
        persistent[31] = 255;
        using Ff7WorldRuntime original = new(installation, persistent, 1, new byte[] { 0, 1, 2 });
        List<FieldAudioCommand> audio = [];
        original.AudioRequested = audio.Add;
        Check(original.Process.Tick == 0 && original.Process.Entities.Length == 0, "Construction must not silently execute the destination.");
        original.Advance();
        Check(audio.Count == 7 && audio[0].Operation == 0xF1 && audio[5] == new FieldAudioCommand(0xC0, 127) && audio[6] == new FieldAudioCommand(0x18, 13, 4) && original.Process.Audio is { Initialized: true, Song: 1, Publications: 7 }, "Native world entry must reset global sound/tempo and select its original theme exactly once.");
        Ff7WorldEntity cloud = original.Process.Entities.Single(value => value.Model == 0);
        Check(cloud.X == 185636 && cloud.Z == 123325 && cloud.Direction == 0 && original.ControlledModel == 0, "Original entry must author the outside-Midgar placement through world EV.");
        Check(original.Process.Vm.Models.Length == 8 && original.Process.Lights.Length == 13 && !original.MovementEnabled, "Original system/onload must create native model/light owners and retain tutorial input lock.");
        Check(original.Process.Vm.Tick == 2 && original.Process.Tick == 1 && original.ReadPersistentByte(31) == 252, "Native initialization must run its separate scheduler pass and clear the original world menu lock bits.");
        for (int i = 0; i < 28; i++)
        {
            original.Advance();
        }
        Check(original.Process.Tick == 29 && original.Process.Dialogue is { Text: 53, Completed: false } && original.Process.Window is { X: 40, Y: 8, Width: 219, Height: 73 }, "Original model onload must reach its tutorial at callback29 with native minimum-eight window placement.");
        Ff7WorldProcess saved = JsonSerializer.Deserialize<Ff7WorldProcess>(JsonSerializer.Serialize(original.Process))!;
        using Ff7WorldRuntime restored = new(installation, original.Machine.CopyPersistent(), 1, new byte[] { 0, 1, 2 });
        List<FieldAudioCommand> restoredAudio = [];
        restored.AudioRequested = restoredAudio.Add;
        restored.Restore(saved);
        Check(restoredAudio.Count == 0, "Cold world restore must not replay module audio initialization or restart music.");
        Check(JsonSerializer.Serialize(original.Process) == JsonSerializer.Serialize(restored.Process), "Cold world restore must preserve native and presentation owners without executing scripts.");
        bool confirmed = false;
        for (int i = 0; i < 600 && !original.MovementEnabled; i++)
        {
            if (original.Process.Dialogue is { Completed: false, AwaitingInput: true } dialogue)
            {
                original.CompleteDialogue(dialogue.RequestId, dialogue.Selected);
                restored.CompleteDialogue(dialogue.RequestId, dialogue.Selected);
                confirmed = true;
            }
            original.Advance();
            restored.Advance();
            Check(JsonSerializer.Serialize(original.Process) == JsonSerializer.Serialize(restored.Process), "Cold world continuation must preserve native script/window timing and input.");
        }
        Check(confirmed && original.MovementEnabled && original.Process.Dialogue is { Completed: true }, "Only native tutorial completion may release world controls.");
        Check(original.CanSave && original.Process.Entities.Single(value => value.Model == original.ControlledModel).TerrainResolved, "The original terrain query and completed tutorial must establish the native world menu/save permission.");
        Ff7WorldProcess completed = original.Process;
        restored.Restore(completed);
        Check(restored.CanSave, "Native save menu must be eligible only after its control, terrain, main-state, fade and original mask checks.");
        Ff7WorldEntity beforeMove = original.Process.Entities.Single(value => value.Model == original.ControlledModel);
        original.SetMovement(1, 0, true);
        restored.SetMovement(1, 0, true);
        original.Advance();
        restored.Advance();
        Ff7WorldEntity afterCardinal = original.Process.Entities.Single(value => value.Model == original.ControlledModel);
        Check(afterCardinal.X == beforeMove.X + 60 && afterCardinal.Z == beforeMove.Z, "Physical cardinal input must traverse the original terrain using its native60-unit movement.");
        Check(JsonSerializer.Serialize(original.Process) == JsonSerializer.Serialize(restored.Process), "Physical cardinal movement must preserve cold native terrain/collision continuation.");
        original.SetMovement(1, 1, true);
        restored.SetMovement(1, 1, true);
        original.Advance();
        restored.Advance();
        Ff7WorldEntity afterDiagonal = original.Process.Entities.Single(value => value.Model == original.ControlledModel);
        Check(afterDiagonal.X == afterCardinal.X + 45 && afterDiagonal.Z == afterCardinal.Z + 45, "Native diagonal input must preserve its authored45/45 displacement.");
        Check(JsonSerializer.Serialize(original.Process) == JsonSerializer.Serialize(restored.Process), "Physical diagonal movement must preserve cold native terrain/collision continuation.");
        CheckPresentation(original);
        CheckPresentation(restored);
        Ff7WorldProcess ready = restored.Process;
        CheckControlOptions(original, restored, ready);
        CheckAnimationRestart(restored, ready);
        CheckFacingDirection(restored, ready);
        CheckNativeModelPool(restored, ready, installation);
        restored.Restore(ready with { EncounterRate = 0, BattleState = null });
        Check(restored.Process.EncounterRate == 0, "A recorded zero encounter rate must remain disabled even when older random-process metadata is absent.");
        WorldScriptCameraTests.Run(original, restored, ready, installation);
        WorldStoredPositionTests.Run(original, restored, ready, installation);
        restored.Restore(ready with { Entities = ready.Entities.Select(value => value with { Terrain = 14 }).ToArray() });
        Check(!restored.CanSave, "The native world menu cannot open on bridge terrain.");
        restored.Restore(saved with { Camera = null });
        Check(restored.Process.Camera == new Ff7WorldCameraState(), "Absent presentation-only camera metadata must recover its native reset default.");
        bool rejected = false;
        try
        {
            restored.Restore(saved with { Entities = saved.Entities[..^1] });
        }
        catch (InvalidDataException)
        {
            rejected = true;
        }
        Check(rejected, "World restore must reject differing entity/script ownership.");
        string beforeInvalid = JsonSerializer.Serialize(restored.Process);
        try
        {
            restored.Restore(saved with { Dialogue = saved.Dialogue! with { Text = int.MaxValue } });
        }
        catch (InvalidDataException)
        {
        }
        Check(JsonSerializer.Serialize(restored.Process) == beforeInvalid, "Invalid cold dialogue state must not partially replace the existing world.");
        Ff7Dialogue current = restored.Process.Dialogue!;
        restored.UpdateDialogue(current with { Presentation = current.Presentation! with { ConfirmPending = true } });
        Check(restored.Process.Dialogue!.Presentation!.ConfirmPending && restored.Process.Vm.ProgramIdentity == saved.Vm.ProgramIdentity, "Shared pager updates must preserve the world script owner and saved request identity.");
        string beforeBadUpdate = JsonSerializer.Serialize(restored.Process);
        try
        {
            restored.UpdateDialogue(current with { RequestId = current.RequestId + 1 });
            throw new InvalidOperationException("World dialogue accepted a different request owner.");
        }
        catch (InvalidDataException)
        {
        }
        Check(JsonSerializer.Serialize(restored.Process) == beforeBadUpdate, "A corrupt shared pager update must not mutate the recorded native dialogue.");
        Console.WriteLine("PASS installed original world system/onload/on_tick, source placement, tutorial, cold continuation and corruption");
    }

    private static void CheckAnimationRestart(Ff7WorldRuntime world, Ff7WorldProcess ready)
    {
        world.Restore(ready);
        Ff7WorldEntity before = world.Process.Entities.Single(entity => entity.Model == world.ControlledModel);
        for (int restart = 1; restart <= 2; restart++)
        {
            world.Execute(new(ready.Vm.NextRequestId, before.Model, before.Model, 0, new(WorldOperation.Animation, [before.Animation, 1])));
            Ff7WorldEntity after = world.Process.Entities.Single(entity => entity.Model == before.Model);
            Check(after.Animation == before.Animation && after.AnimationFrame == 0 && after.PresentationAnimationEpoch == before.PresentationAnimationEpoch + restart, "Every native animation command, including a repeated clip, must invalidate presentation pose interpolation.");
            Check(after.PresentationEpoch == before.PresentationEpoch && after.X == before.X && after.Y == before.Y && after.Z == before.Z, "Restarting a clip must preserve position interpolation and native movement.");
        }
        Ff7WorldEntity cold = JsonSerializer.Deserialize<Ff7WorldEntity>(JsonSerializer.Serialize(world.Process.Entities.Single(entity => entity.Model == before.Model)))!;
        Check(cold.PresentationAnimationEpoch == 0, "Presentation animation epochs must remain transient and absent from standalone save contracts.");
    }

    private static void CheckNativeModelPool(Ff7WorldRuntime world, Ff7WorldProcess ready, Ff7Installation installation)
    {
        world.Restore(ready);
        Ff7WorldEntity removed = ready.Entities.First(entity => entity.Model != ready.ControlledModel && ready.Vm.Models.Any(model => model.Model == entity.Model && !model.Detached));
        world.Execute(new(ready.Vm.NextRequestId, removed.Model, removed.Model, 0, new(WorldOperation.DeleteActiveModel, [])));
        world.Machine.RemoveModel(removed.Model);
        world.Execute(new(ready.Vm.NextRequestId + 1, removed.Model, removed.Model, 0, new(WorldOperation.Speed, [77])) { FreeModelIndex = 0 });
        Check(world.Process.FreeEntities is [{ Speed: 77 }] && !world.Process.Entities.Any(entity => entity.Model == removed.Model) && world.ReadSpecial(2, removed.Model, 0) == (removed.X & 8191), "A freed native object must retain independent position and property owners for free-list script continuation.");
        using Ff7WorldRuntime cold = new(installation, world.Machine.CopyPersistent(), ready.EntrySelector, new byte[] { 0, 1, 2 }, ready.WorldId);
        cold.Restore(JsonSerializer.Deserialize<Ff7WorldProcess>(JsonSerializer.Serialize(world.Process))!);
        Check(JsonSerializer.Serialize(world.Process) == JsonSerializer.Serialize(cold.Process), "Native free-pool object and script memory must cold-restore without re-executing the deleted actor.");
        world.Machine.EnsurePresentationModel(removed.Model);
        cold.Machine.EnsurePresentationModel(removed.Model);
        Check(world.Process.FreeEntities is null && world.Process.Vm.FreeModels is null && world.Process.Entities.Single(entity => entity.Model == removed.Model).Speed == 0 && world.Process.Vm.Models.Single(model => model.Model == removed.Model).ProgramCounter == 0 && JsonSerializer.Serialize(world.Process) == JsonSerializer.Serialize(cold.Process), "Reusing a native free-pool object must reset its properties, avoid inventing on_load and retain cold equality.");
    }

    private static void CheckFacingDirection(Ff7WorldRuntime world, Ff7WorldProcess ready)
    {
        world.Restore(ready);
        Ff7WorldEntity before = world.Process.Entities.Single(entity => entity.Model == world.ControlledModel);
        world.Execute(new(ready.Vm.NextRequestId, before.Model, before.Model, 0, new(WorldOperation.Direction, [128])));
        world.Execute(new(ready.Vm.NextRequestId + 1, before.Model, before.Model, 0, new(WorldOperation.TargetDirection, [64])));
        Ff7WorldEntity after = world.Process.Entities.Single(entity => entity.Model == before.Model);
        Check(after.Direction == before.Direction && after.TargetDirection == 2048 && after.ScriptDirection == 1024 && world.ReadSpecial(4, before.Model) == 128, "Native facing, smoothed body direction and script movement direction must retain separate owners.");
        world.SetMovement(0, 0, true);
        world.Advance();
        after = world.Process.Entities.Single(entity => entity.Model == before.Model);
        int desired = 2048;
        if (Math.Abs(before.Direction - desired) > Math.Abs(before.Direction - desired + 4096))
        {
            desired -= 4096;
        }
        Check(after.Direction == ((before.Direction * 3 + desired) >> 2 & 4095), "Every native model scheduler callback must smooth its body toward facing once, including idle controlled models.");
    }

    internal static void CheckPresentation(Ff7WorldRuntime world)
    {
        Ff7WorldProcess state = world.Process;
        Ff7WorldPresentationSample expected = Ff7WorldPresentationSample.FromProcess(state, world.PresentationArea);
        Ff7WorldPresentationSample sample = world.CapturePresentation();
        Check(sample.Models.SequenceEqual(expected.Models) && sample.SkyZones.SequenceEqual(expected.SkyZones) && sample.Effects.SequenceEqual(expected.Effects) && sample.MarshSegments.SequenceEqual(expected.MarshSegments) && sample.SnowLayers.SequenceEqual(expected.SnowLayers), "The live draw sample must match the ordered save-backed projection.");
        Check(sample with { Models = expected.Models, SkyZones = expected.SkyZones, Effects = expected.Effects, MarshSegments = expected.MarshSegments, SnowLayers = expected.SnowLayers } == expected, "The live draw sample must match the saved camera, pose timing and visual controls.");
        Check(world.PresentationFadeAlpha == state.FadeDisplayedAlpha && world.PresentationWhiteFade == state.WhiteFadeDisplayed && world.PresentationDialogue == state.Dialogue && world.PresentationWindow == state.Window, "World overlays must read the same live fade and dialogue owners.");
    }

    private static void CheckControlOptions(Ff7WorldRuntime original, Ff7WorldRuntime restored, Ff7WorldProcess ready)
    {
        foreach (int percent in new[] { 50, 150 })
        {
            original.Restore(ready);
            restored.Restore(ready);
            string before = JsonSerializer.Serialize(original.Process);
            original.ConfigureMovementSpeed(percent);
            restored.ConfigureMovementSpeed(percent);
            Check(JsonSerializer.Serialize(original.Process) == before, "A world movement preference must not mutate recorded native progress or timing.");
            Ff7WorldEntity player = original.Process.Entities.Single(entity => entity.Model == original.ControlledModel);
            original.SetMovement(1, 0, true);
            restored.SetMovement(1, 0, true);
            original.Advance();
            restored.Advance();
            Ff7WorldEntity moved = original.Process.Entities.Single(entity => entity.Model == original.ControlledModel);
            Check(moved.X == player.X + 60 * percent / 100 && original.Process.Tick == ready.Tick + 1 && original.Process.Vm.Tick == ready.Vm.Tick + 1, "World movement preferences must scale input magnitude without scaling native callback or VM timing.");
            Check(JsonSerializer.Serialize(original.Process) == JsonSerializer.Serialize(restored.Process), "Configured world movement must preserve cold continuation.");
        }
        original.ConfigureMovementSpeed(100);
        restored.ConfigureMovementSpeed(100);
        original.Restore(ready);
        restored.Restore(ready);
        original.SetMovement(0, 0, false);
        original.SetButtons(0x100, 0x100);
        original.Advance();
        Check(original.Process.RadarMode == (ready.RadarMode + 1) % 3, "Native Select must cycle the world radar mode.");
        restored.Restore(JsonSerializer.Deserialize<Ff7WorldProcess>(JsonSerializer.Serialize(original.Process))!);
        original.Advance();
        restored.Advance();
        Check(original.Process.RadarMode == (ready.RadarMode + 1) % 3 && JsonSerializer.Serialize(original.Process) == JsonSerializer.Serialize(restored.Process), "Held Select must not repeat its native radar edge after a cold restore.");
        foreach (Ff7WorldRuntime runtime in new[] { original, restored })
        {
            runtime.SetButtons(1, 1);
            runtime.SetMovement(0, -1, true);
            runtime.Advance();
        }
        Check(original.Process.ViewMode == 2 && JsonSerializer.Serialize(original.Process) == JsonSerializer.Serialize(restored.Process), "The native shoulder edge must select free camera with cold input ownership intact.");
        Ff7WorldEntity beforeRotation = original.Process.Entities.Single(entity => entity.Model == original.ControlledModel);
        foreach (Ff7WorldRuntime runtime in new[] { original, restored })
        {
            runtime.SetButtons(8, 8);
            runtime.Advance();
        }
        Ff7WorldEntity afterRotation = original.Process.Entities.Single(entity => entity.Model == original.ControlledModel);
        Check(original.Process.Input?.CameraHeadingTarget == 16 && original.Process.Camera?.Heading == 1 && afterRotation.X == beforeRotation.X + 1 && afterRotation.Z == beforeRotation.Z - 59, "Free camera must rotate native input by its target angle while the visible camera follows its separate smoothing owner.");
        Check(JsonSerializer.Serialize(original.Process) == JsonSerializer.Serialize(restored.Process), "Rotated native world input and pose must cold-continue exactly.");
        foreach (Ff7WorldRuntime runtime in new[] { original, restored })
        {
            runtime.SetButtons(1, 1);
            runtime.SetMovement(0, 0, false);
            runtime.Advance();
        }
        Check(original.Process.ViewMode == 0 && original.Process.Input?.CameraHeadingTarget == 0, "The next native shoulder edge must return to fixed camera and reset its target heading.");
        original.Restore(ready);
        restored.Restore(ready);
    }

    private static void NativeModuleAudio()
    {
        Ff7FieldResources field = new("module-audio-fixture", null!, null!, null!, [], [], null!, null!, null!);
        Ff7FieldProcess process = new() { NativeMusicTrack = 13, MusicTicks = 91, MusicVolume = 47, MusicVolumeFade = new(0, -30) };
        Ff7FieldHost host = new(field, (_, _) => 1, process);
        List<FieldAudioCommand> publications = [];
        host.AudioRequested = publications.Add;
        host.SubmitNativeAudio(new(0x18, 13, 4));
        Check(host.Process.NativeMusicTrack == 13 && host.Process.MusicTicks == 91 && host.Process.MusicVolume == 127 && host.Process.MusicVolumeFade is null, "The original short same-track transition must preserve playback position and complete its volume change synchronously.");
        host.SubmitNativeAudio(new(0x18, 71, 4));
        Check(host.Process.NativeMusicTrack == 71 && host.Process.MusicTicks == 0 && host.Process.Tick == process.Tick, "A native module song change must start the selected global track once without advancing field actors or scripts.");
        host.AdvanceNativeMusicClock();
        Check(host.Process.MusicTicks == 1 && host.Process.Tick == process.Tick, "The shared module music clock must not advance frozen field simulation.");
        Ff7FieldHost cold = new(field, (_, _) => 1, JsonSerializer.Deserialize<Ff7FieldProcess>(JsonSerializer.Serialize(host.Capture()))!);
        cold.SubmitNativeAudio(new(0x14, 71, 4));
        Check(cold.Process.MusicTicks == 1, "Native immediate same-track publication must preserve cold playback continuation.");
        cold.SubmitNativeAudio(new(0x18, 13, 20));
        Check(cold.Process.NativeMusicTrack == 71 && cold.Process.MusicTicks == 1 && cold.Process.MusicTransition is { Track: 13, Duration: 10, Phase: Ff7MusicTransitionPhase.FadeOut }, "A timed music transition must retain its current track during fade-out.");
        Ff7FieldHost fadingCold = new(field, (_, _) => 1, JsonSerializer.Deserialize<Ff7FieldProcess>(JsonSerializer.Serialize(cold.Capture()))!);
        foreach (Ff7FieldHost fading in new[] { cold, fadingCold })
        {
            fading.AdvanceAudioClock(TimeSpan.FromMilliseconds(200));
            Check(fading.Process.NativeMusicTrack == 13 && fading.Process.MusicTicks == 0 && fading.Process.MusicTransition is { Phase: Ff7MusicTransitionPhase.FadeIn }, "The timed fade-out must start its target track and retain fade-in ownership.");
            fading.AdvanceAudioClock(TimeSpan.FromMilliseconds(200));
        }
        Check(cold.Process.MusicTransition is null && cold.Process.MusicVolume == 127 && cold.Process.Tick == process.Tick && JsonSerializer.Serialize(cold.Capture()) == JsonSerializer.Serialize(fadingCold.Capture()), "The timed transition must finish identically after a cold restore without advancing field simulation.");
        cold.SubmitNativeAudio(new(0xF1));
        cold.Capture().Validate();
        Ff7FieldHost stoppedCold = new(field, (_, _) => 1, JsonSerializer.Deserialize<Ff7FieldProcess>(JsonSerializer.Serialize(cold.Capture()))!);
        stoppedCold.Capture().Validate();
        Check(cold.Process.SoundChannelStoppedByFade.All(value => value) && cold.Process.SoundChannelLoopIds.All(value => value == 0), "Native module sound stop must retire all existing resident playback owners.");
        Check(publications.Count == 2, "Each native module audio command must publish once through the existing FFVII audio owner.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
