namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private bool HasExpandedCombine(BattleCombatant actor)
    {
        return actor.NativeLimit is { Command: 19, InvocationChoices.Length: 2 } &&
            (definition.NativeSavedBattleFlagsKnownMask & 0x10) != 0 && (CurrentNativeSavedBattleFlags() & 0x10) == 0 &&
            definition.LimitProgress is { AngeloFlags: >= 0x10 };
    }

    private bool HasExpandedAngelWing(BattleCombatant actor)
    {
        return actor.NativeLimit is { Command: 19, InvocationChoices.Length: 2 } &&
            (definition.NativeSavedBattleFlagsKnownMask & 0x20) != 0 && (CurrentNativeSavedBattleFlags() & 0x20) != 0 &&
            IsExpandedAngelWingLimit(FindInstalledNativeAction(19, 4)) && CanCastAngelWing(actor);
    }

    private bool CanCastAngelWing(BattleCombatant actor)
    {
        if (definition.AngelWingWeaponPolicy is { } weighted)
        {
            return weighted.ForWeapon(actor.WeaponId) is { } table &&
                table.Spells.All(spell => AngelWingWeaponPolicy.Supports(FindInstalledNativeAction(2, spell.SpellId)));
        }
        return definition.AngelWingPolicy is not null || CanCastExpandedAngelWingStock(actor);
    }

    private bool CanCastExpandedAngelWingStock(BattleCombatant actor)
    {
        (NativeMagicStock[] inventory, _, NativeCharacterVitals? owner) = NativeAngelWingInventory(actor);
        IEnumerable<byte> spells = inventory.Select(stock => stock.SpellId);
        if (owner?.MagicSystem.SharedMagicStock == true)
        {
            // Other party members can add Draw stock while Angel Wing owns this actor's commands.
            spells = spells.Concat(enemies.SelectMany(enemy => enemy.NativeDrawSlots).Where(slot => slot.Id < 64).Select(slot => (byte)slot.Id));
        }
        return spells.Distinct().Where(spell => IsNativeAngelWingSpell(actor, spell, owner))
            .All(spell => SupportsExpandedAngelWingSpell(FindInstalledNativeAction(2, spell)));
    }

    private static bool IsExpandedAngelWingLimit(BattleNativeAction action)
    {
        return action is { Command: 19, KernelSection: 25, AttackType: 2, Power: 0, HitCount: 1, TargetFlags: byte flags, Statuses0: 0, Statuses1: 0x2000000, StatusAttack: 255 } &&
            NativeBattleLimitRules.IsFixedAllyTarget(flags) && ExpandedBattleActionRules.SupportsContacts(action);
    }

    private static bool SupportsExpandedCombine(BattleNativeAction action)
    {
        return action is { Command: 19, KernelSection: 25, AttackType: 1 or 2, TargetFlags: byte flags } &&
            (flags & 0xB3) is 0 or 0x10 && (action.Statuses1 & 0x2000000) == 0 && ExpandedBattleActionRules.SupportsContacts(action);
    }

    private BattleCombatant? SelectExpandedCombineTarget(BattleActionDefinition action)
    {
        BattleNativeAction native = action.NativeAction!;
        byte flags = native.TargetFlags!.Value;
        bool requiresInvincibilityRecipient = RestrictsInvincibilityRecipients && GrantsInvincibility(native);
        BattleSide side = (flags & 0x40) == 0 ? BattleSide.Allies : BattleSide.Enemies;
        BattleCombatant[] candidates = Roster(side).Where(candidate => !candidate.Untargetable && HasValidTargetLifeState(action, candidate) && (!requiresInvincibilityRecipient || CanReceiveInvincibility(candidate, native))).ToArray();
        if (candidates.Length == 0)
        {
            return null;
        }
        return (flags & 0x30) == 0x10 ? candidates[NextRandomByte() % candidates.Length] : candidates[0];
    }

    private void DispatchExpandedAngelWingActors()
    {
        foreach (BattleCombatant actor in allies.Where(actor => actor.IsReady && HasNativeAngelWing(actor) && GetGuardianForm(actor.Id) is null))
        {
            BattleCombatant[] enemies = Roster(BattleSide.Enemies).Where(IsExpandedAiTarget).ToArray();
            if (enemies.Length == 0)
            {
                continue;
            }
            if (definition.AngelWingPolicy is { } policy)
            {
                DispatchAngelWingTactics(actor, enemies, policy);
                continue;
            }
            byte? spell = SelectNativeAngelWingSpell(actor);
            if (spell is not byte spellId)
            {
                EnqueueAttack(actor, enemies[NextRandomByte() % enemies.Length]);
                continue;
            }
            BattleNativeAction native = FindInstalledNativeAction(2, spellId);
            bool weighted = definition.AngelWingWeaponPolicy is not null;
            if (weighted ? !AngelWingWeaponPolicy.Supports(native) : !SupportsExpandedAngelWingSpell(native))
            {
                throw new NotSupportedException("The selected Angel Wing spell requires a contact contract outside the expanded battle host.");
            }
            byte flags = native.TargetFlags!.Value;
            BattleCombatant target;
            BattleTargetRequest request;
            if (weighted)
            {
                (BattleTargetRequest weightedRequest, BattleCombatant? selected) = SelectExpandedCompelledTargets(flags, true);
                if (selected is null)
                {
                    actor.Atb = 0;
                    continue;
                }
                target = selected;
                request = new(weightedRequest.Selection, BattleTargetEligibility.AiAvailable, weightedRequest.AllowsKnockedOutAllies, weightedRequest.Replacement);
            }
            else
            {
                target = (flags & 0x30) == 0x10 ? enemies[NextRandomByte() % enemies.Length] : enemies[0];
                BattleTargetSelection selection = (flags & 2) != 0 ? new BattleTargetSelection.RandomOnSide(BattleSide.Enemies)
                    : (flags & 0x30) == 0x10 ? new BattleTargetSelection.Explicit([TargetActorReference(target)])
                    : new BattleTargetSelection.SideGroup(BattleTargetSide.Enemies);
                request = new(selection, BattleTargetEligibility.AiAvailable, false, BattleTargetReplacement.None);
            }
            byte sequence = NativeBattleActionGraphics.ResolvePlayerSequence(2, 0, spellId, definition.NativeCommandSequences);
            OnNativePlayerCommandSubmitted(actor, 2);
            actions.Enqueue(new(actor.Id, target.Id, request, BattleAbility.EnemyAbility, spellId)
            {
                NativeQueuedCommand = 2,
                NativeAction = native,
                NativeSequence = sequence,
                FreeNativeMagic = true
            });
            actor.Atb = 0;
            actor.IsBusy = true;
            nativeLimitLevels.Remove(actor.Id);
            Log("Queued", actor.Id, target.Id, 0, $"{actor.Name}: {native.Name} queued.");
        }
    }

    private static bool SupportsExpandedAngelWingSpell(BattleNativeAction? action)
    {
        return action is { Command: 2, KernelSection: 1, TargetFlags: byte flags } && (flags & 0x40) != 0 &&
            ExpandedBattleActionRules.SupportsPlayerAction(BattleAbility.Magic, action);
    }

    private bool MatchesExpandedAngelWingSpell(BattleCombatant actor, BattleCombatant target, BattleNativeAction action, BattleTargetRequest request)
    {
        if (!HasNativeAngelWing(actor))
        {
            return false;
        }
        if (definition.AngelWingWeaponPolicy is not { } weighted)
        {
            return !target.IsPlayer && SupportsExpandedAngelWingSpell(action);
        }
        if (!AngelWingWeaponPolicy.Supports(action) || weighted.ForWeapon(actor.WeaponId)?.Spells.Any(spell => spell.SpellId == action.ActionId) != true ||
            request.Eligibility != BattleTargetEligibility.AiAvailable)
        {
            return false;
        }
        byte flags = action.TargetFlags!.Value;
        bool bothSides = (flags & 0x30) == 0x20;
        return (bothSides || target.IsPlayer == ((flags & 0x40) == 0)) && MatchesExpandedCompelledTargets(request, target, flags);
    }

    private static bool SupportsExpandedAngelWingTacticSpell(BattleNativeAction? action)
    {
        return action is { Command: 2, KernelSection: 1, TargetFlags: byte flags } && (flags & 0x30) != 0x30 &&
            (ExpandedBattleActionRules.SupportsPlayerAction(BattleAbility.Magic, action) || action.AttackType is 3 or 32 && ExpandedBattleActionRules.SupportsContacts(action));
    }

    private bool BlocksAngelWingStatus(BattleCombatant target, uint incoming, bool battle)
    {
        return definition.AngelWingPolicy is { } policy && HasNativeAngelWing(target) &&
            ((battle ? ProjectDoubleStatus(incoming) : incoming) & (battle ? policy.BlockedBattleStatusMask : policy.BlockedSavedStatusMask)) != 0;
    }
}
