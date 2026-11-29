using System.Reflection;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CactuarWorldUpdateTests
{
    [Fact]
    public void TypedWorldOwnersKeepTheSameSpawnContactsAndRefusal()
    {
        string directory = TestResources.GameDirectory;
        using WorldAssets assets = new(directory);
        GameSession session = NativeRagnarokFootTests.Fixture();
        using WorldMapScene scene = new(session, directory);
        Assert.True(scene.Apply(new(PlayerActionKind.Wait, Frames: 24)).Accepted);
        WorldState world = scene.State;
        NativeRagnarokWorldRuntimeState ragnarok = world.NativeRagnarokRuntime!;
        GameSession gardenSession = WorldGardenCameraSceneTests.Fixture();
        using WorldMapScene gardenScene = new(gardenSession, directory);
        NativeGardenWorldRuntimeState garden = gardenScene.State.NativeGardenRuntime!;

        NativeWorldForestState forest = NativeWorldForestState.Create(0, 0);
        NativeWorldForestState afterDraws = forest.DrawRandom(assets.ForestTables.Random, out byte x).DrawRandom(assets.ForestTables.Random, out byte z);
        var (groundX, rawZ, ground) = FindCactuarTerrain(assets, WorldTerrainSelection.Replacements(world.ReplacementMask));
        NativeWorldPathPosition position = new(groundX, -(int)ground.Ground.Height, -rawZ);
        NativeWorldPathPosition seed = position with { X = position.X - 16 * x, Z = position.Z + 16 * z };
        NativeWorldForestState afterBurst = afterDraws.EmitCactuarBurst(position, assets.ForestTables.Random, assets.ForestTables.Effects);
        Assert.NotEmpty(afterBurst.Particles);

        NativeWorldGroundIdentity previous = ragnarok.GroundCache!.Alternatives[0].CurrentGround;
        Assert.NotEqual(ground.Identity, previous);
        NativeWorldGroundCacheState cache = NativeWorldGroundCacheState.CreateFresh(previous);
        NativeWorldGroundCacheState divergent = cache with { Alternatives = [cache.Alternatives[0], cache.Alternatives[1] with { CurrentGround = ground.Identity }] };
        NativeCactuarWorldState waiting = NativeCactuarWorldState.CreateAfterLoad();
        NativeCactuarWorldState contact = new(1, 1);
        NativeWorldFootCameraState camera = ragnarok.ProjectionCamera! with { X = groundX, RawZ = rawZ, NativeHeight = position.Y };
        NativeGardenWorldObject body = new(94, 0, seed, 3, 5, 7);

        NativeFootWorldRuntimeState foot = NativeFootWorldRuntimeState.CreateFirstNormalLoad(session.State.SavedWorld!, 2) with { Forest = forest };
        NativeNormalFootObjectProcess ordinary = new(1, assets.ReadTrainWorldAllocation(2145, 1), world.Frame, null, null, camera, null, null)
        {
            CactuarLoadPosition = seed,
            GuardianForce13Flags = 0
        };
        int gardenIndex = garden.Allocation.CactuarIndex >= 0 ? garden.Allocation.CactuarIndex : garden.Objects.Length;
        var gardenObjects = gardenIndex == garden.Objects.Length ? garden.Objects.Add(body) : garden.Objects.SetItem(gardenIndex, body);
        var gardenAllocationObjects = gardenIndex == garden.Allocation.Objects.Length ? garden.Allocation.Objects.Add(body) : garden.Allocation.Objects.SetItem(gardenIndex, body);
        NativeGardenWorldAllocation gardenAllocation = garden.Allocation with { CactuarLoadPosition = seed, Objects = gardenAllocationObjects };
        int ragnarokIndex = ragnarok.Objects.Select((item, index) => (item, index)).Single(entry => entry.item.ShapeId == 94).index;
        NativeRagnarokWorldObject shipBody = ragnarok.Objects[ragnarokIndex] with { Position = seed, Pitch = 3, Yaw = 5, Roll = 7 };
        NativeRagnarokWorldAllocation shipAllocation = ragnarok.Allocation with { Objects = ragnarok.Allocation.Objects.SetItem(ragnarokIndex, shipBody) };

        foreach (string owner in new[] { "FootType2", "Garden", "Ragnarok" })
        {
            WorldState spawnState = WithCactuar(owner, cache, waiting, seed);
            NativeWorldSalaryState salary = NativeWorldSalaryState.Begin(session.State);
            object?[] arguments = [spawnState, salary];
            MethodInfo step = typeof(WorldMapScene).GetMethod($"Step{owner}Cactuar", BindingFlags.Instance | BindingFlags.NonPublic)!;
            WorldState spawned = Assert.IsType<WorldState>(step.Invoke(scene, arguments));
            var result = ReadCactuar(owner, spawned);
            Assert.Equal(contact, result.Cactuar);
            Assert.Equal(position, result.Position);
            Assert.Equal(((short)0, (short)0, (short)0), result.Rotation);
            Assert.True(NativeWorldForestState.ContentEquals(afterBurst, result.Forest));
            Assert.Same(salary, arguments[1]);

            WorldState contactState = WithCactuar(owner, cache, contact, camera.Origin);
            WorldState restored = JsonSerializer.Deserialize<WorldState>(JsonSerializer.Serialize(contactState))!;
            arguments = [restored, salary];
            Assert.Same(restored, step.Invoke(scene, arguments));
            RandomEncounterSessionState encounters = ((NativeWorldSalaryState)arguments[1]!).RandomEncounters!;
            Assert.Equal(new RandomEncounterRequest(SceneKind.WorldMap, session.State.FieldId, world.Frame, 712, scene.AllocationProgramSha256), encounters.Pending);
            Assert.True(NativeWorldForestState.ContentEquals(forest, ReadCactuar(owner, restored).Forest));

            GameState beforeRefusal = session.State;
            arguments = [WithCactuar(owner, divergent, waiting, seed), salary];
            TargetInvocationException failed = Assert.Throws<TargetInvocationException>(() => step.Invoke(scene, arguments));
            Assert.Contains("ground-cache alternatives", Assert.IsType<NotSupportedException>(failed.InnerException).Message);
            Assert.Same(salary, arguments[1]);
            Assert.Same(beforeRefusal, session.State);
        }

        WorldState WithCactuar(string owner, NativeWorldGroundCacheState selectedCache, NativeCactuarWorldState cactuar, NativeWorldPathPosition current)
        {
            NativeFootWorldRuntimeState selectedFoot = foot with { GroundCache = selectedCache };
            NativeGardenWorldObject currentBody = body with { Position = current };
            return owner switch
            {
                "FootType2" => world with { NativeRagnarokRuntime = null, NativeFootRuntime = selectedFoot with { NormalObjects = ordinary with { Cactuar = cactuar, CactuarBody = currentBody } } },
                "Garden" => world with { NativeRagnarokRuntime = null, NativeFootRuntime = selectedFoot, NativeGardenRuntime = garden with { Cactuar = cactuar, Allocation = gardenAllocation, Objects = gardenObjects.SetItem(gardenIndex, currentBody), ProjectionCamera = camera, GroundCache = selectedCache, Forest = forest } },
                "Ragnarok" => world with { NativeFootRuntime = selectedFoot, NativeRagnarokRuntime = ragnarok with { Cactuar = cactuar, Allocation = shipAllocation, Objects = ragnarok.Objects.SetItem(ragnarokIndex, shipBody with { Position = current }), ProjectionCamera = camera, GroundCache = selectedCache, Forest = forest } },
                _ => throw new ArgumentOutOfRangeException(nameof(owner))
            };
        }

        (NativeCactuarWorldState Cactuar, NativeWorldForestState Forest, NativeWorldPathPosition Position, (short, short, short) Rotation) ReadCactuar(string owner, WorldState state)
        {
            if (owner == "Ragnarok")
            {
                NativeRagnarokWorldRuntimeState runtime = state.NativeRagnarokRuntime!;
                NativeRagnarokWorldObject modeled = runtime.Objects[ragnarokIndex];
                Assert.True(NativeWorldForestState.ContentEquals(runtime.Forest, state.NativeFootRuntime!.Forest));
                return (runtime.Cactuar!, runtime.Forest!, modeled.Position, (modeled.Pitch, modeled.Yaw, modeled.Roll));
            }
            if (owner == "Garden")
            {
                NativeGardenWorldRuntimeState runtime = state.NativeGardenRuntime!;
                NativeGardenWorldObject modeled = runtime.Objects[gardenIndex];
                Assert.True(NativeWorldForestState.ContentEquals(runtime.Forest, state.NativeFootRuntime!.Forest));
                return (runtime.Cactuar!, runtime.Forest, modeled.Position, (modeled.RotationX, modeled.RotationY, modeled.RotationZ));
            }
            NativeFootWorldRuntimeState runtimeFoot = state.NativeFootRuntime!;
            NativeGardenWorldObject modeledFoot = runtimeFoot.NormalObjects!.CactuarBody!;
            return (runtimeFoot.NormalObjects.Cactuar!, runtimeFoot.Forest!, modeledFoot.Position, (modeledFoot.RotationX, modeledFoot.RotationY, modeledFoot.RotationZ));
        }
    }

    private static (int X, int RawZ, WorldGroundSelection Ground) FindCactuarTerrain(WorldAssets assets, IReadOnlyDictionary<int, int> replacements)
    {
        NativeWorldPathPosition seed = assets.ReadFootType2CactuarLoadPosition();
        for (int offsetX = -4096; offsetX <= 4096; offsetX += 512)
        {
            for (int offsetZ = -4096; offsetZ <= 4096; offsetZ += 512)
            {
                int x = seed.X + offsetX;
                int rawZ = -seed.Z + offsetZ;
                if (assets.LookupNativeGround(x, rawZ, replacements, []) is { Ground.Triangle.GroundType: 8 } ground)
                {
                    return (x, rawZ, ground);
                }
            }
        }
        throw new InvalidDataException("The original Cactuar seed had no nearby type-8 ground.");
    }
}
