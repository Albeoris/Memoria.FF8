using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel? quakeGround;
    private Ff7BattleEffectModel? clubGround;

    private void DrawQuake(ITriangleRenderer renderer, Ff7BattlePrimaryQuakeDraw draw, CameraView view)
    {
        if (draw.Scale == 0)
        {
            return;
        }
        Ff7BattleEffectModel model = draw.Club
            ? clubGround ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/special/club1", "queik.rsd", vertexScale: 25)
            : quakeGround ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/magic/queik", "queik.rsd", vertexScale: 25);
        Matrix4x4 transform = Matrix4x4.CreateScale(draw.Scale / 4096f) * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: 4);
    }
}
