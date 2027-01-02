using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel?[]? autumnLeaves;

    private void DrawAutumnLeaves(ITriangleRenderer renderer, Ff7BattlePrimaryAutumnLeavesDraw draw, CameraView view)
    {
        const string directory = "ff7/data/battle/special/konoha/";
        autumnLeaves ??= new Ff7BattleEffectModel?[3];
        int index = draw.Model % 3;
        Ff7BattleEffectModel model = autumnLeaves[index] ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, $"konoha{index + 1}.rsd", vertexScale: 25);
        Matrix4x4 transform = draw.Rotation;
        transform.Translation = new(draw.X, draw.Y, draw.Z);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Alpha), effectBlendMode: draw.Model < 3 ? 4 : 1);
    }
}
