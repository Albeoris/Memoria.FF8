using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record BattleStrategicPhoenixWipe(long Frame, long? Callback, int PartySlots, int LegalDamageTargets, bool? EligibleEnemy, bool ResurrectionSealed, string? Decision, bool Recovered);

public sealed record BattleStrategicPhoenixProgress(int? Encounter, int FullKnockouts, int Invocations, int Rebirths, BattleStrategicPhoenixWipe Last, ImmutableArray<BattleStrategicPhoenixWipe> Previous);

public sealed partial class BattleSession
{
    public BattleStrategicPhoenixProgress? StrategicPhoenixProgress { get; private set; }
    private bool strategicPhoenixWipeOpen;

    private void ObserveStrategicPhoenixWipe()
    {
        if (!definition.StrategicPhoenixRecovery)
        {
            return;
        }
        bool fullKnockout = true;
        int slots = 0;
        foreach (BattleCombatant actor in allies)
        {
            if (actor.IsActive && actor.Slot.HasValue)
            {
                slots++;
                fullKnockout &= actor.CurrentHp == 0 && (NativeSavedStatusBits(actor) & 1) != 0;
            }
        }
        if (slots != 0 && fullKnockout)
        {
            if (!strategicPhoenixWipeOpen)
            {
                strategicPhoenixWipeOpen = true;
                bool sealedRevival = (definition.NativeFieldBattleRules.GetValueOrDefault() & (byte)NativeCommandSeal.Resurrection) != 0;
                BattleStrategicPhoenixWipe wipe = new(Frame, NativeHostCallbacks, slots, ExpandedAutomaticGuardianTargets().Length, null, sealedRevival, null, false);
                BattleStrategicPhoenixProgress? history = StrategicPhoenixProgress;
                ImmutableArray<BattleStrategicPhoenixWipe> previous = history is null ? [] : [.. history.Previous.TakeLast(3), history.Last];
                StrategicPhoenixProgress = new(EncounterId, (history?.FullKnockouts ?? 0) + 1, history?.Invocations ?? 0, history?.Rebirths ?? 0, wipe, previous);
            }
        }
        else if (strategicPhoenixWipeOpen && StrategicPhoenixProgress is { } progress)
        {
            strategicPhoenixWipeOpen = false;
            bool recovered = allies.Any(actor => actor.IsActive && actor.Slot.HasValue && actor.CurrentHp > 0 && IsNativeBattleCapable(actor));
            StrategicPhoenixProgress = progress with { Rebirths = progress.Rebirths + (recovered && IsQueuedStrategicPhoenixDecision(progress.Last.Decision) ? 1 : 0), Last = progress.Last with { Recovered = recovered } };
        }
    }

    private static bool IsExpandedAutomaticGuardian(BattleNativeAction? action, BattleNativePlayerReaction? reaction)
    {
        return reaction == BattleNativePlayerReaction.AutomaticGuardian && IsExpandedAutomaticGuardianAction(action);
    }

    private static bool IsExpandedAutomaticGuardianAction(BattleNativeAction? action)
    {
        return action is { Command: 245, KernelSection: 9, ActionId: 0 or 1 or 7 or 8 or 9 or 10, AttackType: 11 or 35, HitCount: 1, TargetFlags: byte flags } &&
            (flags & 0x72) == 0x40;
    }

    private bool PhoenixRecoveryUnlocked()
    {
        const byte phoenixUnlocked = 4;
        return (definition.NativeSavedBattleFlagsKnownMask & phoenixUnlocked) != 0 && (CurrentNativeSavedBattleFlags() & phoenixUnlocked) != 0;
    }

    private bool TryQueueExpandedPhoenixRecovery()
    {
        if (LimitedGuardian(GuardianAutoSummon.Phoenix) is int phoenix && (HasUsedGuardianForceSummon(phoenix) || IsLimitedGuardianReserved(phoenix)))
        {
            return false;
        }
        bool enabled = AllowsAutomaticSummon(GuardianAutoSummon.Phoenix);
        bool unowned = definition.MagicVitals?.GetAutomaticGuardianId(GuardianAutoSummon.Phoenix) is int id && guardianForces.GetValueOrDefault(id)?.Acquired != true;
        if ((enabled || unowned) && TryQueueGuaranteedPhoenixRecovery())
        {
            return true;
        }
        if (!enabled)
        {
            return false;
        }
        // 486450 reaches 483270 after the death callbacks, with a KO party row and a capable enemy.
        // NG-005: Original483270 excludes encounter317.
        if (!NativeBattleSupportPolicy.RollPhoenix(PhoenixRecoveryUnlocked(), definition.EncounterId == 317, IsGuardianSummonOccupied,
            allies.Any(actor => actor.IsActive && actor.Slot.HasValue && (NativeSavedStatusBits(actor) & 5) == 1),
            ExpandedAutomaticGuardianTargets().Any(IsNativeBattleCapable), NextRandomByte))
        {
            return false;
        }
        QueueExpandedAutomaticGuardian(1);
        return true;
    }

    private bool TryQueueGuaranteedPhoenixRecovery()
    {
        if (!IsRecoverablePhoenixWipe())
        {
            RecordStrategicPhoenixDecision("IneligibleParty", false);
            return false;
        }
        bool eligibleEnemy = ExpandedAutomaticGuardianTargets().Any(IsNativeBattleCapable);
        if (!IsGuardianSummonOccupied)
        {
            if (eligibleEnemy)
            {
                QueueExpandedAutomaticGuardian(1, strategicPhoenix: true);
                RecordStrategicPhoenixDecision("Queued", true);
            }
            else
            {
                QueuePhoenixRevivalWithoutOffensiveTarget();
                RecordStrategicPhoenixDecision("QueuedRevivalOnly", false);
            }
        }
        else
        {
            RecordStrategicPhoenixDecision("SummonOccupied", eligibleEnemy);
        }
        return true;
    }

    private void RecordStrategicPhoenixDecision(string decision, bool eligibleEnemy)
    {
        if (!strategicPhoenixWipeOpen || StrategicPhoenixProgress is not { } progress || progress.Last.Decision == decision && !IsQueuedStrategicPhoenixDecision(decision))
        {
            return;
        }
        StrategicPhoenixProgress = progress with
        {
            Invocations = progress.Invocations + (IsQueuedStrategicPhoenixDecision(decision) ? 1 : 0),
            Last = progress.Last with { Decision = decision, EligibleEnemy = decision == "IneligibleParty" ? null : eligibleEnemy }
        };
    }

    private static bool IsQueuedStrategicPhoenixDecision(string? decision) => decision is "Queued" or "QueuedRevivalOnly";

    private static bool HasNativePhoenixRevival(ImmutableArray<ExpandedBattleContact> contacts)
    {
        return contacts.Any(contact => contact.Contact.PresentedAmount > 0 && (contact.Contact.HitFlags & 5) == 1 && (contact.Contact.SavedStatuses4 & 1) == 0);
    }

    private bool IsRecoverablePhoenixWipe()
    {
        if (!definition.GuaranteesPhoenixRecovery)
        {
            return false;
        }
        BattleCombatant[] party = allies.Where(actor => actor.IsActive && actor.Slot.HasValue).ToArray();
        return party.Length != 0 && party.All(actor => actor.CurrentHp == 0 && (NativeSavedStatusBits(actor) & 5) == 1);
    }

    private void QueuePhoenixRevivalWithoutOffensiveTarget()
    {
        // Effect 140 requires an offensive recipient to place its animation. Its native
        // 484050 ally branch has its own KO set and does not require that damage header.
        BattleCombatant actor = NativeSupportActor();
        BattleNativeAction revival = NativePhoenixRevivalAction();
        actions.Enqueue(new(actor.Id, actor.Id, SelectPhoenixRevivalTargets(), BattleAbility.EnemyAbility, revival.ActionId)
        {
            NativePlayerReaction = BattleNativePlayerReaction.PhoenixRevival,
            NativeQueuedCommand = revival.Command,
            NativeAction = revival
        });
        actor.IsBusy = true;
        Log("Queued", actor.Id, actor.Id, revival.ActionId, $"{actor.Name}: Rebirth Flame queued.");
    }

    private void AwardPhoenixRecoveryGrowth()
    {
        foreach (BattleCombatant actor in allies.Where(actor => actor.IsActive && actor.Slot.HasValue))
        {
            BattleNativeCharacterGrowth growth = actor.NativeGrowth ?? throw new InvalidDataException("Guaranteed Phoenix recovery requires saved character growth for every party member.");
            actor.NativeGrowth = growth.Add("phoenix-recovery", 1, [1, 1, 1, 1, 1, 1], definition.Tuning.LevelBasedStatBonuses);
        }
    }

    private BattleCombatant[] ExpandedAutomaticGuardianTargets()
    {
        return enemies.Where(actor => actor.IsActive && actor.IsAlive && !actor.Untargetable).ToArray();
    }

    private void QueueExpandedAutomaticGuardian(byte id, bool strategicPhoenix = false)
    {
        BattleNativeAction action = FindInstalledNativeAction(245, id);
        if (!IsExpandedAutomaticGuardianAction(action))
        {
            throw new NotSupportedException("The automatic guardian lacks an expanded contact contract.");
        }
        BattleCombatant[] targets = ExpandedAutomaticGuardianTargets();
        if (targets.Length == 0)
        {
            return;
        }
        BattleCombatant actor = NativeSupportActor();
        BattleTargetRequest request = new(new BattleTargetSelection.SideGroup(BattleTargetSide.Enemies), BattleTargetEligibility.Living, false, BattleTargetReplacement.None);
        actions.Enqueue(new(actor.Id, targets[0].Id, request, BattleAbility.EnemyAbility, id)
        {
            StrategicPhoenix = strategicPhoenix,
            NativePlayerReaction = BattleNativePlayerReaction.AutomaticGuardian,
            NativeQueuedCommand = 245,
            NativeAction = action,
            NativeSequence = NativeBattleActionGraphics.ResolvePlayerSequence(245, 0, id, definition.NativeCommandSequences)
        });
        actor.IsBusy = true;
        Log("Queued", actor.Id, targets[0].Id, id, $"{actor.Name}: {action.Name} queued.");
    }
}
