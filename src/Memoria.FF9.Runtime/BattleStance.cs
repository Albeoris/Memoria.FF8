namespace Memoria.FF9.Runtime;

// Frame is local to the selected clip. The ordinary animation clock keeps
// running independently, including while another character owns the turn.
internal readonly record struct BattleStance(int Motion, int Frame, bool Waiting);

public sealed partial class BattleUnit
{
    internal BattleStance? Stance { get; set; }
    internal bool CommandIdle => Stance is { Waiting: true };

    internal void CancelStance()
    {
        if (Stance is { Waiting: true } stance)
        {
            Stance = Active && Alive && stance.Motion == 9 ? new BattleStance(32, 0, false) : null;
        }
    }
}

public sealed partial class Ff9Battle
{
    private void PrepareOrder(BattleUnit actor)
    {
        int motion = Ff9BattlePose.StandMotion(actor) switch
        {
            1 => 11,
            13 => 14,
            _ => 10
        };
        actor.Stance = new BattleStance(motion, 0, true);
        if (actor.LastImpact is { HasHitMotion: true } hit && Frame - hit.Frame < Rig.Clip(actor, hit.Motion).FrameCount)
        {
            actor.Stance = new BattleStance(hit.Motion, Frame - hit.Frame, true);
        }

        actor.Status &= ~(uint)BattleCondition.Defend;
        actor.Queued = true;
        RemoveReady(actor);
    }

    private void TickStances()
    {
        foreach (BattleUnit unit in Units)
        {
            if (unit.Stance is not { } stance)
            {
                continue;
            }
            if (!unit.Active || !unit.Alive || stance.Motion is 12 or 13 && !unit.Has(BattleCondition.Defend))
            {
                unit.Stance = null;
                continue;
            }
            if (unit.MotionPaused || unit.CoveredAlly != null || unit.RunningAway)
            {
                continue;
            }

            if (stance.Waiting && unit.LastImpact is { HasHitMotion: true } hit && hit.Frame == Frame - 1)
            {
                stance = new BattleStance(hit.Motion, 0, true);
            }
            int frames = Rig.Clip(unit, stance.Motion).FrameCount;
            int next = stance.Frame + 1;
            if (stance.Motion is 9 or 13)
            {
                unit.Stance = stance with { Frame = next > frames ? 1 : next };
            }
            else if (stance.Motion is 10 or 11 or 14 or 32 ? next <= frames : next < frames)
            {
                unit.Stance = stance with { Frame = next };
            }
            else
            {
                // A heavy hit passes through the down-to-kneeling clip.
                // The normal and weakened recoveries each have their own
                // path back to the same command-ready stance.
                unit.Stance = stance.Motion switch
                {
                    2 => new BattleStance(10, 0, true),
                    3 => new BattleStance(6, 0, true),
                    6 => new BattleStance(11, 0, true),
                    10 or 11 or 14 => new BattleStance(9, 1, true),
                    12 => new BattleStance(13, 0, false),
                    32 => null,
                    _ => throw new InvalidDataException($"Invalid command motion {stance.Motion}.")
                };
            }
        }
    }

    private bool WaitingForStance(Command command)
    {
        if (!command.PlayerOrder || command.Reaction || command.CommandId >= 55)
        {
            return false;
        }
        BattleUnit unit = Unit(command.Slot);
        return unit.Stance is { Waiting: true, Motion: not 9 } && !unit.RunningAway;
    }
}
