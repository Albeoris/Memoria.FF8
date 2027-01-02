using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private bool IsLimitPosePaused(Ff7BattleQueuedCommand command)
    {
        return command.Argument switch
        {
            0x86 => IsOmnislashPosePaused(),
            0x8D => IsCatastrophePosePaused(command.ActorSlot),
            0x9B => IsFinalHeavenPosePaused(),
            _ => false
        };
    }

    private bool IsOmnislashPosePaused()
    {
        if (state.PrimaryEffects is { } primary)
        {
            for (int i = 0; i < primary.Slots.Count; i++)
            {
                if (primary.Slots[i] is Ff7BattlePrimaryOmnislashController controller)
                {
                    return controller.Age is >= 19 and <= 60 or >= 186 and <= 235 or >= 246 and <= 270;
                }
            }
        }
        return false;
    }

    private static Ff7BattleActionState ApplyLimitMovement(Ff7BattleActionState action, Ff7BattlePrimaryState primary)
    {
        if (action.Command is { CommandId: (byte)Ff7BattleCommand.Limit, Argument: 0x86 or 0x8D or 0x9A or 0x9B or 0xA0 or 0xA1 or 0xA8 })
        {
            for (int i = 0; i < primary.ActorWrites.Count; i++)
            {
                Ff7BattleActorModelWrite write = primary.ActorWrites[i];
                if (write.Target != action.Command.ActorSlot)
                {
                    continue;
                }
                if (write is { WorldX: short x, WorldY: short y, WorldZ: short z, WorldYaw: short yaw })
                {
                    // This actor's script owns the visible root until the return and facing instructions.
                    return action with { Motion = new(new(x, y, z), default, 0), FacingYaw = yaw };
                }
                if (write.WorldY is short height && action.Motion is { } motion)
                {
                    return action with { Motion = motion with { Position = motion.Position with { Y = height } } };
                }
            }
        }
        return action;
    }
}
