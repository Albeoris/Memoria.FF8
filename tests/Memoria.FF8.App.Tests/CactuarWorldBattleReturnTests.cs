using System.Reflection;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CactuarWorldBattleReturnTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreparedReloadUsesPostBattleGuardianForceFlagsWithoutPublishingLiveState(bool acquired)
    {
        using TerrainStreamProbe source = new(GameDataSourceFactory.Open(TestResources.GameDirectory));
        using GameAssets assets = new(TestResources.GameDirectory, resources: new ResourceService(source));
        GameSession session = new(GameSession.Load(TestResources.FixturePath("cactuar-world-contact-source")));
        using GameWorld world = new(session, TestResources.GameDirectory, sharedAssets: assets, validateWorldPresentation: false);
        world.EnsureField();
        Assert.True(world.Apply(new(PlayerActionKind.Wait, Frames: 24)).Accepted);
        WorldMapScene previous = Assert.IsType<WorldMapScene>(world.WorldScene);
        WorldState state = previous.State;
        NativeRagnarokWorldRuntimeState runtime = state.NativeRagnarokRuntime!;
        int index = runtime.Objects.Select((item, index) => (item, index)).Single(pair => pair.item.ShapeId == 94).index;
        NativeWorldFootCameraState camera = runtime.ProjectionCamera!;
        NativeRagnarokWorldObject body = runtime.Objects[index] with { Position = new(camera.X, camera.NativeHeight, -camera.RawZ) };
        session.SetWorldState(state with { NativeRagnarokRuntime = runtime with { Objects = runtime.Objects.SetItem(index, body), Cactuar = new(2, 1) } });
        Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);
        Assert.Equal((ushort)712, session.State.RandomEncounters!.Pending!.Formation);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: 4));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        ExpandedBattleInstalledEntry.WaitForEntry(world, battle);
        // Preparation only requires the terminal result selector; execute no combat or effects.
        typeof(BattleSession).GetProperty(nameof(BattleSession.Outcome))!.SetValue(battle, acquired ? BattleOutcome.Victory : BattleOutcome.Escaped);
        try
        {
            GameState departure = session.State;
            NativeCharacterVitals vitals = departure.CharacterVitals!;
            Assert.Equal(0, vitals.GuardianForces[13].Flags & 1);
            NativeCharacterVitals projected = acquired ? vitals.AcquireGuardianForce(13) : vitals;
            MethodInfo prepare = typeof(GameWorld).GetMethod("PrepareNativeWorldBattleReturn", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Stream liveTerrain = Assert.Single(source.Terrain, stream => stream.CanRead);
            int preflightOpens = source.Terrain.Count;
            NativeWorldMusicSelection? selection = world.Events.Scene.WorldMusicSelection;
            var musicSelection = typeof(SceneEventState).GetProperty(nameof(SceneEventState.WorldMusicSelection))!;
            musicSelection.SetValue(world.Events.Scene, null);
            TargetInvocationException failure = Assert.Throws<TargetInvocationException>(() => prepare.Invoke(world, [battle, departure.PendingBattleEncounter!, projected]));
            Assert.IsType<NotSupportedException>(failure.InnerException);
            Assert.False(Assert.Single(source.Terrain.Skip(preflightOpens)).CanRead);
            Assert.Same(departure, session.State);
            Assert.Same(previous, world.WorldScene);
            musicSelection.SetValue(world.Events.Scene, selection);
            int publicationOpens = source.Terrain.Count;
            (PreparedWorldEntry prepared, Action publish) = ((PreparedWorldEntry, Action))prepare.Invoke(world, [battle, departure.PendingBattleEncounter!, projected])!;
            Stream preparedTerrain = Assert.Single(source.Terrain.Skip(publicationOpens));
            using (prepared)
            {
                Assert.True(preparedTerrain.CanRead);
                Assert.Same(departure, session.State);
                Assert.Same(previous, world.WorldScene);
                Assert.Equal(0, session.State.CharacterVitals!.GuardianForces[13].Flags & 1);
                NativeRagnarokWorldRuntimeState reloaded = prepared.InitialState.NativeRagnarokRuntime!;
                Assert.Equal(acquired ? 1 : 0, reloaded.Allocation.GuardianForce13Flags & 1);
                Assert.Equal(!acquired, reloaded.Objects.Any(item => item.ShapeId == 94));
                Assert.Equal(!acquired, reloaded.Cactuar is not null);
                Assert.Equal((departure.World!.X, departure.World.Z, departure.World.BodyYaw), (prepared.InitialState.X, prepared.InitialState.Z, prepared.InitialState.BodyYaw));
                Assert.Equal(NativeFootWorldRuntimeState.BattleReloadRule, prepared.InitialState.NativeFootRuntime!.Rule);
                Assert.Throws<InvalidOperationException>(publish);
                Assert.Same(departure, session.State);
                Assert.Same(previous, world.WorldScene);
            }
            Assert.Throws<ObjectDisposedException>(() => prepared.ValidateAdoption(departure));
            Assert.False(preparedTerrain.CanRead);
            Assert.True(liveTerrain.CanRead);
        }
        finally
        {
            typeof(BattleSession).GetProperty(nameof(BattleSession.Outcome))!.SetValue(battle, BattleOutcome.Active);
        }
    }

    private sealed class TerrainStreamProbe(IResourceSource original) : IResourceSource, IResourceSourceProvider
    {
        public List<Stream> Terrain { get; } = [];
        public ResourceSourceDescriptor Descriptor => original.Descriptor;

        public ResourceContent? Find(ResourceKey key)
        {
            ResourceContent? content = original.Find(key);
            if (content is null || key.Path != "world/wmx.obj")
            {
                return content;
            }
            return content with { OpenRead = () =>
            {
                Stream stream = content.OpenRead();
                Terrain.Add(stream);
                return stream;
            } };
        }

        public object? GetSource(Type capability, ResourceService? resources = null)
        {
            return (original as IResourceSourceProvider)?.GetSource(capability, resources) ?? (capability.IsInstanceOfType(original) ? original : null);
        }

        public void Dispose() => original.Dispose();
    }
}
