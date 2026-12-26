using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private PixelImage?[]? zeroSkyPages;
    private Ff7BattleSkySurface? zeroSkyA;
    private Ff7BattleSkySurface? zeroSkyB;

    private PixelImage ZeroSkyPage(int index)
    {
        zeroSkyPages ??= new PixelImage?[7];
        if (zeroSkyPages[index] is { } ready)
        {
            return ready;
        }
        string name = index switch
        {
            0 => "cosmo_2.tex",
            1 or 2 or 3 => $"nebula_{index}.tex",
            4 => ZeroDirectory + "sky_a.tex",
            5 => "sky_b.tex",
            6 => "exp2.tex",
            _ => throw new InvalidDataException("Unknown Bahamut ZERO sky page.")
        };
        return zeroSkyPages[index] = Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), name), paletteOverride: 0);
    }

    private void DrawZeroSky(ITriangleRenderer renderer, Ff7BattlePrimaryZeroSkyDraw draw, CameraView view)
    {
        if (draw.Frame < 585)
        {
            DrawZeroStars(renderer, view, draw.Space.Sign);
        }
        else if (draw.Frame < 640)
        {
            zeroSkyA ??= Ff7PcExecutableData.LoadBattleSkySurface(EffectInstallation(), outer: false);
            zeroSkyB ??= Ff7PcExecutableData.LoadBattleSkySurface(EffectInstallation(), outer: true);
            DrawZeroClouds(renderer, view, zeroSkyA, ZeroSkyPage(4), draw.Frame - 585, false);
            DrawZeroClouds(renderer, view, zeroSkyB, ZeroSkyPage(5), draw.Frame - 585, true);
        }
        else if (draw.Frame >= 666)
        {
            DrawZeroDome(renderer, view, draw.Space, draw.Frame - 666);
        }
    }

    private void DrawZeroStars(ITriangleRenderer renderer, CameraView view, int sign)
    {
        var viewport = ViewportLayout.Fit(320, 240, view.Width, view.Height);
        int yaw = (int)(MathF.Atan2(sign * view.Forward.X, sign * view.Forward.Z) * (1024 / MathF.PI));
        int pitch = (int)(MathF.Asin(Math.Clamp(view.Forward.Y, -1, 1)) * (1024 / MathF.PI));
        for (int row = 0; row < 2; row++)
        {
            for (int column = 0; column < 3; column++)
            {
                Tile(column * 256 - (yaw & 255), row * 256 - (pitch & 255), 256, 0);
            }
        }
        Tile(Wrap(200 - yaw), Wrap(900 - pitch), 96, 1);
        Tile(Wrap(800 - yaw), Wrap(500 - pitch), 128, 2);
        Tile(Wrap(500 - yaw), Wrap(100 - pitch), 64, 3);

        static int Wrap(int value) => ((value % 768 + 768) % 768 - 128) * 2;

        void Tile(int x, int y, int size, int page)
        {
            TriangleMaterial material = new(ZeroSkyPage(page), page == 0 ? TriangleBlend.Replace : TriangleBlend.Add, TriangleDepthComparison.Always, false, Sampler: TriangleSampler.PointClamp);
            var a = Corner(x, y, 0, 0);
            var b = Corner(x + size, y, 1, 0);
            var c = Corner(x, y + size, 0, 1);
            var d = Corner(x + size, y + size, 1, 1);
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
        }

        TriangleVertex Corner(int x, int y, int u, int v)
        {
            return new(new(viewport.X + x * viewport.Width / 320f, viewport.Y + y * viewport.Height / 240f), 0, 1, new(u, v), Vector4.One);
        }
    }

    private void DrawZeroClouds(ITriangleRenderer renderer, CameraView view, Ff7BattleSkySurface surface, PixelImage page, int age, bool outer)
    {
        int travel = Math.Min(40, age) * 4096 / 40;
        int progress = Math.Max(0, age - 40) * 4096 / 15;
        int expansion = Ff7BattlePrimaryEffects.ZeroSkyExpansion(progress);
        int pitch = 1024 + (Ff7BattlePrimaryEffects.ZeroSkyTilt(progress) * (outer ? 1536 : 2048) >> 12);
        var transform = Matrix4x4.CreateScale(1 + (1536 * progress >> 12) / 4096f) * BattleRigidPose.Rotation(new((short)pitch, 0, 0));
        transform.Translation = new((travel * 40 >> 12) - 40, (-40 * travel >> 12) - 552, 4096);
        Span<Vector3> positions = EffectVertexBuffer(surface.Mesh.Vertices.Length).Span;
        for (int i = 0; i < positions.Length; i++)
        {
            Vector3 position = Vector3.Transform(surface.Vertex(i, expansion), transform);
            positions[i] = new(position.X, -position.Y, position.Z);
        }
        TriangleMaterial material = new(page, outer ? TriangleBlend.Add : TriangleBlend.Replace, TriangleDepthComparison.Always, false, Sampler: TriangleSampler.PointClamp);
        foreach (var face in surface.Mesh.Faces)
        {
            var a = Corner(face.A, positions);
            var b = Corner(face.B, positions);
            var c = Corner(face.C, positions);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            if (face.Quad)
            {
                CameraSpaceTriangleSubmission.Draw(renderer, b, Corner(face.D, positions), c, view.Width, view.Height, view.Focal, material);
            }
        }

        CameraSpaceVertex Corner(Ff7BattleExplosionCorner v, ReadOnlySpan<Vector3> vertices)
        {
            return new(vertices[v.Index], new((v.U + 0.5f) / page.Width, (v.V + 0.5f) / page.Height), Vector4.One);
        }
    }

    private void DrawZeroDome(ITriangleRenderer renderer, CameraView view, Ff7BattleSummonSpace space, int frame)
    {
        TriangleMaterial material = new(ZeroSkyPage(6), TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        float scale = (4096 + 2 * (frame * 4096 / 89)) / 4096f;
        Span<Vector3> inner = stackalloc Vector3[16];
        Span<Vector3> outer = stackalloc Vector3[16];
        int innerHeight = Ring(inner, 0);
        for (int row = 0; row < 32; row++)
        {
            int height = Ring(outer, row + 1);
            if (innerHeight < 0 || height < 0)
            {
                float v = (row * 8 + 0.5f) / 256;
                float nextV = (Math.Min(254, (row + 1) * 8) + 0.5f) / 256;
                for (int column = 0; column < 16; column++)
                {
                    int next = (column + 1) & 15;
                    float u = Longitude(column);
                    float nextU = Longitude(next);
                    var a = Corner(inner[column], u, v, innerHeight);
                    var b = Corner(inner[next], nextU, v, innerHeight);
                    var c = Corner(outer[column], u, nextV, height);
                    var d = Corner(outer[next], nextU, nextV, height);
                    CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
                    CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
                }
            }
            Span<Vector3> previous = inner;
            inner = outer;
            outer = previous;
            innerHeight = height;
        }

        static float Longitude(int column) => ((Math.Min(column, 16 - column) * 255 >> 3) + 0.5f) / 256;

        int Ring(Span<Vector3> ring, int row)
        {
            int y = Ff7BattlePrimaryEffects.ZeroBlastHeight(row, frame);
            int radius = Math.Min(8128, 256 * row);
            for (int column = 0; column < 16; column++)
            {
                (float sin, float cos) = MathF.SinCos(column * (MathF.Tau / 16));
                Vector3 p = space.World(new Vector3(MathF.Floor(sin * radius), y, MathF.Floor(-cos * radius)) * scale);
                ring[column] = view.Transform(p);
            }
            return y;
        }

        static CameraSpaceVertex Corner(Vector3 position, float u, float v, int height)
        {
            float tint = Math.Min(1, -height / 500f);
            return new(position, new(u, v), new(tint, tint, tint, 1));
        }
    }
}
