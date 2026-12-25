using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? aqualungSprite;

    private void DrawAqualung(ITriangleRenderer renderer, Ff7BattlePrimaryAqualungDraw draw, CameraView view)
    {
        if (draw.Scale == 0)
        {
            return;
        }
        aqualungSprite ??= LoadBillboard("aqua.s", ["aqua.tex"], 1, _ => 0, TriangleBlend.Add);
        Ff7BattleBraverPoint position = draw.Position;
        aqualungSprite.Draw(renderer, 0, SpriteAnchor(position.X, position.Y, position.Z, draw.Scale >> 2, view), view.Width, view.Height, view.Focal, draw.Scale / 4096f);
    }
}
