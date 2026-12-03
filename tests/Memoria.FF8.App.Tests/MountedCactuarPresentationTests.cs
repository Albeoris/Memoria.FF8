using System.Reflection;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Platform;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class MountedCactuarPresentationTests
{
    [Fact]
    public void NearbyDormantActorRestoresAndContinuesOnTheMountedWorld()
    {
        GameState original = LoadOriginal();
        using GameResourceHost resources = OpenResources();
        GameSession session = new(original);
        using WorldMapScene scene = new(session, TestResources.GameDirectory, resources.Resources);
        NativeGardenWorldRuntimeState objects = scene.State.NativeChocoboRuntime!.Objects;
        int index = objects.Allocation.CactuarIndex;
        Assert.Null(objects.CactuarDrawPhase);
        Assert.Equal(0, objects.Cactuar!.Phase);
        Assert.True(NativeWorldPathProjectionCertificate.CreateFoot(objects.ProjectionCamera!).IsNear(objects.Objects[index].Position));
        AssertDraw(scene, index, visible: false);
        Assert.True(scene.Apply(new(PlayerActionKind.Wait)).Accepted);
        Assert.Equal(original.World!.Frame + 1, scene.State.Frame);
        Assert.Equal(0, scene.State.NativeChocoboRuntime!.Objects.CactuarDrawPhase);
        Assert.NotEqual(objects.Forest.RandomCursor, scene.State.NativeChocoboRuntime.Objects.Forest.RandomCursor);
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Assert.Equal(original.PendingBattleEncounter, session.State.PendingBattleEncounter);
        AssertDraw(scene, index, visible: false);
    }

    [Theory]
    [InlineData(1, 2, false)]
    [InlineData(3, 4, true)]
    public void MountedDrawUsesThePhaseBeforeAiAndKeepsItAcrossRestore(int phase, int nextPhase, bool visible)
    {
        GameState original = LoadOriginal();
        using GameResourceHost resources = OpenResources();
        GameSession session = new(original);
        using WorldMapScene scene = new(session, TestResources.GameDirectory, resources.Resources);
        NativeChocoboWorldRuntimeState mounted = scene.State.NativeChocoboRuntime!;
        NativeGardenWorldRuntimeState objects = mounted.Objects;
        int index = objects.Allocation.CactuarIndex;
        NativeWorldFootCameraState camera = objects.ProjectionCamera!;
        NativeGardenWorldObject body = objects.Objects[index] with { Position = camera.Target };
        objects = objects with { Cactuar = new(phase, 29), Objects = objects.Objects.SetItem(index, body) };
        session.SetWorldState(scene.State with { NativeChocoboRuntime = mounted with { Objects = objects } });
        Assert.True(scene.Apply(new(PlayerActionKind.Wait)).Accepted);
        objects = scene.State.NativeChocoboRuntime!.Objects;
        Assert.Equal(phase, objects.CactuarDrawPhase);
        Assert.Equal(nextPhase, objects.Cactuar!.Phase);
        Assert.Equal(body, objects.Objects[index]);
        AssertDraw(scene, index, visible);

        GameSession restored = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!);
        using WorldMapScene resumed = new(restored, TestResources.GameDirectory, resources.Resources);
        AssertDraw(resumed, index, visible);
        Assert.Equal(scene.Apply(new(PlayerActionKind.Wait)), resumed.Apply(new(PlayerActionKind.Wait)));
        Assert.Equal(JsonSerializer.Serialize(scene.State), JsonSerializer.Serialize(resumed.State));
    }

    private static void AssertDraw(WorldMapScene scene, int index, bool visible)
    {
        Assert.NotEmpty(scene.Render(160, 112));
        WorldPresentation history = (WorldPresentation)typeof(WorldMapScene).GetField("presentation", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene)!;
        NativeWorldStaticModelDraw[] draws = history.Current!.StaticModels!.Where(draw => draw.ObjectId == new WorldRenderObjectId(WorldRenderObjectKind.Allocation, index)).ToArray();
        Assert.Equal(visible ? 1 : 0, draws.Length);
        if (visible)
        {
            Assert.Equal(30, draws[0].Model.ModelIndex);
            Assert.NotEmpty(draws[0].Model.Faces);
        }
    }

    private static GameState LoadOriginal()
    {
        string manifest = TestResources.FixturePath("App.Tests.MountedCactuarPresentation");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        return AutoPlayCheckpointStore.Load(snapshot);
    }

    private static GameResourceHost OpenResources()
    {
        string output = TestResources.ArtifactFile("mounted-cactuar-presentation");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        return new(TestResources.GameDirectory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
    }
}
