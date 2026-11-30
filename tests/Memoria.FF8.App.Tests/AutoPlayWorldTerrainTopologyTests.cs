using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayWorldTerrainTopologyTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PeriodicEdgesKeepSourceIdentityCrossingsAndAllOrderedNeighbors(bool horizontal)
    {
        WorldMapScene.AutoPlayTerrain terrain = new(0);
        Vector3 a = horizontal ? new(131072, 32, -40) : new(-40, 32, 98304);
        Vector3 b = horizontal ? new(131072, 32, 40) : new(40, 32, 98304);
        Vector3 displacement = horizontal ? new(-262144, 0, 0) : new(0, 0, -196608);
        WorldTriangle first = Triangle(a, b, horizontal ? a - Vector3.UnitX : a - Vector3.UnitZ, 254);
        WorldTriangle second = Triangle(b + displacement, a + displacement, horizontal ? a + displacement + Vector3.UnitX : a + displacement + Vector3.UnitZ, 7);
        WorldTriangle third = Triangle(a + displacement, b + displacement, second.C + Vector3.UnitY, 8);
        terrain.AddSegment(new WorldSegment(767, 834, 0, [first]));
        terrain.AddSegment(new WorldSegment(0, 0, 0, [second, third]));

        Assert.Equal(3, terrain.Polygons.Count);
        WorldMapScene.AutoPlayTerrain.Side edge = terrain.Polygons[0].FirstEdge;
        Assert.Equal(horizontal ? (-131072, 0) : (0, -98304), edge.Crossing);
        Assert.Equal(edge, terrain.Polygons[1].FirstEdge);
        Assert.Equal(edge, terrain.Polygons[2].FirstEdge);
        WorldMapScene.AutoPlayTerrain.Neighbors adjacent = terrain.Adjacency[edge.EdgeIndex];
        Assert.Equal((0, 1), (adjacent.First, adjacent.Second));
        Assert.Equal(2, Assert.Single(adjacent.Additional!));

        NativeWorldGroundIdentity replacement = new(767, 834, 15, 254);
        Assert.Equal(0, terrain.Indices[WorldMapScene.AutoPlayTerrain.PolygonIdentity.FromNative(replacement)]);
        Assert.False(terrain.Indices.ContainsKey(WorldMapScene.AutoPlayTerrain.PolygonIdentity.FromNative(replacement with { SourceId = 767 })));
        Assert.False(terrain.Indices.ContainsKey(WorldMapScene.AutoPlayTerrain.PolygonIdentity.FromNative(replacement with { PolygonIndex = 255 })));
        Assert.True(terrain.Polygons[0].FieldEntrance);
        Assert.Equal((int)MathF.Round((first.A.X + first.B.X + first.C.X) / 3), terrain.Polygons[0].EntranceX);
        Assert.Equal((int)MathF.Round((first.A.Z + first.B.Z + first.C.Z) / 3), terrain.Polygons[0].EntranceZ);
    }

    private static WorldTriangle Triangle(Vector3 a, Vector3 b, Vector3 c, int polygon)
    {
        return new WorldTriangle(a, b, c, Vector2.Zero, Vector2.Zero, Vector2.Zero, 0, 0, 28, 8, 128)
        {
            NativeBlockIndex = 15,
            NativePolygonIndex = polygon
        };
    }
}
