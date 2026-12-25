using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? level5DeathSprite;
    private Ff7BattleEffectModel? level5DeathLight;
    private Vector3[]? level5DeathPositions;

    private void DrawLevel5Death(ITriangleRenderer renderer, Ff7BattlePrimaryLevel5DeathDraw draw, CameraView view)
    {
        Vector3 anchor = SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, draw.Scale >> (draw.Model ? 3 : 2), view);
        float scale = draw.Scale / 4096f;
        if (!draw.Model)
        {
            level5DeathSprite ??= LoadBillboard("lv5deth.s", ["lv5deth.tex"], 8, _ => 0, TriangleBlend.AlphaAdd);
            level5DeathSprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, scale, brightness: draw.Weight / 128f, opacity: 128f / 255);
            return;
        }
        level5DeathLight ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/blue/lv5deth/", "light_1.rsd", vertexScale: 25);
        DrawBillboardLight(renderer, view, level5DeathLight, ref level5DeathPositions, anchor, scale, draw.Weight);
    }
}
