using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string WLaserDirectory = "ff7/data/battle/special/wlaser/";
    private readonly Ff7BattleBillboardRenderer?[] wLaserSprites = new Ff7BattleBillboardRenderer?[4];

    private void DrawWLaser(ITriangleRenderer renderer, Ff7BattlePrimaryWLaserDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer beam = wLaserSprites[0] ??= LoadBillboard(WLaserDirectory + "reza1.s", ["wlaser02.tex"], 8, _ => 0, TriangleBlend.AlphaAdd);
        Ff7BattleBillboardRenderer.Axes axes = new(view.TransformDirection(draw.Basis.Right.Position / 4096), view.TransformDirection(draw.Basis.Up.Position / 4096));
        beam.Draw(renderer, draw.Frame, view.Transform(draw.Origin.Position), view.Width, view.Height, view.Focal, opacity: 128f / 255, axes: axes);
    }

    private void DrawWLaserBurst(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = wLaserSprites[draw.Resource] ??= draw.Resource switch
        {
            1 => LoadBillboard(WLaserDirectory + "maru.s", ["wlaser01.tex"], 3, _ => 0, TriangleBlend.AlphaAdd),
            2 => LoadSharedHitmarkBillboard(WLaserDirectory + "jo_c04.s", 6),
            3 => LoadBillboard(WLaserDirectory + "baku1.s", ["wlaser00.tex"], 16, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("Unknown FFVII W-Laser impact.")
        };
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, 8192, 255, 0, draw.Resource == 2 ? 1 : 128f / 255);
    }
}
