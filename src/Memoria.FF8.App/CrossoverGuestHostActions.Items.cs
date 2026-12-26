using System.Collections.Immutable;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions
{
    internal const ushort PhoenixPinion = 31;

    public bool HasOriginItems => encounter.Items is not null;
    public IReadOnlyList<ushort> ItemIds => kit.Commands.Contains((byte)4) && encounter.Items is { } inventory ? ReadOriginItemIds(inventory.Slots, assets.NativeActions, encounter.ItemOrder) : [];

    internal static IReadOnlyList<ushort> ReadOriginItemIds(IReadOnlyCollection<NativeItemStock> stocks, IEnumerable<BattleNativeAction> actions, IReadOnlyList<byte>? order)
    {
        bool extended = stocks.Count == NativeEconomy.ExtendedItemSlotCount;
        HashSet<ushort> battleItems = actions.Where(action => action.Command == 4).Select(action => action.ActionId).ToHashSet();
        return stocks.Where(stock => NativeBattleItemStockRules.IsSelectableItem(stock.ItemId, extended) && stock.Count != 0 && battleItems.Contains(stock.ItemId)).Select(stock => (ushort)stock.ItemId).Distinct().OrderBy(id => NativeBattleItemStockRules.DisplayRank(id, order)).ToArray();
    }
    public int ItemStock(ushort item) => ItemIds.Contains(item) ? encounter.Items!.Slots.SingleOrDefault(stock => stock.ItemId == item)?.Count ?? 0 : 0;
    public bool ItemTargetsGroup(ushort item) => (OriginalItem(item).TargetFlags & 0x30) is 0 or 0x20;
    public bool ItemTargetsBothSides(ushort item) => (OriginalItem(item).TargetFlags & 0x30) == 0x20;

    public string ItemName(ushort item) => OriginalItem(item).Name ?? throw new InvalidDataException("The original item has no localized source name.");

    public bool SupportsItem(ushort item, Ff7BattleGuestAttackTarget target)
    {
        BattleNativeAction? original = FindItemAction(item);
        return (kit.Commands.Contains((byte)4) || encounter.Items?.PendingFor(ActorSlot, autoPotion: true)?.Selection.ItemId == item) && HasOriginItems && original?.TargetFlags is byte flags && CanSelectTarget(flags, target.Slot, ItemCuresPetrify(original)) && ItemInvocationUnsupportedReason(original) is null && ItemOriginStatusUnsupportedReason(original, target.Slot) is null && PresentationUnsupportedReason(original, CrossoverGuestAbilityCatalog.Key(4, item), target.Slot) is null;
    }

    internal string? ItemTargetUnsupportedReason(ushort item, int target)
    {
        BattleNativeAction original = OriginalItem(item);
        return ItemInvocationUnsupportedReason(original) ?? ItemOriginStatusUnsupportedReason(original, target) ?? PresentationUnsupportedReason(original, CrossoverGuestAbilityCatalog.Key(4, item), target);
    }

    public string? ItemTargetUnsupportedReason(ushort item, Ff7BattleGuestAttackTarget target) => ItemTargetUnsupportedReason(item, target, prioritize: false);

    public bool IsItemTargetCapabilityPending(ushort item, Ff7BattleGuestAttackTarget target) => ItemTargetUnsupportedReason(item, target, prioritize: false) == CapabilityPreparing;

    public void PrioritizeItemTargetCapability(ushort item, Ff7BattleGuestAttackTarget target)
    {
        _ = ItemTargetUnsupportedReason(item, target, prioritize: true);
    }

    private string? ItemTargetUnsupportedReason(ushort item, Ff7BattleGuestAttackTarget target, bool prioritize)
    {
        BattleNativeAction original = OriginalItem(item);
        return ItemInvocationUnsupportedReason(original) ?? TargetSelectionUnsupportedReason(original.TargetFlags!.Value, target.Slot, ItemCuresPetrify(original)) ?? ItemOriginStatusUnsupportedReason(original, target.Slot) ??
            PresentationUnsupportedReason(original, CrossoverGuestAbilityCatalog.Key(4, item), target.Slot, prioritize);
    }

    public string? ItemUnsupportedReason(ushort item)
    {
        BattleNativeAction original = OriginalItem(item);
        if (ItemInvocationUnsupportedReason(original) is { } unsupported)
        {
            return unsupported;
        }
        string? reason = null;
        foreach (var actor in host.Actors.Where(actor => original.TargetFlags is byte flags && CanSelectTarget(flags, actor.Actor.Slot, ItemCuresPetrify(original))))
        {
            string? current = ItemOriginStatusUnsupportedReason(original, actor.Actor.Slot) ?? PresentationUnsupportedReason(original, CrossoverGuestAbilityCatalog.Key(4, item), actor.Actor.Slot);
            if (current is null)
            {
                return null;
            }
            reason = current;
        }
        return reason ?? "No valid original item target is available.";
    }

    public Ff7BattleGuestItemEffect DescribeItem(ushort item)
    {
        BattleNativeAction action = OriginalItem(item);
        if (IsPhoenixPinion(action))
        {
            return new(0) { OffensiveContact = DescribeOriginAction(action, ReadAngeloSupportAbility(0xF501)!.AbilityLevel) };
        }
        if (action.AttackType == 28 && OriginItemUnsupportedReason(action) is null)
        {
            return new(0) { OffensiveContact = DescribeOriginAction(action) };
        }
        return DescribeOriginItem(action, kit.StatusPassives);
    }

    internal static string? OriginItemUnsupportedReason(BattleNativeAction original)
    {
        if (IsPhoenixPinion(original))
        {
            return original.TargetFlags is byte target && (target & 0x30) == 0 ? CrossoverBattleAbilityRules.UnsupportedReason(original) : "Phoenix requires its original enemy group selection.";
        }
        if (original.Command != 4 || original.PresentationOnly || original.DispatchCommand is not (null or 4) || original.AttackType is not (4 or 5 or 28 or 32))
        {
            return "The native item requires a combat or progression operation that the recovery bridge cannot represent.";
        }
        if (original.HitCount != 1 || original.TargetFlags is not byte flags || (flags & 2) != 0 || (flags & 0x30) == 0x30 || (flags & 1) != 0 && original.AttackType != 5)
        {
            return "The native item requires an unsupported target selection process.";
        }
        if (original.AttackType == 28)
        {
            return original.PresentationInvocation?.Command == 244 ? CrossoverBattleAbilityRules.UnsupportedReason(original) : "The native item requires an independent summon action.";
        }
        if (original.Element != 0 || (original.Statuses1 & 0x04008000) != 0)
        {
            return "The native item requires elemental or action-control semantics outside the recovery bridge.";
        }
        if (original.AttackType == 32 && original.Power > 16)
        {
            return "The native fractional recovery exceeds the host recovery profile.";
        }
        if (original.AttackType != 5 && original.Hit != 255)
        {
            return "The native item's hit chance requires its source random transaction.";
        }
        if (original.AttackType != 5 && original.StatusAttack is > 0 and <= 100 && (original.Statuses0 != 0 || original.Statuses1 != 0))
        {
            return "The native item's status recovery requires its source random transaction.";
        }
        if (original.AttackType != 5 && original.StatusAttack > 100 && (original.Statuses0 & 1) != 0)
        {
            return "The native item mixes revival with a different recovery formula.";
        }
        if (original.AttackType != 5 && original.Power == 0 && ItemRecoveryStatuses(original) == 0 && ItemRecoveryParameterStatuses(original) == 0 && ItemRecoveryOriginSavedStatuses(original) == 0)
        {
            return "The native item has no recovery operation in the host status profile.";
        }
        return null;
    }

    private string? ItemInvocationUnsupportedReason(BattleNativeAction original)
    {
        if (original.ActionId == PhoenixPinion)
        {
            if (LimitedSupportGuardian(GuardianAutoSummon.Phoenix) is int id && ((encounter.GuardianProgress.Summoned & (1u << id)) != 0 ||
                encounter.PhoenixUnlockedByPinion || encounter.Items?.AllPending.Any(item => item.Selection.ItemId == PhoenixPinion && item.Selection.ActorSlot != ActorSlot) == true))
            {
                return "Phoenix can only be summoned once per battle.";
            }
            if (!HasAcquiredSupportGuardian)
            {
                return "Phoenix Pinion requires at least one acquired Guardian Force.";
            }
            if (!encounter.HasCompleteSavedBattleFlags)
            {
                return "Phoenix Pinion requires the complete saved FFVIII battle flags.";
            }
            if (HasOccupiedGuestSummon || host.IsGuestAutomaticSummonOccupied || host.Action?.Command.CommandId == (byte)Ff7BattleCommand.Summon)
            {
                return "A summon is already active.";
            }
        }
        return OriginItemUnsupportedReason(original);
    }

    private static bool IsPhoenixPinion(BattleNativeAction action)
    {
        return action is { Command: 4, ActionId: PhoenixPinion, KernelSection: 9, AttackType: 11, HitCount: 1, Statuses0: 0, Statuses1: 0, PresentationInvocation: { Command: 244, Argument: 1 } };
    }

    private string? ItemOriginStatusUnsupportedReason(BattleNativeAction original, int target)
    {
        Ff7BattleGuestVitalsBinding? binding = host.GuestVitalsBindings.SingleOrDefault(binding => binding.HostSlot == target);
        Ff7BattleActorState actor = host.Actors.Single(actor => actor.Actor.Slot == target);
        uint battle = binding is null ? Ff7GuestBattleStatuses.ToOriginBattle(actor.Actor.Statuses) | (actor.ParameterStatus?.SourceStatusMask ?? 0) : host.GetGuestOriginBattleStatuses(target);
        return OriginItemStatusUnsupportedReason(original, host.GetOriginSavedStatuses(target), battle);
    }

    internal static string? OriginItemStatusUnsupportedReason(BattleNativeAction original, ushort savedStatuses, uint battleStatuses)
    {
        if (original.AttackType == 5 || original.StatusAttack <= 100)
        {
            return null;
        }
        uint common = ItemRecoveryStatuses(original);
        ushort unprojectedSaved = (ushort)(original.Statuses0 & ~(Ff7GuestBattleStatuses.ToOrigin(common) | ItemRecoveryOriginSavedStatuses(original)));
        uint unprojectedBattle = original.Statuses1 & ~(Ff7GuestBattleStatuses.ToOriginBattle(common) | ItemRecoveryParameterStatuses(original));
        return (unprojectedSaved & savedStatuses) != 0 || (unprojectedBattle & battleStatuses) != 0 ? "The recipient has an original status that this item cannot remove through the host status profile." : null;
    }

    private static bool ItemCuresPetrify(BattleNativeAction action) => (ItemRecoveryStatuses(action) & 0x4000) != 0;

    private static uint ItemRecoveryStatuses(BattleNativeAction original)
    {
        return original.StatusAttack > 100 ? Ff7GuestBattleStatuses.ToHostStatuses((ushort)(original.Statuses0 & Ff7GuestBattleStatuses.SupportedOrigin), original.Statuses1) : 0;
    }

    private static uint ItemRecoveryParameterStatuses(BattleNativeAction original)
    {
        return original.StatusAttack > 100 ? original.Statuses1 & NativeBattleParameterRules.DefenseReductionStatus : 0;
    }

    private static ushort ItemRecoveryOriginSavedStatuses(BattleNativeAction original)
    {
        return original.StatusAttack > 100 ? (ushort)(original.Statuses0 & Ff7OriginSavedStatusRules.Zombie) : (ushort)0;
    }

    internal static Ff7BattleGuestItemEffect DescribeOriginItem(BattleNativeAction original, uint statusPassives)
    {
        if (OriginItemUnsupportedReason(original) is { } unsupported)
        {
            throw new NotSupportedException(unsupported);
        }
        if (original.AttackType == 5)
        {
            return new(0, ReviveDivisor: (statusPassives & 2) != 0 ? (byte)4 : (byte)8);
        }
        uint removed = ItemRecoveryStatuses(original);
        bool medData = (original.AttackFlags & 3) == 2 && (statusPassives & 2) != 0;
        if (original.AttackType == 32)
        {
            return new(0, removed, MaximumHitPointFraction: original.Power, FractionRecoveryLimit: checked((ushort)NativeBattleDamage.HitPointLimit(original.AttackFlags)), RecoveryMultiplier: medData ? (byte)2 : (byte)1) { RemoveParameterStatuses = ItemRecoveryParameterStatuses(original), RemoveOriginSavedStatuses = ItemRecoveryOriginSavedStatuses(original), SourceRecoveryRolls = 2 };
        }
        int maximum = NativeBattleDamage.HitPointLimit(original.AttackFlags);
        return new(checked((ushort)Math.Min(maximum, 50 * original.Power * (medData ? 2 : 1))), removed) { RemoveParameterStatuses = ItemRecoveryParameterStatuses(original), RemoveOriginSavedStatuses = ItemRecoveryOriginSavedStatuses(original), SourceRecoveryRolls = 2 };
    }

    public void ReserveItem(Ff7BattleGuestItemSelection selection)
    {
        if (encounter.Items is not { } inventory || selection.RequestId != host.RequestId || selection.ActorSlot != ActorSlot || selection.SubmittedAt != host.Tick || (selection.AutoPotion ? OriginItemCount(selection.ItemId) : ItemStock(selection.ItemId)) == 0)
        {
            throw new InvalidDataException("The guest item does not belong to the current original inventory and host turn.");
        }
        encounter.Items = inventory.Reserve(selection);
    }

    public void CancelItem(int target, ushort item)
    {
        encounter.Items = (encounter.Items ?? throw new InvalidDataException("The guest has no origin inventory owner.")).Complete(ActorSlot, target, item, refund: true);
    }

    public void CompleteCancelledAutoPotion(ushort item)
    {
        encounter.Items = (encounter.Items ?? throw new InvalidDataException("The guest has no origin inventory owner.")).Complete(ActorSlot, ActorSlot, item, refund: false, autoPotion: true);
    }

    private int OriginItemCount(ushort item) => encounter.Items?.Slots.SingleOrDefault(stock => stock.ItemId == item)?.Count ?? 0;

    public void PrepareItem(Ff7BattleGuestPhysicalHit value)
    {
        if (prepared is not null || Invocation is not null || value.PreparedContact is not { Invocation.GuestCommand: 4 })
        {
            throw new InvalidDataException("The guest item requires one prepared host contact.");
        }
        prepared = value;
    }

    public Task<string?>? PrepareItemUnsupportedReasonAsync(Ff7BattleGuestPhysicalHit prepared)
    {
        if (capabilityPreparation is null || attack.Visual is not { } visual || roster.Guests.Any(guest => encounter.GuestAt(guest.HostSlot)?.ProcessActive == true))
        {
            return null;
        }
        Ff7BattleGuestPreparedContact receipt = prepared.PreparedContact ?? throw new InvalidDataException("The native action requires its prepared host contact.");
        Ff7BattleGuestInvocation invocation = receipt.Invocation;
        BattleNativeAction original = OriginalItem(invocation.GuestAbility);
        if (SourceStatusTargetUnsupportedReason(original, invocation.TargetSlot) is { } unsupported)
        {
            return Task.FromResult<string?>(unsupported);
        }
        if (UsesOrdinaryPresentationBridge(original))
        {
            return Task.FromResult<string?>(null);
        }
        ImmutableArray<CrossoverNativeMagicTarget> targets = [new(invocation.TargetSlot, PreparedPresentationContact(original, receipt, ReadPresentationOwner(invocation.TargetSlot)))];
        return ScheduleDispatchProbe(original, visual.Model, targets, targets, allowSingleTargetGeometry: true);
    }

    public void PublishItemPreparationRefusal(Ff7BattleGuestPhysicalHit prepared, string reason)
    {
        Ff7BattleGuestInvocation invocation = prepared.PreparedContact!.Invocation;
        BattleNativeAction original = OriginalItem(invocation.GuestAbility);
        if (SourceStatusTargetUnsupportedReason(original, invocation.TargetSlot) is null)
        {
            RecordPreparedRejection(original, invocation, item: true, reason);
        }
    }

    private BattleNativeAction OriginalItem(ushort item)
    {
        return FindItemAction(item) ?? throw new InvalidDataException("The selected source inventory item has no original battle action record.");
    }

    private BattleNativeAction? FindItemAction(ushort item)
    {
        BattleNativeAction? original = assets.NativeActions.SingleOrDefault(action => action.Command == 4 && action.ActionId == item);
        bool guardianAcquired = item == PhoenixPinion ? HasAcquiredSupportGuardian : Enumerable.Range(0, encounter.Working.GuardianForces.Length).Any(encounter.Working.IsGuardianAvailable);
        if (original is not { KernelSection: 7, AttackType: 14, HitCount: 1 } || !guardianAcquired)
        {
            return original;
        }
        // The item selects an independent action. The item owns targeting and stock; the child owns the contact and presentation.
        BattleNativeAction? child = assets.NativeActions.SingleOrDefault(action => action.Command == 244 && action.ActionId == original.MagicId);
        if (item == PhoenixPinion && child is { ActionId: 1, KernelSection: 9, AttackType: 11, HitCount: 1, Statuses0: 0, Statuses1: 0 })
        {
            return child with { Command = original.Command, ActionId = original.ActionId, TargetFlags = original.TargetFlags, Name = original.Name, PresentationInvocation = child.ReadPresentationInvocation() };
        }
        return child is { KernelSection: 9, AttackType: 28, HitCount: 1, Element: 0, Statuses0: 0, Statuses1: 0 }
            ? child with { Command = original.Command, ActionId = original.ActionId, TargetFlags = original.TargetFlags, Name = original.Name, PresentationInvocation = child.ReadPresentationInvocation() }
            : original;
    }

    private void BeginItem(Ff7BattleGuestInvocation invocation, Ff7BattlePlacement source, Ff7BattleGuestAttackTarget target)
    {
        bool grouped = !preparedGroup.IsEmpty;
        bool autoPotion = invocation.Reaction == Ff7BattleGuestReaction.AutoPotion;
        if (Invocation is not null || prepared is not { PreparedContact: { } receipt } hit || (receipt.Invocation with { TargetSlot = invocation.TargetSlot }) != invocation || encounter.Items is not { } inventory || inventory.PendingFor(ActorSlot, autoPotion) is not { } cost || !SupportsItem(invocation.GuestAbility, target) || cost.Selection.ItemId != invocation.GuestAbility || cost.Selection.TargetSlot != invocation.TargetSlot || !grouped && receipt.Invocation.TargetSlot != target.Slot)
        {
            throw new InvalidDataException("The guest item requires one reserved origin unit and one prepared host receipt.");
        }
        CrossoverGunbladeHostPlacement placement = new(Ff7BattlePosition.FromVector(source.Position), source.Yaw);
        NativeBattleGraphicsModel model = attack.Visual?.Model ?? throw new InvalidDataException("The guest item has no loaded original caster.");
        BattleNativeAction original = OriginalItem(invocation.GuestAbility);
        CrossoverNativeMagicPresentationState? program;
        try
        {
            ImmutableArray<CrossoverNativeMagicTarget> targets = PresentationTargets(grouped ? preparedGroup : [hit], original);
            program = fireProgram.Begin(model, target.Slot, encounter.CrtRandom, targets[0].Contact, original, encounter.GlobalRandom, CreateArena(placement), targets: targets);
        }
        catch (NotSupportedException error) when (CanOmitPresentation(original, error))
        {
            LastPresentationOmission = new(invocation, original.MagicId, error.Message);
            program = null;
        }
        encounter.Items = inventory.Complete(ActorSlot, invocation.TargetSlot, invocation.GuestAbility, refund: false, autoPotion: autoPotion);
        if (program is null)
        {
            fallback = new(invocation, original, hit) { ItemCost = cost };
        }
        else
        {
            BattlePresentationCallbackStep clock = BattlePresentationTiming.Advance(0, false, TimeSpan.FromTicks(HostTime(invocation.StartedAt)));
            fire = new(invocation, invocation.StartedAt, clock.Subticks, clock.HalfSubtick, placement, target.CollisionRadius, hit, null, program, false) { ItemCost = cost, GroupPrepared = preparedGroup };
        }
        preparedGroup = [];
        prepared = null;
    }
}
