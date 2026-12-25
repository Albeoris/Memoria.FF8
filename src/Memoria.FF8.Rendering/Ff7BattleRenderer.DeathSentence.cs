using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleSummonAnimation? sentenceAnimation;
    private PixelImage? roulettePointer;

    private void DrawDeathSentence(ITriangleRenderer renderer, Ff7BattlePrimaryDeathSentenceDraw draw, CameraView view)
    {
        if (draw.PointerSlot < 0)
        {
            sentenceAnimation ??= Ff7BattleSummonAnimation.Load(MagicArchive(), "5dethdat");
            DrawEffectActor(renderer, view, sentenceAnimation, draw.Position, draw.Yaw, draw.ScriptAge, draw.FadeOut);
            return;
        }
        Vector3 anchor = view.Transform(draw.Position.Position);
        if (anchor.Z <= 0)
        {
            return;
        }
        PixelImage texture = roulettePointer ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "yubi.tex"), useColorKey: true);
        Vector2 point = CameraSpaceTriangleSubmission.Project(new(anchor, Vector2.Zero), view.Width, view.Height, view.Focal).Position;
        float unit = view.Height / 240f;
        bool ally = draw.PointerSlot < 4;
        float left = point.X - (ally ? 24 * unit : 0);
        float right = left + 24 * unit;
        float bottom = point.Y + 16 * unit;
        float u0 = ally ? 48f / texture.Width : 0;
        float u1 = ally ? 0 : 48f / texture.Width;
        DrawLayer(0, 32, TriangleBlend.Replace, 1);
        DrawLayer(33, 64, TriangleBlend.Alpha, 128f / 255);

        void DrawLayer(int topV, int bottomV, TriangleBlend blend, float opacity)
        {
            Vector4 color = new(1, 1, 1, opacity);
            float v0 = topV / (float)texture.Height;
            float v1 = bottomV / (float)texture.Height;
            TriangleVertex a = new(new(left, point.Y), 0.2f, 1, new(u0, v0), color);
            TriangleVertex b = new(new(right, point.Y), 0.2f, 1, new(u1, v0), color);
            TriangleVertex c = new(new(left, bottom), 0.2f, 1, new(u0, v1), color);
            TriangleVertex d = new(new(right, bottom), 0.2f, 1, new(u1, v1), color);
            TriangleMaterial material = new(texture, blend, TriangleDepthComparison.Always, false, Sampler: TriangleSampler.PointClamp);
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
        }
    }
}
