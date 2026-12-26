using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string ConfuMissileDirectory = "ff7/data/battle/special/yami/";
    private Ff7BattleEffectModel?[]? confuMissileModels;
    private Ff7BattleBillboardRenderer? confuMissileExhaust;
    private Ff7BattleBillboardRenderer? confuMissileHit;
    private Ff7BattleBillboardRenderer? confuMissileBurst;

    private void DrawConfuMissile(ITriangleRenderer renderer, Ff7BattlePrimaryConfuMissileModelDraw draw, CameraView view)
    {
        confuMissileModels ??= new Ff7BattleEffectModel?[10];
        Ff7BattleEffectModel model = confuMissileModels[draw.Model] ??= Ff7BattleEffectModel.Read(MagicArchive(), ConfuMissileDirectory, $"misa{draw.Model + 1}.rsd", vertexScale: 25);
        Matrix4x4 transform = draw.Basis.Matrix;
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, Ff7BattleStageFade.Alpha(128)), effectBlendMode: 4);
    }

    private void DrawConfuMissile(ITriangleRenderer renderer, Ff7BattlePrimaryConfuMissileSpriteDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = draw.Resource switch
        {
            10 => confuMissileExhaust ??= LoadBillboard(ConfuMissileDirectory + "hunsya.s", ["yami00.tex"], 3, _ => 0, TriangleBlend.Replace),
            12 => confuMissileBurst ??= LoadBillboard(ConfuMissileDirectory + "baku1.s", ["yami03.tex"], 16, _ => 0, TriangleBlend.AlphaAdd),
            13 => confuMissileHit ??= LoadBillboard(ConfuMissileDirectory + "hit1.s", ["yami00.tex"], 8, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("Unknown FFVII Confu Missile sprite.")
        };
        byte brightness = draw.Resource switch
        {
            12 => 32,
            13 => 192,
            _ => 255
        };
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, draw.Resource == 12 ? 16384 : 8192, brightness, 0, draw.Resource == 10 ? 1 : 128f / 255);
    }

    private static void DrawConfuMissile(ITriangleRenderer renderer, Ff7BattlePrimaryConfuMissileSparkDraw draw, CameraView view)
    {
        foreach (Ff7BattleParticlePoint point in draw.Points)
        {
            DrawWorldSpark(renderer, view, new(point.X, point.Y, point.Z), new(128f / 255, 64f / 255, 32f / 255, 1));
        }
    }
}
