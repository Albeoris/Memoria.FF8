using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    // Each summon owns one arena projection. Retain the pixels and value key
    // only while the corresponding controller or render packet is present.
    private readonly record struct TerrainProjection(Vector3 Origin, Vector3 Right, Vector3 Up, int Width = 128, int Height = 256, float Depth = 0.25f);
    private readonly record struct SummonStage(Ff7BattlePrimaryDraw? Ground, Ff7BattlePrimaryDraw? Sky, Ff7BattlePrimaryTypoon? Typoon);

    private PixelImage? summonArena;
    private TerrainProjection summonProjection;

    private SummonStage PrepareSummonStage(ITriangleRenderer renderer, Ff7BattlePrimaryState? primary)
    {
        Ff7BattlePrimaryDraw? ground = null;
        Ff7BattlePrimaryDraw? sky = null;
        Ff7BattlePrimaryTypoon? typoon = null;
        TerrainProjection? projection = null;
        if (primary is not null)
        {
            for (int i = 0; i < primary.Draws.Count; i++)
            {
                switch (primary.Draws[i])
                {
                    case Ff7BattlePrimaryZeroSkyDraw or Ff7BattlePrimaryKnightsSkyDraw:
                        sky = primary.Draws[i];
                        break;
                    case Ff7BattlePrimaryTitanDraw { Resource: 0 or 3 } titan:
                        projection ??= TitanProjection(titan);
                        break;
                    case Ff7BattlePrimaryAlexanderGroundDraw alexander:
                        int sign = alexander.Space.Sign;
                        var origin = alexander.Space.World(new Vector3(0, -24576, -563 / 0.375f));
                        projection ??= new(origin, new(0, 0, -0.375f * sign), new(0.5f * sign, 0, 0), Width: 192, Depth: 0.5f);
                        break;
                    case Ff7BattlePrimaryNeoBahamutTerrainDraw neo:
                        ground ??= neo;
                        int facing = neo.Space.Sign;
                        projection ??= new(new(0, -8192, -facing * neo.Space.TargetZ), new(0.25f * facing, 0, 0), new(0, 0, 0.5f * facing), Depth: 1);
                        break;
                    case Ff7BattlePrimaryKjataGroundDraw kjata:
                        ground ??= kjata;
                        projection ??= Overhead(kjata.Space, -49152, -5000, 0.25f, 256);
                        break;
                    case Ff7BattlePrimaryPhoenixGroundDraw phoenix:
                        ground ??= phoenix;
                        projection ??= Overhead(phoenix.Space, -12288, 0, 1, 192);
                        break;
                    case Ff7BattlePrimaryKnightsFloorDraw knights:
                        ground ??= knights;
                        projection ??= Overhead(knights.Space, -24576, 0, 0.25f, 196);
                        break;
                    case Ff7BattlePrimaryTypoonDebrisDraw bank when Array.Exists(bank.Bank, static p => p.Kind is >= 1 and <= 3):
                        projection ??= Overhead(bank.Space, -65536, 7000, -0.125f, 256);
                        break;
                }
            }
            // Typoon captures before the first debris and also owns the camera roll.
            for (int i = 0; i < primary.Slots.Count; i++)
            {
                if (primary.Slots[i] is Ff7BattlePrimaryTypoon controller)
                {
                    typoon = controller;
                    if (controller.Age is >= 155 and <= 408)
                    {
                        projection ??= Overhead(controller.Space, -65536, 7000, -0.125f, 256);
                    }
                    break;
                }
            }
        }

        if (projection is not { } page)
        {
            summonArena = null;
        }
        else if (summonArena is null || summonProjection != page)
        {
            summonArena = CaptureArenaPage(renderer, page.Origin, page.Right, page.Up, page.Height, page.Depth, page.Width);
            summonProjection = page;
        }
        return new(ground, sky, typoon);
    }

    private static TerrainProjection Overhead(Ff7BattleSummonSpace space, int y, int z, float scale, int size)
    {
        float axis = scale * space.Sign;
        return new(space.World(new Vector3(0, y, z)), new(axis, 0, 0), new(0, 0, axis), size, size, MathF.Abs(scale));
    }

    private static TerrainProjection TitanProjection(Ff7BattlePrimaryTitanDraw titan)
    {
        var space = titan.Space;
        float sign = space.Sign;
        bool second = titan.Resource == 3 || titan.Frame >= 98;
        Vector3 origin = second ? new(sign * 500, -9000, sign * (4000 - space.TargetZ)) : new(0, -10000, -sign * space.TargetZ);
        return new(origin, new(sign, 0, 0), new(0, 0, sign), Width: 192, Depth: 1);
    }

    private void DrawSummonGround(ITriangleRenderer renderer, Ff7BattlePrimaryDraw? ground, CameraView view)
    {
        switch (ground)
        {
            case Ff7BattlePrimaryNeoBahamutTerrainDraw neo:
                DrawNeoGround(renderer, neo, view);
                break;
            case Ff7BattlePrimaryKnightsFloorDraw knights:
                DrawKnightsFloor(renderer, knights, view);
                break;
            case Ff7BattlePrimaryKjataGroundDraw { Age: >= 13 } kjata:
                DrawKjata(renderer, kjata, view);
                break;
            case Ff7BattlePrimaryPhoenixGroundDraw { Age: >= 10 } phoenix:
                DrawPhoenix(renderer, phoenix, view);
                break;
        }
    }

    private static void DrawSummonRings(ITriangleRenderer renderer, CameraView view, PixelImage texture, Ff7BattleSummonSpace space, ReadOnlySpan<int> heights, int scale, int offset)
    {
        int center = texture.Width / 2;
        float size = texture.Width;
        TriangleMaterial material = new(texture, TriangleBlend.Replace, TriangleDepthComparison.Always, true, Sampler: TriangleSampler.PointClamp);
        Span<CameraSpaceVertex> vertices = stackalloc CameraSpaceVertex[32];
        for (int ring = 0; ring < heights.Length; ring++)
        {
            int current = (ring & 1) * 16;
            int previous = 16 - current;
            int radius = Math.Min(center - 1, ring * center / 32);
            int height = heights[ring];
            for (int sector = 0; sector < 16; sector++)
            {
                (int sine, int cosine) = WhirlsandDirections[sector];
                int x = radius * scale * sine >> 12;
                int z = offset + (-radius * scale * cosine >> 12);
                int u = center + (radius * sine >> 12);
                int v = center + (radius * cosine >> 12);
                Vector3 point = space.World(new Vector3(x, height, z));
                vertices[current + sector] = new(view.Transform(point), new(u / size, v / size));
            }
            if (ring == 0)
            {
                continue;
            }
            for (int sector = 0; sector < 16; sector++)
            {
                int next = (sector + 1) & 15;
                var a = vertices[previous + sector];
                var b = vertices[previous + next];
                var c = vertices[current + sector];
                var d = vertices[current + next];
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
                CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
            }
        }
    }

    private static void DrawSummonTerrain(ITriangleRenderer renderer, CameraView view, Ff7BattleExplosionMesh mesh, Ff7BattleSummonTerrain? terrain, Matrix4x4 matrix, int frame, PixelImage texture, PixelImage? alternate = null, int textureOffset = 0, int fade = 0, bool forceTranslucent = false)
    {
        Span<Vector3> vertices = stackalloc Vector3[mesh.Vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 p = terrain?.Position(i, frame) ?? mesh.Vertices[i];
            vertices[i] = view.Transform(Vector3.Transform(p, matrix));
        }
        float offset = textureOffset - 0.5f;
        float brightness = Ff7BattleStageFade.Alpha((short)fade) / 255f;
        TriangleMaterial surface = new(texture, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true, Sampler: TriangleSampler.PointClamp);
        foreach (var face in mesh.Faces)
        {
            TriangleMaterial material = face.Textured ? face.AlternatePalette ? surface with { Texture = alternate } : surface : surface with { Texture = null };
            if (face.Translucent || forceTranslucent)
            {
                material = material with { Blend = TriangleBlend.Add, DepthWrite = false };
            }
            CameraSpaceVertex a = Corner(face.A, vertices[face.A.Index]);
            CameraSpaceVertex b = Corner(face.B, vertices[face.B.Index]);
            CameraSpaceVertex c = Corner(face.C, vertices[face.C.Index]);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material, cull: true, clockwiseFront: true);
            if (face.Quad)
            {
                CameraSpaceVertex d = Corner(face.D, vertices[face.D.Index]);
                CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material, cull: true, clockwiseFront: true);
            }

            CameraSpaceVertex Corner(Ff7BattleExplosionCorner corner, Vector3 p)
            {
                Vector3 rgb = new(corner.Red, corner.Green, corner.Blue);
                Vector4 tint = new(Vector3.Min(Vector3.One, rgb * (brightness / (face.Textured ? 128 : 255))), 1);
                return new(p, new((corner.U - offset) / texture.Width, (corner.V - offset) / texture.Height), tint);
            }
        }
    }
}
