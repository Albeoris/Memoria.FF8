namespace Memoria.FF8.Runtime;

public sealed record BattleNativeLimitState(string ActorId, byte CrisisLevel)
{
    public BattleLimitFamily? SelectedFamily { get; init; }
    public bool? HasCrisisSelection { get; init; }
    public BattleNativeSlotsRoll? Slots { get; init; }
    public BattleNativeShotState? Shot { get; init; }
    public BattleNativeDuelState? Duel { get; init; }
    public BattleNativeRenzokukenState? Renzokuken { get; init; }
}

public sealed partial class BattleSession
{
    private readonly Dictionary<string, byte> nativeLimitLevels = new(StringComparer.Ordinal);
    public bool ForceLimitOncePerTurn => definition.Tuning.ForceLimitOncePerTurn;

    /// <summary>Reports the castle seal without removing the command from the actor's bindings.</summary>
    public bool IsPlayerCommandSealed(string actorId, byte command)
    {
        return IsPlayerCommandSealed(GetActor(actorId), command);
    }

    private bool IsPlayerCommandSealed(BattleCombatant actor, byte command)
    {
        if (!actor.IsPlayer || definition.NativeFieldBattleRules is not byte restrictions || (restrictions & 0x3F) == 0)
        {
            return false;
        }
        int slot = actor.NativeCommandSlots.IsDefaultOrEmpty ? -1 : actor.NativeCommandSlots.IndexOf(command);
        if (slot < 0)
        {
            if (actor.NativeLimit?.Command == command)
            {
                return (restrictions & 0x20) != 0;
            }
            slot = command is 1 or 12 ? 0 : 1;
        }
        return NativeBattleLimitRules.CommandSlotSealFlags(slot, command, restrictions) != 0;
    }

    private void RequireUnsealedPlayerCommand(BattleCombatant actor, byte command)
    {
        if (IsPlayerCommandSealed(actor, command))
        {
            throw new InvalidOperationException($"Player command {command} is sealed.");
        }
    }

    public bool HasNativeLimitSelection(string actorId)
    {
        _ = GetActor(actorId);
        return nativeLimitLevels.ContainsKey(actorId);
    }

    public byte GetNativeLimitLevel(string actorId)
    {
        _ = GetActor(actorId);
        return nativeLimitLevels.GetValueOrDefault(actorId);
    }

    public string GetNativeLimitCommandName(string actorId)
    {
        BattleCombatant actor = GetActor(actorId);
        BattleNativeLimitDefinition limit = actor.NativeLimit ?? throw new InvalidOperationException("Character has no native Limit command.");
        if (actor.ActiveNativeLimitFamily is BattleLimitFamily.Combine or BattleLimitFamily.AngelWing)
        {
            int choice = actor.ActiveNativeLimitFamily == BattleLimitFamily.Combine ? 0 : 1;
            return limit.InvocationChoices.ElementAtOrDefault(choice)?.Name ?? throw new InvalidDataException("The selected Rinoa Limit family requires its original invocation name.");
        }
        return definition.NativeCommandNames.ElementAtOrDefault(limit.Command) ?? limit.InvocationChoices.FirstOrDefault()?.Name ?? throw new NotSupportedException("Limit command text requires the original kernel command name.");
    }

    public IReadOnlyList<BattleActionDefinition> GetNativePlayerActionChoices(string actorId, bool limits, int? command = null, byte limitLevel = 0)
    {
        BattleCombatant actor = GetActor(actorId);
        List<BattleNativeAction> choices = [];
        if (limits)
        {
            byte crisis = GetNativeLimitLevel(actorId);
            if (crisis == 0 || actor.NativeLimit is not { } limit || !SupportsPlayerLimitSelection(actorId))
            {
                return [];
            }
            if (limit.Command is 5 or 11)
            {
                BattleNativeCommandBinding binding = limit.InvocationChoices.Single();
                return [new(BattleAbility.LimitBreak, limit.Command << 16, binding.Name, BattleActionEffect.Native, 0, (binding.TargetFlags & 0x40) == 0)];
            }
            if (limit.Command == 15)
            {
                NativeLimitProgress progress = definition.LimitProgress ?? throw new NotSupportedException("Blue Magic requires the actual saved learned spell flags.");
                progress.Validate();
                if (!CanOpenBlueMagic(actor))
                {
                    return [];
                }
                ushort learned = CurrentBlueMagicFlags;
                for (ushort spell = 0; spell < 16; spell++)
                {
                    if ((learned & (1 << spell)) == 0)
                    {
                        continue;
                    }
                    byte row = SelectBlueMagicRow(actor, spell, crisis, limitLevel);
                    if (installedActions.FindNative(15, spell, row) is { } action)
                    {
                        choices.Add(action);
                    }
                }
            }
            else if (limit.CharacterId is >= 6 and <= 10)
            {
                choices.Add(FindInstalledNativeAction(limit.Command, NativeBattleLimitRules.GuestActionId(limit.CharacterId), crisis));
            }
            else if (limit.Command == 19)
            {
                choices.AddRange(GetNativeRinoaLimitActions(actor, crisis));
            }
            else if (limit.Command == 16)
            {
                if (nativeSlotsRolls.TryGetValue(actorId, out BattleNativeSlotsRoll? roll))
                {
                    choices.Add(FindInstalledNativeAction(16, roll.MagicId));
                }
            }
            else if (limit.Command == 14)
            {
                choices.AddRange(GetNativeShotChoices());
            }
            else
            {
                throw new NotSupportedException($"Native Limit command {limit.Command} requires its original invocation process.");
            }
        }
        else
        {
            foreach (BattleNativeCommandBinding binding in actor.NativeCommands.Where(binding => binding.Command is not (1 or 2 or 3 or 4 or 6 or 12) && (command is null || binding.Command == command)))
            {
                if (IsPlayerCommandSealed(actor, binding.Command))
                {
                    continue;
                }
                choices.Add(FindNativeCommandAction(actor, binding.Command, NativeBindingActionId(binding)));
            }
        }
        BattleAbility ability = limits ? BattleAbility.LimitBreak : BattleAbility.NativeCommand;
        if (limits)
        {
            if (actor.NativeLimit?.Command == 16 && nativeSlotsRolls.TryGetValue(actorId, out BattleNativeSlotsRoll? expandedRoll))
            {
                return choices.Select(action => CreateNativePlayerActionChoice(ability, action, action.TargetFlags!.Value, action.Name) with
                {
                    Available = CanCastSlots(action, expandedRoll),
                    DisplayName = $"{action.Name} ×{expandedRoll.Repetitions}"
                }).ToArray();
            }
            if (actor.NativeLimit?.Command == 14)
            {
                return choices.Where(IsExpandedShotAction).Select(action => ExpandedLimitDefinition(actor, action) with
                {
                    Available = nativeItems.Any(stock => stock.ItemId == action.ActionId + 101 && stock.Count != 0)
                }).ToArray();
            }
            return choices.Where(SupportsExpandedLimit).Select(action => ExpandedLimitDefinition(actor, action)).ToArray();
        }
        return choices.Where(action => SupportsExpandedOrdinaryCommand(actor, action) && !IsGuardianCommandBlocked(action)).Select(action => ExpandedOrdinaryCommandDefinition(actor, action)).ToArray();
    }

    private static BattleActionDefinition CreateNativePlayerActionChoice(BattleAbility ability, BattleNativeAction action, byte targetFlags, string? name)
    {
        int id = (action.Command << 16) | action.ActionId;
        return new(ability, id, name ?? $"Command {action.Command}", BattleActionEffect.Native, action.Power, (targetFlags & 0x40) == 0, (targetFlags & 0x30) != 0x10 && (targetFlags & 2) == 0)
        {
            NativeAction = action,
            NativeAttackFlags = action.AttackFlags
        };
    }

    private bool SupportsExpandedOrdinaryCommand(BattleCombatant actor, BattleNativeAction action, bool guardianForm = false)
    {
        if (action.Command is EngineGuardianAbilities.TauntCommand or EngineGuardianAbilities.SightUnseeingCommand)
        {
            return !guardianForm && actor.IsPlayer && action is { ActionId: 0, DispatchCommand: 1, TargetFlags: 0x50, HitCount: 1 };
        }
        if (definition.NativeCommandVariants?.FirstOrDefault(rule => rule.Matches(action)) is { } variant)
        {
            return action.TargetFlags is byte targets && (targets & 0x71) == 0x50 && action is { PresentationOnly: false, CrisisLevel: null } &&
                (variant.Kind == NativeBattleCommandVariantKind.Theft ? enemies.Any(enemy => enemy.NativeMug is not null) :
                    !guardianForm && actor.IsPlayer && (action.AttackType == 10 && HasEquippedGunblade(actor) || ExpandedBattleActionRules.SupportsContacts(action)));
        }
        if (guardianForm && action is { Command: 28, DispatchCommand: 28, ActionId: 0, KernelSection: 3, TargetFlags: byte formTargets })
        {
            return (formTargets & 0x31) == 0x10 && action.UsesPhysicalDamageFormula && ExpandedBattleActionRules.SupportsContacts(action);
        }
        if (action is { Command: 28, DispatchCommand: 28, ActionId: 0, KernelSection: 4, CharacterId: not null, MagicId: 0, HitCount: 1, AttackFlags: 0, TargetFlags: byte weaponTargets })
        {
            // Native485160 recalculates the ordinary gunblade contact for command28. The hosted event also owns its self-cost.
            bool gunblade = (guardianForm || actor.IsPlayer && HasEquippedGunblade(actor)) && action is { AttackType: 10, PresentationOnly: false, CrisisLevel: null } && (action.Statuses1 & 0x10000) == 0;
            return (weaponTargets & 0x31) == 0x10 && (gunblade || action.AttackType is 1 or 7 or 9 or 18 or 34 or 36 && ExpandedBattleActionRules.SupportsContacts(action));
        }
        if (IsExpandedMiniMogAction(action))
        {
            return definition.NativePocketStation is not null && nativeGil is not null && (definition.NativeSavedBattleFlagsKnownMask & 1) != 0;
        }
        // Section 10 also contains special invocations with separate admission state.
        return action.KernelSection == 10 && action.TargetFlags is byte flags && (flags & 0x30) != 0x30 &&
            ((flags & 1) == 0 || action.AttackType is 5 or 6) &&
            (IsNativeLevelCommand(action)
                ? definition.ExpandedEnemyLevels is not null && action.HitCount == 1 && !action.PresentationOnly && action.CrisisLevel is null && (flags & 0x32) == 0x10
                : IsExpandedTargetedSpecial(action)
                    ? enemies.Any(enemy => CanTargetExpandedSpecial(action, enemy)) && action.HitCount == 1 && !action.PresentationOnly && action.CrisisLevel is null && (flags & 0x72) == 0x50
                    : action.AttackType is 2 or 3 or 4 or 5 or 6 or 18 or 25 or 32 && ExpandedBattleActionRules.SupportsContacts(action));
    }

    private static bool IsExpandedMiniMogAction(BattleNativeAction? action)
    {
        return action is { Command: 38, ActionId: 255, KernelSection: 9, KernelIndex: 6, MagicId: 96, AttackType: 24, HitCount: 1, TargetFlags: null };
    }

    private static BattleActionDefinition ExpandedOrdinaryCommandDefinition(BattleCombatant actor, BattleNativeAction native)
    {
        if (IsExpandedMiniMogAction(native))
        {
            BattleNativeCommandBinding binding = actor.NativeCommands.Single(binding => binding.Command == 38);
            return CreateNativePlayerActionChoice(BattleAbility.NativeCommand, native, binding.TargetFlags, binding.Name);
        }
        return CreateNativePlayerActionChoice(BattleAbility.NativeCommand, native, native.TargetFlags!.Value, native.Name) with
        {
            Available = native.Command != EngineGuardianAbilities.SightUnseeingCommand || HasStatus(actor, BattleStatusKind.Blind)
        };
    }

    public byte RefreshNativeLimit(string actorId)
    {
        RequireNoPendingSlotsDeal();
        BattleCombatant actor = GetActor(actorId);
        if (Outcome != BattleOutcome.Active || !CanChoosePlayerCommand(actorId) || actor.NativeLimitReadiness is not { } limit)
        {
            throw new InvalidOperationException("Native Limit selection requires a ready player with its original character record.");
        }
        if (!SupportsPlayerLimitSelection(actorId))
        {
            return 0;
        }
        if (definition.EffectiveLimitOncePerTurn && actor.LimitTurnCrisis is byte retainedCrisis)
        {
            nativeLimitLevels[actorId] = retainedCrisis;
            return retainedCrisis;
        }
        bool disabled = definition.NativeLimitsDisabled ?? throw new NotSupportedException("Native Limit selection requires the actual battle prohibition flag.");
        int deadParty = allies.Count(member => member.IsActive && member.Slot is not null && (NativeSavedStatusBits(member) & 1) != 0);
        ushort savedStatuses = NativeSavedStatusBits(actor);
        uint battleStatuses = NativeBattleStatusBits(actor);
        bool canRoll = !disabled && (battleStatuses & 0x200) == 0;
        byte forced = canRoll && definition.BattleAssist == BattleAssistMode.Remastered ? (byte)4 : (byte)0;
        byte roll = canRoll && forced == 0 ? (byte)NextRandomByte() : (byte)0;
        byte crisis = NativeBattleLimitRules.CrisisLevel(limit, actor.CurrentHp, actor.MaximumHp, savedStatuses, battleStatuses, deadParty, roll, disabled, forced);
        if (crisis == 1 && definition.Tuning.CrisisLevelOneGuardianForce is int guardianForce && GuardianForceIsAssignedToActor(actor, guardianForce))
        {
            crisis = 2;
        }
        nativeLimitLevels[actorId] = crisis;
        if (definition.EffectiveLimitOncePerTurn)
        {
            actor.LimitTurnCrisis = crisis;
        }
        nativeSlotsRolls.Remove(actorId);
        return crisis;
    }

    public void QueueNativePlayerCommand(string actorId, string targetId, byte command, ushort actionId, byte sequence = 0, byte? crisis = null)
    {
        QueueNativePlayerCommand(actorId, targetId, command, actionId, sequence, crisis, strategicEmergencyCure: false);
    }

    private void QueueNativePlayerCommand(string actorId, string targetId, byte command, ushort actionId, byte sequence, byte? crisis, bool strategicEmergencyCure, bool strategicRecovery = false, bool selectedLimit = false, byte? limitLevel = null)
    {
        RequireNoPendingSlotsDeal();
        RequireNativeEntryReady();
        RequireNormalGuardianFormCommands(actorId);
        BattleCombatant actor = GetActor(actorId);
        BattleCombatant target = GetActor(targetId);
        if (Outcome != BattleOutcome.Active || !CanChoosePlayerCommand(actorId))
        {
            throw new InvalidOperationException("Native player command requires an active battle and a ready player.");
        }
        bool alternate = selectedLimit && actor.NativeLimit?.Command != command;
        BattleActionDefinition? branch = alternate ? GetNativeLimitBranches(actorId).SingleOrDefault(choice => choice.Available && choice.NativeAction?.Command == command && choice.NativeAction.ActionId == actionId) : null;
        if (alternate && branch is null)
        {
            throw new InvalidOperationException("The selected Limit branch is unavailable for this actor.");
        }
        bool limit = alternate || actor.NativeLimit?.Command == command;
        if (limit && !SupportsPlayerLimitSelection(actorId))
        {
            throw new NotSupportedException("This command requires a battle process outside the expanded host.");
        }
        if (limit)
        {
            RequireSelectedNativeLimitFamily(actor, actionId);
            byte currentCrisis = nativeLimitLevels.GetValueOrDefault(actorId);
            if (currentCrisis == 0 || crisis is not null && crisis != currentCrisis)
            {
                throw new InvalidOperationException("Native Limit command has no current owned crisis selection.");
            }
            crisis = currentCrisis;
            if (!alternate)
            {
                ValidateNativeLimitSelection(actor, command, actionId);
                if (command == 15)
                {
                    if (limitLevel is not null && ReadLimitLevels(actor, actionId) is null)
                    {
                        throw new InvalidOperationException("This spell has no selectable level.");
                    }
                    crisis = SelectBlueMagicRow(actor, actionId, currentCrisis, limitLevel ?? 0);
                }
            }
        }
        else
        {
            RequireUnsealedPlayerCommand(actor, command);
            if (command == EngineGuardianAbilities.SightUnseeingCommand && !HasStatus(actor, BattleStatusKind.Blind))
            {
                throw new InvalidOperationException("Sight Unseeing requires Blind.");
            }
            if (command is EngineGuardianAbilities.TauntCommand or EngineGuardianAbilities.SightUnseeingCommand && (target.IsPlayer || !target.IsAlive))
            {
                throw new InvalidOperationException("Choose a living enemy.");
            }
            if (!actor.NativeCommands.Any(binding => binding.Command == command && NativeBindingActionId(binding) == actionId))
            {
                throw new InvalidOperationException("Native command is not equipped in this character's saved command slots.");
            }
        }
        if (limit && command == 5)
        {
            QueueNativeRenzokuken(actor, target, crisis!.Value);
            return;
        }
        if (limit && command == 11)
        {
            QueueNativeDuelInvocation(actor, target, crisis!.Value);
            return;
        }
        BattleNativeAction native = FindNativeCommandAction(actor, command, actionId, alternate ? null : crisis);
        if (limit && command == 16)
        {
            QueueSlots(actor, native, sequence, nativeSlotsRolls[actorId], strategicEmergencyCure, strategicRecovery);
            return;
        }
        if (limit && command == 14 && IsExpandedShotAction(native))
        {
            BeginNativeShot(actor, target, native, crisis!.Value);
            OnNativePlayerCommandSubmitted(actor, command);
            return;
        }
        if (IsGuardianCommandBlocked(native))
        {
            throw new InvalidOperationException("Guardian Forces cannot be summoned while another character is in Guardian Form.");
        }
        if (!limit && !SupportsExpandedOrdinaryCommand(actor, native))
        {
            throw new NotSupportedException("The equipped command requires a battle process outside the expanded host.");
        }
        BattleActionDefinition expandedAction = branch ?? (limit ? ExpandedLimitDefinition(actor, native) : ExpandedOrdinaryCommandDefinition(actor, native));
        QueueExpandedPlayerAction(actor, target, expandedAction, sequence, strategicEmergencyCure, strategicRecovery);
    }

    private static ushort NativeBindingActionId(BattleNativeCommandBinding binding)
    {
        return binding.Command is 1 or 12 or 28 ? (ushort)0 : binding.ActionId;
    }

    private void ValidateNativeLimitSelection(BattleCombatant actor, byte command, ushort actionId)
    {
        if (command == 15)
        {
            NativeLimitProgress progress = definition.LimitProgress ?? throw new NotSupportedException("Blue Magic requires the actual saved learned spell flags.");
            progress.Validate();
            if (!CanOpenBlueMagic(actor) || actionId >= 16 || (CurrentBlueMagicFlags & (1 << actionId)) == 0)
            {
                throw new InvalidOperationException("Blue Magic spell has not been learned.");
            }
        }
        else if (actor.NativeLimit?.CharacterId is >= 6 and <= 10)
        {
            if (actionId != NativeBattleLimitRules.GuestActionId(actor.NativeLimit!.CharacterId))
            {
                throw new InvalidOperationException("Guest Limit command selected another character's native row.");
            }
        }
        else if (command == 19)
        {
            if (!GetNativeRinoaLimitActions(actor, GetNativeLimitLevel(actor.Id)).Any(action => action.ActionId == actionId))
            {
                throw new InvalidOperationException("Rinoa Limit selection is not available in the current saved flags and crisis level.");
            }
        }
        else if (command == 16)
        {
            if (!nativeSlotsRolls.TryGetValue(actor.Id, out BattleNativeSlotsRoll? roll) || roll.MagicId != actionId)
            {
                throw new InvalidOperationException("Slots requires its current owned roll before accepting a magic choice.");
            }
        }
        else if (command == 14)
        {
            if (!GetNativeShotChoices().Any(action => action.ActionId == actionId) || !nativeItems.Any(stock => stock.ItemId == actionId + 101 && stock.Count != 0))
            {
                throw new InvalidOperationException("Shot requires the actual selected ammunition stock.");
            }
        }
        else if (command is 5 or 11)
        {
            if (actionId != 0)
            {
                throw new InvalidOperationException("Timed Limit invocation does not select an effect row before its native move process.");
            }
        }
        else
        {
            throw new NotSupportedException($"Native Limit command {command} requires its original invocation process.");
        }
    }

    private BattleNativeLimitState[] CaptureNativeLimits()
    {
        return nativeLimitLevels.Keys.Concat(allies.Where(actor => actor.SelectedNativeLimitFamily is not null).Select(actor => actor.Id)).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).Select(id => new BattleNativeLimitState(id, nativeLimitLevels.GetValueOrDefault(id))
        {
            SelectedFamily = GetActor(id).SelectedNativeLimitFamily,
            HasCrisisSelection = GetActor(id).SelectedNativeLimitFamily is null || nativeLimitLevels.ContainsKey(id) ? null : false,
            Slots = nativeSlotsRolls.GetValueOrDefault(id),
            Shot = OwnsHostedShotClosing(expandedHostedEvent, id) ? nativeShotProcesses.GetValueOrDefault(id) : GetNativeShot(id),
            Duel = OwnsHostedDuelRestore(expandedHostedEvent, id) ? nativeDuelProcesses.GetValueOrDefault(id) : GetNativeDuel(id),
            Renzokuken = GetNativeRenzokuken(id)
        }).ToArray();
    }

    private void RestoreNativeLimits(BattleNativeLimitState[] states, ExpandedHostedEvent? hostedEvent, NativeBattleTriggerReceipt? hostedRenzokukenTrigger = null)
    {
        if (states is not null && states.Sum(state => (state?.Shot is null ? 0 : 1) + (state?.Duel is null ? 0 : 1) + (state?.Renzokuken is null ? 0 : 1)) > 1)
        {
            throw new InvalidDataException("Saved timed Limit processes contradict the single native UI process owner.");
        }
        if (states is null || states.Any(state => state is null || state.CrisisLevel > 4 || !byId.TryGetValue(state.ActorId, out BattleCombatant? actor) || !actor.IsPlayer || actor.NativeLimit is null) || states.Select(state => state.ActorId).Distinct(StringComparer.Ordinal).Count() != states.Length)
        {
            throw new InvalidDataException("Saved Limit selection has invalid character ownership or crisis level.");
        }
        nativeLimitLevels.Clear();
        nativeSlotsRolls.Clear();
        nativeShotProcesses.Clear();
        nativeDuelProcesses.Clear();
        nativeRenzokukenProcesses.Clear();
        foreach (BattleNativeLimitState state in states)
        {
            BattleCombatant owner = GetActor(state.ActorId);
            if (state.SelectedFamily is { } family && !AssignedNativeLimitFamilies(owner).Any(entry => entry.Family == family))
            {
                throw new InvalidDataException("Saved selected Limit family is no longer assigned.");
            }
            owner.SelectedNativeLimitFamily = state.SelectedFamily;
            if (state.HasCrisisSelection != false)
            {
                nativeLimitLevels.Add(state.ActorId, state.CrisisLevel);
            }
            if (state.Slots is { } roll)
            {
                if (byId[state.ActorId].NativeLimit!.Command != 16 || state.CrisisLevel == 0 || roll.Repetitions == 0)
                {
                    throw new InvalidDataException("Saved Slots roll does not belong to a current Selphie Limit selection.");
                }
                _ = FindInstalledNativeAction(16, roll.MagicId);
                nativeSlotsRolls.Add(state.ActorId, roll);
            }
            if (state.Shot is { } shot)
            {
                RestoreNativeShot(state.ActorId, state.CrisisLevel, shot, hostedEvent);
            }
            if (state.Duel is { } duel)
            {
                RestoreNativeDuel(state.ActorId, state.CrisisLevel, duel, hostedEvent);
            }
            if (state.Renzokuken is { } renzokuken)
            {
                RestoreNativeRenzokuken(state.ActorId, state.CrisisLevel, renzokuken, hostedEvent);
            }
        }
        ValidateNativeRenzokukenOwners(hostedEvent, hostedRenzokukenTrigger);
        ValidateNativeLimitCallbacks();
    }
}
