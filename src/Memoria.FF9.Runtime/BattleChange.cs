using System.Numerics;

namespace Memoria.FF9.Runtime;

/// <summary>A row change has a ready pose, a fixed 400-unit step and a recovery pose.</summary>
internal sealed class BattleChange
{
    private readonly BattleUnit actor;
    private readonly Vector3 start;
    private readonly int step;
    private readonly int approach;
    private readonly int travel;
    private readonly int shift;

    public BattleChange(Ff9Battle battle, BattleUnit actor)
    {
        this.actor = actor;
        int players = battle.Units.Count(unit => unit.IsPlayer);
        start = Ff9BattlePose.Origin(actor, players, battle.Resources.Scene.Patterns[battle.PatternIndex], battle.Frame);
        step = 29 + actor.Row;
        shift = actor.Row == 0 ? 400 : -400;
        approach = battle.Rig.Clip(actor, 9).FrameCount;
        travel = battle.Rig.Clip(actor, step).FrameCount;
        Duration = Impact + battle.Rig.Clip(actor, 32).FrameCount;
    }

    public int Impact => approach + travel;
    public int Duration { get; }

    public Ff9BattleEffectPose Sample(int tick)
    {
        int motion;
        int frame;
        int distance;
        if (tick < approach)
        {
            motion = 9;
            frame = tick;
            distance = 0;
        }
        else if (tick < Impact)
        {
            motion = step;
            frame = tick - approach;
            distance = shift * (frame + 1) / travel;
        }
        else
        {
            motion = 32;
            frame = tick - Impact;
            distance = shift;
        }
        return new Ff9BattleEffectPose(start + Vector3.UnitZ * distance, actor.Heading, motion, frame, actor.Hidden, actor.HiddenMeshes);
    }
}
