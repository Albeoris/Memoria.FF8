using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? echoScreen;
    private Ff7BattleBillboardRenderer? smokeBomb;

    private void DrawItemMist(ITriangleRenderer renderer, Ff7BattlePrimaryItemMistDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer strip;
        Vector3 position;
        if (draw.Anchor is { } joint)
        {
            strip = echoScreen ??= LoadBillboard("ff7/data/battle/item/yamabiko/kemuri.s", ["echoes.tex"], Ff7BattlePrimaryEffects.ItemMistFrames, _ => 0, TriangleBlend.Add);
            position = SpriteAnchor(joint.X, joint.Y, joint.Z, draw.Radius, view) + new Vector3(draw.X, -draw.Y, 0);
        }
        else
        {
            strip = smokeBomb ??= LoadBillboard("ff7/data/battle/item/kemuri/kemuri.s", ["smkball.tex"], Ff7BattlePrimaryEffects.ItemMistFrames, _ => 0, TriangleBlend.Add);
            position = new(draw.X * 4, -draw.Y * 4, view.NativeFocal * 4);
        }
        strip.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, draw.Scale / 4096f);
    }
}
