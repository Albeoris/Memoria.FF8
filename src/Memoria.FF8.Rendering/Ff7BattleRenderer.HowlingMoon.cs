using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private PixelImage? howlingMoonTexture;
    private Ff7BattleBillboardRenderer? howlingMoonCloud;

    private void DrawHowlingMoon(ITriangleRenderer renderer, Ff7BattlePrimaryHowlingMoonDraw draw, CameraView view)
    {
        if (draw.Brightness == 0)
        {
            return;
        }
        float light = draw.Brightness * 2 / 255f;
        if (draw.Resource == 3)
        {
            const string directory = "ff7/data/battle/limit3/h_moon/";
            howlingMoonCloud ??= LoadBillboard(directory + "smoke_1.s", [directory + "smoke_1.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
            foreach (Ff7BattleFangSprite sprite in draw.Sprites!)
            {
                Ff7BattleParticlePoint p = sprite.Point;
                Vector3 anchor = SpriteAnchor(p.X, p.Y, p.Z, sprite.Scale >> 3, view);
                howlingMoonCloud.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, sprite.Scale / 4096f, brightness: light, opacity: 128f / 255);
            }
            return;
        }

        PixelImage texture = howlingMoonTexture ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "moon.tex"));
        bool additive = draw.Resource == 1;
        TriangleMaterial material = new(texture, additive ? TriangleBlend.AlphaAdd : TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        Vector4 tint = new(new Vector3(light), additive ? 128f / 255 : 1);
        Ff7BattleParticlePoint center = draw.Center;
        Matrix4x4 transform = draw.Basis!.Matrix;
        transform.Translation = new(center.X, center.Y, center.Z);
        int offset = Ff7BattlePrimaryEffects.HowlingMoonRowOffset(draw, 0);
        CameraSpaceVertex a = Corner(0, 0, offset);
        CameraSpaceVertex b = Corner(255, 0, offset);
        for (int row = 1; row <= 255; row++)
        {
            offset = Ff7BattlePrimaryEffects.HowlingMoonRowOffset(draw, row);
            CameraSpaceVertex c = Corner(0, row, offset);
            CameraSpaceVertex d = Corner(255, row, offset);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
            a = c;
            b = d;
        }

        CameraSpaceVertex Corner(int u, int v, int shift)
        {
            Vector3 local = new((u == 0 ? -1024 : 1024) + shift, -1024 + v * 8, 0);
            return new(view.Transform(Vector3.Transform(local, transform)), new((u + 0.5f) / texture.Width, (v + 0.5f) / texture.Height), tint);
        }
    }
}
