using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    public string ActionName(BattleAbility ability, int id)
    {
        return ability == BattleAbility.Attack ? "Attack" : ability == BattleAbility.EnemyAbility ? $"Enemy ability {id}" : ability == BattleAbility.Draw ? $"Draw {(id >= 64 ? GameNames.DefaultName(GameNames.GuardianForceSubject(id - 64)) : FindAction(BattleAbility.Magic, id).Name)}" : FindAction(ability, id).Name;
    }

    public void QueueAction(string actorId, string targetId, BattleAbility ability, int actionId, bool drawCast = false, IReadOnlyList<string>? magicTargets = null, string? drawCastTargetId = null)
    {
        QueueAction(actorId, targetId, ability, actionId, drawCast, magicTargets, drawCastTargetId, strategicEmergencyCure: false);
    }

    public void QueueAction(BattleInput input)
    {
        input.Validate();
        if (input.Kind != BattleInputKind.Action)
        {
            throw new InvalidOperationException("Only an action input can submit a battle command.");
        }
        if (input.MultiItem is { } multiItem)
        {
            QueueNativeMultiItem(input.ActorId!, multiItem);
            return;
        }
        QueueAction(input.ActorId!, input.TargetId!, input.Ability, input.ActionId, input.DrawCast, input.MagicTargets.IsEmpty ? null : input.MagicTargets, input.DrawCastTargetId, input.StrategicEmergencyCure, input.StrategicRecovery, input.LimitLevel, input.GroupMagic, input.SecondSpell);
    }

    private void QueueAction(string actorId, string targetId, BattleAbility ability, int actionId, bool drawCast, IReadOnlyList<string>? magicTargets, string? drawCastTargetId, bool strategicEmergencyCure, bool strategicRecovery = false, byte? limitLevel = null, bool groupMagic = false, BattleSpellSelection? second = null)
    {
        if (ability is not (BattleAbility.Attack or BattleAbility.Magic or BattleAbility.Item or BattleAbility.Draw or BattleAbility.GuardianForce or BattleAbility.NativeCommand or BattleAbility.LimitBreak or BattleAbility.Technique))
        {
            throw new NotSupportedException("This command requires a battle process outside the expanded host.");
        }
        if (drawCast && ability != BattleAbility.Draw)
        {
            throw new InvalidOperationException("Only Draw can request a Cast selection.");
        }
        RequireNoPendingSlotsDeal();
        RequireNativeEntryReady();
        RequireNormalGuardianFormCommands(actorId);
        if (ExpandedTimedLimitOwnsInput)
        {
            throw new InvalidOperationException("The active timed Limit owns player command input.");
        }
        if (magicTargets is not null && ability != BattleAbility.Magic)
        {
            throw new InvalidOperationException("Only a native Magic command can retain several cast targets.");
        }
        if (drawCastTargetId is not null && ability != BattleAbility.Draw)
        {
            throw new InvalidOperationException("Only Draw can retain a separate spell recipient.");
        }
        if (ability == BattleAbility.Draw)
        {
            QueuePlayerDraw(actorId, targetId, actionId, drawCast, drawCastTargetId, strategicEmergencyCure, strategicRecovery);
            return;
        }
        if (ability is BattleAbility.NativeCommand or BattleAbility.LimitBreak)
        {
            QueueNativePlayerCommand(actorId, targetId, checked((byte)(actionId >> 16)), unchecked((ushort)actionId), 0, null, strategicEmergencyCure, strategicRecovery, ability == BattleAbility.LimitBreak, limitLevel);
            return;
        }
        if (ability == BattleAbility.Attack)
        {
            QueueAttack(actorId, targetId);
            return;
        }
        BattleCombatant actor = GetActor(actorId);
        byte nativeMenuCommand = ability switch
        {
            BattleAbility.Technique => 1,
            BattleAbility.Magic => 2,
            BattleAbility.GuardianForce => 3,
            BattleAbility.Item => 4,
            _ => throw new InvalidOperationException($"Unexpected ordinary battle command {ability}.")
        };
        RequireUnsealedPlayerCommand(actor, nativeMenuCommand);
        BattleCombatant target = GetActor(targetId);
        BattleActionDefinition action = ability == BattleAbility.Technique ? actor.TechniqueAction(actionId) : FindAction(ability, actionId);
        if (ability == BattleAbility.Technique && TechniqueUnavailable(actor, actionId) is { } reason)
        {
            throw new InvalidOperationException(reason);
        }
        if (groupMagic && actor.MagicPoints?.CanGroup(actionId, second.HasValue ? 1 : magicTargets?.Count ?? 1) != true)
        {
            throw new InvalidOperationException("The selected caster has insufficient group casts.");
        }
        ImmutableArray<BattleMagicCastInvocation> casts = PreparePlayerMagicTargets(actor, action, targetId, magicTargets, groupMagic, second);
        if (action.NativeAction is { } native)
        {
            ValidateNativeActionContract(native);
            ValidateIndependentGuardianItem(actor, native);
        }
        if (Outcome != BattleOutcome.Active || HasPendingExpandedTerminal || !IsReadyForCommand(actor) || RequiresNativeCompelledCommand(actor) || (ability == BattleAbility.Technique ? !actor.IsPlayer : !actor.Abilities.Contains(ability)) || !(TreatsAsInvincibilityItem(action) ? CanUseInvincibilityItem(actor, action, target) : IsValidSelectedActionTarget(actor, action, target)) || HasStatus(actor, BattleStatusKind.Sleep) || ability is BattleAbility.Magic or BattleAbility.Draw && HasStatus(actor, BattleStatusKind.Silence))
        {
            throw new InvalidOperationException("Action requires an available command, a ready actor and a valid target.");
        }
        RequireExpandedAction(action);
        BattleTargetRequest request = casts.IsDefaultOrEmpty ? BuildActionTargetRequest(actor, target, action, groupMagic) : casts[0].Targets;
        if (strategicRecovery)
        {
            RequireStrategicRecoveryAllowance(actor, action, request, casts.Length);
        }
        int? reservedItemSlot = null;
        switch (ability)
        {
            case BattleAbility.Technique:
                break;
            case BattleAbility.Magic:
                if (GetAvailableMagicCasts(actorId, actionId) == 0)
                {
                    throw new InvalidOperationException("The selected battle magic stock is exhausted.");
                }
                break;
            case BattleAbility.Item:
                if (IsGuardianCommandBlocked(action.NativeAction))
                {
                    throw new InvalidOperationException("This Guardian Force is unavailable for summoning.");
                }
                reservedItemSlot = ConsumeNativeItem(actionId);
                break;
            case BattleAbility.GuardianForce:
                if (!CanSelectExpandedGuardianForce(actor.Id, actionId))
                {
                    throw new InvalidOperationException("Summoning requires an available junctioned GF and a caster able to charge.");
                }
                break;
            default:
                throw new NotSupportedException($"Battle command {ability} is unsupported.");
        }
        int magicMode = actor.IsPlayer && casts.Length == 2 && (NativeBattleStatusBits(actor) & 0x60000) == 0x40000 ? 3 : 0;
        BattleAttackCommand queued = new(actorId, targetId, request, ability, actionId, drawCast) { MagicCasts = casts, NativeMagicCastMode = magicMode, ReservedNativeItemSlot = reservedItemSlot, NativeQueuedCommand = ability == BattleAbility.GuardianForce ? (byte)254 : nativeMenuCommand, StrategicEmergencyCure = strategicEmergencyCure };
        queued = EnsureMagicReservation(actor, queued with { SmartAttack = pendingSmartAttack, NativeAction = ability == BattleAbility.Technique ? action.NativeAction : null });
        OnNativePlayerCommandSubmitted(actor, queued.NativeQueuedCommand!.Value);
        if (ability == BattleAbility.GuardianForce)
        {
            QueueGuardianForce(actor, queued);
        }
        else
        {
            EnqueueSelectedAction(actor, queued);
        }
        PrepareQueuedEffectResources(action.NativeAction?.MagicId ?? 0);
        actor.Atb = 0;
        actor.IsBusy = true;
        nativeLimitLevels.Remove(actor.Id);
        Log("Queued", actorId, targetId, 0, $"{actor.Name}: {action.Name} queued.");
    }

    private void EnqueueSelectedAction(BattleCombatant actor, BattleAttackCommand command)
    {
        if (command.Ability == BattleAbility.Technique && actor.Technique(command.ActionId).Jump is { } jump)
        {
            actor.AirborneTicks = jump.Duration;
        }
        actions.Enqueue(command);
    }

    private BattleTargetRequest BuildActionTargetRequest(BattleCombatant actor, BattleCombatant target, BattleActionDefinition action, bool groupMagic = false)
    {
        if (actor.TargetFlags(action, groupMagic) is byte flags)
        {
            return CreatePlayerTargetRequest(actor, target, flags, TreatsAsInvincibilityItem(action) ? BattleTargetReplacement.None : BattleTargetReplacement.UseCurrentBattlePolicy);
        }
        if (!action.AllTargets)
        {
            return SelectBattleTarget(target, IsNativeRevive(action), BattleTargetEligibility.Living);
        }
        BattleTargetSide side = target.IsPlayer ? BattleTargetSide.Allies : BattleTargetSide.Enemies;
        return new(new BattleTargetSelection.SideGroup(side), BattleTargetEligibility.Living, IsNativeRevive(action), BattleTargetReplacement.None);
    }

    private BattleActionDefinition FindAction(BattleAbility ability, int id)
    {
        return installedActions.Find(ability, id) ?? throw new NotSupportedException($"Battle {ability} {id} has no supported installed effect contract.");
    }

    private void ApplySignedDamage(BattleCombatant actor, BattleCombatant target, int damage, string source)
    {
        if (damage < 0)
        {
            ApplyHealing(target, Math.Min(9999, -damage), source);
        }
        else
        {
            ApplyDamage(actor, target, damage, source);
        }
    }

    private int NextRandomByte()
    {
        return NativeBattleRandomState.DrawBattleByte(ref random, ref nativeCrtRandom, definition.Tuning.UseCrtBattleRandom);
    }
    private static bool HasStatus(BattleCombatant actor, BattleStatusKind kind)
    {
        return kind switch
        {
            BattleStatusKind.Poison => (NativeSavedStatusBits(actor) & 2) != 0,
            BattleStatusKind.Blind => (NativeSavedStatusBits(actor) & 8) != 0,
            BattleStatusKind.Silence => (NativeSavedStatusBits(actor) & 16) != 0,
            BattleStatusKind.Sleep => (NativeBattleStatusBits(actor) & 1) != 0,
            BattleStatusKind.Haste => (NativeBattleStatusBits(actor) & 2) != 0,
            BattleStatusKind.Slow => (NativeBattleStatusBits(actor) & 4) != 0,
            BattleStatusKind.Regen => (NativeBattleStatusBits(actor) & 16) != 0,
            BattleStatusKind.Protect => (NativeBattleStatusBits(actor) & 32) != 0,
            BattleStatusKind.Shell => (NativeBattleStatusBits(actor) & 64) != 0,
            _ => false
        };
    }

    private static void ValidateStocks(BattleStock[] stocks, int maximum)
    {
        if (stocks is null || stocks.Length > maximum || stocks.Any(stock => stock is null || stock.Id <= 0 || stock.Count is < 1 or > 100) || stocks.Select(stock => stock.Id).Distinct().Count() != stocks.Length)
        {
            throw new InvalidDataException("Invalid battle inventory stocks.");
        }
    }
}
