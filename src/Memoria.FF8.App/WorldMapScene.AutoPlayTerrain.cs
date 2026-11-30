using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class WorldMapScene
{
    internal sealed class AutoPlayTerrain(int entityType)
    {
        public readonly record struct PolygonIdentity(ushort MapId, ushort SourceId, byte Block, byte Polygon)
        {
            public static PolygonIdentity FromNative(NativeWorldGroundIdentity identity)
            {
                return new(checked((ushort)identity.MapId), checked((ushort)identity.SourceId), checked((byte)identity.BlockIndex), checked((byte)identity.PolygonIndex));
            }
        }

        public readonly record struct Side(int EdgeIndex, (int X, int RawZ) Crossing);

        public readonly record struct Polygon(PolygonIdentity Identity, byte TextureFlags, int EntranceX, int EntranceZ, Side FirstEdge, Side SecondEdge, Side ThirdEdge)
        {
            public bool FieldEntrance => (TextureFlags & 8) != 0;
        }

        public readonly record struct Neighbors(int First, int Second = -1, List<int>? Additional = null);

        public int EntityType { get; } = entityType;
        public List<Polygon> Polygons { get; } = [];
        public Dictionary<PolygonIdentity, int> Indices { get; } = [];
        public Dictionary<(Vector3 A, Vector3 B), int> Edges { get; } = [];
        public List<Neighbors> Adjacency { get; } = [];
        public HashSet<int> LoadedSegments { get; } = [];
        public HashSet<int> ExpandedSegments { get; } = [];

        public void AddSegment(WorldSegment segment)
        {
            foreach (WorldTriangle triangle in segment.Triangles)
            {
                if (!AutoPlayCanTraverse(triangle, EntityType))
                {
                    continue;
                }

                int index = Polygons.Count;
                PolygonIdentity identity = new(checked((ushort)segment.MapId), checked((ushort)segment.SourceId), checked((byte)triangle.NativeBlockIndex), checked((byte)triangle.NativePolygonIndex));
                int x = triangle.FieldEntrance ? (int)MathF.Round((triangle.A.X + triangle.B.X + triangle.C.X) / 3) : 0;
                int z = triangle.FieldEntrance ? (int)MathF.Round((triangle.A.Z + triangle.B.Z + triangle.C.Z) / 3) : 0;
                Side first = AddSide(index, triangle.A, triangle.B);
                Side second = AddSide(index, triangle.B, triangle.C);
                Side third = AddSide(index, triangle.C, triangle.A);
                Polygons.Add(new(identity, triangle.TextureFlags, x, z, first, second, third));
                Indices.TryAdd(identity, index);
            }
            LoadedSegments.Add(segment.MapId);
        }

        private Side AddSide(int polygon, Vector3 a, Vector3 b)
        {
            var key = Edge(a, b);
            if (!Edges.TryGetValue(key, out int index))
            {
                index = Adjacency.Count;
                Edges.Add(key, index);
                Adjacency.Add(new Neighbors(polygon));
            }
            else
            {
                Neighbors neighbors = Adjacency[index];
                // Preserve original source order, including repeated or nonmanifold edges.
                if (neighbors.Second < 0)
                {
                    Adjacency[index] = neighbors with { Second = polygon };
                }
                else if (neighbors.Additional is { } additional)
                {
                    additional.Add(polygon);
                }
                else
                {
                    Adjacency[index] = neighbors with { Additional = [polygon] };
                }
            }
            // Crossings belong to this polygon's unwrapped endpoints. The shared edge
            // key identifies the same seam from either periodic image.
            return new Side(index, Crossing(a, b));
        }
    }
}
