using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel? trine;

    private void DrawTrine(ITriangleRenderer renderer, Ff7BattlePrimaryTrineDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        trine ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/blue/trainn/", "trainn_1.rsd", vertexScale: 25);
        Matrix4x4 transform = draw.Basis.Matrix;
        transform.Translation = draw.Center.Position;
        DrawModel(renderer, trine.Mesh, trine.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }
}
