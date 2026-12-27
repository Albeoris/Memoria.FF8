using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleSummonAnimation? confusionAnimation;
    private Ff7BattleBillboardRenderer? confusionSprite;

    private void DrawConfusion(ITriangleRenderer renderer, Ff7BattlePrimaryConfusionDraw draw, CameraView view)
    {
        if (draw.Basis is null)
        {
            confusionAnimation ??= Ff7BattleSummonAnimation.Load(MagicArchive(), "confdat");
            DrawEffectActor(renderer, view, confusionAnimation, draw.Position, draw.Yaw, draw.ScriptAge, draw.FadeOut);
            return;
        }
        confusionSprite ??= LoadBillboard("confu_1.s", ["confu_1.tex"], 1, _ => 0, TriangleBlend.Add);
        confusionSprite.Draw(renderer, 0, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, brightness: draw.Brightness / 255f, axes: SpriteAxes(view, draw.Basis.Matrix));
    }
}
