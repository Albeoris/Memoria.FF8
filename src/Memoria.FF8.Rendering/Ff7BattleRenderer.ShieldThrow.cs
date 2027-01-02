using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel?[]? thrownShields;
    private Ff7BattleEffectModel?[]? rocketPunches;

    private void DrawShieldThrow(ITriangleRenderer renderer, Ff7BattlePrimaryShieldThrowDraw draw, CameraView view)
    {
        Ff7BattleEffectModel?[] models = draw.Rocket
            ? rocketPunches ??= new Ff7BattleEffectModel?[2]
            : thrownShields ??= new Ff7BattleEffectModel?[2];
        int side = draw.Model & 1;
        string directory = draw.Rocket ? "ff7/data/battle/special/punch/" : "ff7/data/battle/special/shield/";
        string descriptor = draw.Rocket ? (side == 0 ? "gardl.rsd" : "gardr.rsd") : (side == 0 ? "mag_a.rsd" : "mag_b.rsd");
        Ff7BattleEffectModel model = models[side] ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, descriptor, vertexScale: 25);
        Matrix4x4 transform = draw.Basis.Matrix;
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Model < 2 ? 1 : 4);
    }
}
