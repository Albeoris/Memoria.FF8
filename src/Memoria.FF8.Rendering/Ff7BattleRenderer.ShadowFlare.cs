using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string ShadowFlareDirectory = "ff7/data/battle/blue/sflea/";
    private Ff7BattleBillboardRenderer? shadowFlareParticles;
    private Ff7BattleBillboardRenderer? shadowFlareBlast;
    private PixelImage? shadowFlareGround;

    private void DrawShadowFlare(ITriangleRenderer renderer, Ff7BattlePrimaryShadowFlareDraw draw, CameraView view)
    {
        if (draw.Part == Ff7BattleShadowFlarePart.Flash)
        {
            float right = 319 * view.Width / 320f;
            float bottom = 180 * view.Height / 240f;
            TriangleMaterial material = new(null, TriangleBlend.Replace, TriangleDepthComparison.Always, false);
            TriangleVertex a = new(Vector2.Zero, 1, 1, default, new(new Vector3(draw.Weight / 255f), 1));
            TriangleVertex b = a with { Position = new(right, 0) };
            TriangleVertex c = a with { Position = new(0, bottom) };
            TriangleVertex d = a with { Position = new(right, bottom) };
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
            return;
        }
        if (draw.Part == Ff7BattleShadowFlarePart.Ground)
        {
            DrawShadowFlareGround(renderer, draw, view);
            return;
        }
        Ff7BattleBillboardRenderer sprite = draw.Part switch
        {
            Ff7BattleShadowFlarePart.Particle => shadowFlareParticles ??= LoadBillboard(ShadowFlareDirectory + "exp_1.s", [ShadowFlareDirectory + "flea_4.tex"], 8, _ => 0, TriangleBlend.Alpha),
            Ff7BattleShadowFlarePart.Blast => shadowFlareBlast ??= LoadBillboard(ShadowFlareDirectory + "exp_2.s", [ShadowFlareDirectory + "flea_3.tex"], 16, _ => 0, TriangleBlend.Alpha),
            _ => throw new InvalidDataException("FFVII Shadow Flare has an unknown sprite.")
        };
        Vector3 anchor = SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, draw.Offset, view);
        sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Weight / 255f);
    }

    private void DrawShadowFlareGround(ITriangleRenderer renderer, Ff7BattlePrimaryShadowFlareDraw draw, CameraView view)
    {
        shadowFlareGround ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), ShadowFlareDirectory + "flea_5.tex"), paletteOverride: 0);
        TriangleMaterial material = new(shadowFlareGround, TriangleBlend.Alpha, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp) { AlphaMultiplier = Ff7ModelMaterialState.EffectAlpha(TriangleBlend.Alpha) / 255f };
        Vector4 tint = new(new Vector3(draw.Weight / 255f), 1);
        Vector3 origin = draw.Position.Position;
        float half = 288 * draw.Scale / 4096f;
        CameraSpaceVertex a = new(view.Transform(origin + new Vector3(-half, 0, -half)), new(0, 0), tint);
        CameraSpaceVertex b = new(view.Transform(origin + new Vector3(half, 0, -half)), new(1, 0), tint);
        CameraSpaceVertex c = new(view.Transform(origin + new Vector3(-half, 0, half)), new(0, 1), tint);
        CameraSpaceVertex d = new(view.Transform(origin + new Vector3(half, 0, half)), new(1, 1), tint);
        CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
        CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
    }
}
