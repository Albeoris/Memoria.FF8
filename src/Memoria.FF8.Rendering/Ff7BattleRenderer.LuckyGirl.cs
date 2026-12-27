using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? luckyGirlEmblem;
    private Ff7BattleBillboardRenderer? luckyGirlHeart;

    private void DrawLuckyGirl(ITriangleRenderer renderer, Ff7BattlePrimaryLuckyGirlDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = draw.Resource switch
        {
            0 => luckyGirlEmblem ??= LoadBillboard("lucky.s", ["lucky00.tex"], 1, _ => 0, TriangleBlend.Add),
            1 or 2 => luckyGirlHeart ??= LoadBillboard("ff7/data/battle/limit/lgirl/heart.s", ["heart01.tex"], 1, _ => 0, TriangleBlend.Add),
            _ => throw new InvalidDataException("Unknown FFVII Lucky Girl layer.")
        };
        Vector3 position = view.Transform(draw.Anchor.Position);
        if (draw.Resource == 1)
        {
            position += new Vector3(draw.Offset.X, -draw.Offset.Y, draw.Offset.Z);
        }
        else
        {
            position = OffsetTowardCamera(position, draw.Scale >> 3);
        }
        sprite.Draw(renderer, 0, position, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Brightness / 128f);
    }
}
