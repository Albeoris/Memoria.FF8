using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer?[]? cidJumpSprites;

    private void DrawCidJumpSprite(ITriangleRenderer renderer, Ff7BattlePrimaryCidJumpSpriteDraw draw, CameraView view)
    {
        int index = (draw.Hyper ? 2 : 0) + (draw.Hit ? 1 : 0);
        cidJumpSprites ??= new Ff7BattleBillboardRenderer?[4];
        if (cidJumpSprites[index] is not { } sprite)
        {
            string directory = "ff7/data/battle/limit3/" + (draw.Hyper ? "h_jump/" : "b_jump/");
            string page = (draw.Hyper ? "hyper" : "boost") + (draw.Hit ? "01.tex" : "00.tex");
            sprite = LoadBillboard(directory + (draw.Hit ? "hj_hit.s" : "h_jump.s"), [page], draw.Hit ? 6 : 8, _ => 0, TriangleBlend.AlphaAdd);
            cidJumpSprites[index] = sprite;
        }
        Ff7BattleParticlePoint point = draw.Position;
        Vector3 position = view.Transform(new(point.X, point.Y, point.Z));
        sprite.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, 2, opacity: 128f / 255);
    }
}
