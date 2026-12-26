using System.Numerics;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleEffectRenderer
{
    public void DrawStatuses(ITriangleRenderer renderer, Ff9Battle battle, int width, int height, Func<int, int, Vector3, (Vector2, float)> projectBone)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        foreach (BattleUnit actor in battle.Units)
        {
            if (actor.Active && actor.Alive && (actor.Status & ~(uint)128) != 0 && !(ActorPose(actor.Slot)?.Hidden ?? actor.Hidden))
            {
                DrawStatusIcons(renderer, actor, battle.Frame, width, height, projectBone);
            }
        }
    }

    partial void DrawStatusIcons(ITriangleRenderer renderer, BattleUnit actor, int frame, int width, int height, Func<int, int, Vector3, (Vector2, float)> projectBone);
}
