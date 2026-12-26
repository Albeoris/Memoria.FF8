using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? magicBreath;
    private Ff7BattleBillboardRenderer? tropicWind;

    private void DrawMagicBreath(ITriangleRenderer renderer, Ff7BattlePrimaryMagicBreathDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Brightness == 0)
        {
            return;
        }
        Ff7BattleBillboardRenderer sprite = draw.Heat
            ? tropicWind ??= LoadBillboard("ff7/data/battle/special/heatbu/magikal.s", ["heat.tex"], 1, _ => 0, TriangleBlend.AlphaAdd)
            : magicBreath ??= LoadBillboard("ff7/data/battle/blue/magikal/magikal.s", ["magikal.tex"], 1, _ => 0, TriangleBlend.AlphaAdd);
        Ff7BattleParticlePoint position = draw.Position;
        float brightness = Math.Min(255, draw.Brightness * 2) / 255f;
        sprite.Draw(renderer, 0, SpriteAnchor(position.X, position.Y, position.Z, draw.Scale >> 2, view), view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: brightness, opacity: 128f / 255);
    }
}
