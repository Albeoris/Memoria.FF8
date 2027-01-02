using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class BattleUnit
{
    internal int JumpTargets { get; set; }
}

public sealed partial class Ff9Battle
{
    private void StartJump(BattleUnit actor, int targets)
    {
        actor.JumpTargets = targets;
        actor.Queued = false;
        actor.Status |= (uint)BattleCondition.Jump;
        StartStatusTimers(actor, (uint)BattleCondition.Jump);
    }

    private static void LeaveGround(BattleUnit actor)
    {
        actor.Targetable = false;
        actor.Hidden = true;
    }

    private void Land(BattleUnit actor)
    {
        actor.Status &= ~(uint)BattleCondition.Jump;
        actor.Hidden = false;
        actor.Targetable = true;
        actor.JumpTargets = 0;
        actor.StatusTime[30] = 0;
        actor.Atb = Assisted(actor) ? actor.MaxAtb - 1 : 0;
        actor.Queued = false;
    }

    private void TickJump(BattleUnit actor, int rate)
    {
        if (actor.Queued || (actor.StatusTime[30] -= rate) >= 0)
        {
            return;
        }
        bool trance = actor.Has(BattleCondition.Trance);
        int targets = trance ? ActiveMask & 0xF0 : actor.JumpTargets;
        actor.Queued = true;
        QueueReaction(new Command(BattleActionKind.Spear, actor.Slot, targets, trance ? 186 : 185, trance ? 11 : 10));
    }

    private int SpearDamage(BattleUnit actor, BattleUnit target, BattleAttack attack)
    {
        bool multi = attack.Program == 83;
        return SpearDamage(actor.Level, actor.Strength, actor.Weapon!.Power, actor.Supports(SupportAbility.HighJump), multi, (BattleCondition)actor.Status, (BattleCondition)target.Status, target.Defense, multi ? Units.Count(IsEnemyTarget) : 1, _random.Word);
    }
}
