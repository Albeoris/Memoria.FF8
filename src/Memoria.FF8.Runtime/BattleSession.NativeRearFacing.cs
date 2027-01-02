namespace Memoria.FF8.Runtime;

public sealed partial class BattleCombatant
{
    public NativeRearFacingFreeze? NativeRearFacingFreeze { get; internal set; }
}

public sealed partial class BattleSession
{
    private NativeRearFacingRule? ReadNativeRearFacingRule(BattleNativeAction action)
    {
        NativeBattleCommandVariant? setting = FindNativeCommandVariant(action.Command, action.ActionId, NativeBattleCommandVariantKind.RearFacing);
        return setting?.Matches(action) == true ? setting.RearFacing : null;
    }

    private bool CanApplyNativeRearFacing(BattleCombatant recipient, NativeRearFacingRule rule)
    {
        const int confuseResistanceIndex = 22;
        return (NativeBattleStatusBits(recipient) & NativeRearFacingRule.Status) == 0 && !rule.Resists(GetNativeStatusResistance(recipient, confuseResistanceIndex), NextRandomByte);
    }

    private static void StartNativeRearFacingFreeze(BattleCombatant recipient, NativeRearFacingRule rule)
    {
        NativeBattleAtbState gauge = recipient.NativeAtb ?? throw new NotSupportedException("A rear-facing command requires the target's native ATB gauge.");
        int remaining = checked((int)((long)gauge.Maximum * rule.FreezePercent / 100));
        recipient.NativeRearFacingFreeze = remaining == 0 ? null : new(remaining, rule.DelayReadyTurn);
    }

    private void RestoreNativeRearFacingFreeze(BattleCombatant actor, NativeRearFacingFreeze? freeze)
    {
        if (freeze is not null && (freeze.Remaining <= 0 || actor.NativeAtb is not { } gauge || definition.NativeCommandVariants?.Any(variant =>
            variant.RearFacing is { } rule && rule.DelayReadyTurn == freeze.DelayReadyTurn && (long)gauge.Maximum * rule.FreezePercent / 100 >= freeze.Remaining) != true))
        {
            throw new InvalidDataException("The retained rear-facing freeze requires its native ATB gauge and selected command rule.");
        }
        actor.NativeRearFacingFreeze = freeze;
    }

    private static int ConsumeNativeRearFacingFreeze(BattleCombatant actor, int gain)
    {
        if (actor.NativeRearFacingFreeze is not { } freeze)
        {
            return gain;
        }
        if ((NativeBattleStatusBits(actor) & NativeRearFacingRule.Status) == 0 || gain >= freeze.Remaining)
        {
            actor.NativeRearFacingFreeze = null;
            return (NativeBattleStatusBits(actor) & NativeRearFacingRule.Status) == 0 ? gain : gain - freeze.Remaining;
        }
        actor.NativeRearFacingFreeze = freeze with { Remaining = freeze.Remaining - gain };
        return 0;
    }

    private void ClearEnemyNativeRearFacingOnTurn(BattleCombatant actor)
    {
        if (actor.IsPlayer || (NativeBattleStatusBits(actor) & NativeRearFacingRule.Status) == 0 || definition.NativeCommandVariants?.Any(variant => variant.RearFacing is not null) != true)
        {
            return;
        }
        RemoveNativeStatuses(actor, 0, NativeRearFacingRule.Status);
        RefreshNativePresentationStatus(actor);
        StageExpandedHostedControl(new BattlePresentationProcess.HostedDispatchControl.StatusClear(ReadPresentationModelOwner(actor.Id), 23));
    }

    private bool IsHeldCommand(BattleAttackCommand packet)
    {
        if (packet.Ability == BattleAbility.Technique && GetActor(packet.ActorId).AirborneTicks.HasValue)
        {
            return true;
        }
        return packet is { NativePlayerReaction: null, NativeAiCallbackStage: null or 1, RosterOperation: null } && packet.ExpandedAiCallback is null or { Stage: 1 } &&
            GetActor(packet.ActorId) is { NativeRearFacingFreeze.DelayReadyTurn: true } actor && (NativeBattleStatusBits(actor) & NativeRearFacingRule.Status) != 0;
    }

    private bool SelectRunnableNativeCommand()
    {
        if (!actions.TryPeek(out BattleAttackCommand? head) || !IsHeldCommand(head))
        {
            return head is not null;
        }
        BattleAttackCommand[] queued = actions.ToArray();
        int firstRunnable = Array.FindIndex(queued, packet => !IsHeldCommand(packet));
        if (firstRunnable < 0)
        {
            return false;
        }
        // Scan past held ordinary actions. Keep skipped actions in their existing order.
        actions.Clear();
        actions.Enqueue(queued[firstRunnable]);
        for (int index = 0; index < queued.Length; index++)
        {
            if (index != firstRunnable)
            {
                actions.Enqueue(queued[index]);
            }
        }
        return true;
    }
}
