using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private PixelImage? earthBreathRibbon;
    private Ff7BattleBillboardRenderer? earthBreathSpark;

    private void DrawEarthBreath(ITriangleRenderer renderer, Ff7BattlePrimaryEarthBreathDraw draw, CameraView view)
    {
        if (draw.Resource == 0)
        {
            earthBreathSpark ??= LoadBillboard("daichi.s", ["daichi.tex"], 10, _ => 0, TriangleBlend.Add);
            foreach (Ff7BattleParticlePoint point in draw.Points)
            {
                earthBreathSpark.Draw(renderer, draw.Frame, view.Transform(new(point.X, point.Y, point.Z)), view.Width, view.Height, view.Focal);
            }
            return;
        }

        PixelImage texture = earthBreathRibbon ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "hl_wind.tex"));
        Vector4 color = new(new Vector3(draw.Weight / 255f), 1);
        TriangleMaterial material = new(texture, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        for (int i = 0; i < draw.Segments; i++)
        {
            int u = i == 0 || i == draw.Segments - 1 ? 64 : 0;
            int v = i == 0 ? 63 : 0;
            CameraSpaceVertex a = Corner(i, -100, u, v);
            CameraSpaceVertex b = Corner(i, 100, u + 63, v);
            CameraSpaceVertex c = Corner(i + 1, -100, u, 63 - v);
            CameraSpaceVertex d = Corner(i + 1, 100, u + 63, 63 - v);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
        }

        CameraSpaceVertex Corner(int index, int offset, int u, int v)
        {
            Ff7BattleParticlePoint point = draw.Points[(draw.Frame + index) % 21];
            Vector3 position = new(point.X, (short)(point.Y + offset), point.Z);
            return new(view.Transform(position), new((u + 0.5f) / texture.Width, (v + 0.5f) / texture.Height), color);
        }
    }
}
