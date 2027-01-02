using System.Numerics;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session
{
    private void UpdateFlightCycles(WorldResources world, int control)
    {
        WorldRider rider = world.Rider;
        if (control != rider.Control || !State.Actors.TryGetValue(Machine.ControlId, out FieldActor? player) || player.Index != rider.Mount)
        {
            return;
        }

        foreach (EventObject item in Machine.Objects)
        {
            if (item.Kind == EventObjectKind.Actor && (item.Id == rider.RiderCycle.Target || item.ScriptId == rider.BirdCycle.Target))
            {
                FieldAnimationState animation = Actor(item.Id).Animation;
                if (animation.Clip >= 0)
                {
                    animation.FrameCount = rider.FrameCount(item.ScriptId, item.Id, animation.Clip, animation.FrameCount);
                }
            }
        }
    }

    // World attachments follow the vehicle transform after the event tick. The local
    // animation, scale and mount offset belong to the rider, independent of the bones.
    private void UpdateWorldRiders(WorldResources world)
    {
        int mount = State.Actors.GetValueOrDefault(Machine.ControlId)?.Index ?? 0;
        foreach ((int id, FieldActor actor) in State.Actors)
        {
            if (actor.ParentId is int parentId && State.Actors.TryGetValue(parentId, out FieldActor? parent))
            {
                int script = Machine.Find(id)?.ScriptId ?? -1;
                Vector3? offset = world.Rider.Offset(script, Progress.World!.Control, mount, actor.Animation.Clip, actor.Animation.Frame);
                if (offset.HasValue)
                {
                    actor.Position = parent.Position + ConvertWorldAxes(offset.Value) * WorldGrid.FixedPointScale;
                }
            }
        }
    }
}
