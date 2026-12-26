using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel?[]? furyBrandModels;
    private Ff7BattleBillboardRenderer?[]? furyBrandSprites;

    private void DrawFuryBrand(ITriangleRenderer renderer, Ff7BattlePrimaryFuryBrandDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Weight == 0)
        {
            return;
        }

        Ff7BattleParticlePoint point = draw.Position;
        if (draw.Resource <= 1)
        {
            furyBrandModels ??= new Ff7BattleEffectModel?[2];
            Ff7BattleEffectModel model = furyBrandModels[draw.Resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/limit/rakuin/", draw.Resource == 0 ? "ikari1.rsd" : "ikari2.rsd", 200);
            Matrix4x4 transform = Matrix4x4.CreateScale(draw.Scale / 4096f);
            transform.Translation = new(point.X, point.Y, point.Z);
            DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
            return;
        }
        furyBrandSprites ??= new Ff7BattleBillboardRenderer?[3];
        Ff7BattleBillboardRenderer sprite = furyBrandSprites[draw.Resource - 2] ??= LoadBillboard(draw.Resource == 2 ? "thunder.s" : $"dengeki{draw.Resource - 2}.s", ["plazma.tex"], draw.Resource == 2 ? 2 : 8, _ => 0, TriangleBlend.Add);
        Vector3 position = SpriteAnchor(point.X, point.Y, point.Z, -draw.Offset, view);
        sprite.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Weight / 255f, axes: LimitSpriteAxes(draw.Roll));
    }

    private static Ff7BattleBillboardRenderer.Axes? LimitSpriteAxes(short roll)
    {
        if (roll == 0)
        {
            return null;
        }
        (short cosine, short sine) = Ff7BattlePrimaryEffects.LimitSpriteTilt(roll);
        return new(new Vector3(cosine, -sine, 0) / 4096, new Vector3(-sine, -cosine, 0) / 4096);
    }
}
