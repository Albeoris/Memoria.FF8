using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string UltrasoundDirectory = "ff7/data/battle/special/onpa/";
    private const string WarCryDirectory = "ff7/data/battle/special/toboe2/";
    private Ff7BattleEffectModel? warCryRing;
    private Ff7BattleEffectModel? warCryFlash;
    private Ff7BattleBillboardRenderer? warCrySpark;
    private Ff7BattleEffectModel? ultrasoundRing;
    private Ff7BattleBillboardRenderer? ultrasoundSpark;

    private void DrawUltrasound(ITriangleRenderer renderer, Ff7BattlePrimaryUltrasoundDraw draw, CameraView view)
    {
        if (draw.Basis is { } orientation)
        {
            Ff7BattleEffectModel model = draw switch
            {
                { WarCry: true, Resource: 1 } => warCryFlash ??= Ff7BattleEffectModel.Read(MagicArchive(), WarCryDirectory, "hikari.rsd", vertexScale: 25),
                { WarCry: true } => warCryRing ??= Ff7BattleEffectModel.Read(MagicArchive(), WarCryDirectory, "onpa_11.rsd", vertexScale: 25),
                _ => ultrasoundRing ??= Ff7BattleEffectModel.Read(MagicArchive(), UltrasoundDirectory, "onpa_11.rsd", vertexScale: 25)
            };
            Matrix4x4 basis = orientation.Matrix;
            if (draw.Resource == 1)
            {
                DrawCameraEffectModel(renderer, view, model, basis, view.Transform(draw.Position.Position), draw.Weight, 1, cull: false);
                return;
            }
            basis.Translation = draw.Position.Position;
            DrawModel(renderer, model.Mesh, model.Textures, basis, view, BeginEffectMaterial(), effectBlendMode: 1);
            return;
        }
        if (draw.WarCry)
        {
            warCrySpark ??= LoadBillboard(WarCryDirectory + "onpa1.s", ["toboe00.tex"], 1, _ => 0, TriangleBlend.AlphaAdd);
            DrawBlastSprite(renderer, view, warCrySpark, draw.Position, draw.Frame, draw.Scale, draw.Weight, 0, 128f / 255);
            return;
        }
        ultrasoundSpark ??= LoadSharedHitmarkBillboard(UltrasoundDirectory + "jo_c04.s", 6);
        DrawBlastSprite(renderer, view, ultrasoundSpark, draw.Position, draw.Frame, 8192, 255, 0, 1);
    }
}
