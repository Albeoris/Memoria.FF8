using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private bool TryAdvanceAutoPlayBattle(GameTime gameTime, Ff7BattleSession battle)
    {
        if (autoPlay is not { Running: true, Paused: false })
        {
            return false;
        }
        if (battle.GuestAbilityFailure is { } failure && !ReferenceEquals(failure, acknowledgedGuestAbilityFailure))
        {
            throw new NotSupportedException($"Automatic combat stopped at an unavailable guest action: {failure.Reason}");
        }
        if (battle.Outcome != Ff7BattleOutcome.Fighting)
        {
            PrepareAutoPlayCapabilities(null);
            if (!battle.ResultReady)
            {
                AdvanceBattleTime(gameTime, battle, escapeHeld: false);
                return true;
            }
            Ff7Session session = Session!;
            if (battle.Outcome == Ff7BattleOutcome.Victory)
            {
                PrepareBattleResult(session);
                if (battleResults!.MoveNext())
                {
                    UpdateAudio();
                    return true;
                }
            }
            ConfirmPresentedBattleResult(session, battle);
            return true;
        }
        if (CurrentBattleAtbMode == BattleAtbMode.TurnBased && battle.ReadyPlayer is null)
        {
            battle.AdvanceTurn();
        }
        bool escapeHeld = battle.EscapeInProgress && battle.CanAttemptEscape;
        if (!escapeHeld && battle.ReadyPlayer is int owner)
        {
            var (choice, pendingRecovery) = ReadAutoPlayBattleTurn(battle, owner);
            PrepareAutoPlayCapabilities(pendingRecovery);
            if (pendingRecovery is not null)
            {
                AdvanceBattleTime(gameTime, battle, escapeHeld: false);
                return true;
            }
            if (ShouldAutoPlayBattleRetreat(battle, choice))
            {
                escapeHeld = true;
                autoPlay.ResetIdleDeadline();
            }
            else if (choice is { } action)
            {
                selectedBattleCommand = null;
                firstBattleSelection = null;
                battleCommandPage = null;
                BattleSmartAttackPreview? preview = action.Command.Command == Ff7BattleCommand.Attack ? mixedCombat?.GuestAt(owner)?.PreviewSmartAttack(action.TargetSlot, forcePhysical: false) : null;
                ushort mask = AutoPlayBattleTargetMask(action.Command, action.TargetSlot);
                bool submitted;
                if (preview is not null)
                {
                    submitted = mixedCombat!.GuestAt(owner)!.SubmitSmartAttack(preview);
                }
                else if (battle.CanUseDoubleCommand(owner, action.Command.Command))
                {
                    Ff7BattleSelection selection = new(action.Command.Argument, mask);
                    submitted = battle.SubmitDoubleCommand(owner, action.Command.Command, selection, selection);
                }
                else
                {
                    submitted = battle.Submit(owner, action.Command.Command, action.Command.Argument, mask);
                }
                if (!submitted)
                {
                    throw new InvalidOperationException("The native battle rejected the selected automatic command.");
                }
                autoPlay.ResetIdleDeadline();
            }
        }
        else
        {
            PrepareAutoPlayCapabilities(null);
        }
        pendingLimitConfirm = battle.BeatRushSelecting || battle.CaitSlotsSelecting;
        AdvanceBattleTime(gameTime, battle, escapeHeld);
        return true;
    }

    private void PrepareAutoPlayCapabilities(CrossoverMenuInterest? interest)
    {
        mixedCombat?.SetMenuInterest(interest);
        mixedCombat?.PrepareCommandCapabilities();
    }

    internal static ((Ff7BattleCommandOption Command, int TargetSlot)? Choice, CrossoverMenuInterest? PendingRecovery) ReadAutoPlayBattleTurn(Ff7BattleSession battle, int owner)
    {
        IReadOnlyList<Ff7BattleCommandOption> commands = battle.AutoPlayCommands(owner);
        if (battle.CanUseDoubleCommand(owner, Ff7BattleCommand.Item))
        {
            commands = commands.Where(command => command.Command != Ff7BattleCommand.Item || command.Cost >= 2).ToArray();
        }
        var choice = PlanAutoPlayBattleCommand(commands, battle.Actors, (command, target) => battle.GuestAbilityTargetUnsupportedReason(owner, command.Command, command.Argument, target) is null,
            (command, target) => battle.DescribeRecovery(owner, command, target, includePendingPresentation: true),
            (command, target) => battle.DescribeRestorativeDamage(owner, command, target), RecoveryTargets);
        if (choice is { Command.Command: Ff7BattleCommand.Item or Ff7BattleCommand.Magic } recovery && recovery.TargetSlot < 3)
        {
            ushort targets = AutoPlayBattleTargetMask(recovery.Command, recovery.TargetSlot, recovery.Command.CandidateTargets ?? recovery.Command.ValidTargets);
            ushort pending = (ushort)(targets & ~recovery.Command.ValidTargets);
            if (pending != 0)
            {
                return (null, new(owner, null, GuestMenuChoice(recovery.Command), pending));
            }
        }
        return (choice, null);

        ushort RecoveryTargets(Ff7BattleCommandOption command)
        {
            ushort eligible = 0;
            ushort candidates = command.CandidateTargets ?? command.ValidTargets;
            foreach (Ff7BattleActorState actor in battle.Actors)
            {
                int slot = actor.Actor.Slot;
                if (slot < 3 && (candidates & 1 << slot) != 0 &&
                    ((command.ValidTargets & 1 << slot) != 0 ? battle.GuestAbilityTargetUnsupportedReason(owner, command.Command, command.Argument, slot) is null
                        : battle.IsGuestTargetCapabilityPending(owner, command.Command, command.Argument, slot)))
                {
                    eligible |= (ushort)(1 << slot);
                }
            }
            return eligible;
        }
    }

    internal static bool ShouldAutoPlayBattleRetreat(Ff7BattleSession battle, (Ff7BattleCommandOption Command, int TargetSlot)? choice)
    {
        bool recovery = choice is { Command.Command: Ff7BattleCommand.Item or Ff7BattleCommand.Magic } or { Command.HealingWeapon: true };
        AutoPlayBattleRecoveryTarget[] targets = battle.Actors.Where(actor => actor.Actor.Slot < 3 && !actor.RemovedFromParty).Select(actor => new AutoPlayBattleRecoveryTarget(actor.Actor.HitPoints, actor.Actor.MaxHitPoints, actor.Actor.HitPoints == 0 || (actor.Actor.Statuses & Ff7NativeBattleActionResolver.Death) != 0)).ToArray();
        return AutoPlayBattlePolicy.ShouldRetreat(battle.CanAttemptEscape, recovery, targets);
    }

    internal static (Ff7BattleCommandOption Command, int TargetSlot)? PlanAutoPlayBattleCommand(IReadOnlyList<Ff7BattleCommandOption> commands, IReadOnlyList<Ff7BattleActorState> actors, Func<Ff7BattleCommandOption, int, bool>? targetSupported = null, Func<Ff7BattleCommandOption, int, Ff7BattleRecoveryKind>? recoveryKind = null, Func<Ff7BattleCommandOption, int, Ff7BattleRestorativeBenefit>? restorativeBenefit = null, Func<Ff7BattleCommandOption, ushort>? recoveryTargets = null)
    {
        (Ff7BattleCommandOption Command, int TargetSlot)? maintenance = null;
        if (recoveryKind is not null)
        {
            List<AutoPlayBattleRecoveryOption> options = [];
            for (int commandIndex = 0; commandIndex < commands.Count; commandIndex++)
            {
                Ff7BattleCommandOption candidate = commands[commandIndex];
                if (candidate.UnsupportedReason is not null || !candidate.HealingWeapon && candidate.Command is not (Ff7BattleCommand.Item or Ff7BattleCommand.Magic))
                {
                    continue;
                }
                ushort eligible = recoveryTargets?.Invoke(candidate) ?? candidate.ValidTargets;
                for (int targetIndex = 0; targetIndex < actors.Count; targetIndex++)
                {
                    int slot = actors[targetIndex].Actor.Slot;
                    if (slot is < 0 or >= 3 || (eligible & 1 << slot) == 0)
                    {
                        continue;
                    }
                    ushort targets = AutoPlayBattleTargetMask(candidate, slot, recoveryTargets is null ? candidate.ValidTargets : candidate.CandidateTargets ?? eligible);
                    if ((targets & ~eligible) != 0 || (targets & 0x3F0) != 0 ||
                        recoveryTargets is null && targetSupported is not null && actors.Any(actor => (targets & 1 << actor.Actor.Slot) != 0 && !targetSupported(candidate, actor.Actor.Slot)))
                    {
                        continue;
                    }
                    Ff7BattleRecoveryKind kind = recoveryKind(candidate, slot);
                    if (kind != Ff7BattleRecoveryKind.None)
                    {
                        options.Add(new(commandIndex, targetIndex, kind == Ff7BattleRecoveryKind.Revive));
                    }
                }
            }
            AutoPlayBattleRecoveryTarget[] vitals = actors.Select(actor => new AutoPlayBattleRecoveryTarget(actor.Actor.HitPoints, actor.Actor.MaxHitPoints, actor.Actor.HitPoints == 0 || (actor.Actor.Statuses & Ff7NativeBattleActionResolver.Death) != 0)).ToArray();
            if (AutoPlayBattlePolicy.ChooseRecovery(vitals, options, urgentOnly: true) is { } recovery)
            {
                return (commands[recovery.CommandIndex], actors[recovery.TargetIndex].Actor.Slot);
            }
            if (AutoPlayBattlePolicy.ChooseRecovery(vitals, options) is { } routine)
            {
                maintenance = (commands[routine.CommandIndex], actors[routine.TargetIndex].Actor.Slot);
            }
        }
        if (restorativeBenefit is not null)
        {
            foreach (Ff7BattleCommandOption candidate in commands)
            {
                if (candidate.UnsupportedReason is not null || !candidate.SelectSingle || candidate.AllTargets || candidate.Command is not (Ff7BattleCommand.Item or Ff7BattleCommand.Magic))
                {
                    continue;
                }
                foreach (Ff7BattleActorState target in actors)
                {
                    int slot = target.Actor.Slot;
                    if (slot < 4 || target.Actor.HitPoints == 0 || (target.Actor.Statuses & Ff7NativeBattleActionResolver.Death) != 0 || (candidate.ValidTargets & 1 << slot) == 0 || targetSupported is not null && !targetSupported(candidate, slot))
                    {
                        continue;
                    }
                    if (restorativeBenefit(candidate, slot).GuaranteedHpDamage >= target.Actor.HitPoints)
                    {
                        return (candidate, slot);
                    }
                }
            }
        }
        if (maintenance is not null)
        {
            return maintenance;
        }
        Ff7BattleCommandOption? command = commands.FirstOrDefault(option => !option.HealingWeapon && (option.Command is Ff7BattleCommand.Attack or Ff7BattleCommand.SlashAll or Ff7BattleCommand.DoubleCut or Ff7BattleCommand.Flash or Ff7BattleCommand.FourCut) && option.UnsupportedReason is null)
            ?? commands.FirstOrDefault(option => option.Command == Ff7BattleCommand.Limit && option.UnsupportedReason is null);
        if (command is null)
        {
            if (commands.Any(option => option.HealingWeapon) && commands.FirstOrDefault(option => option.Command == Ff7BattleCommand.Defend && option.UnsupportedReason == null && option.ValidTargets != 0) is { } defend)
            {
                return (defend, System.Numerics.BitOperations.TrailingZeroCount(defend.ValidTargets));
            }
            throw new NotSupportedException("Automatic combat requires an available native attack or Limit command.");
        }
        AutoPlayBattleDecision decision = AutoPlayBattlePolicy.Choose(false, true, "Fighting", true, false,
            [new(true, true, true, false, true)],
            actors.Select(actor => new AutoPlayBattleTarget(actor.Actor.Slot >= 4, (command.ValidTargets & 1 << actor.Actor.Slot) != 0, actor.Actor.HitPoints > 0, targetSupported is not null && !targetSupported(command, actor.Actor.Slot))).ToArray());
        if (decision.Kind != AutoPlayBattleDecisionKind.Attack)
        {
            return null;
        }
        int targetSlot = actors[decision.TargetIndex].Actor.Slot;
        ushort mask = AutoPlayBattleTargetMask(command, targetSlot);
        if (targetSupported is not null && actors.Any(actor => (mask & 1 << actor.Actor.Slot) != 0 && !targetSupported(command, actor.Actor.Slot)))
        {
            throw new NotSupportedException("The native automatic command requires an unavailable group target bridge.");
        }
        return (command, targetSlot);
    }

    internal static ushort AutoPlayBattleTargetMask(Ff7BattleCommandOption command, int targetSlot)
    {
        return AutoPlayBattleTargetMask(command, targetSlot, command.ValidTargets);
    }

    private static ushort AutoPlayBattleTargetMask(Ff7BattleCommandOption command, int targetSlot, ushort candidates)
    {
        return command.SelectSingle ? checked((ushort)(1 << targetSlot)) : (ushort)(candidates & (command.AllTargets ? ushort.MaxValue : targetSlot < 3 ? 15 : 0x3F0));
    }
}
