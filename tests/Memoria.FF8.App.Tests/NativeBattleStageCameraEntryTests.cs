using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleStageCameraEntryTests
{
    [Fact]
    public void StageCameraCanSampleRetainedModelCellsBeforeTheFirstActorLoads()
    {
        string source = TestResources.FixturePath("App.Tests.StageCameraEntry.1");
        string directory = TestResources.GameDirectory;
        string profile = Environment.GetEnvironmentVariable("MEMORIA_FF8_PRELOAD_MODS_DIRECTORY") ?? TestResources.ArtifactDirectory;
        using GameResourceHost host = new(directory, TestResources.ArtifactDirectory, watch: false, modLocations: new(profile, [profile], profile, profile));
        using GameAssets assets = new(directory, resources: host.Resources);
        GameSession session = new(AutoPlayCheckpointStore.Load(source));
        using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host);
        world.EnsureField();
        BattleSession battle = world.PrepareBattleEntry(184, 0, 1, BattleAtbMode.TurnBased).Battle;
        BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        for (int tick = 0; tick < 1200 && process.Graphics.Callback < 4; tick++)
        {
            battle.Tick();
        }
        Assert.Equal(4, process.Graphics.Callback);
        Assert.Equal(0, process.Graphics.ModelLoadCount);
        BattleSession fork = battle.ForkForContinuation();
        battle.Tick();
        fork.Tick();
        Assert.Equal(5, process.Graphics.Callback);
        Assert.Equal(process.NativeCamera!.CurrentPose, fork.Presentation!.NativeCamera!.CurrentPose);
        NativeBattleVector point = new(-1200, 0, 2100);
        Assert.Equal(process.NativeCamera.Projection!.ReadPan(point), fork.Presentation.NativeCamera.Projection!.ReadPan(point));
        Assert.Equal(0, process.Graphics.ModelLoadCount);
        for (int callback = 0; callback < 1200 && !process.EntryReady; callback++)
        {
            battle.Tick();
        }
        Assert.True(process.EntryReady);
    }
}
