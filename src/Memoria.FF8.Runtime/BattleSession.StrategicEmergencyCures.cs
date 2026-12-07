using System.Numerics;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private const ushort EmergencyPetrify = 1 << (int)NativeStatusId.Petrify;
    private const uint EmergencyStop = 1u << ((int)NativeStatusId.Stop - 16);
    private const int GradualPetrifyTimer = (int)NativeStatusId.Petrifying - 16;
    private const uint GradualPetrify = 1u << GradualPetrifyTimer;

    private static bool HasEmergencyStatus(BattleCombatant actor)
    {
        uint statuses = NativeBattleStatusBits(actor);
        return actor.IsActive && actor.IsAlive && ((NativeSavedStatusBits(actor) & EmergencyPetrify) != 0 ||
            (statuses & EmergencyStop) != 0 || (statuses & GradualPetrify) != 0 && actor.NativeStatusTimers[GradualPetrifyTimer] != -1111);
    }

    private static bool CanRemoveEmergencyStatus(BattleActionDefinition action)
    {
        return action.NativeAction is { AttackType: 3 or 4 or 21 or 25 or 32 } native &&
            ((native.Statuses0 & EmergencyPetrify) != 0 || (native.Statuses1 & (EmergencyStop | GradualPetrify)) != 0);
    }

    private uint RemovableEmergencyConditions(BattleCombatant target, BattleActionDefinition action)
    {
        if (!target.IsPlayer || !HasEmergencyStatus(target) || NativeActionReflects(target, action.NativeAction!))
        {
            return 0;
        }
        BattleStatusPresentation removable = ReadRemovableRecoveryStatuses(target.Id, action);
        return ((uint)(removable.Saved & EmergencyPetrify) << 16) | (removable.Battle & (EmergencyStop | GradualPetrify));
    }

    private BattleActionDefinition? FindEmergencyCure(BattleAbility ability, int id, bool drawCast, BattleNativeAction? native)
    {
        if (ability == BattleAbility.Draw && !drawCast)
        {
            return null;
        }
        BattleAbility actionAbility = ability == BattleAbility.Draw ? BattleAbility.Magic : ability;
        BattleActionDefinition? action = actionAbility is BattleAbility.NativeCommand or BattleAbility.LimitBreak && native?.TargetFlags is byte flags
            ? CreateNativePlayerActionChoice(actionAbility, native, flags, native.Name)
            : definition.ActionDefinitions.FirstOrDefault(choice => choice.Ability == actionAbility && choice.Id == id);
        return action is not null && CanRemoveEmergencyStatus(action) ? action : null;
    }

    private bool HasEmergencyCureRecipient(BattleAbility ability, int id, bool drawCast, BattleNativeAction? native, BattleTargetRequest request)
    {
        return FindEmergencyCure(ability, id, drawCast, native) is { } cure &&
            ResolveBattleTargets(request, sampleRandom: false).Any(target => RemovableEmergencyConditions(target, cure) != 0);
    }

    private bool TryWithdrawFromStrategicEmergency(BattleCombatant[] available, BattleCombatant[] sources, uint pendingCures, bool allowSoloPetrify, bool allowGroupEmergency)
    {
        bool withdraw = false;
        if (!EscapeDisabled && PendingSlotsDeal is null && !ExpandedTimedLimitOwnsInput && HasEscapeParticipant)
        {
            bool resurrectionSealed = (definition.NativeFieldBattleRules.GetValueOrDefault() & (byte)NativeCommandSeal.Resurrection) != 0;
            bool memberDisabling = allies.Any(actor => actor.IsActive &&
                (HasEmergencyStatus(actor) && !available.Contains(actor) || resurrectionSealed && (actor.CurrentHp == 0 || (NativeSavedStatusBits(actor) & 1) != 0)));
            if (allowGroupEmergency && pendingCures == 0 && memberDisabling)
            {
                withdraw = true;
            }
            else if (allowSoloPetrify && available is [BattleCombatant fighter] && CanParticipateInEscape(fighter) &&
                (NativeBattleStatusBits(fighter) & GradualPetrify) != 0 && fighter.NativeStatusTimers[GradualPetrifyTimer] != -1111)
            {
                BattleInput? cure = PlanStrategicEmergencyCure([fighter], sources, out uint pendingConditions, fighter);
                withdraw = cure is null && (pendingConditions & GradualPetrify) == 0;
            }
        }
        if (nativeEscape.Held != withdraw)
        {
            PublishNativeEscapeButtons(withdraw ? (ushort)3 : (ushort)0);
        }
        return withdraw;
    }

    private BattleInput? PlanStrategicEmergencyCure(BattleCombatant[] ready, BattleCombatant[] sources, out uint pendingConditions, BattleCombatant? pendingRecipient = null, BattleCombatant? protectedEnemy = null)
    {
        pendingConditions = 0;
        if (PendingSlotsDeal is not null || !allies.Any(HasEmergencyStatus))
        {
            return null;
        }

        Dictionary<string, uint> covered = new(StringComparer.Ordinal);
        void CoverPending(BattleAbility ability, int id, bool drawCast, BattleNativeAction? native, BattleTargetRequest request)
        {
            if (request.Selection is BattleTargetSelection.RandomOnSide || FindEmergencyCure(ability, id, drawCast, native) is not { } cure)
            {
                return;
            }
            foreach (BattleCombatant recipient in ResolveBattleTargets(request, sampleRandom: false))
            {
                uint removable = RemovableEmergencyConditions(recipient, cure);
                if (removable != 0)
                {
                    covered[recipient.Id] = covered.GetValueOrDefault(recipient.Id) | removable;
                }
            }
        }
        foreach (BattleAttackCommand queued in actions)
        {
            if (GetActor(queued.ActorId).IsPlayer && queued.NativePlayerReaction is null)
            {
                CoverPending(queued.Ability, queued.ActionId, queued.DrawCast, queued.NativeAction, queued.TargetRequest);
            }
        }
        if (ActiveAction is { NativePlayerReaction: null } active && GetActor(active.ActorId).IsPlayer && active.NativeDraw?.Failed != true)
        {
            CoverPending(active.Ability, active.ActionId, active.DrawCast, active.NativeAction, active.TargetRequest);
        }
        foreach (BattleGuardianForceCast cast in guardianForceCasts.Values)
        {
            BattleAttackCommand command = cast.Command;
            CoverPending(command.Ability, command.ActionId, command.DrawCast, command.NativeAction, command.TargetRequest);
        }

        pendingConditions = pendingRecipient is not null
            ? covered.GetValueOrDefault(pendingRecipient.Id)
            : covered.Values.Aggregate(0u, (conditions, recipient) => conditions | recipient);
        List<(BattleInput Input, double Score)> options = [];
        foreach (BattleCombatant actor in ready)
        {
            foreach (BattleActionDefinition action in definition.ActionDefinitions.Where(action => action.Available && CanRemoveEmergencyStatus(action) && SupportsExpandedAction(action)))
            {
                bool available = action.Ability switch
                {
                    BattleAbility.Magic => CanUseStrategicCommand(actor, BattleAbility.Magic, 2) && GetAvailableMagicCasts(actor.Id, action.Id) > 0,
                    BattleAbility.Item => CanUseStrategicCommand(actor, BattleAbility.Item, 4) && nativeItems.Any(stock => stock.ItemId == action.Id && stock.Count > 0) && !IsGuardianCommandBlocked(action.NativeAction),
                    BattleAbility.GuardianForce => CanUseStrategicCommand(actor, BattleAbility.GuardianForce, 3) && CanSelectExpandedGuardianForce(actor.Id, action.Id),
                    _ => false
                };
                if (available)
                {
                    AddEmergencyCureOptions(actor, action, covered, options, protectedEnemy);
                }
                if (action.Ability == BattleAbility.Magic && action.Id is >= 1 and <= NativeMagicStock.MaximumSpellId && nativeKnownMagic is not null && CanUseStrategicCommand(actor, BattleAbility.Draw, 6))
                {
                    foreach (BattleCombatant source in sources.Where(source => source.NativeDrawSlots.Any(slot => slot.Id == action.Id) && PreviewDrawQuantity(actor, source, action.Id, 31) > 0))
                    {
                        AddEmergencyCureOptions(actor, action, covered, options, protectedEnemy, source);
                    }
                }
            }
            foreach (BattleActionDefinition action in GetNativePlayerActionChoices(actor.Id, limits: false).Where(CanRemoveEmergencyStatus))
            {
                AddEmergencyCureOptions(actor, action, covered, options, protectedEnemy);
            }
            // Slots single-recipient spells choose a random recipient. Only an already-owned single-cast whole-party roll can vouch for the affected ally.
            if (actor.NativeLimit?.Command == 16 && !IsPlayerCommandSealed(actor, 16) && GetNativeSlotsRoll(actor.Id) is { Repetitions: 1 })
            {
                foreach (BattleActionDefinition action in GetNativePlayerActionChoices(actor.Id, limits: true).Where(action => action.Available &&
                    action.NativeAction?.TargetFlags is byte flags && (flags & 0x72) == 0 && CanRemoveEmergencyStatus(action)))
                {
                    AddEmergencyCureOptions(actor, action, covered, options, protectedEnemy);
                }
            }
        }
        return BestStrategicOption(options);
    }

    private void AddEmergencyCureOptions(BattleCombatant actor, BattleActionDefinition action, Dictionary<string, uint> covered,
        List<(BattleInput Input, double Score)> options, BattleCombatant? protectedEnemy, BattleCombatant? source = null)
    {
        foreach (BattleCombatant anchor in allies.Where(target => HasEmergencyStatus(target) && IsValidSelectedActionTarget(actor, action, target)))
        {
            BattleTargetRequest request = BuildActionTargetRequest(actor, anchor, action);
            if (request.Selection is BattleTargetSelection.RandomOnSide || !CanUseStrategicActionWithProtectedEnemy(actor, action, anchor, protectedEnemy))
            {
                continue;
            }
            int score = ResolveBattleTargets(request, sampleRandom: false).Sum(target => BitOperations.PopCount(RemovableEmergencyConditions(target, action) & ~covered.GetValueOrDefault(target.Id)));
            if (score == 0)
            {
                continue;
            }
            BattleInput input = source is null ? StrategicAction(actor, anchor, action.Ability, action.Id)
                : new(BattleInputKind.Action, ActorId: actor.Id, TargetId: source.Id, Ability: BattleAbility.Draw, ActionId: action.Id, DrawCast: true) { DrawCastTargetId = anchor.Id };
            options.Add((input with { StrategicEmergencyCure = true }, score * 2 + (source is null ? 1 : 0)));
        }
    }
}
