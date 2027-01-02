namespace Memoria.FF9.Runtime;

// Frame is local to the selected clip. The ordinary animation clock keeps
// running independently, including while another character owns the turn.
internal readonly record struct BattleStance(int Motion, int Frame, bool Waiting);

public sealed partial class BattleUnit
{
    internal BattleStance? Stance { get; set; }
    public bool CommandIdle => Stance is { Waiting: true };

    internal void CancelStance()
    {
        if (Stance is { Waiting: true } stance)
        {
            Stance = stance.Motion switch
            {
                2 or 3 or 5 or 6 => stance with { Waiting = false },
                9 when Active => new BattleStance(32, 0, false),
                _ => null
            };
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
        actor.Stance = actor.Stance is { Motion: 2 or 3 or 5 or 6 } recovering
            ? recovering with { Waiting = true }
            : new BattleStance(motion, 0, true);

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
            if (!unit.Active || stance.Motion is 12 or 13 && !unit.Has(BattleCondition.Defend))
            {
                unit.Stance = null;
                continue;
            }
            if (!unit.Alive || unit.MotionPaused || unit.CoveredAlly != null || unit.RunningAway)
            {
                continue;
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
                    2 when stance.Waiting => new BattleStance(10, 0, true),
                    3 => new BattleStance(6, 0, stance.Waiting),
                    6 when stance.Waiting => new BattleStance(11, 0, true),
                    6 when Ff9BattlePose.DefaultIdle(unit) == 0 => new BattleStance(5, 0, false),
                    5 when stance.Waiting => new BattleStance(9, 1, true),
                    10 or 11 or 14 => new BattleStance(9, 1, true),
                    12 => new BattleStance(13, 0, false),
                    2 or 5 or 6 or 32 => null,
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
