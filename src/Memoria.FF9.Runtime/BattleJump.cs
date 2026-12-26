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

    private static void Land(BattleUnit actor)
    {
        actor.Status &= ~(uint)BattleCondition.Jump;
        actor.Hidden = false;
        actor.Targetable = true;
        actor.JumpTargets = 0;
        actor.StatusTime[30] = 0;
        actor.Atb = 0;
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
        int variation = _random.Word() % (1 + ((actor.Level + actor.Strength) >> 3));
        int strength = variation + (multi ? _random.Word() % actor.Strength : actor.Strength);
        strength = actor.Supports(SupportAbility.HighJump) ? strength * 2 : strength + strength / 2;
        if (actor.Has(BattleCondition.Mini))
        {
            strength /= 2;
        }
        strength = TargetStatusMultiplier(target, strength);
        int power = Math.Max(1, actor.Weapon!.Power - target.Defense);
        int damage = multi ? power * Math.Max(4, strength) / Units.Count(IsEnemyTarget) : power * Math.Max(1, strength);
        return Math.Min(9999, damage);
    }
}
