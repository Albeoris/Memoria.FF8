using System.Numerics;
using System.Runtime.CompilerServices;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Rendering;

public sealed partial class WorldTerrainRenderer
{
    private readonly ConditionalWeakTable<WorldSegment, TerrainGeometry> terrainGeometry = new();
    private readonly object terrainMeshOwner = new();

    private readonly record struct TerrainMeshIdentity(object Owner, int MapId, int SourceId);

    private sealed record TerrainRun(WorldTriangle TextureSource, int Start, int Count, Vector3 Minimum, Vector3 Maximum);

    private sealed class TerrainGeometry
    {
        public readonly List<TerrainRun> Opaque = [];
        public readonly WorldTriangle[] Transparent;
        public readonly WorldTerrainMesh Mesh;
        public Vector3 Minimum = new(float.PositiveInfinity);
        public Vector3 Maximum = new(float.NegativeInfinity);

        public TerrainGeometry(WorldSegment segment, object meshOwner)
        {
            int transparentCount = 0;
            foreach (WorldTriangle triangle in segment.Triangles)
            {
                if (triangle.Transparent)
                {
                    transparentCount++;
                }
            }
            Transparent = new WorldTriangle[transparentCount];
            WorldTerrainVertex[] vertices = new WorldTerrainVertex[3 * (segment.Triangles.Count - transparentCount)];
            WorldTriangle? source = null;
            int transparentIndex = 0;
            int vertexIndex = 0;
            int runStart = 0;
            Vector3 runMinimum = new(float.PositiveInfinity);
            Vector3 runMaximum = new(float.NegativeInfinity);
            foreach (WorldTriangle triangle in segment.Triangles)
            {
                Vector3 minimum = Vector3.Min(triangle.A, Vector3.Min(triangle.B, triangle.C)) / 16;
                Vector3 maximum = Vector3.Max(triangle.A, Vector3.Max(triangle.B, triangle.C)) / 16;
                Minimum = Vector3.Min(Minimum, minimum);
                Maximum = Vector3.Max(Maximum, maximum);
                if (triangle.Transparent)
                {
                    Transparent[transparentIndex++] = triangle;
                    continue;
                }
                if (source is not null && !SameTexture(source, triangle))
                {
                    Opaque.Add(new TerrainRun(source, runStart, vertexIndex - runStart, runMinimum, runMaximum));
                    runStart = vertexIndex;
                    runMinimum = new Vector3(float.PositiveInfinity);
                    runMaximum = new Vector3(float.NegativeInfinity);
                }
                source = triangle;
                runMinimum = Vector3.Min(runMinimum, minimum);
                runMaximum = Vector3.Max(runMaximum, maximum);
                // Road polygons also carry the water bit, but use the full-height road atlas.
                Vector2 scale = triangle.Water && !triangle.Road ? new Vector2(1, 2) : Vector2.One;
                Vector3 facing = TerrainFaceNormal(triangle);
                vertices[vertexIndex++] = new WorldTerrainVertex(triangle.A / 16, triangle.UvA * scale, triangle.NormalA != Vector3.Zero ? triangle.NormalA : facing);
                vertices[vertexIndex++] = new WorldTerrainVertex(triangle.B / 16, triangle.UvB * scale, triangle.NormalB != Vector3.Zero ? triangle.NormalB : facing);
                vertices[vertexIndex++] = new WorldTerrainVertex(triangle.C / 16, triangle.UvC * scale, triangle.NormalC != Vector3.Zero ? triangle.NormalC : facing);
            }
            if (source is not null)
            {
                Opaque.Add(new TerrainRun(source, runStart, vertexIndex - runStart, runMinimum, runMaximum));
            }
            Mesh = new WorldTerrainMesh(vertices, new TerrainMeshIdentity(meshOwner, segment.MapId, segment.SourceId));
        }

        private static bool SameTexture(WorldTriangle first, WorldTriangle second)
        {
            if (first.Road || second.Road)
            {
                return first.Road && second.Road;
            }
            if (first.Water || second.Water)
            {
                return first.Water && second.Water && first.TexturePage == second.TexturePage && first.Palette == second.Palette;
            }
            return first.TexturePage == second.TexturePage && first.Palette == second.Palette;
        }
    }

    internal sealed class TransparentTerrainQueue
    {
        private readonly record struct Entry(WorldTriangle Triangle, Vector3 Offset, float Distance, int SourceOrder);
        private readonly List<Entry> entries = [];

        public int Count => entries.Count;
        public (WorldTriangle Triangle, Vector3 Offset) this[int index] => (entries[index].Triangle, entries[index].Offset);

        public void Add(WorldTriangle triangle, Vector3 offset, Vector3 eye)
        {
            float distance = Vector3.DistanceSquared((triangle.A + triangle.B + triangle.C) / 48 + offset, eye);
            entries.Add(new(triangle, offset, distance, entries.Count));
        }

        public void Sort()
        {
            entries.Sort(static (first, second) =>
            {
                int distance = second.Distance.CompareTo(first.Distance);
                return distance != 0 ? distance : first.SourceOrder.CompareTo(second.SourceOrder);
            });
        }

        public void Clear()
        {
            entries.Clear();
        }
    }

    private TerrainGeometry DrawRetainedTerrain(IWorldTerrainRenderer hardware, WorldSegment segment, Vector3 offset, Vector3 eye)
    {
        TerrainGeometry geometry = terrainGeometry.GetOrAdd(segment, static (source, owner) => new TerrainGeometry(source, owner), terrainMeshOwner);
        if (!TerrainVisible(geometry.Minimum + offset, geometry.Maximum + offset))
        {
            return geometry;
        }
        WorldTerrainView camera = new(view, offset, focal, nativeTerrain);
        foreach (TerrainRun run in geometry.Opaque)
        {
            if (!TerrainVisible(run.Minimum + offset, run.Maximum + offset))
            {
                continue;
            }
            // Resolve current resource handles each frame; geometry survives texture replacement.
            TriangleMaterial material = TerrainMaterial(assets.GetTexture(run.TextureSource, terrainReplacementMask, textureAnimation), false) with { SceneSun = SceneSun };
            hardware.DrawTerrain(geometry.Mesh, camera, material, run.Start, run.Count);
            DrawnTriangles += run.Count / 3;
        }
        foreach (WorldTriangle triangle in geometry.Transparent)
        {
            transparentTerrain.Add(triangle, offset, eye);
        }
        return geometry;
    }

    private bool TerrainVisible(Vector3 minimum, Vector3 maximum)
    {
        if (minimum.X > maximum.X)
        {
            return false;
        }
        if (nativeTerrain)
        {
            // Curvature depends on the uncurved camera depth. Bound the continuous expression
            // over the entire segment before testing its curved box against the frustum.
            float depthMinimum = float.PositiveInfinity;
            float depthMaximum = float.NegativeInfinity;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = BoxCorner(minimum, maximum, corner);
                float depth = -Vector3.Transform(point, view).Z;
                depthMinimum = MathF.Min(depthMinimum, depth);
                depthMaximum = MathF.Max(depthMaximum, depth);
            }
            float last = Math.Clamp(depthMaximum * 16, 0, 65535) * 0.25f - 5216;
            if (last >= 0)
            {
                float first = Math.Max(0, Math.Clamp(depthMinimum * 16, 0, 65535) * 0.25f - 5216);
                float nativeMinimum = -maximum.Y * 16;
                float nativeMaximum = -minimum.Y * 16;
                float a = (4096 - first) * nativeMinimum;
                float b = (4096 - first) * nativeMaximum;
                float c = (4096 - last) * nativeMinimum;
                float d = (4096 - last) * nativeMaximum;
                float heightMinimum = first * first / 4096 + Math.Min(Math.Min(a, b), Math.Min(c, d)) / 4096;
                float heightMaximum = last * last / 4096 + Math.Max(Math.Max(a, b), Math.Max(c, d)) / 4096;
                bool wraps = heightMinimum < -32768 || heightMaximum >= 32768;
                float curvedMinimum = wraps ? -32768 / 16f : -heightMaximum / 16;
                float curvedMaximum = wraps ? 32768 / 16f : -heightMinimum / 16;
                minimum.Y = MathF.Min(minimum.Y, curvedMinimum);
                maximum.Y = MathF.Max(maximum.Y, curvedMaximum);
            }
        }
        int outside = 63;
        for (int corner = 0; corner < 8; corner++)
        {
            Vector3 camera = Vector3.Transform(BoxCorner(minimum, maximum, corner), view);
            float z = -camera.Z;
            float x = camera.X * focal;
            float y = camera.Y * focal;
            int planes = (z < 1 ? 1 : 0) | (z > far ? 2 : 0) | (x < -Width / 2f * z ? 4 : 0) | (x > Width / 2f * z ? 8 : 0) | (y < -Height / 2f * z ? 16 : 0) | (y > Height / 2f * z ? 32 : 0);
            outside &= planes;
        }
        return outside == 0;
    }

    private static Vector3 BoxCorner(Vector3 minimum, Vector3 maximum, int corner)
    {
        return new Vector3((corner & 1) == 0 ? minimum.X : maximum.X, (corner & 2) == 0 ? minimum.Y : maximum.Y, (corner & 4) == 0 ? minimum.Z : maximum.Z);
    }
}
