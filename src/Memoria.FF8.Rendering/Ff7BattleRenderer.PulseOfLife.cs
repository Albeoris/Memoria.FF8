using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel? pulseOfLifeGlow;
    private Ff7BattleBillboardRenderer? pulseOfLifeRing;
    private Ff7BattleBillboardRenderer? pulseOfLifeLight;

    private void DrawPulseOfLife(ITriangleRenderer renderer, Ff7BattlePrimaryPulseOfLifeDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }

        Ff7BattleParticlePoint point = draw.Position;
        Vector3 position = SpriteAnchor(point.X, point.Y, point.Z, draw.Radius, view);
        if (draw.Resource == 0)
        {
            pulseOfLifeGlow ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/limit/kodou/", "gl_light.rsd", 100);
            DrawCameraEffectModel(renderer, view, pulseOfLifeGlow, Matrix4x4.CreateScale(draw.Scale / 4096f), position, draw.Weight, 1, cull: false);
            return;
        }
        Ff7BattleBillboardRenderer sprite = draw.Resource == 1
            ? pulseOfLifeRing ??= LoadBillboard("kodou.s", ["kodou.tex"], 10, _ => 0, TriangleBlend.Add)
            : pulseOfLifeLight ??= LoadBillboard("hl_light.s", ["hl_light.tex"], 4, _ => 0, TriangleBlend.Add);
        Ff7BattleBillboardRenderer.Axes? axes = LimitSpriteAxes(draw.Roll);
        for (int i = 0; i < draw.Copies; i++)
        {
            sprite.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Weight / 255f, axes: axes);
        }
    }
}
