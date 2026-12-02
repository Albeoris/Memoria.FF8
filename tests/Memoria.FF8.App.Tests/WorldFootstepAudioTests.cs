using System.Text;
using System.Text.Json.Nodes;
using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Events;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class WorldFootstepAudioTests
{
    [Theory]
    [InlineData(GameDataEdition.Classic)]
    [InlineData(GameDataEdition.Remastered)]
    public void World_movement_plays_both_installed_footsteps_and_resumes_without_replay(GameDataEdition edition)
    {
        string? directory = edition == GameDataEdition.Classic ? TestResources.GameDirectory : Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_DIR");
        Assert.SkipUnless(Directory.Exists(directory), "Set MEMORIA_FF8_REMASTERED_DIR to the installed Remastered resources.");
        using GameAssets assets = new(directory!);
        Assert.Equal(edition, assets.Resources.Source.Edition);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: true);
        document = document with { Resume = document.Resume with { World = document.Resume.World! with { X = 24576, Z = -29406, Height = -657 } } };
        GameSession session = new(GameplaySaveSessionLoader.Restore(document, directory!, sharedAssets: assets));
        using GameWorld world = new(session, directory!, sharedAssets: assets);
        world.EnsureField();
        PcmMixer mixer = new();
        using FieldAudioPresentation audio = new(directory!, "") { OutputFactory = () => new(mixer) };
        audio.Attach(world.Events);
        List<GlobalSoundRequest> steps = ObserveFootsteps(world);

        Assert.Equal(25, world.Apply(new(PlayerActionKind.Wait, Frames: 25)).FramesAdvanced);
        Assert.Empty(steps);
        session.SetWorldState(session.State.World! with { CameraYaw = 0 });
        var start = (session.State.World!.X, session.State.World.Z);
        PlayerAction move = new(PlayerActionKind.Move, Horizontal: 1);
        for (int callback = 0; callback < 24 && steps.Count == 0; callback++)
        {
            Assert.True(world.Apply(move).Accepted);
        }
        Assert.NotEqual(start, (session.State.World!.X, session.State.World.Z));
        Assert.Equal(112, session.State.World.AnimationCounter);
        AssertFootstep(Assert.Single(steps), effect: 3, voice: 2);
        Assert.Equal((uint?)3, session.State.GlobalSoundProcess!.OriginalEffectIds[2]);
        Assert.Equal((byte?)2, session.State.WorldProcess!.FootstepSoundEdges);
        AssertAudiblePcm(audio, mixer);
        Assert.Empty(world.Events.Scene.GlobalSoundRequests);

        using MemoryStream snapshot = new();
        session.WriteSnapshotPayload(snapshot);
        snapshot.Position = 0;
        Assert.Equal((byte?)2, GameSession.Load(snapshot).WorldProcess!.FootstepSoundEdges);
        snapshot.Position = 0;
        JsonNode historical = JsonNode.Parse(snapshot)!;
        Assert.True(historical[nameof(GameState.WorldProcess)]!.AsObject().Remove(nameof(NativeWorldProcess.FootstepSoundEdges)));
        using MemoryStream historicalSnapshot = new(Encoding.UTF8.GetBytes(historical.ToJsonString()));
        GameSession resumed = new(GameSession.Load(historicalSnapshot));
        Assert.Null(resumed.State.WorldProcess!.FootstepSoundEdges);
        using GameWorld restored = new(resumed, directory!, sharedAssets: assets);
        restored.EnsureField();
        audio.Attach(restored.Events);
        List<GlobalSoundRequest> resumedSteps = ObserveFootsteps(restored);

        Assert.True(restored.Apply(move with { Frames = 9 }).Accepted);
        Assert.Empty(resumedSteps);
        Assert.Equal(256, resumed.State.World!.AnimationCounter);
        Assert.True(restored.Apply(move).Accepted);
        Assert.Equal(272, resumed.State.World!.AnimationCounter);
        AssertFootstep(Assert.Single(resumedSteps), effect: 2, voice: 1);
        Assert.Equal((uint?)2, resumed.State.GlobalSoundProcess!.OriginalEffectIds[1]);
        AssertAudiblePcm(audio, mixer);

        Assert.True(restored.Apply(move with { Frames = 10 }).Accepted);
        Assert.Collection(resumedSteps, step => AssertFootstep(step, effect: 2, voice: 1), step => AssertFootstep(step, effect: 3, voice: 2));
        Assert.True(restored.Apply(new(PlayerActionKind.Wait, Frames: 20)).Accepted);
        Assert.Equal(2, resumedSteps.Count);
        Assert.Empty(restored.Events.Scene.GlobalSoundRequests);
        Assert.Null(audio.Error);
    }

    private static List<GlobalSoundRequest> ObserveFootsteps(GameWorld world)
    {
        List<GlobalSoundRequest> steps = [];
        world.Events.AudioCommandExecuted += command =>
        {
            if (command is GlobalSoundRequest { OriginalEffectId: 2 or 3 } step)
            {
                steps.Add(step);
            }
        };
        return steps;
    }

    private static void AssertFootstep(GlobalSoundRequest step, uint effect, int voice)
    {
        Assert.Equal(effect, step.OriginalEffectId);
        Assert.Equal((int)effect, step.Resource.SampleIndex);
        Assert.Equal(voice, step.Voice);
        Assert.Equal(1u << (voice - 1), step.RawChannelMask);
        Assert.Equal(64u, step.EffectivePan);
        Assert.Equal(40u, step.Volume);
        Assert.False(step.Resource.LoopPolicy.IsLooping());
    }

    private static void AssertAudiblePcm(FieldAudioPresentation audio, PcmMixer mixer)
    {
        Assert.Null(audio.Error);
        short[] output = new short[44100 * 2];
        mixer.Render(output);
        Assert.Contains(output, sample => sample != 0);
    }
}
