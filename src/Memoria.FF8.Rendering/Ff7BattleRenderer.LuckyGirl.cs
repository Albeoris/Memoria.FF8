using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer?[]? luckyGirlSprites;

    private void DrawLuckyGirl(ITriangleRenderer renderer, Ff7BattlePrimaryLuckyGirlDraw draw, CameraView view)
    {
        bool emblem = draw.Resource == 0;
        int index = (emblem ? 0 : 2) + (draw.Additive ? 1 : 0);
        luckyGirlSprites ??= new Ff7BattleBillboardRenderer?[4];
        Ff7BattleBillboardRenderer sprite = luckyGirlSprites[index] ??= LoadBillboard(emblem ? "lucky.s" : "ff7/data/battle/limit/lgirl/heart.s", [emblem ? "lucky00.tex" : "heart01.tex"], 1, _ => 0, draw.Additive ? TriangleBlend.AlphaAdd : TriangleBlend.Replace);
        Vector3 position = view.Transform(draw.Anchor.Position);
        if (draw.Resource == 1)
        {
            position += new Vector3(draw.Offset.X, -draw.Offset.Y, draw.Offset.Z);
        }
        else
        {
            position = OffsetTowardCamera(position, draw.Scale >> 3);
        }
        sprite.Draw(renderer, 0, position, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Brightness / 128f, opacity: draw.Additive ? 128f / 255 : 1);
    }
}
