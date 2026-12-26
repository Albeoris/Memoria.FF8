using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private readonly BigWaveResources tidalWave = new("ff7/data/battle/special/tunami/");
    private readonly BigWaveResources sewerWave = new("ff7/data/battle/special/gesui1/");

    private sealed class BigWaveResources(string directory)
    {
        public readonly string Directory = directory;
        public Ff7BattleBillboardRenderer? Explosion;
        public Ff7BattleBillboardRenderer? Spark;
        public PixelImage? Surface;
    }

    private void DrawBigWave(ITriangleRenderer renderer, Ff7BattlePrimaryBigWaveDraw draw, CameraView view)
    {
        BigWaveResources wave = draw.Sewer ? sewerWave : tidalWave;
        switch (draw.Resource)
        {
            case 0:
                wave.Explosion ??= LoadBillboard(wave.Directory + "baku1.s", [wave.Directory + "baku1.tex"], 12, _ => 0, TriangleBlend.AlphaAdd);
                DrawBlastSprite(renderer, view, wave.Explosion, draw.Position!, draw.Frame, 6144, 255, 0, 128f / 255);
                break;
            case 1:
                wave.Spark ??= LoadSharedHitmarkBillboard(wave.Directory + "jo_c03.s", 8);
                DrawBlastSprite(renderer, view, wave.Spark, draw.Position!, draw.Frame, 10240, 255, 0, 1);
                break;
            case 2:
            case 3:
                wave.Surface ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), wave.Directory + "1.tex"), paletteOverride: 0);
                DrawBigWaveSurface(renderer, draw, view, wave.Surface);
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Big Wave layer.");
        }
    }

    private static void DrawBigWaveSurface(ITriangleRenderer renderer, Ff7BattlePrimaryBigWaveDraw draw, CameraView view, PixelImage texture)
    {
        bool opaque = draw.Resource == 2;
        TriangleMaterial material = new(texture, opaque ? TriangleBlend.Replace : TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, opaque, Sampler: TriangleSampler.PointClamp);
        Vector4 color = new(new Vector3(draw.Brightness / 255f), 1);
        Span<Vector3> first = stackalloc Vector3[17];
        Span<Vector3> next = stackalloc Vector3[17];
        for (int row = -4; row <= 16; row++)
        {
            for (int column = 0; column <= 16; column++)
            {
                next[column] = view.Transform(draw.SurfacePoint(column, row));
            }
            if (row > -4)
            {
                (int v0, int v1) = draw.SurfaceV(row - 1);
                for (int column = 0; column < 16; column++)
                {
                    Vector3 a = first[column];
                    Vector3 b = next[column];
                    Vector3 c = first[column + 1];
                    Vector3 d = next[column + 1];
                    if (a.Z <= 0 || b.Z <= 0 || c.Z <= 0 || d.Z <= 0 || (int)((a.Z + b.Z + c.Z) / 3) < 4)
                    {
                        continue;
                    }
                    // Native submission walks the Z edge first, while U advances by column.
                    (int u0, int u1) = draw.SurfaceU(column);
                    CameraSpaceVertex left = new(a, new(u0 / 256f, v0 / 256f), color);
                    CameraSpaceVertex front = new(b, new(u1 / 256f, v0 / 256f), color);
                    CameraSpaceVertex right = new(c, new(u0 / 256f, v1 / 256f), color);
                    CameraSpaceVertex back = new(d, new(u1 / 256f, v1 / 256f), color);
                    CameraSpaceTriangleSubmission.Draw(renderer, left, front, right, view.Width, view.Height, view.Focal, material);
                    CameraSpaceTriangleSubmission.Draw(renderer, front, back, right, view.Width, view.Height, view.Focal, material);
                }
            }
            Span<Vector3> previous = first;
            first = next;
            next = previous;
        }
    }
}
