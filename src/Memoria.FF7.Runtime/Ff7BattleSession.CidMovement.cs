using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private static Ff7BattleActionState ApplyCidMovement(Ff7BattleActionState action, Ff7BattlePrimaryState primary)
    {
        if (action.Command is { CommandId: (byte)Ff7BattleCommand.Limit, Argument: 0xA0 or 0xA1 })
        {
            for (int i = 0; i < primary.ActorWrites.Count; i++)
            {
                if (primary.ActorWrites[i] is { WorldX: short x, WorldY: short y, WorldZ: short z, WorldYaw: short yaw } write && write.Target == action.Command.ActorSlot)
                {
                    // This actor's script owns the visible root until the return and facing instructions.
                    return action with { Motion = new(new(x, y, z), default, 0), FacingYaw = yaw };
                }
            }
        }
        return action;
    }
}
