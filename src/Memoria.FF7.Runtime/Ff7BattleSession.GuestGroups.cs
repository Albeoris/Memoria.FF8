using System.Numerics;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    public object? GuestCapabilityPreparationState(int slot) => (GetGuestAttack(slot) as IFf7BattleGuestAbilities)?.CapabilityPreparationState;

    public void PrioritizeGuestTargetCapability(int slot, Ff7BattleCommand command, ushort ability, int targetSlot)
    {
        if (!state.Actors.Any(actor => actor.Actor.Slot == targetSlot))
        {
            return;
        }
        IFf7BattleGuestAttack? guest = GetGuestAttack(slot);
        if (command == Ff7BattleCommand.Item && guest is IFf7BattleGuestItems { HasOriginItems: true } items)
        {
            items.PrioritizeItemTargetCapability(ability, DescribeGuestTarget(targetSlot));
        }
        else if (guest is IFf7BattleGuestAbilities catalog)
        {
            catalog.PrioritizeTargetCapability(command, ability, DescribeGuestTarget(targetSlot));
        }
    }

    public bool IsGuestTargetCapabilityPending(int slot, Ff7BattleCommand command, ushort ability, int targetSlot)
    {
        if (state.Actors.SingleOrDefault(actor => actor.Actor.Slot == targetSlot) is not { } target)
        {
            return false;
        }
        IFf7BattleGuestAttack? guest = GetGuestAttack(slot);
        if (command == Ff7BattleCommand.Item && guest is IFf7BattleGuestItems { HasOriginItems: true } items)
        {
            return items.IsItemTargetCapabilityPending(ability, DescribeGuestTarget(targetSlot)) && GuestItemTargetLifeIsLegal(items, ability, target);
        }
        return guest is IFf7BattleGuestAbilities catalog && catalog.IsTargetCapabilityPending(command, ability, DescribeGuestTarget(targetSlot));
    }

    public string? GuestAbilityTargetUnsupportedReason(int slot, Ff7BattleCommand command, ushort ability, int targetSlot)
    {
        if (GetGuestAttack(slot) is not { } guest)
        {
            return null;
        }
        if (targetSlot is < 0 or 3 or > 9 || !state.Actors.Any(actor => actor.Actor.Slot == targetSlot))
        {
            return "The selected actor is not present.";
        }
        Ff7BattleGuestAttackTarget target = DescribeGuestTarget(targetSlot);
        if (command == Ff7BattleCommand.Item && guest is IFf7BattleGuestItems { HasOriginItems: true } items)
        {
            return items.ItemTargetUnsupportedReason(ability, target) ?? (GuestItemTargetLifeIsLegal(items, ability, Actor(targetSlot)) ? null : "The original item cannot be applied to this target.");
        }
        if (command == Ff7BattleCommand.Attack)
        {
            return guest.PlayerAttackUnsupportedReason ?? GuestPlayerTheftUnavailableReason(guest, targetSlot) ?? (guest.Supports(target) ? null : "The original attack cannot reach this target.");
        }
        if (guest is IFf7BattleGuestAbilities catalog)
        {
            if (command == Ff7BattleCommand.Magic && !GuestMagicTargetIsLegal(guest, ability, Actor(targetSlot)))
            {
                return "The selected target does not meet the original ability's living or knocked-out target rule.";
            }
            Ff7BattleGuestAbility? choice = catalog.ReadAbility(command, ability);
            if (command == Ff7BattleCommand.Magic && choice is { TargetFlags: var flags } && (flags & 4) != 0 && guest is not IFf7BattleGuestGroupMagic && guest is not IFf7BattleGuestCompositeActions)
            {
                return "The origin has not supplied a group action bridge.";
            }
            return catalog.TargetUnsupportedReason(command, ability, target);
        }
        return null;
    }

    private bool GuestMagicTargetIsLegal(IFf7BattleGuestAttack guest, ushort ability, Ff7BattleActorState target)
    {
        Ff7BattleGuestAbility? choice = (guest as IFf7BattleGuestAbilities)?.ReadAbility(Ff7BattleCommand.Magic, ability);
        bool revive = choice?.CanTargetDead == true;
        return target.Actor.Slot != 3 && (choice?.SelfTargetOnly != true || target.Actor.Slot == guest.ActorSlot) && (revive ? GuestRevivalTarget(target) : Ff7GuestBattleStatuses.IsLivingTarget(target.Actor, choice?.CanTargetPetrified == true)) && ((target.Actor.Conditions & 8) != 0 || revive && target.Actor.Slot < 3);
    }

    private bool GuestRevivalTarget(Ff7BattleActorState target)
        => target.Actor.Slot < 3 && (target.Actor.HitPoints == 0 || (target.Actor.Statuses & 1) != 0) || IsAlive(target) && Ff7OriginSavedStatusRules.IsZombie(GetOriginSavedStatuses(target.Actor.Slot));

    private bool SubmitGuestMagicTargets(int slot, ushort targets, ushort ability, bool group)
    {
        if (ability is 0 or >= 0xF00B and <= 0xF00E or 0xF500 or 0xF501 or 0xF5FF or >= 0xF507 and <= 0xF50A || Outcome != Ff7BattleOutcome.Fighting || GetGuestAttack(slot) is not IFf7BattleGuestAttack guest || ReadyPlayer != slot || !CanAct(Actor(slot)))
        {
            return false;
        }
        Ff7BattleCommandOption? option = ReadAvailableCommand(slot, Ff7BattleCommand.Magic, ability);
        if (option is null || option.UnsupportedReason is not null || !MatchesGuestMagicTargets(guest, option, targets, group, option.ValidTargets))
        {
            return false;
        }
        return StageGuestMagic(slot, targets, ability, group || !option.SelectSingle, confirmed: false);
    }

    /// <summary>Admits a final manual target selection to the normal queue and its authoritative presentation check.</summary>
    /// <remarks>A false result without a refusal means the source requires its ordinary command admission path.</remarks>
    public bool TrySubmitConfirmedGuestMagic(int slot, ushort ability, ushort targets, bool group, out string? refusal)
    {
        refusal = null;
        if (ability == 0 || ReadyPlayer != slot || GetGuestAttack(slot) is not IFf7BattleGuestAttack guest || guest is IFf7BattleGuestGuardian guardian && guardian.IsGuardianForceAbility(ability) || !AllowsConfirmedGuestMagic(guest, ability) || MaximumMagicCasts(slot, ability) > 1)
        {
            return false;
        }
        Ff7BattleCommandOption? option = Commands(slot).SingleOrDefault(candidate => candidate.Command == Ff7BattleCommand.Magic && candidate.Argument == ability);
        refusal = option?.UnsupportedReason;
        if (option is null || refusal is not null || !MatchesGuestMagicTargets(guest, option, targets, group, option.CandidateTargets ?? option.ValidTargets))
        {
            refusal ??= "The selected guest ability or target is no longer available.";
            return false;
        }
        foreach (Ff7BattleActorState target in state.Actors)
        {
            if ((targets & (1 << target.Actor.Slot)) != 0 && KnownGuestMagicRefusal(slot, guest, ability, target) is { } known)
            {
                refusal = known;
                return false;
            }
        }
        return StageGuestMagic(slot, targets, ability, group || !option.SelectSingle, confirmed: true);
    }

    private static bool AllowsConfirmedGuestMagic(IFf7BattleGuestAttack guest, ushort ability)
    {
        return guest is IFf7BattleGuestMagic and IFf7BattleGuestAbilities and IFf7BattleGuestCompositeActions composite &&
            (guest is not IFf7BattleGuestOperation operation || !operation.HandlesOperation(ability)) && composite.CanPrepareConfirmedComposite(ability);
    }

    private string? KnownGuestMagicRefusal(int slot, IFf7BattleGuestAttack guest, ushort ability, Ff7BattleActorState target)
    {
        if (!GuestMagicTargetIsLegal(guest, ability, target))
        {
            return "The selected target does not meet the original ability's living or knocked-out target rule.";
        }
        return IsGuestTargetCapabilityPending(slot, Ff7BattleCommand.Magic, ability, target.Actor.Slot) ? null : GuestAbilityTargetUnsupportedReason(slot, Ff7BattleCommand.Magic, ability, target.Actor.Slot);
    }

    private static bool MatchesGuestMagicTargets(IFf7BattleGuestAttack guest, Ff7BattleCommandOption option, ushort targets, bool group, ushort admittedTargets)
    {
        if (targets == 0 || (targets & ~admittedTargets) != 0)
        {
            return false;
        }
        if (!group && option.SelectSingle)
        {
            return BitOperations.IsPow2(targets);
        }
        ushort side = option.AllTargets ? (ushort)0x3F7 : (ushort)((targets & 7) != 0 ? 7 : 0x3F0);
        return (guest is IFf7BattleGuestGroupMagic or IFf7BattleGuestCompositeActions) && (!option.SelectSingle || option.GroupUses > 0) && targets == ((option.CandidateTargets ?? option.ValidTargets) & side);
    }

    private bool StageGuestMagic(int slot, ushort targets, ushort ability, bool grouped, bool confirmed)
    {
        if (GetGuestAttack(slot) is IFf7BattleGuestGuardian guardian && guardian.IsGuardianForceAbility(ability))
        {
            if (!guardian.StartGuardianForceCharge(ability, targets, grouped))
            {
                return false;
            }
        }
        else
        {
            byte command = (byte)Ff7BattleCommand.Magic;
            Ff7BattleQueuedCommand action = new(Ff7BattleCommandQueue.ReadyPriority(command), slot, command, ability, targets, GroupTarget: grouped) { GuestAttack = true, GuestAbility = ability, GuestPresentationConfirmed = confirmed };
            state = state with { Queue = Ff7BattleCommandQueue.StageReady(state.Queue, action) };
        }
        Replace(Actor(slot) with { AwaitingTurn = false });
        return true;
    }

    private void DispatchGuestGroupMagic(Ff7BattleQueuedCommand command, IFf7BattleGuestAttack guest, Ff7BattleGuestInvocation invocation)
    {
        if (guest is not IFf7BattleGuestGroupMagic group || guest is not IFf7BattleGuestMagic magic)
        {
            throw new InvalidDataException("The queued group has no origin group action owner.");
        }
        Ff7BattleGuestCompositeAction program = new([new(magic.DescribeMagic(command.GuestAbility))]);
        DispatchGuestCompositeAction(command, guest, new GuestGroupCompositeAdapter(group, magic, program), program, invocation, groupPublication: true);
    }

    private sealed class GuestGroupCompositeAdapter(IFf7BattleGuestGroupMagic group, IFf7BattleGuestMagic magic, Ff7BattleGuestCompositeAction program) : IFf7BattleGuestCompositeActions
    {
        public Ff7BattleGuestCompositeAction DescribeCompositeAction(ushort ability) => program with { Phases = [new(magic.DescribeMagic(ability))] };

        public string? PrepareCompositeUnsupportedReason(Ff7BattleGuestCompositeAction action, IReadOnlyList<Ff7BattleGuestCompositeContact> contacts)
        {
            return group.PrepareGroupUnsupportedReason(contacts.Select(contact => contact.HitDescription).ToArray());
        }

        public void PrepareComposite(Ff7BattleGuestCompositeAction action, IReadOnlyList<Ff7BattleGuestCompositeContact> contacts)
        {
            group.PrepareGroup(contacts.Select(contact => contact.HitDescription).ToArray());
        }
    }
}
