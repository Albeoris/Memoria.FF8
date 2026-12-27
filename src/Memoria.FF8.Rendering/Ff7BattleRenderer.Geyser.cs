using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? goldCoin;
    private Ff7BattleBillboardRenderer? fadingGoldCoin;

    private void DrawGeyser(ITriangleRenderer renderer, Ff7BattlePrimaryGoldCoinDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = draw.Fade == 0
            ? goldCoin ??= LoadBillboard("coin.s", ["coin.tex"], 4, _ => 0, TriangleBlend.Replace)
            : fadingGoldCoin ??= LoadBillboard("coin.s", ["coin.tex"], 4, _ => 0, TriangleBlend.Add);
        byte brightness = (byte)Math.Min(255, 256 - draw.Fade * 32);
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, 4096, brightness, draw.Roll);
    }

    private static void DrawGeyser(ITriangleRenderer renderer, Ff7BattlePrimaryGeyserFlashDraw draw, CameraView view)
    {
        DrawScreenPulse(renderer, draw.Red, draw.Green, draw.Blue, view);
    }
}
