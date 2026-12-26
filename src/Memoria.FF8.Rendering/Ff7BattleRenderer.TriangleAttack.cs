using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string TriangleAttackDirectory = "ff7/data/battle/special/triangle/";
    private Ff7BattleEffectModel?[]? triangleAttackModels;
    private Ff7BattleBillboardRenderer?[]? triangleAttackSprites;

    private void DrawTriangleAttack(ITriangleRenderer renderer, Ff7BattlePrimaryTriangleAttackModelDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        triangleAttackModels ??= new Ff7BattleEffectModel?[13];
        Ff7BattleEffectModel model = triangleAttackModels[draw.Model] ??= LoadTriangleAttackModel(draw.Model);
        Matrix4x4 transform = draw.Basis.Matrix;
        if (draw.Model == 8)
        {
            DrawCameraEffectModel(renderer, view, model, transform, view.Transform(draw.Position.Position), draw.Weight, 1, cull: false);
            return;
        }
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private Ff7BattleEffectModel LoadTriangleAttackModel(int index)
    {
        ReadOnlySpan<string> descriptors = ["eletri1.rsd", "eletri2.rsd", "eletri3.rsd", "eletri4.rsd", "eletri5.rsd", "eletri6.rsd", "tri.rsd", "kaku.rsd", "hikari.rsd", "elec1.rsd", "elec2.rsd", "elec3.rsd", "elec4.rsd"];
        return Ff7BattleEffectModel.Read(MagicArchive(), TriangleAttackDirectory, descriptors[index], vertexScale: 25);
    }

    private void DrawTriangleAttack(ITriangleRenderer renderer, Ff7BattlePrimaryTriangleAttackSpriteDraw draw, CameraView view)
    {
        DrawBlastSprite(renderer, view, TriangleAttackSprite(draw.Resource), draw.Position, draw.Frame, draw.Scale, draw.Brightness, 0, draw.Resource == 17 ? 1 : 128f / 255);
    }

    private void DrawTriangleAttack(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        DrawBlastSprite(renderer, view, TriangleAttackSprite(draw.Resource), draw.Position, draw.Frame, 12288, 255, (short)draw.Roll, 128f / 255);
    }

    private Ff7BattleBillboardRenderer TriangleAttackSprite(int resource)
    {
        triangleAttackSprites ??= new Ff7BattleBillboardRenderer?[8];
        return triangleAttackSprites[resource - 13] ??= resource switch
        {
            >= 13 and <= 16 => LoadBillboard(TriangleAttackDirectory + $"hit{resource - 12}.s", ["tri01.tex"], 12, _ => 0, TriangleBlend.AlphaAdd),
            17 => LoadSharedHitmarkBillboard(TriangleAttackDirectory + "jo_c01.s", 8),
            18 or 19 => LoadBillboard($"t_{resource - 17}.s", ["tri02.tex"], 14, _ => 0, TriangleBlend.AlphaAdd),
            20 => LoadBillboard(TriangleAttackDirectory + "kou.s", ["tri01.tex"], 2, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("Unknown FFVII Triangle Attack sprite.")
        };
    }
}
