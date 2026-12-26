namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    // The guest bindings share one origin party and its enabled GF passives.
    private Ff7BattleGuestVitalsBinding? GuestGuardBinding => state.GuestVitals ?? (state.GuestSlots is { Length: > 0 } guests ? guests[0].Binding : null);

    private uint GuestGuardStatuses(Ff7BattleActorState actor)
    {
        if (GuestGuardBinding is not { } binding)
        {
            return 0;
        }
        uint mask = binding.ChronoGuard ? Ff7NativeBattleStatuses.Haste | Ff7NativeBattleActionResolver.Slow | Ff7NativeBattleStatuses.Stop : 0;
        if (binding.DeathGuard && !Ff7OriginSavedStatusRules.IsZombie(ProjectOriginSavedStatuses(actor, GetGuestBinding(actor.Actor.Slot)?.OriginStatuses ?? 0)))
        {
            mask |= Ff7NativeBattleActionResolver.Death | Ff7NativeBattleStatuses.DeathSentence;
        }
        return mask;
    }

    private Ff7BattleActorState ApplyGuestPassiveStatuses(Ff7BattleActorState actor)
    {
        if (GuestGuardBinding is null)
        {
            return actor;
        }
        // Lethal HP damage still produces KO. Only the status application is guarded.
        uint statuses = actor.Actor.Statuses & ~(GuestGuardStatuses(actor) & ~Ff7NativeBattleActionResolver.Death);
        if (actor.Actor.HitPoints != 0 && (statuses & Ff7NativeBattleActionResolver.Death) == 0 && GetGuestBinding(actor.Actor.Slot)?.AutoRegen == true)
        {
            statuses |= Ff7NativeBattleStatuses.Regen;
        }
        if (statuses == actor.Actor.Statuses)
        {
            return actor;
        }
        return actor with { Actor = actor.Actor with { Statuses = statuses }, Timers = Ff7NativeBattleStatusClock.Apply(actor.Timers, actor.Actor.Statuses, statuses) };
    }

    private void ResolveGuestAutoRevives()
    {
        if (GuestGuardBinding is null)
        {
            return;
        }
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            if (!actor.PendingGuestAutoRevive)
            {
                continue;
            }
            int slot = actor.Actor.Slot;
            if (actor.Actor.HitPoints != 0 || actor.RemovedFromParty || (GetOriginSavedStatuses(slot) & 5) != 1)
            {
                Replace(actor with { PendingGuestAutoRevive = false });
                continue;
            }
            uint hp = Math.Max(1u, actor.Actor.MaxHitPoints / 8);
            uint statuses = actor.Actor.Statuses & ~Ff7NativeBattleActionResolver.Death;
            Replace(actor with { PendingGuestAutoRevive = false, Actor = actor.Actor with { HitPoints = hp, Statuses = statuses } });
            if (state.ActorModels.Length != 0)
            {
                ReplaceActorModel(ActorModelState(slot) with { PresentedKnockedOut = false });
            }
        }
    }
}
