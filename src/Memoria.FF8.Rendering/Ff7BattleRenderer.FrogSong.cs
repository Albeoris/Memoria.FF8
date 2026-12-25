using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? frogSongFrogs;
    private Ff7BattleBillboardRenderer? frogSongNotes;

    private void DrawFrogSong(ITriangleRenderer renderer, Ff7BattlePrimaryFrogSongDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprites = draw.Note
            ? frogSongNotes ??= LoadBillboard("onpu1.s", ["ff7/data/battle/blue/kaeru/onpu1.tex"], 1, _ => 0, TriangleBlend.AlphaAdd)
            : frogSongFrogs ??= LoadBillboard("kaeru.s", ["kaeru_1.tex"], 12, _ => 0, TriangleBlend.AlphaAdd);
        float brightness = Math.Min(255, draw.Brightness * 2) / 255f;
        foreach (Ff7BattleFrogSongSprite sprite in draw.Sprites)
        {
            Vector3 anchor = SpriteAnchor(sprite.Position.X, sprite.Position.Y, sprite.Position.Z, sprite.Scale >> 2, view);
            sprites.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, sprite.Scale / 4096f, brightness: brightness, opacity: 128f / 255);
        }
    }
}
