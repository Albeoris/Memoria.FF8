using System.Collections.Immutable;
using System.Numerics;
using Memoria.Battle;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed record Ff7VisitorJump(ushort Technique, ushort Targets, bool ActiveMenu, int Remaining);

public sealed partial class Ff7BattleSession
{
    private TechniqueInventory sourceInventory = new([]);

    public IReadOnlyDictionary<int, int> VisitorStockSpent => state.VisitorStockSpent ?? ImmutableDictionary<int, int>.Empty;

    private TechniqueInventory CurrentVisitorInventory()
    {
        return state.VisitorStockSpent is { } spent ? sourceInventory.Restore(spent) : sourceInventory;
    }

    private BattleTechnique Technique(Ff7BattleQueuedCommand command)
    {
        return VisitorTechnique(command.ActorSlot, command.Argument, command.ActiveVisitorMenu);
    }

    private BattleTechnique VisitorTechnique(int slot, ushort index, bool activeMenu)
    {
        if (VisitorCommands(slot, activeMenu) is not { } menu || index >= menu.Techniques.Count)
        {
            throw new InvalidDataException("A visiting technique must belong to the issuing character's command list.");
        }
        return menu.Techniques[index];
    }

    private string? TechniqueUnavailable(BattleTechnique technique, Ff7BattleActorState actor, TechniqueInventory inventory)
    {
        CombatCondition conditions = TechniqueConditions(actor);
        if (technique.Unavailable(actor.VisitorGauge, inventory, actor.Actor.MagicPoints, conditions) is { } reason)
        {
            return reason;
        }
        if (technique.Partner is { } required)
        {
            Ff7BattleActorState? partner = state.Actors.FirstOrDefault(candidate => candidate.VisitorOriginSlot == required.SourceSlot);
            if ((conditions & required.BlockedCaster) != 0 || partner == null || partner.Actor.Slot == actor.Actor.Slot || !CanAct(partner) || (TechniqueConditions(partner) & required.BlockedPartner) != 0)
            {
                return "The required partners cannot act together.";
            }
        }
        if (technique.Meal != null || technique.Inspect)
        {
            return null;
        }
        if (technique.Damage is null || technique.Contact is { Effect.Operation: not (CombatOperation.Damage or CombatOperation.FixedDamage) })
        {
            return "This technique requires a different contact operation.";
        }
        return technique.Contact?.Effect.Incompatibility(Ff7BattleProfile.Profile);
    }

    private ushort MealTargets(ushort candidates, TechniqueMeal meal, out string? reason)
    {
        ushort edible = Mask(state.Actors.Where(actor => (candidates & (1 << actor.Actor.Slot)) != 0 && CanResolveGuestMonsterAction(actor.Actor.Slot, Ff7GuestMonsterAction.Devour)));
        ushort eligible = Mask(state.Actors.Where(actor => (edible & (1 << actor.Actor.Slot)) != 0 && actor.Actor.MaxHitPoints <= int.MaxValue && meal.CanSwallow((int)actor.Actor.HitPoints, (int)actor.Actor.MaxHitPoints)));
        reason = edible == 0 ? "No target has an eligible Devour profile." : eligible == 0 ? "The monster has too much HP to eat." : null;
        return eligible;
    }

    private bool AdmitsTechniqueTargets(BattleTechnique technique, ushort targets)
    {
        return targets != 0 && (technique.Meal is not { } meal || BitOperations.IsPow2(targets) && MealTargets(targets, meal, out _) == targets);
    }

    private static Ff7BattleAttack ReadTechniqueAttack(BattleTechnique technique)
    {
        CombatContact? contact = technique.Contact;
        byte targets = Ff7BattleProfile.Targets(technique.Targets, selectable: true);
        ushort elements = Ff7BattleProfile.Elements(contact?.Effect.Elements ?? 0);
        uint statuses = (uint)Ff7BattleProfile.Conditions.Write(contact?.Effect.Conditions ?? 0);
        byte statusChance = statuses == 0 ? byte.MaxValue : Ff7BattleProfile.StatusThreshold(contact!.Chance);
        // A computed contact has a fixed amount, no kernel effect and no native weapon add-ons.
        return new(byte.MaxValue, byte.MaxValue, 0, checked((ushort)technique.Cost), ushort.MaxValue, ushort.MaxValue, ushort.MaxValue, targets,
            byte.MaxValue, 0x0A, 0, 0, statusChance, byte.MaxValue, 0, statuses, elements, contact is { Physical: false } ? ushort.MaxValue : (ushort)0xFFFB);
    }

    private CombatCondition TechniqueConditions(Ff7BattleActorState actor)
    {
        CombatCondition conditions = Ff7BattleProfile.Conditions.Read(actor.Actor.Statuses);
        if (visitors.TryGetValue(actor.Actor.Slot, out Ff7BattleVisitor? visitor))
        {
            conditions |= visitor.UnmappedConditions;
        }
        if (actor.Defending)
        {
            conditions |= CombatCondition.Defend;
        }
        if (actor.VisitorGauge?.Active == true)
        {
            conditions |= CombatCondition.Trance;
        }
        return conditions;
    }

    private Ff7BattleDamageAction TechniqueDamage(BattleTechnique technique, Ff7BattleQueuedCommand command, Ff7BattleActorState target, Ff7BattleDamageAction action)
    {
        Ff7BattleActorState source = Actor(command.ActorSlot);
        int defense = technique.Contact is { Physical: false } ? target.Actor.MagicDefense : target.Actor.Defense;
        TechniqueTarget context = new(defense, TechniqueConditions(source), TechniqueConditions(target), () => random.NextWord(), BitOperations.PopCount(command.TargetMask));
        int amount = technique.Damage!(context);
        return action with { FixedDamage = amount, GuestHitPointDamageLimit = technique.Contact?.DamageLimit ?? 9999 };
    }

    private bool PrepareTechnique(Ff7BattleQueuedCommand command)
    {
        Ff7BattleActorState actor = Actor(command.ActorSlot);
        BattleTechnique technique = Technique(command);
        bool landing = actor.VisitorJump != null;
        if (landing)
        {
            Replace(EndVisitorJump(actor));
        }
        if (!AdmitsTechniqueTargets(technique, command.TargetMask) || TechniqueUnavailable(technique, actor, CurrentVisitorInventory()) != null)
        {
            FinishTurn(command.ActorSlot);
            return true;
        }
        if (!landing && technique.Jump is { } jump)
        {
            StartVisitorJump(command, jump);
            return true;
        }
        return false;
    }

    private void StartVisitorJump(Ff7BattleQueuedCommand command, TechniqueJump jump)
    {
        Ff7BattleActorState actor = Actor(command.ActorSlot);
        if (!IsAlive(actor) || (actor.Actor.Conditions & 8) == 0)
        {
            return;
        }
        Replace(actor with
        {
            Gauge = 0,
            AwaitingTurn = false,
            Defending = false,
            VisitorJump = new(command.Argument, command.TargetMask, command.ActiveVisitorMenu, jump.Duration),
            Actor = actor.Actor with { Conditions = actor.Actor.Conditions & ~8u }
        });
    }

    private static Ff7BattleActorState EndVisitorJump(Ff7BattleActorState actor)
    {
        return actor with { VisitorJump = null, Actor = actor.Actor with { Conditions = actor.Actor.Conditions | 8u } };
    }

    private bool AdvanceVisitorJump(Ff7BattleActorState actor)
    {
        Ff7VisitorJump current = actor.VisitorJump!;
        if (!IsAlive(actor))
        {
            Replace(EndVisitorJump(actor));
            return true;
        }
        if (current.Remaining < 0 || !CanAct(actor))
        {
            return false;
        }
        int slot = actor.Actor.Slot;
        BattleTechnique technique = VisitorTechnique(slot, current.Technique, current.ActiveMenu);
        TechniqueJump jump = technique.Jump ?? throw new InvalidDataException("A jumping character requires a landing command.");
        int remaining = current.Remaining;
        bool landingDue = jump.Tick(ref remaining, TechniqueConditions(actor));
        Replace(actor with { VisitorJump = current with { Remaining = remaining } });
        if (landingDue)
        {
            const byte kind = (byte)Ff7BattleCommand.Technique;
            Ff7BattleQueuedCommand landing = new(Ff7BattleCommandQueue.ReadyPriority(kind), slot, kind, current.Technique, current.Targets) { ActiveVisitorMenu = current.ActiveMenu };
            state = state with { Queue = Ff7BattleCommandQueue.StageReady(state.Queue, landing) };
        }
        return true;
    }
}
