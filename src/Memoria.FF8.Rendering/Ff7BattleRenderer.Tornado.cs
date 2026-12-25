using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string TornadoDirectory = "ff7/data/battle/magic/tornado/";
    private Ff7BattleEffectModel? tornadoUpper;
    private Ff7BattleEffectModel? tornadoLower;
    private Ff7BattleBillboardRenderer? tornadoParticle;

    private void DrawTornado(ITriangleRenderer renderer, Ff7BattlePrimaryTornadoDraw draw, CameraView view)
    {
        if (draw.Part == Ff7BattleTornadoPart.Particle)
        {
            tornadoParticle ??= new([[new(0, 0, -24, -24, 0, 0, 0x2C, 0x7808, 47, 47)]], [ReadMagicTexture(MagicArchive(), TornadoDirectory + "tornad00.tex")], _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true);
            foreach (Ff7BattleTornadoStream stream in draw.Streams)
            {
                int count = Math.Min((int)stream.Age - 1, 5);
                for (int i = 1; i < count; i++)
                {
                    Ff7BattleTornadoPoint point = stream[8 - count + i - 1];
                    Vector3 anchor = view.Transform(new(point.X, point.Y, point.Z));
                    if (anchor.Z is > 0 and < 30000)
                    {
                        int shade = i * 128 / 5 * draw.Fade >> 12;
                        tornadoParticle.Draw(renderer, 0, anchor, view.Width, view.Height, view.Focal, brightness: shade * 2 / 255f, opacity: 128f / 255);
                    }
                }
            }
            return;
        }
        if (draw.Part == Ff7BattleTornadoPart.Ribbon)
        {
            DrawTornadoRibbons(renderer, draw, view);
            return;
        }

        if (draw.Weight == 0)
        {
            return;
        }
        Ff7BattleEffectModel model = draw.Part == Ff7BattleTornadoPart.Upper
            ? tornadoUpper ??= Ff7BattleEffectModel.Read(MagicArchive(), TornadoDirectory, "tornado1.rsd", vertexScale: 25)
            : tornadoLower ??= Ff7BattleEffectModel.Read(MagicArchive(), TornadoDirectory, "tornado2.rsd", vertexScale: 25);
        Matrix4x4 transform = (draw.Basis ?? throw new InvalidDataException("FFVII Tornado lost its model orientation.")).Matrix;
        transform.Translation = draw.Center.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private static void DrawTornadoRibbons(ITriangleRenderer renderer, Ff7BattlePrimaryTornadoDraw draw, CameraView view)
    {
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        float increment = (draw.Fade * 16 >> 12) / 255f;
        foreach (Ff7BattleTornadoStream stream in draw.Streams)
        {
            int count = Math.Min((int)stream.Age - 1, 8);
            for (int i = 1; i < count; i++)
            {
                Ff7BattleTornadoPoint start = stream[8 - count + i - 1];
                Ff7BattleTornadoPoint end = stream[8 - count + i];
                float previous = increment * (i - 1);
                float next = i == count - 1 ? 0 : increment * i;
                CameraSpaceVertex a = Corner(start, -25, previous);
                CameraSpaceVertex b = Corner(start, 25, previous);
                CameraSpaceVertex c = Corner(end, -25, next);
                CameraSpaceVertex d = Corner(end, 25, next);
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
                CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
            }
        }

        CameraSpaceVertex Corner(Ff7BattleTornadoPoint point, int offset, float shade)
        {
            return new(view.Transform(new(point.X, point.Y + offset, point.Z)), default, new(shade, shade, shade, 1));
        }
    }
}
