namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Ff7BattleActorState ApplyStatusTransitions(Ff7BattleActorState previous, Ff7BattleActorState actor)
    {
        actor = ApplyGuestPassiveStatuses(actor);
        uint current = actor.Actor.Statuses;
        bool dead = (current & Ff7NativeBattleActionResolver.Death) != 0;
        if ((dead || actor.RemovedFromParty) && actor.VincentForm is { } form)
        {
            actor = form.Restore(actor);
        }
        if (previous.Actor.Statuses == current && !dead && (actor.ReflectionCount is null || (current & Ff7NativeBattleStatuses.Reflect) != 0))
        {
            return actor;
        }
        uint statuses = Ff7NativeBattleStatuses.ApplyTransitions(previous.Actor.Statuses, current, dead ? BattleStatusImmunities(actor) : 0);
        if (statuses != current || dead)
        {
            actor = actor with
            {
                Actor = actor.Actor with { Statuses = statuses },
                Timers = Ff7NativeBattleStatusClock.Apply(actor.Timers, current, statuses),
                ManipulationController = (statuses & Ff7NativeBattleStatuses.Manipulate) == 0 ? null : actor.ManipulationController
            };
        }
        if ((statuses & Ff7NativeBattleStatuses.Reflect) == 0)
        {
            actor = actor with { ReflectionCount = null };
        }
        else if ((previous.Actor.Statuses & Ff7NativeBattleStatuses.Reflect) == 0)
        {
            actor = actor with { ReflectionCount = 3 };
        }
        if (!dead)
        {
            return actor;
        }
        if (actor.VisitorGauge is { } gauge && visitors.GetValueOrDefault(actor.Actor.Slot)?.Gauge is { } rules)
        {
            actor = actor with { VisitorGauge = rules.KnockOut(gauge) };
        }
        actor = actor with
        {
            Actor = actor.Actor with { HitPoints = 0 },
            LimitGauge = 0,
            AttackModifier = 0,
            MagicModifier = 0,
            DefensiveModifier = 0,
            EvasionModifier = 0
        };
        return NormalizeOriginKnockout(actor);
    }

    private bool HasCompelledPlayerTurn(Ff7BattleActorState actor)
    {
        return actor.Actor.Slot < 3 && (GetGuestAttack(actor.Actor.Slot) is IFf7BattleGuestProcess { ProcessOwnsReadyTurn: true } || (actor.Actor.Statuses & (Ff7NativeBattleStatuses.Confusion | 0x800000)) != 0);
    }

    private bool TryStageCompelledPlayerTurn(Ff7BattleActorState actor)
    {
        if (!actor.AwaitingTurn || !HasCompelledPlayerTurn(actor) || !CanAct(actor))
        {
            return false;
        }
        if (GetGuestAttack(actor.Actor.Slot) is IFf7BattleGuestProcess { ProcessOwnsReadyTurn: true })
        {
            return true;
        }
        int slot = actor.Actor.Slot;
        bool guest = GetGuestAttack(slot) is not null;
        state = state with { Queue = Ff7BattleCommandQueue.StageReady(state.Queue, slot, (byte)Ff7BattleCommand.Attack, guestAttack: guest, compelledAttack: guest) };
        Replace(actor with { AwaitingTurn = false });
        return true;
    }

    private Ff7BattleTargetMasks CompelledTargetMasks()
    {
        Ff7BattleAiMasks masks = Ff7BattleAiCallbacks.ProjectActiveMasks(state.Actors, NativeImprisonedType);
        return new(masks.TurnEligible, masks.Targetable, masks.KnockedOut, CloseRangeTargets(masks.Targetable), Mask(state.Actors.Where(actor => FacingGroup(actor.Actor) == 0)), Mask(state.Actors.Where(actor => FacingGroup(actor.Actor) == 2)));
    }
}
