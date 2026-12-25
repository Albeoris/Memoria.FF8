using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string UltrasoundDirectory = "ff7/data/battle/special/onpa/";
    private Ff7BattleEffectModel? ultrasoundRing;
    private Ff7BattleBillboardRenderer? ultrasoundSpark;

    private void DrawUltrasound(ITriangleRenderer renderer, Ff7BattlePrimaryUltrasoundDraw draw, CameraView view)
    {
        if (draw.Resource == 0)
        {
            ultrasoundRing ??= Ff7BattleEffectModel.Read(MagicArchive(), UltrasoundDirectory, "onpa_11.rsd", vertexScale: 25);
            Matrix4x4 basis = draw.Basis!.Matrix;
            basis.Translation = draw.Position.Position;
            DrawModel(renderer, ultrasoundRing.Mesh, ultrasoundRing.Textures, basis, view, BeginEffectMaterial(), effectBlendMode: 1);
            return;
        }
        ultrasoundSpark ??= LoadSharedHitmarkBillboard(UltrasoundDirectory + "jo_c04.s", 6);
        DrawBlastSprite(renderer, view, ultrasoundSpark, draw.Position, draw.Frame, 8192, 255, 0, 1);
    }
}
