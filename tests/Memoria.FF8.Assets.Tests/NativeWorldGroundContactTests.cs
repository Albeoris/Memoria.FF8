using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeWorldGroundContactTests
{
    [Fact]
    public void BlockingTheChosenTerrainCandidateKeepsTheBodyAndGroundPointersButCommitsTheLookupCache()
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        IReadOnlyDictionary<int, int> replacements = WorldTerrainSelection.Replacements(285);
        WorldGroundSelection source = assets.LookupNativeGround(10845, -79939, replacements, [])!;
        NativeWorldGroundCacheState prior = NativeWorldGroundCacheState.CreateFresh(source.Identity) with { Alternatives = [new(0, [], source.Identity, source.Identity) { FailedSelections = 3 }] };
        string before = JsonSerializer.Serialize(prior);
        WorldNativeGroundResult clear = assets.ResolveNativeGround(10845, -79939, 31, 0, 1162, null, prior, replacements, 0);
        List<(int X, int Z, int Height)> calls = [];
        WorldNativeGroundResult blocked = assets.ResolveNativeGround(10845, -79939, 31, 0, 1162, null, prior, replacements, 0, footprintContact: (probes, padding) =>
        {
            Assert.Equal(0, padding);
            calls.Add((probes[0].X, probes[0].Z, probes[0].Y));
            return 3;
        });
        Assert.Single(calls);
        Assert.Equal((clear.X, clear.Z, NativeWorldTerrain.ResolveHeight(0, -(int)clear.Center!.Ground.Height, clear.Center.Ground.Triangle.GroundType, -842).Height), calls[0]);
        Assert.True(blocked.Blocked);
        Assert.Equal(3, blocked.PrimaryContact);
        Assert.Equal(3, blocked.BroadContact);
        Assert.Null(blocked.Center);
        Assert.Equal((10845, -79939, 0), (blocked.X, blocked.Z, blocked.GroundYaw));
        NativeWorldGroundAlternative result = Assert.Single(blocked.Cache.Alternatives);
        Assert.Equal(source.Identity, result.CurrentGround);
        Assert.Equal(source.Identity, result.PreviousGround);
        Assert.Equal(0, result.FailedSelections);
        Assert.Equal(clear.Cache.Alternatives[0].Entries, result.Entries);
        Assert.NotEmpty(result.Entries);
        Assert.Equal(before, JsonSerializer.Serialize(prior));
        Assert.Equal((source.Ground.Triangle.TextureFlags & 8) != 0, Assert.Single(clear.Cache.Alternatives).TerrainFlag109Bit0);
        Assert.Null(result.TerrainFlag109Bit0);
    }

    [Fact]
    public void PaddedContactPreservesMovementAndTerrainFailureStillPublishesBothQueries()
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        IReadOnlyDictionary<int, int> replacements = WorldTerrainSelection.Replacements(285);
        WorldGroundSelection source = assets.LookupNativeGround(10845, -79939, replacements, [])!;
        NativeWorldGroundCacheState prior = NativeWorldGroundCacheState.CreateFresh(source.Identity) with { Alternatives = [new(0, [], source.Identity, source.Identity) { FailedSelections = 0 }] };
        WorldNativeGroundResult baseline = assets.ResolveNativeGround(10845, -79939, 31, 0, 1162, null, prior, replacements, 0);
        List<int> calls = [];
        int Query(IReadOnlyList<WorldNativeGardenProbe> probes, int padding)
        {
            Assert.Equal(5, probes.Count);
            calls.Add(padding);
            return padding == 0 ? -1 : 7;
        }

        WorldNativeGroundResult checkedResult = assets.ResolveNativeGround(10845, -79939, 31, 0, 1162, null, prior, replacements, 0, footprintContact: Query);
        Assert.Equal([0, 200], calls);
        Assert.Equal(JsonSerializer.Serialize(baseline with { PrimaryContact = -1, BroadContact = 7 }), JsonSerializer.Serialize(checkedResult));
        calls.Clear();
        WorldNativeGroundResult blockedCar = assets.ResolveNativeGround(10845, -79939, 31, 0, 1162, null, prior, replacements, 33, footprintContact: Query);
        Assert.True(blockedCar.Blocked);
        Assert.Equal([0, 200], calls);
        Assert.Equal(-1, blockedCar.PrimaryContact);
        Assert.Equal(7, blockedCar.BroadContact);
    }
}
