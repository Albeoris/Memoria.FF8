namespace Memoria.FF8.Assets.Tests;

public sealed class NativeRailwayPolygonFilterTests
{
    [Fact]
    public void OriginalCallbacksClassifyEveryByteCountOrdinalIncludingAllBoundaries()
    {
        Dictionary<int, (int First, int Last)[]> excluded = new()
        {
            [3660] = [(17, 17), (19, 23), (25, 31), (39, 39), (45, 45), (47, 254)],
            [3788] = [(16, 17), (19, 23), (25, 31), (39, 39), (45, 45), (48, 254)],
            [3916] = [(8, 15), (25, 25), (50, 254)],
            [5980] = [(40, 54), (66, 76)],
            [5981] = [(17, 33), (57, 254)],
            [5982] = [(51, 63), (75, 85)],
            [5983] = [(30, 44), (60, 72)],
            [5724] = [(18, 35), (58, 254)],
            [5725] = [(18, 35), (58, 254)],
            [5726] = [(18, 35), (37, 37), (60, 254)],
            [5727] = [(18, 18), (24, 38), (60, 67), (69, 74)],
            [5852] = [(18, 18), (24, 32), (34, 38), (60, 72)],
            [5853] = [(35, 49), (85, 97)],
            [5854] = [(30, 44), (68, 80)],
            [5855] = [(39, 53), (83, 83), (85, 95), (99, 99)],
            [6108] = [(18, 35), (54, 254)],
            [6109] = [(23, 37), (56, 68)],
            [6110] = [(21, 36), (51, 64)],
            [6111] = [(30, 45), (66, 78)]
        };
        foreach ((int cell, (int First, int Last)[] ranges) in excluded)
        {
            for (int polygon = 0; polygon < byte.MaxValue; polygon++)
            {
                bool expected = !ranges.Any(range => polygon >= range.First && polygon <= range.Last);
                Assert.Equal(expected, WorldAssets.NativeFastTerrainAdmitsPolygon(cell, polygon));
            }
        }
        foreach (int cell in new[] { 3659, 3661, 3787, 3789, 3915, 3917, 5723, 5728, 5851, 5856, 5979, 5984, 6107, 6112 })
        {
            for (int polygon = 0; polygon < byte.MaxValue; polygon++)
            {
                Assert.True(WorldAssets.NativeFastTerrainAdmitsPolygon(cell, polygon));
            }
        }
    }
}
