using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string DiamondSuitDirectory = "ff7/data/battle/special/dia1/";
    private Ff7BattleEffectModel? diamondCoin;
    private Ff7BattleBillboardRenderer? diamondLight;
    private Ff7BattleBillboardRenderer? diamondHit;

    private void DrawCardSuit(ITriangleRenderer renderer, Ff7BattlePrimaryCardSuitModelDraw draw, CameraView view)
    {
        diamondCoin ??= Ff7BattleEffectModel.Read(MagicArchive(), DiamondSuitDirectory, "koin.rsd", vertexScale: 100);
        Matrix4x4 transform = draw.Rotation;
        transform.Translation = new(draw.Position.X, draw.Position.Y, draw.Position.Z);
        DrawModel(renderer, diamondCoin.Mesh, diamondCoin.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Resource == 4 ? 4 : 1);
    }

    private void DrawCardSuit(ITriangleRenderer renderer, Ff7BattlePrimaryCardSuitSpriteDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = draw.Resource == 2
            ? diamondLight ??= LoadBillboard(DiamondSuitDirectory + "hikari1.s", [DiamondSuitDirectory + "hikari1.tex"], 3, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true)
            : diamondHit ??= LoadBillboard(DiamondSuitDirectory + "hit1.s", [DiamondSuitDirectory + "hit1.tex"], 8, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true);
        foreach (Ff7BattleDiamondSpark spark in draw.Sparks)
        {
            Ff7BattleParticlePoint point = spark.Position;
            Vector3 anchor = SpriteAnchor(point.X, point.Y, point.Z, spark.Scale >> 3, view);
            sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, spark.Scale / 4096f, brightness: draw.Resource == 2 ? 1 : 208f / 255, opacity: 128f / 255);
        }
    }
}
