using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record BattleItemPick(int ItemId, string TargetId);

public sealed record BattleMultiItemSelection(byte Command, ImmutableArray<BattleItemPick> Picks);

public sealed record BattleReservedItemFollowup(byte Command, int ItemId, string TargetId, int InventorySlot);

public sealed partial class BattleSession
{
    public bool HasNativeMultiItemCommand(string actorId, byte command)
    {
        return definition.Tuning.MultiItemCommand == command && byId.TryGetValue(actorId, out BattleCombatant? actor) &&
            actor.IsPlayer && actor.NativeCommands.Any(binding => binding.Command == command);
    }

    private void QueueNativeMultiItem(string actorId, BattleMultiItemSelection selection)
    {
        RequireNoPendingSlotsDeal();
        RequireNativeEntryReady();
        RequireNormalGuardianFormCommands(actorId);
        BattleCombatant actor = GetActor(actorId);
        RequireUnsealedPlayerCommand(actor, selection.Command);
        if (!HasNativeMultiItemCommand(actorId, selection.Command) || Outcome != BattleOutcome.Active || HasPendingExpandedTerminal ||
            ExpandedTimedLimitOwnsInput || !IsReadyForCommand(actor) || RequiresNativeCompelledCommand(actor) || HasStatus(actor, BattleStatusKind.Sleep))
        {
            throw new InvalidOperationException("The selected multi-item command needs its junctioned command and a ready actor.");
        }

        BattleAttackCommand[] prepared = new BattleAttackCommand[selection.Picks.Length];
        for (int index = 0; index < selection.Picks.Length; index++)
        {
            BattleItemPick pick = selection.Picks[index];
            BattleCombatant target = GetActor(pick.TargetId);
            BattleActionDefinition action = FindAction(BattleAbility.Item, pick.ItemId);
            if (action.NativeAction is not { Command: 4 } item || IsGuardianCommandBlocked(item) ||
                !(TreatsAsInvincibilityItem(action) ? CanUseInvincibilityItem(actor, action, target) : IsValidSelectedActionTarget(actor, action, target)))
            {
                throw new InvalidOperationException("Each item selection needs a supported item and valid target.");
            }
            ValidateNativeActionContract(item);
            ValidateIndependentGuardianItem(actor, item);
            RequireExpandedAction(action);
            prepared[index] = new(actorId, pick.TargetId, BuildActionTargetRequest(actor, target, action), BattleAbility.Item, pick.ItemId)
            {
                NativeQueuedCommand = 4,
                NativeAction = item
            };
        }
        foreach (var group in selection.Picks.GroupBy(pick => pick.ItemId))
        {
            if (group.Key == PhoenixPinionItem && group.Count() > 1 && LimitedGuardian(GuardianAutoSummon.Phoenix).HasValue)
            {
                throw new InvalidOperationException("Phoenix can only be summoned once per battle.");
            }
            if (nativeItems.Where(stock => stock.ItemId == group.Key).Sum(stock => stock.Count) < group.Count())
            {
                throw new InvalidOperationException("The selected battle item stock cannot cover both picks.");
            }
        }
        foreach (BattleAttackCommand pick in prepared)
        {
            PrepareQueuedEffectResources(pick.NativeAction!.MagicId);
        }

        int firstSlot = ConsumeNativeItem(prepared[0].ActionId);
        BattleAttackCommand queued = prepared[0] with { ReservedNativeItemSlot = firstSlot };
        if (prepared.Length == 2)
        {
            BattleAttackCommand second = prepared[1];
            int secondSlot = ConsumeNativeItem(second.ActionId);
            queued = queued with { NativeItemFollowup = new(selection.Command, second.ActionId, second.TargetId, secondSlot) };
        }
        OnNativePlayerCommandSubmitted(actor, selection.Command);
        actions.Enqueue(queued);
        actor.Atb = 0;
        actor.IsBusy = true;
        nativeLimitLevels.Remove(actor.Id);
        Log("Queued", actor.Id, queued.TargetId, 0, $"{actor.Name}: {ActionName(BattleAbility.Item, queued.ActionId)} queued.");
    }

    private void PromoteNativeMultiItemFollowup(string actorId, BattleReservedItemFollowup followup)
    {
        BattleCombatant actor = GetActor(actorId);
        if (!CanNativeBattleActorAct(actor))
        {
            RefundNativeReservedItem(followup.InventorySlot, followup.ItemId);
            return;
        }

        BattleCombatant target = GetActor(followup.TargetId);
        BattleActionDefinition action = FindAction(BattleAbility.Item, followup.ItemId);
        BattleAttackCommand second = new(actorId, target.Id, BuildActionTargetRequest(actor, target, action), BattleAbility.Item, followup.ItemId)
        {
            NativeQueuedCommand = 4,
            NativeAction = action.NativeAction,
            ReservedNativeItemSlot = followup.InventorySlot
        };

        // The original second pick replaces the spent first record. Reaction callbacks still take precedence.
        BattleAttackCommand[] queued = actions.ToArray();
        actions.Clear();
        foreach (BattleAttackCommand reaction in queued.Where(IsBetweenItemReaction))
        {
            actions.Enqueue(reaction);
        }
        actions.Enqueue(second);
        foreach (BattleAttackCommand ordinary in queued.Where(packet => !IsBetweenItemReaction(packet)))
        {
            actions.Enqueue(ordinary);
        }
    }

    private static bool IsBetweenItemReaction(BattleAttackCommand packet) => packet.ExpandedAiCallback?.Stage is 2 or 3;

    private void ValidateNativeMultiItemFollowup(string actorId, BattleAbility ability, byte? command, int? inventorySlot, BattleReservedItemFollowup? followup)
    {
        if (followup is null)
        {
            return;
        }
        if (ability != BattleAbility.Item || command != 4 || inventorySlot is null || !HasNativeMultiItemCommand(actorId, followup.Command) ||
            !byId.ContainsKey(followup.TargetId) || (uint)followup.InventorySlot >= nativeItems.Length ||
            FindAction(BattleAbility.Item, followup.ItemId).NativeAction is not { Command: 4 })
        {
            throw new InvalidDataException("A saved multi-item action must identify its equipped command and the remaining item reservation.");
        }
    }
}
