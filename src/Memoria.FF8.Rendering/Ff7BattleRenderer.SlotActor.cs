using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleSummonAnimation? toySoldierAnimation;
    private Ff7BattleSummonAnimation? mogAnimation;

    private void DrawSlotActor(ITriangleRenderer renderer, Ff7BattlePrimarySlotActorDraw draw, CameraView view)
    {
        if (draw.Flash >= 0)
        {
            SharedParticleStrip(0x7A87, 0x20).Draw(renderer, draw.Flash, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal);
            return;
        }
        Ff7BattleSummonAnimation animation = EffectActorAnimation(draw.Mog ? Ff7BattleEffectActor.Mog : Ff7BattleEffectActor.ToySoldiers);
        DrawEffectActor(renderer, view, animation, draw.Position, draw.Yaw, draw.Frame, -1);
    }
}
