using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string RockTossDirectory = "ff7/data/battle/special/toseki/";
    private Ff7BattleBillboardRenderer? rockTossHit;
    private Ff7BattleExplosionMesh? rockTossModel;
    private PixelImage? rockTossTexture;

    private void DrawRockToss(ITriangleRenderer renderer, Ff7BattlePrimaryRockTossDraw draw, CameraView view)
    {
        if (draw.Resource == 4)
        {
            rockTossHit ??= LoadBillboard(RockTossDirectory + "hit1.s", [RockTossDirectory + "hit1.tex"], 8, _ => 0, TriangleBlend.AlphaAdd);
            DrawBlastSprite(renderer, view, rockTossHit, draw.Position, draw.Frame, 8192, 255, 0, 128f / 255);
            return;
        }

        Ff7BattleExplosionMesh mesh = rockTossModel ??= Ff7PcExecutableData.LoadBattleRockToss(EffectInstallation());
        if (rockTossTexture is null)
        {
            PcTexture page = ReadMagicTexture(MagicArchive(), RockTossDirectory + "isi.tex");
            int palette = (mesh.Clut >> 6) - BinaryPrimitives.ReadInt32LittleEndian(page.Header.Span[0xE0..]);
            rockTossTexture = Ff7TextureDecoder.Decode(page, paletteOverride: palette);
        }
        Matrix4x4 transform = draw.Basis!.Matrix;
        transform.Translation = draw.Position.Position;
        bool split = draw.Resource == 1;
        TriangleMaterial material = new(rockTossTexture, split ? TriangleBlend.Add : TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, !split, Sampler: TriangleSampler.PointClamp);
        float brightness = split ? (256 - draw.Frame * 32) / 255f : 1;
        DrawEffectFragments(renderer, view, mesh, draw.Fragments, transform, draw.Spin?.Matrix ?? Matrix4x4.Identity, Math.Min(1, brightness), material, new(rockTossTexture.Width, rockTossTexture.Height));
    }
}
