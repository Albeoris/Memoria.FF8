using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? selfDestruct;

    private void DrawSelfDestruct(ITriangleRenderer renderer, Ff7BattlePrimarySelfDestructDraw draw, CameraView view)
    {
        selfDestruct ??= LoadBillboard("zibaku1.s", ["zibaku1.tex"], 16, _ => 0, TriangleBlend.Replace);
        DrawBlastSprite(renderer, view, selfDestruct, draw.Position, draw.Frame, 8192, 255, 0, 1);
    }
}
