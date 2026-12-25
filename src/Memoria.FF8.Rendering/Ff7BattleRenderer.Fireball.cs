using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string FireballPath = "ff7/data/battle/special/kaen/";
    private Ff7BattleEffectModel?[]? fireballModels;
    private Ff7BattleBillboardRenderer?[]? fireballSprites;

    private void DrawFireballMesh(ITriangleRenderer renderer, Ff7BattlePrimaryFireballMeshDraw draw, CameraView view)
    {
        fireballModels ??= new Ff7BattleEffectModel?[8];
        Ff7BattleEffectModel model = fireballModels[draw.Model] ??= Ff7BattleEffectModel.Read(MagicArchive(), FireballPath, $"soto{draw.Model + 1}.rsd", vertexScale: 25);
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: 1);
    }

    private void DrawFireballSprite(ITriangleRenderer renderer, Ff7BattlePrimaryFireballSpriteDraw draw, CameraView view)
    {
        int scale = draw.Resource == 8 ? 4096 : draw.Frame < 4 ? 5120 : 8192;
        Ff7BattleBillboardRenderer sprite = FireballSprite(draw.Resource, draw.Brightness < 255);
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, scale, draw.Brightness, draw.Roll, 1);
    }

    private Ff7BattleBillboardRenderer FireballSprite(int resource, bool fading)
    {
        fireballSprites ??= new Ff7BattleBillboardRenderer?[6];
        int index = fading ? 5 : resource - 8;
        return fireballSprites[index] ??= LoadFireballSprite(resource, fading);
    }

    private Ff7BattleBillboardRenderer LoadFireballSprite(int resource, bool fading)
    {
        const string texture = FireballPath + "kaen202.tex";
        switch (resource)
        {
            case 8:
                return LoadBillboard(FireballPath + "hikari1.s", [texture], 1, _ => 0, TriangleBlend.Add);
            case 9:
                return LoadBillboard(FireballPath + "hit1.s", [texture], 8, _ => 0, TriangleBlend.Replace);
            case 10:
                PcTexture atlas = grenadeTexture ?? throw new InvalidOperationException("FFVII Fireball requires the shared hitmark atlas.");
                return new(BattleBillboard.Read(Read(MagicArchive(), FireballPath + "jo_c02.s")), [atlas], _ => 0, TriangleBlend.Replace);
            case 11:
                return LoadBillboard(FireballPath + "hassya1.s", [texture], 8, _ => 0, TriangleBlend.Replace);
            case 12:
                return LoadBillboard(FireballPath + "hahen.s", [texture], 20, _ => 0, fading ? TriangleBlend.Add : TriangleBlend.Replace);
            default:
                throw new InvalidDataException("Unknown FFVII Fireball sprite.");
        }
    }
}
