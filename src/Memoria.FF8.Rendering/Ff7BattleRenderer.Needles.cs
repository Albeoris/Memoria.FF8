using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string NeedlesDirectory = "ff7/data/battle/special/hari/";
    private Ff7BattleEffectModel? needlesModel;
    private Ff7BattleBillboardRenderer? needlesSpark;

    private void DrawNeedlesMesh(ITriangleRenderer renderer, Ff7BattlePrimaryNeedlesMeshDraw draw, CameraView view)
    {
        needlesModel ??= Ff7BattleEffectModel.Read(MagicArchive(), NeedlesDirectory, "hari1.rsd", vertexScale: 25);
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, needlesModel.Mesh, needlesModel.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Model == 0 ? 4 : 1);
    }

    private void DrawNeedlesSpark(ITriangleRenderer renderer, Ff7BattlePrimaryNeedlesSparkDraw draw, CameraView view)
    {
        needlesSpark ??= LoadBillboard("iro.s", ["iro.tex"], 8, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true);
        Vector3 anchor = SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, draw.Radius, view);
        needlesSpark.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, 3, opacity: 128f / 255);
    }
}
