using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel? diceModel;

    private void DrawDice(ITriangleRenderer renderer, Ff7BattlePrimaryDiceDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        diceModel ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/limit2/dise/", "dise.rsd", 25);
        Matrix4x4 transform = draw.Basis.Matrix;
        transform.Translation = new(draw.Position.X, draw.Position.Y, draw.Position.Z);
        DrawModel(renderer, diceModel.Mesh, diceModel.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Resource == 0 ? 4 : 1);
    }
}
