using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF8.Runtime;

public sealed record BattleStrategicAutoPlayProgress(int? Encounter, int Enemies, int Scanned, int EligibleUnscanned, int DrawEntries, int Stocked, int EligibleUnstocked, int MagicCommandOwners = 0, int DrawCommandOwners = 0)
{
    public int DrawStockCapped { get; init; }
    public int DrawNoSuccessfulRoll { get; init; }
    public int? EncounteredScanTypes { get; init; }
    public int? AlreadyKnownScanTypes { get; init; }
    public int? NewlyScannedTypes { get; init; }
    public int? UncoveredScanTypes { get; init; }
}
public readonly record struct BattleStrategicScanProgress(byte? PrimaryPhase, ushort? PrimaryRemaining, byte? ViewerPhase, ushort? ViewerRemaining, ushort? KnownTargetPage, ushort? KnownTargetRemaining);
public readonly record struct BattleStrategicHostedProgress(int? AiStage, uint Handler, int NextOperation, int? CurrentOperation, bool LogicallyComplete, long? CompletionToken, int ContactOccurrences, int RoutedContacts, ushort? SelectedAction, ushort? SelectedEffect);

internal readonly record struct BattleStrategicActionUse(string ActorId, BattleAbility Ability, int ActionId);

public sealed partial class BattleSession
{
    private readonly HashSet<string> strategicAutoPlayEnemies = new(StringComparer.Ordinal);
    private readonly HashSet<int> strategicAutoPlayEnemyTypes = [];
    private readonly HashSet<int> strategicAutoPlayScannable = [];
    private readonly HashSet<(string Enemy, int Spell)> strategicAutoPlayDrawEntries = [];
    private readonly HashSet<(string Enemy, int Spell)> strategicAutoPlayDrawable = [];
    private readonly HashSet<(string Enemy, int Spell)> strategicAutoPlayGathered = [];
    private readonly HashSet<(string Enemy, int Spell)> strategicAutoPlayStocked = [];
    private readonly HashSet<(string Enemy, int Spell)> strategicAutoPlayStockCapped = [];
    private readonly HashSet<(string Enemy, int Spell)> strategicAutoPlayDrawResisted = [];
    private readonly HashSet<int> strategicAutoPlayCompletedUses = [];
    private readonly HashSet<string> strategicAutoPlayMagicOwners = new(StringComparer.Ordinal);
    private readonly HashSet<string> strategicAutoPlayDrawOwners = new(StringComparer.Ordinal);
    private ImmutableHashSet<BattleStrategicActionUse>? strategicActionUses;
    private ImmutableHashSet<string>? strategicSelfBerserk;
    private bool strategicAutoPlayPrioritizeSurvival;

    public static int StrategicAutoPlayActionKey(BattleAbility ability, int action) => ((int)ability << 24) | action;

    public IReadOnlySet<int> StrategicAutoPlayCompletedUses => strategicAutoPlayCompletedUses;
    public ushort? StrategicAutoPlayQuezacotlPhase => Presentation?.Graphics?.OriginalEffect is { Quezacotl: not null } effect &&
        effect.Pools.FirstOrDefault(pool => pool.DescriptorAddress == 0x2521738) is { Head: int index } child
        ? child.Slots[index].ReadWord(12)
        : null;

    public ushort? StrategicAutoPlayPhoenixAge => Presentation?.Graphics?.OriginalEffect is { Binding.Entry: NativeBattleEffect140Profile.Entry } effect &&
        effect.Pools.FirstOrDefault(pool => pool.DescriptorAddress == 0x2517AD8) is { Head: int index } main
        ? main.Slots[index].ReadWord(0xC)
        : null;

    public BattleStrategicHostedProgress? ReadStrategicAutoPlayHostedProgress()
    {
        if (expandedHostedEvent is not { } hosted)
        {
            return null;
        }
        BattleNativeAction? selected = CurrentExpandedHostedInvocation?.Command.NativeAction;
        return new(hosted.Command.ExpandedAiCallback?.Stage, hosted.Callback, expandedOperationCursor.Next, expandedOperationCursor.Current, hosted.LogicallyComplete, hosted.CompletionToken,
            expandedInvocationProgress?.Occurrences.Count ?? 0, expandedInvocationProgress?.PresentedRoutedContacts ?? 0, selected?.ActionId, selected?.MagicId);
    }

    public BattleStrategicScanProgress? ReadStrategicAutoPlayScanProgress()
    {
        if (Presentation?.Graphics?.OriginalEffect is not { RequestedEffect: 40, Binding.Entry: 0x84D030 } effect)
        {
            return null;
        }
        byte? primaryPhase = null;
        ushort? primaryRemaining = null;
        byte? viewerPhase = null;
        ushort? viewerRemaining = null;
        ushort? knownTargetPage = null;
        ushort? knownTargetRemaining = null;
        foreach (NativeBattleEffectTaskPool pool in effect.Pools)
        {
            foreach (NativeBattleModulePoolTask task in pool.Slots)
            {
                if ((task.Flags & 1) == 0)
                {
                    continue;
                }
                if (task.Callback == 0x84D4B0)
                {
                    primaryPhase = task.ReadByte(0x29);
                    primaryRemaining = primaryPhase is 1 or 2 or 3 or 5 ? task.ReadWord(0x66) : null;
                }
                else if (task.Callback == 0x850B40)
                {
                    primaryPhase = task.ReadByte(0x29);
                    primaryRemaining = primaryPhase is 1 or 2 ? task.ReadWord(0x66) : null;
                }
                else if (task.Callback == 0x84F860)
                {
                    viewerPhase = task.ReadByte(0x29);
                    viewerRemaining = viewerPhase == 3 ? task.ReadWord(0x66) : null;
                }
                else if (task.Callback == 0x850FD0 && task.ReadByte(0x29) == 2)
                {
                    knownTargetPage = task.ReadWord(0x6C);
                    knownTargetRemaining = task.ReadWord(0x66);
                }
            }
        }
        return new(primaryPhase, primaryRemaining, viewerPhase, viewerRemaining, knownTargetPage, knownTargetRemaining);
    }

    public BattleStrategicAutoPlayProgress ReadStrategicAutoPlayProgress()
    {
        int previouslyKnown = strategicAutoPlayEnemyTypes.Count(model => definition.NativeScannedModels?.Contains(model) == true);
        int known = strategicAutoPlayEnemyTypes.Count(IsStrategicScanTypeKnown);
        int missing = strategicAutoPlayDrawable.Count(entry => entry.Spell >= 64
            ? guardianForces.GetValueOrDefault(entry.Spell - 64)?.Acquired != true
            : !strategicAutoPlayGathered.Contains(entry));
        return new(EncounterId, strategicAutoPlayEnemies.Count, known - previouslyKnown, strategicAutoPlayScannable.Count(model => !IsStrategicScanTypeKnown(model)),
            strategicAutoPlayDrawEntries.Count, strategicAutoPlayStocked.Count, missing, strategicAutoPlayMagicOwners.Count, strategicAutoPlayDrawOwners.Count)
        {
            DrawStockCapped = strategicAutoPlayStockCapped.Count,
            DrawNoSuccessfulRoll = strategicAutoPlayDrawResisted.Count(entry => !strategicAutoPlayDrawable.Contains(entry) && !strategicAutoPlayGathered.Contains(entry) && !strategicAutoPlayStockCapped.Contains(entry)),
            EncounteredScanTypes = strategicAutoPlayEnemyTypes.Count,
            AlreadyKnownScanTypes = previouslyKnown,
            NewlyScannedTypes = known - previouslyKnown,
            UncoveredScanTypes = strategicAutoPlayEnemyTypes.Count - known
        };
    }

    private void ObserveStrategicAutoPlayCompletion(BattleActionPresentation action)
    {
        if (strategicActionUses is null || action.NativePlayerReaction is not null || !GetActor(action.ActorId).IsPlayer)
        {
            return;
        }
        if (action is { Ability: BattleAbility.Draw, DrawCast: false, NativeDraw: { Failed: false } draw })
        {
            if (draw.Added > 0 || action.ActionId >= 64)
            {
                (string Enemy, int Spell) entry = (action.TargetId, action.ActionId);
                strategicAutoPlayStocked.Add(entry);
                strategicAutoPlayStockCapped.Remove(entry);
            }
            if ((definition.DrawOncePerSpell || strategicAutoPlayPrioritizeSurvival) && draw.Added > 0)
            {
                strategicAutoPlayGathered.Add((action.TargetId, action.ActionId));
            }
        }
        if (action.Ability is BattleAbility.Magic or BattleAbility.Item or BattleAbility.GuardianForce or BattleAbility.NativeCommand or BattleAbility.LimitBreak ||
            action is { Ability: BattleAbility.Draw, DrawCast: true, NativeDraw.Failed: false })
        {
            strategicAutoPlayCompletedUses.Add(StrategicAutoPlayActionKey(action.Ability, action.ActionId));
        }
    }

    private static BattleStrategicActionUse? StrategicUse(string actorId, BattleAbility ability, int actionId, bool drawCast, BattleNativePlayerReaction? reaction = null)
    {
        if (reaction is not (null or BattleNativePlayerReaction.AutoPotion))
        {
            return null;
        }
        return ability switch
        {
            BattleAbility.Magic or BattleAbility.Item or BattleAbility.GuardianForce => new(actorId, ability, actionId),
            BattleAbility.Draw when drawCast => new(actorId, BattleAbility.Magic, actionId),
            BattleAbility.LimitBreak when actionId >> 16 == 16 => new(actorId, BattleAbility.Magic, (ushort)actionId),
            BattleAbility.LimitBreak when actionId >> 16 == 14 => new(actorId, BattleAbility.Item, (ushort)actionId + 101),
            _ => null
        };
    }

    private void RecordStrategicActionUse(BattleActionPresentation action)
    {
        if (!action.StrategicEmergencyCure && action.NativeLimitCallback is null && GetActor(action.ActorId).IsPlayer &&
            action is not { Ability: BattleAbility.Draw, NativeDraw.Failed: true } &&
            StrategicUse(action.ActorId, action.Ability, action.ActionId, action.DrawCast, action.NativePlayerReaction) is { } use)
        {
            RecordStrategicActionUse(use);
        }
    }

    private void RecordStrategicActionUse(BattleStrategicActionUse use)
    {
        strategicActionUses = strategicActionUses?.Add(use);
    }

    internal bool CanUseStrategicResource(string actorId, BattleAbility ability, int actionId)
    {
        if (StrategicUse(actorId, ability, actionId, drawCast: false) is not { } use)
        {
            return true;
        }
        return strategicActionUses?.Contains(use) != true && !IsStrategicUsePending(use);
    }

    private bool IsStrategicUsePending(BattleStrategicActionUse use)
    {
        return ActiveAction is { } active && StrategicUse(active.ActorId, active.Ability, active.ActionId, active.DrawCast, active.NativePlayerReaction) == use ||
            actions.Any(action => StrategicUse(action.ActorId, action.Ability, action.ActionId, action.DrawCast, action.NativePlayerReaction) == use) ||
            guardianForceCasts.TryGetValue(use.ActorId, out BattleGuardianForceCast? cast) && StrategicUse(use.ActorId, cast.Command.Ability, cast.Command.ActionId, cast.Command.DrawCast, cast.Command.NativePlayerReaction) == use;
    }

    public bool HasStrategicCompoundDisableThreat()
    {
        const uint savedDisables = (1u << (int)NativeStatusId.Petrify) | (1u << (int)NativeStatusId.Silence) | (1u << (int)NativeStatusId.Berserk);
        const uint battleDisables = (1u << ((int)NativeStatusId.Sleep - 16)) | (1u << ((int)NativeStatusId.Stop - 16)) | (1u << ((int)NativeStatusId.Confuse - 16));
        return enemies.Where(actor => actor.IsActive && actor.IsAlive && !actor.IsEjected && !actor.Untargetable)
            .Select(actor => actor.NativeAi).OfType<NativeBattleAiDefinition>()
            .Any(ai => ai.Abilities.Skip(16 * ai.LevelBand).Take(16).Any(attack => attack.StatusAttack > 0 &&
                System.Numerics.BitOperations.PopCount((uint)attack.Statuses0 & savedDisables) +
                System.Numerics.BitOperations.PopCount(attack.Statuses1 & battleDisables) > 1));
    }

    public BattleInput PlanStrategicAutoPlayInput(IReadOnlySet<int>? usedActions, bool followScriptedWithdrawal = false, bool allowSoloPetrifyWithdrawal = false, bool allowGroupEmergencyWithdrawal = false, bool preferOptionalWithdrawal = false, bool preferElementalSequence = false, bool deferOrdinaryStock = false, IReadOnlySet<int>? protectGuardianForces = null, bool preferFinaleSupport = false, int preferredMugItem = 0, bool preserveHealthJunctions = false)
    {
        strategicActionUses ??= ImmutableHashSet<BattleStrategicActionUse>.Empty;
        if (CanReturnToField)
        {
            return new(BattleInputKind.Return);
        }
        if (Outcome != BattleOutcome.Active || !NativeEntryReady || Presentation?.UiState.Paused != false)
        {
            return new(BattleInputKind.Tick);
        }
        BattleCombatant? protectedEnemy = ReadStrategicProtectedEnemy();
        BattleCombatant[] livingEnemies = enemies.Where(enemy => enemy.IsActive && enemy.IsAlive && enemy != protectedEnemy).ToArray();
        bool lethalPressure = IsStrategicStockUnderLethalPressure(livingEnemies) || protectedEnemy is not null && protectedEnemy.CurrentHp * 2L < protectedEnemy.MaximumHp;
        if (!strategicAutoPlayPrioritizeSurvival && (lethalPressure || allies.Any(actor => actor.IsActive && ((NativeSavedStatusBits(actor) & 5) != 0 || (NativeBattleStatusBits(actor) & 0x11400) != 0)) ||
            IsSoloFighterTakingHostileDamage()))
        {
            // Preserve first discoveries and GF acquisition without spending more turns on covered stock.
            strategicAutoPlayPrioritizeSurvival = true;
            foreach (BattleOriginalStockDrawOperation operation in originalStockDrawOperations)
            {
                if (operation.Result is { Failed: false, Added: > 0 } result)
                {
                    strategicAutoPlayStocked.Add((operation.SourceId, result.Selection));
                }
            }
            strategicAutoPlayGathered.UnionWith(strategicAutoPlayStocked);
        }
        foreach (BattleCombatant enemy in livingEnemies)
        {
            strategicAutoPlayEnemies.Add(enemy.Id);
            if (enemy.ModelId >= 0)
            {
                strategicAutoPlayEnemyTypes.Add(enemy.ModelId);
            }
            strategicAutoPlayDrawEntries.UnionWith(enemy.NativeDrawSlots.Where(slot => slot.Id > 0).Select(slot => (enemy.Id, (int)slot.Id)));
        }
        strategicAutoPlayMagicOwners.UnionWith(allies.Where(actor => actor.IsActive && actor.Abilities.Contains(BattleAbility.Magic) && !IsPlayerCommandSealed(actor, 2)).Select(actor => actor.Id));
        strategicAutoPlayDrawOwners.UnionWith(allies.Where(actor => actor.IsActive && actor.Abilities.Contains(BattleAbility.Draw) && !IsPlayerCommandSealed(actor, 6)).Select(actor => actor.Id));
        BattleCombatant[] targets = livingEnemies.Where(enemy => !enemy.Untargetable).ToArray();
        BattleCombatant[] available = allies.Where(actor => actor.IsActive && actor.CanAct && !actor.Suspended && !RequiresNativeCompelledCommand(actor) && GetGuardianForm(actor.Id) is null).ToArray();
        BattleCombatant[] ready = ReadyPlayerCommandOrder.Where(actor => GetGuardianForm(actor.Id) is null).ToArray();
        bool allyBusy = allies.Any(actor => actor.IsBusy);
        HashSet<string> protectedTargets = new(StringComparer.Ordinal);
        List<(string Enemy, int Spell)> cappedDraws = [];
        BattleInput? draw = ObserveStrategicDrawOptions(targets, available, ready, cappedDraws, protectedTargets, allyBusy, allowOrdinaryStock: !lethalPressure && !deferOrdinaryStock, out bool waitingToDraw);
        BattleInput? scan = ObserveStrategicScanOptions(targets, available, ready, protectedTargets, out bool waitingToScan);
        if (CanQueueNativeScanInput)
        {
            return new(BattleInputKind.ScanInput) { ScanButton = BattleScanButton.Confirm };
        }
        if (NativeRenzokukenTriggerWindowOpen)
        {
            TriggerNativeRenzokuken();
            return new(BattleInputKind.Tick);
        }
        if (GunbladeTriggerWindowOpen)
        {
            return new(BattleInputKind.GunbladeTrigger);
        }
        if (NativeGuardianBoost is { Enabled: true, Phase: 4, Window: 1, PendingPress: false, Remaining: > 30 } &&
            Presentation?.PendingGuardianBoost is null)
        {
            return new(BattleInputKind.GuardianBoost);
        }
        foreach ((string actorId, BattleNativeShotState shot) in nativeShotProcesses)
        {
            if (shot is { Phase: BattleNativeShotPhase.Ready, RemainingTimer: > 0, RemainingAmmo: > 0, FireRequested: false })
            {
                if (strategicActionUses.Contains(new(actorId, BattleAbility.Item, shot.ActionId + 101)))
                {
                    EndNativeShot(actorId);
                    return new(BattleInputKind.Tick);
                }
                return new(BattleInputKind.ShotTrigger, ActorId: actorId);
            }
        }
        DriveStrategicDuel(protectedEnemy);
        if (followScriptedWithdrawal && TryFollowStrategicWithdrawal(waitingToScan || waitingToDraw))
        {
            return new(BattleInputKind.Tick);
        }

        bool allowEmergencyWithdrawal = allowSoloPetrifyWithdrawal || allowGroupEmergencyWithdrawal;
        if (PlanStrategicEmergencyCure(ready, targets, out uint pendingCures, protectedEnemy: protectedEnemy) is { } emergency)
        {
            if (allowEmergencyWithdrawal && nativeEscape.Held)
            {
                PublishNativeEscapeButtons(0);
            }
            return emergency;
        }
        if (preferOptionalWithdrawal && pendingCures == 0 && !EscapeDisabled && HasEscapeParticipant && PendingSlotsDeal is null && !ExpandedTimedLimitOwnsInput)
        {
            PublishNativeEscapeButtons(3);
            return new(BattleInputKind.Tick);
        }
        if (allowEmergencyWithdrawal && !followScriptedWithdrawal && TryWithdrawFromStrategicEmergency(available, targets, pendingCures, allowSoloPetrifyWithdrawal, allowGroupEmergencyWithdrawal))
        {
            return new(BattleInputKind.Tick);
        }

        if (targets.Length == 0 || ready.Length == 0 || PendingSlotsDeal is not null)
        {
            return WaitForStrategicTurn();
        }

        List<(BattleInput Input, double Score)> options = [];
        foreach (BattleCombatant actor in ready)
        {
            AddStrategicOptions(actor, targets, usedActions, options, urgentOnly: true, protectedEnemy, preserveHealthJunctions: preserveHealthJunctions);
            AddStrategicRecoveryDrawOptions(actor, targets, options, protectedEnemy);
        }
        if (BestStrategicOption(options) is { } urgent)
        {
            return urgent;
        }
        if (PlanStrategicRedGiantMeltdown(ready, targets) is { } meltdown)
        {
            return meltdown;
        }
        if (preferredMugItem > 0 &&
            ready.FirstOrDefault(actor => PhysicalCommand(actor) == 12 && CanUseStrategicCommand(actor, BattleAbility.Attack, 12)) is { } mugger &&
            targets.FirstOrDefault(target => HasMugItem(target) && target.NativeMug is { } mug &&
                Enumerable.Range(0, 4).Any(slot => mug.Item(target.Level, slot) is { Count: > 0 } candidate && candidate.Id == preferredMugItem)) is { } source)
        {
            return StrategicAction(mugger, source, BattleAbility.Attack);
        }
        if (lethalPressure && PlanStrategicProtect(ready, livingEnemies) is { } protect)
        {
            return protect;
        }
        if (preferFinaleSupport && PlanStrategicFinaleSupport(ready, livingEnemies) is { } preparation)
        {
            return preparation;
        }
        if (protectedEnemy is not null && PlanStrategicSurvivorShell(ready, livingEnemies, protectedEnemy) is { } shell)
        {
            return shell;
        }
        if (protectedEnemy is not null && PlanStrategicProtectedPartyHaste(ready, protectedEnemy) is { } haste)
        {
            return haste;
        }

        if (scan is not null)
        {
            return scan;
        }
        strategicAutoPlayGathered.UnionWith(cappedDraws);
        if (draw is not null)
        {
            return draw;
        }
        if (waitingToScan || waitingToDraw)
        {
            BattleCombatant[] covered = targets.Where(target => !protectedTargets.Contains(target.Id)).ToArray();
            foreach (BattleCombatant actor in ready)
            {
                // Ally-side support and exact physical targets cannot consume an unfinished enemy's opportunity.
                AddStrategicOptions(actor, [], usedActions, options, urgentOnly: false, protectedEnemy, protectGuardianForces, preserveHealthJunctions);
                if (protectedEnemy is null || !allyBusy)
                {
                    AddStrategicAttackOptions(actor, covered, options);
                }
            }
            return BestStrategicOption(options) ?? WaitForStrategicTurn();
        }
        if (allyBusy)
        {
            return WaitForStrategicTurn();
        }

        foreach (BattleCombatant actor in ready)
        {
            AddStrategicOptions(actor, targets, usedActions, options, urgentOnly: false, protectedEnemy, protectGuardianForces, preserveHealthJunctions);
            AddStrategicDrawCastOptions(actor, targets, usedActions, options, protectedEnemy);
            AddStrategicLimitOptions(actor, targets, usedActions, options, protectedEnemy);
        }
        BattleInput selected = BestStrategicOption(options) ?? WaitForStrategicTurn();
        if (!preferElementalSequence || selected is not { Kind: BattleInputKind.Action, Ability: BattleAbility.Attack } || targets is not [BattleCombatant target])
        {
            return selected;
        }
        if (actions.Count != 0 || ActiveAction is not null)
        {
            return new(BattleInputKind.Tick);
        }
        BattleCombatant[] exploiting = available.Where(actor => actor.ElementAttack != 0 &&
            target.ElementDefenseAt(System.Numerics.BitOperations.TrailingZeroCount((uint)actor.ElementAttack)) < 800 &&
            CanUseStrategicCommand(actor, BattleAbility.Attack, PhysicalCommand(actor))).ToArray();
        if (exploiting.Where(actor => actor.IsReady).OrderByDescending(actor => actor.Attack * actor.ElementAttackPercent).FirstOrDefault() is { } attacker)
        {
            return selected with { ActorId = attacker.Id };
        }
        return exploiting.Length > 0 && CanAdvanceTurnBasedTime ? new(BattleInputKind.AdvanceTurn) : selected;
    }

    internal bool TryFollowStrategicWithdrawal(bool gatheringPending)
    {
        bool nativeWindow = (EscapeFlags & 1) != 0 && nativeScriptState.EscapeDisabled == false;
        if ((nativeWindow || nativeEscape.Requested) && (nativeEscape.Held || !gatheringPending) &&
            HasEscapeParticipant && PendingSlotsDeal is null && !ExpandedTimedLimitOwnsInput)
        {
            PublishNativeEscapeButtons(3);
            return true;
        }
        if (nativeEscape.Held)
        {
            PublishNativeEscapeButtons(0);
        }
        return false;
    }

    private bool IsStrategicScanTypeKnown(int model) => nativeScannedModels?.Contains(model) == true;

    private bool IsStrategicStockUnderLethalPressure(BattleCombatant[] livingEnemies)
    {
        // A living attacker has already shown what an ordinary hostile turn can cost.
        // With multiple enemies still acting, budget for another such contact before recovery.
        int hits = Math.Min(livingEnemies.Length, 2);
        if (hits == 0)
        {
            return false;
        }
        foreach (BattleCombatant ally in allies)
        {
            if (ally.IsActive && ally.IsAlive && ally.CurrentHp < ally.MaximumHp &&
                FindLatestStrategicHostileDamage(ally, livingEnemies) is { } damage && ally.CurrentHp <= (long)damage.Amount * hits)
            {
                return true;
            }
        }
        return false;
    }

    private BattleEvent? FindLatestStrategicHostileDamage(BattleCombatant ally, BattleCombatant[] livingEnemies)
    {
        for (int index = events.Count - 1; index >= 0; index--)
        {
            BattleEvent entry = events[index];
            if (entry.Kind != "Damage" || entry.Amount <= 0 || entry.TargetId != ally.Id)
            {
                continue;
            }
            foreach (BattleCombatant enemy in livingEnemies)
            {
                if (enemy.Id == entry.ActorId)
                {
                    return entry;
                }
            }
        }
        return null;
    }

    private BattleInput? PlanStrategicProtect(BattleCombatant[] ready, BattleCombatant[] livingEnemies)
    {
        const uint protect = 0x20;
        int hits = Math.Min(livingEnemies.Length, 2);
        BattleActionDefinition? spell = definition.ActionDefinitions.FirstOrDefault(action => action is { Available: true, Ability: BattleAbility.Magic, Allies: true, NativeAction: { AttackType: 2, Power: 0, AppliedBattleStatuses: protect } } && SupportsExpandedAction(action));
        if (spell is null)
        {
            return null;
        }

        BattleNativeAction native = spell.NativeAction!;
        foreach (BattleCombatant ally in allies.Where(ally => ally.IsActive && ally.IsAlive && (NativeBattleStatusBits(ally) & protect) == 0))
        {
            // Older damage receipts lack the native formula classification and cannot justify an urgent cast.
            if (FindLatestStrategicHostileDamage(ally, livingEnemies) is not { ProtectMitigatesDamage: true } damage ||
                ally.CurrentHp > (long)damage.Amount * hits || ally.CurrentHp <= (long)(damage.Amount / 2) * hits || HasPendingStrategicProtect(ally) ||
                NativeMagicContactBlocked(native, NativeSavedStatusBits(ally), NativeBattleStatusBits(ally)) || NativeActionReflects(ally, native))
            {
                continue;
            }
            foreach (BattleCombatant actor in ready)
            {
                if (CanUseStrategicCommand(actor, BattleAbility.Magic, 2) && CanUseStrategicResource(actor.Id, BattleAbility.Magic, spell.Id) && GetAvailableMagicCasts(actor.Id, spell.Id) > 0 &&
                    IsValidSelectedActionTarget(actor, spell, ally) && NativeStatusChanceSucceeds(ally, (int)NativeStatusId.Protect - 8, actor.Magic, EffectiveStat(ally, BattleStatId.Spirit), native.StatusAttack, null))
                {
                    return StrategicAction(actor, ally, BattleAbility.Magic, spell.Id);
                }
            }
        }
        return null;
    }

    private BattleInput? PlanStrategicProtectedPartyHaste(BattleCombatant[] ready, BattleCombatant protectedEnemy)
    {
        const uint haste = 1u << ((int)NativeStatusId.Haste - 16);
        BattleActionDefinition? spell = definition.ActionDefinitions.FirstOrDefault(action => action is { Available: true, Ability: BattleAbility.Magic,
            Allies: true, NativeAction: { AttackType: 2, Power: 0, AppliedBattleStatuses: haste } } && SupportsExpandedAction(action));
        if (spell?.NativeAction is not { } native)
        {
            return null;
        }
        foreach (BattleCombatant target in allies.Where(ally => ally.IsActive && ally.CanAct && (NativeBattleStatusBits(ally) & haste) == 0)
            .OrderByDescending(ally => ally.NativeLimit is { Command: 5 or 11 }).ThenByDescending(ally => ally.CurrentHp))
        {
            if (HasPendingStrategicMitigation(target, haste) || NativeActionReflects(target, native) ||
                NativeMagicContactBlocked(native, NativeSavedStatusBits(target), NativeBattleStatusBits(target)))
            {
                continue;
            }
            foreach (BattleCombatant actor in ready)
            {
                if (CanUseStrategicCommand(actor, BattleAbility.Magic, 2) && CanUseStrategicResource(actor.Id, BattleAbility.Magic, spell.Id) &&
                    GetAvailableMagicCasts(actor.Id, spell.Id) > 0 && IsValidSelectedActionTarget(actor, spell, target) &&
                    CanUseStrategicActionWithProtectedEnemy(actor, spell, target, protectedEnemy) &&
                    NativeStatusChanceSucceeds(target, (int)NativeStatusId.Haste - 8, actor.Magic, EffectiveStat(target, BattleStatId.Spirit), native.StatusAttack, null))
                {
                    return StrategicAction(actor, target, spell.Ability, spell.Id);
                }
            }
        }
        return null;
    }

    private BattleInput? PlanStrategicFinaleSupport(BattleCombatant[] ready, BattleCombatant[] enemies)
    {
        BattleCombatant[] party = allies.Where(ally => ally.IsActive && ally.IsAlive && !ally.IsEjected).ToArray();
        // NG-083: Griever's native party-wide spells can follow the original Ultimecia's transition.
        if (enemies.Any(enemy => enemy.ModelId == 122 || enemy.ModelId == 121 && enemy.CurrentHp * 4L <= enemy.MaximumHp))
        {
            BattleInput? shell = PlanFinaleSpell(NativeStatusId.Shell, party.OrderBy(ally => ally.CurrentHp));
            if (shell is not null)
            {
                return shell;
            }
        }
        return PlanFinaleSpell(NativeStatusId.Haste, party.Where(ally => ally.CanAct && ally.CurrentHp * 2L > ally.MaximumHp).OrderByDescending(ally => ally.Magic)) ??
            PlanFinaleSpell(NativeStatusId.Regen, party.Where(ally => (NativeSavedStatusBits(ally) & 0x40) == 0 && ally.CurrentHp * 5L < ally.MaximumHp * 4L)
                .OrderByDescending(ally => ally.MaximumHp - ally.CurrentHp));

        BattleInput? PlanFinaleSpell(NativeStatusId status, IEnumerable<BattleCombatant> recipients)
        {
            uint mask = 1u << ((int)status - 16);
            BattleActionDefinition? spell = definition.ActionDefinitions.FirstOrDefault(action => action is { Available: true, Ability: BattleAbility.Magic, Allies: true, NativeAction: { AttackType: 2, Power: 0 } candidate } &&
                candidate.AppliedBattleStatuses == mask && SupportsExpandedAction(action));
            if (spell?.NativeAction is not { } native)
            {
                return null;
            }
            foreach (BattleCombatant ally in recipients)
            {
                if ((NativeBattleStatusBits(ally) & mask) != 0 || HasPendingStrategicMitigation(ally, mask) || NativeActionReflects(ally, native) ||
                    NativeMagicContactBlocked(native, NativeSavedStatusBits(ally), NativeBattleStatusBits(ally)))
                {
                    continue;
                }
                foreach (BattleCombatant caster in ready)
                {
                    if (CanUseStrategicCommand(caster, BattleAbility.Magic, 2) && CanUseStrategicResource(caster.Id, BattleAbility.Magic, spell.Id) &&
                        GetAvailableMagicCasts(caster.Id, spell.Id) > 0 && IsValidSelectedActionTarget(caster, spell, ally) &&
                        NativeStatusChanceSucceeds(ally, (int)status - 8, caster.Magic, EffectiveStat(ally, BattleStatId.Spirit), native.StatusAttack, null))
                    {
                        return StrategicAction(caster, ally, spell.Ability, spell.Id);
                    }
                }
            }
            return null;
        }
    }

    private bool HasPendingStrategicProtect(BattleCombatant target)
    {
        return HasPendingStrategicMitigation(target, 0x20);
    }

    private bool HasPendingStrategicMitigation(BattleCombatant target, uint mask)
    {
        return ActiveAction is { } active && active.NativeDraw?.Failed != true && Covers(active.Ability, active.ActionId, active.DrawCast, active.NativeAction, active.TargetRequest) ||
            actions.Any(action => Covers(action.Ability, action.ActionId, action.DrawCast, action.NativeAction, action.TargetRequest));

        bool Covers(BattleAbility ability, int id, bool drawCast, BattleNativeAction? action, BattleTargetRequest request)
        {
            BattleAbility effective = ability == BattleAbility.Draw && drawCast ? BattleAbility.Magic : ability;
            action ??= definition.ActionDefinitions.FirstOrDefault(candidate => candidate.Ability == effective && candidate.Id == id)?.NativeAction;
            return action is { UsesMagicDamageFormula: true } && (action.AppliedBattleStatuses & mask) != 0 && ResolveBattleTargets(request, sampleRandom: false).Contains(target);
        }
    }

    private BattleInput? PlanStrategicSurvivorShell(BattleCombatant[] ready, BattleCombatant[] enemies, BattleCombatant protectedEnemy)
    {
        const uint shell = 0x40;
        if (allies.Any(ally => ally.IsActive && ally.IsAlive && (NativeBattleStatusBits(ally) & shell) != 0 && ally.CurrentHp * 2L >= ally.MaximumHp))
        {
            return null;
        }
        BattleActionDefinition? spell = definition.ActionDefinitions.FirstOrDefault(action => action is { Available: true, Ability: BattleAbility.Magic, Allies: true, NativeAction: { AttackType: 2, Power: 0, AppliedBattleStatuses: shell } } && SupportsExpandedAction(action));
        if (spell?.NativeAction is not { } native)
        {
            return null;
        }
        foreach (BattleCombatant ally in allies.Where(ally => ally.IsActive && ally.IsAlive && (NativeBattleStatusBits(ally) & shell) == 0).OrderByDescending(ally => ally.CurrentHp))
        {
            // The retained physical class distinguishes magic from native weapon or item contacts.
            if (ally.LastNativeAction?.AttackType != 1 || FindLatestStrategicHostileDamage(ally, enemies) is not { } damage ||
                damage.ActorId != ally.LastAttackerId || ally.CurrentHp > 2L * damage.Amount || HasPendingStrategicMitigation(ally, shell) ||
                NativeMagicContactBlocked(native, NativeSavedStatusBits(ally), NativeBattleStatusBits(ally)))
            {
                continue;
            }
            foreach (BattleCombatant actor in ready)
            {
                if (CanUseStrategicCommand(actor, BattleAbility.Magic, 2) && CanUseStrategicResource(actor.Id, BattleAbility.Magic, spell.Id) &&
                    GetAvailableMagicCasts(actor.Id, spell.Id) > 0 && IsValidSelectedActionTarget(actor, spell, ally) &&
                    CanUseStrategicActionWithProtectedEnemy(actor, spell, ally, protectedEnemy) &&
                    NativeStatusChanceSucceeds(ally, (int)NativeStatusId.Shell - 8, actor.Magic, EffectiveStat(ally, BattleStatId.Spirit), native.StatusAttack, null))
                {
                    return StrategicAction(actor, ally, spell.Ability, spell.Id);
                }
            }
        }
        return null;
    }

    private bool IsSoloFighterTakingHostileDamage()
    {
        BattleCombatant? fighter = allies.FirstOrDefault(actor => actor.IsActive && actor.IsAlive && actor.CurrentHp < actor.MaximumHp);
        return fighter is not null && !allies.Any(actor => actor != fighter && actor.IsActive && actor.IsAlive) &&
            events.Any(entry => entry.Kind == "Damage" && entry.Amount > 0 && entry.TargetId == fighter.Id &&
                entry.ActorId is { } source && byId.TryGetValue(source, out BattleCombatant? attacker) && !attacker.IsPlayer);
    }

    private BattleInput? ObserveStrategicScanOptions(BattleCombatant[] targets, BattleCombatant[] available, BattleCombatant[] ready, HashSet<string> protectedTargets, out bool waitingToScan)
    {
        waitingToScan = false;
        if (!targets.Any(target => (uint)target.ModelId < 160 && !IsStrategicScanTypeKnown(target.ModelId)))
        {
            return null;
        }
        BattleActionDefinition? scan = definition.ActionDefinitions.FirstOrDefault(action => action is { Ability: BattleAbility.Magic, Effect: BattleActionEffect.Scan, Available: true } && SupportsExpandedAction(action));
        if (scan is null)
        {
            return null;
        }
        BattleInput? next = null;
        BattleCombatant[] casters = available.Where(actor => CanUseStrategicCommand(actor, BattleAbility.Magic, 2) && CanUseStrategicResource(actor.Id, BattleAbility.Magic, scan.Id) && GetAvailableMagicCasts(actor.Id, scan.Id) > 0).ToArray();
        foreach (BattleCombatant target in targets)
        {
            int model = target.ModelId;
            if ((target.NativeCombatantFlags & 0x2000) != 0 || (uint)model >= 160 || IsStrategicScanTypeKnown(model) || NativeActionReflects(target, scan.NativeAction!))
            {
                continue;
            }
            bool pending = ActiveAction is { Ability: BattleAbility.Magic } active && IsCurrentScan(active.ActorId, active.TargetId, active.ActionId, model) ||
                actions.Any(action => action.Ability == BattleAbility.Magic && IsCurrentScan(action.ActorId, action.TargetId, action.ActionId, model));
            BattleCombatant[] valid = casters.Where(actor => IsValidSelectedActionTarget(actor, scan, target)).ToArray();
            if (pending || valid.Length != 0)
            {
                strategicAutoPlayScannable.Add(model);
                protectedTargets.Add(target.Id);
                waitingToScan = true;
            }
            if (next is null && !pending && valid.FirstOrDefault(ready.Contains) is { } caster)
            {
                next = StrategicAction(caster, target, scan.Ability, scan.Id);
            }
        }
        return next;

        bool IsCurrentScan(string actor, string target, int action, int model) =>
            action == scan.Id && byId[actor].IsPlayer && byId[target] is { IsPlayer: false } recipient && recipient.ModelId == model;
    }

    private BattleInput? ObserveStrategicDrawOptions(BattleCombatant[] targets, BattleCombatant[] available, BattleCombatant[] ready, List<(string Enemy, int Spell)> cappedDraws, HashSet<string> protectedTargets, bool allyBusy, bool allowOrdinaryStock, out bool waitingToDraw)
    {
        waitingToDraw = false;
        BattleInput? summon = null;
        List<(BattleInput Input, double Score)> draws = [];
        BattleCombatant[] drawers = available.Where(actor => CanUseStrategicCommand(actor, BattleAbility.Draw, 6)).ToArray();
        var survivalStocks = strategicAutoPlayPrioritizeSurvival
            ? originalStockDrawOperations.Where(operation => operation.Result is { Failed: false, Added: > 0 }).ToLookup(operation => (byId[operation.SourceId].ModelId, operation.Result.Selection), operation => operation.SourceId)
            : null;
        foreach (BattleCombatant source in targets)
        {
            foreach (NativeBattleDrawSlot slot in source.NativeDrawSlots.Where(slot => slot.Id > 0))
            {
                (string Enemy, int Spell) entry = (source.Id, slot.Id);
                if (slot.Id >= 64)
                {
                    bool pending = HasPendingDraw(source.Id, slot.Id);
                    if ((pending || drawers.Length != 0) && guardianForces.GetValueOrDefault(slot.Id - 64) is { Acquired: false })
                    {
                        strategicAutoPlayDrawable.Add(entry);
                        protectedTargets.Add(source.Id);
                        waitingToDraw = true;
                        if (!pending && drawers.FirstOrDefault(ready.Contains) is { } drawer)
                        {
                            summon ??= StrategicAction(drawer, source, BattleAbility.Draw, slot.Id);
                        }
                    }
                    continue;
                }
                if (strategicAutoPlayGathered.Contains(entry) || !definition.ActionDefinitions.Any(action => action.Ability == BattleAbility.Magic && action.Id == slot.Id))
                {
                    continue;
                }
                bool duplicateInSurvival = source.ModelId >= 0 && survivalStocks?[(source.ModelId, slot.Id)].Any(stockedSource => stockedSource != source.Id) == true;
                if (HasPendingDraw(source.Id, slot.Id))
                {
                    if (allowOrdinaryStock && !duplicateInSurvival)
                    {
                        protectedTargets.Add(source.Id);
                        waitingToDraw = true;
                    }
                    continue;
                }
                if (drawers.Length == 0)
                {
                    continue;
                }
                bool canStock = false;
                bool successfulRoll = false;
                bool stockCapped = false;
                foreach (BattleCombatant drawer in drawers)
                {
                    if (PreviewDrawQuantity(drawer, source, slot.Id, 31) == 0)
                    {
                        continue;
                    }
                    successfulRoll = true;
                    int capacity = StrategicDrawCapacity(drawer, slot.Id);
                    if (capacity <= 0)
                    {
                        stockCapped |= drawer.MagicStocks.Any(stock => stock.Id == slot.Id && stock.Count == 100);
                        continue;
                    }
                    strategicAutoPlayDrawable.Add(entry);
                    strategicAutoPlayStockCapped.Remove(entry);
                    canStock = true;
                    if (!allowOrdinaryStock || duplicateInSurvival)
                    {
                        // Keep the unstocked source visible without delaying combat for ordinary stock.
                        continue;
                    }
                    protectedTargets.Add(source.Id);
                    waitingToDraw = true;
                    if (ready.Contains(drawer) && (!allyBusy || !strategicAutoPlayStocked.Contains(entry)))
                    {
                        int expected = Math.Min(capacity, PreviewDrawQuantity(drawer, source, slot.Id, 15));
                        draws.Add((StrategicAction(drawer, source, BattleAbility.Draw, slot.Id), expected + 1));
                    }
                }
                if (!canStock && stockCapped)
                {
                    cappedDraws.Add(entry);
                    if (!strategicAutoPlayStocked.Contains(entry))
                    {
                        strategicAutoPlayStockCapped.Add(entry);
                    }
                }
                else if (!successfulRoll)
                {
                    strategicAutoPlayDrawResisted.Add(entry);
                }
            }
        }
        return summon ?? BestStrategicOption(draws);
    }

    private bool HasPendingDraw(string sourceId, int spell)
    {
        return ActiveAction is { Ability: BattleAbility.Draw, DrawCast: false } active && Matches(active.TargetId, active.ActionId) ||
            actions.Any(action => action is { Ability: BattleAbility.Draw, DrawCast: false } && Matches(action.TargetId, action.ActionId));

        bool Matches(string targetId, int selection) => selection == spell && (spell >= 64 || targetId == sourceId);
    }

    private int StrategicDrawCapacity(BattleCombatant actor, int spell)
    {
        if (magicVitals is not null && actor.MagicRecordId is int row)
        {
            return magicVitals.SupportsStockedSpell(spell) && magicVitals.GetMagicCapacity(row, spell) == 0 ? 100 - magicVitals.GetMagicCount(row, spell) : 0;
        }
        int? count = actor.MagicStocks.FirstOrDefault(stock => stock.Id == spell)?.Count;
        return count is int current ? 100 - current : actor.NativeMagicInventory.Any(slot => slot.SpellId == 0) ? 100 : 0;
    }

    private bool CanUseStrategicCommand(BattleCombatant actor, BattleAbility ability, byte nativeCommand)
    {
        return actor.Abilities.Contains(ability) && !IsPlayerCommandSealed(actor, nativeCommand) &&
            (ability != BattleAbility.Magic || !UsesBloodMagic(actor.Id) || actor.CurrentHp > BattleBloodMagic.Cost(actor.MaximumHp)) &&
            (ability is not (BattleAbility.Magic or BattleAbility.Draw) || !HasStatus(actor, BattleStatusKind.Silence));
    }

    private BattleInput WaitForStrategicTurn()
    {
        return Mode == BattleAtbMode.TurnBased && CanAdvanceTurnBasedTime && allies.Any(actor => actor.IsReady) && combatants.Any(actor => actor.CanAct && !actor.IsReady && !actor.Suspended)
            ? new(BattleInputKind.AdvanceTurn)
            : new(BattleInputKind.Tick);
    }

    private static BattleInput? BestStrategicOption(List<(BattleInput Input, double Score)> options) =>
        options.OrderByDescending(option => option.Score).FirstOrDefault().Input;

    private static BattleInput StrategicAction(BattleCombatant actor, BattleCombatant target, BattleAbility ability, int actionId = 0) =>
        new(BattleInputKind.Action, ActorId: actor.Id, TargetId: target.Id, Ability: ability, ActionId: actionId);

    private void AddStrategicDrawCastOptions(BattleCombatant actor, BattleCombatant[] enemies, IReadOnlySet<int>? usedActions, List<(BattleInput Input, double Score)> options, BattleCombatant? protectedEnemy)
    {
        if (!CanUseStrategicCommand(actor, BattleAbility.Draw, 6))
        {
            return;
        }
        foreach (BattleActionDefinition spell in definition.ActionDefinitions.Where(action => action.Effect != BattleActionEffect.Scan && IsSmartSpell(action) && SupportsExpandedAction(action)))
        {
            if (!CanUseStrategicResource(actor.Id, BattleAbility.Magic, spell.Id) || UsesRedGiantRecoveryPolicy && spell.Id == StrategicRedGiantMeltdown)
            {
                continue;
            }
            foreach (BattleCombatant source in enemies.Where(enemy => enemy.NativeDrawSlots.Any(slot => slot.Id == spell.Id)))
            {
                if (PreviewDrawQuantity(actor, source, spell.Id, 31) == 0)
                {
                    continue;
                }
                foreach (BattleCombatant target in enemies.Where(target => IsValidSelectedActionTarget(actor, spell, target) &&
                    !NativeActionReflects(target, spell.NativeAction!) && CanUseStrategicActionWithProtectedEnemy(actor, spell, target, protectedEnemy)))
                {
                    BattleDamageForecast forecast = ForecastMagic(actor, target, spell.NativeAction!, 1, source);
                    double score = StrategicDamageScore(target, forecast.ExpectedDamage, forecast.KillProbability);
                    if (score > 0)
                    {
                        BattleInput choice = new(BattleInputKind.Action, ActorId: actor.Id, TargetId: source.Id, Ability: BattleAbility.Draw, ActionId: spell.Id, DrawCast: true) { DrawCastTargetId = target.Id };
                        options.Add((choice, usedActions?.Contains(StrategicAutoPlayActionKey(BattleAbility.Draw, spell.Id)) == true ? score : score * 1.5));
                    }
                }
            }
        }
    }

    private void AddStrategicRecoveryDrawOptions(BattleCombatant actor, BattleCombatant[] enemies, List<(BattleInput Input, double Score)> options, BattleCombatant? protectedEnemy)
    {
        if (!CanUseStrategicCommand(actor, BattleAbility.Draw, 6))
        {
            return;
        }
        foreach (BattleActionDefinition spell in definition.ActionDefinitions.Where(action => action is { Ability: BattleAbility.Magic, Id: >= 1 and <= NativeMagicStock.MaximumSpellId, Available: true, Allies: true } && SupportsExpandedAction(action)))
        {
            bool canUse = CanUseStrategicResource(actor.Id, BattleAbility.Magic, spell.Id);
            if (!canUse && (!UsesRedGiantRecoveryPolicy || !IsStrategicHpRecovery(spell)))
            {
                continue;
            }
            BattleCombatant? source = enemies.FirstOrDefault(enemy => enemy.NativeDrawSlots.Any(slot => slot.Id == spell.Id) && PreviewDrawQuantity(actor, enemy, spell.Id, 0) > 0);
            if (source is null)
            {
                continue;
            }
            foreach (BattleCombatant target in allies.Where(target => IsValidSelectedActionTarget(actor, spell, target) &&
                (canUse || CanRepeatStrategicRecovery(actor, spell, BuildActionTargetRequest(actor, target, spell))) && CanUseStrategicActionWithProtectedEnemy(actor, spell, target, protectedEnemy)))
            {
                double score = ScoreStrategicSupport(actor, target, spell, spell.NativeAction!, urgentOnly: true);
                if (score > 0)
                {
                    BattleInput choice = new(BattleInputKind.Action, ActorId: actor.Id, TargetId: source.Id, Ability: BattleAbility.Draw, ActionId: spell.Id, DrawCast: true) {
                        DrawCastTargetId = target.Id,
                        StrategicRecovery = !canUse
                    };
                    options.Add((choice, score));
                }
            }
        }
    }

    private void AddStrategicLimitOptions(BattleCombatant actor, BattleCombatant[] targets, IReadOnlySet<int>? usedActions, List<(BattleInput Input, double Score)> options, BattleCombatant? protectedEnemy)
    {
        if (actor.NativeLimit is not { } limit || IsPlayerCommandSealed(actor, limit.Command) || !SupportsPlayerLimitSelection(actor.Id))
        {
            return;
        }
        byte crisis = nativeLimitLevels.TryGetValue(actor.Id, out byte current) ? current : RefreshNativeLimit(actor.Id);
        if (crisis == 0)
        {
            return;
        }
        if (limit.Command == 16 && !SelphieCardSlots && GetNativeSlotsRoll(actor.Id) is null)
        {
            RollNativeSlots(actor.Id);
        }
        if (limit.Command == 16 && GetNativeSlotsRoll(actor.Id) is { Repetitions: > 1 })
        {
            return;
        }
        foreach (BattleActionDefinition choice in GetNativePlayerActionChoices(actor.Id, limits: true).Where(choice => choice.Available))
        {
            bool canUse = CanUseStrategicResource(actor.Id, choice.Ability, choice.Id);
            if (!canUse && (!UsesRedGiantRecoveryPolicy || !IsStrategicHpRecovery(choice)) ||
                choice.NativeAction is { } native && IsExpandedAngelWingLimit(native) ||
                protectedEnemy is not null && !CanUseStrategicLimitNearProtectedEnemy(actor, limit.Command))
            {
                continue;
            }
            if (limit.Command is 5 or 11)
            {
                foreach (BattleCombatant target in targets.Where(target => limit.Command == 11 || target.NativeRenzokukenMagicIds.Length == 7))
                {
                    double score = StrategicDamageScore(target, ForecastPhysical(actor, target).ExpectedDamage * 3, 0);
                    if (score > 0)
                    {
                        options.Add((StrategicAction(actor, target, BattleAbility.LimitBreak, choice.Id), score));
                    }
                }
            }
            else if (limit.Command == 16 && choice.NativeAction is { } slots)
            {
                BattleCombatant[] side = choice.Allies ? allies.ToArray() : targets;
                BattleCombatant? target = side.FirstOrDefault(target => IsValidSelectedActionTarget(actor, choice, target) &&
                    (canUse || (slots.TargetFlags.GetValueOrDefault() & 2) == 0 && CanRepeatStrategicRecovery(actor, choice, BuildActionTargetRequest(actor, target, choice))));
                if (target is not null)
                {
                    double score = side.Where(recipient => IsValidSelectedActionTarget(actor, choice, recipient))
                        .Average(recipient => choice.Allies ? ScoreStrategicSupport(actor, recipient, choice, slots, false) : ScoreStrategicOffense(actor, recipient, choice, slots));
                    if (score > 0)
                    {
                        options.Add((StrategicAction(actor, target, BattleAbility.LimitBreak, choice.Id) with { StrategicRecovery = !canUse }, score));
                    }
                }
            }
            else
            {
                AddStrategicActionOptions(actor, choice, targets, usedActions, options, urgentOnly: false, protectedEnemy);
            }
        }
    }

    private bool CanUseStrategicLimitNearProtectedEnemy(BattleCombatant actor, byte command)
    {
        switch (command)
        {
            case 5:
                // Every native finisher the equipped weapon can select must retain the direct target.
                for (ushort index = 0; index < 4; index++)
                {
                    if ((NativeRenzokukenFinisherMask(actor) & (1 << index)) != 0 && !IsStrategicSingleLimitTarget(FindInstalledNativeAction(249, index)))
                    {
                        return false;
                    }
                }
                return true;
            case 11:
                return (RequireNativeDuelProgress().Options978!.Value & 2) == 0;
            case 16:
            case 19:
                return false;
            default:
                return true;
        }
    }

    private static bool IsStrategicSingleLimitTarget(BattleNativeAction action) => (action.TargetFlags.GetValueOrDefault() & 0x32) == 0x10;

    private void AddStrategicOptions(BattleCombatant actor, BattleCombatant[] targets, IReadOnlySet<int>? usedActions, List<(BattleInput Input, double Score)> options, bool urgentOnly, BattleCombatant? protectedEnemy, IReadOnlySet<int>? protectGuardianForces = null, bool preserveHealthJunctions = false)
    {
        List<BattleActionDefinition> choices = [];
        foreach (BattleActionDefinition action in definition.ActionDefinitions.Where(action => action.Available && action.Effect != BattleActionEffect.Scan))
        {
            bool selectable = action.Ability switch
            {
                BattleAbility.Magic => CanUseStrategicCommand(actor, BattleAbility.Magic, 2) && GetAvailableMagicCasts(actor.Id, action.Id) > 0,
                BattleAbility.Item => CanUseStrategicCommand(actor, BattleAbility.Item, 4) && nativeItems.Any(stock => stock.ItemId == action.Id && stock.Count > 0) && !IsGuardianCommandBlocked(action.NativeAction),
                BattleAbility.GuardianForce => !urgentOnly && protectGuardianForces?.Contains(action.Id) != true && actor.Abilities.Contains(BattleAbility.GuardianForce) && CanSelectExpandedGuardianForce(actor.Id, action.Id),
                _ => false
            };
            if (selectable && SupportsExpandedAction(action))
            {
                choices.Add(action);
            }
        }
        choices.AddRange(GetNativePlayerActionChoices(actor.Id, limits: false));
        foreach (BattleActionDefinition choice in choices)
        {
            if (preserveHealthJunctions && choice is { Ability: BattleAbility.Magic, NativeAction: { AttackType: 2, Power: 0 } } &&
                actor.MagicRecordId is int row && magicVitals is { } vitals &&
                vitals.Records[row].Junction.MagicJunctions is [var hp, _, var vitality, ..] && (choice.Id == hp || choice.Id == vitality))
            {
                continue;
            }
            AddStrategicActionOptions(actor, choice, targets, usedActions, options, urgentOnly, protectedEnemy);
        }
        if (!urgentOnly)
        {
            AddStrategicAttackOptions(actor, targets, options);
        }
    }

    private void AddStrategicAttackOptions(BattleCombatant actor, BattleCombatant[] targets, List<(BattleInput Input, double Score)> options)
    {
        if (!CanUseStrategicCommand(actor, BattleAbility.Attack, PhysicalCommand(actor)))
        {
            return;
        }
        foreach (BattleCombatant target in targets)
        {
            BattleDamageForecast attack = ForecastPhysical(actor, target);
            double score = StrategicDamageScore(target, attack.ExpectedDamage, attack.KillProbability);
            if (PhysicalCommand(actor) == 12 && HasMugItem(target))
            {
                score += target.MaximumHp * 0.35;
            }
            options.Add((StrategicAction(actor, target, BattleAbility.Attack), Math.Max(0.01, score)));
        }
    }

    private void AddStrategicActionOptions(BattleCombatant actor, BattleActionDefinition action, BattleCombatant[] targets, IReadOnlySet<int>? usedActions, List<(BattleInput Input, double Score)> options, bool urgentOnly, BattleCombatant? protectedEnemy)
    {
        if (action.NativeAction is not { } native ||
            UsesRedGiantRecoveryPolicy && action is { Ability: BattleAbility.Magic, Id: StrategicRedGiantMeltdown })
        {
            return;
        }
        bool canUse = CanUseStrategicResource(actor.Id, action.Ability, action.Id);
        if (!canUse && (!UsesRedGiantRecoveryPolicy || !IsStrategicHpRecovery(action)))
        {
            return;
        }
        BattleCombatant[] side = action.Allies ? allies.ToArray() : targets;
        IEnumerable<BattleCombatant> anchors = action.Allies && !urgentOnly && CanSelectEitherTargetSide(action) && native.AttackType is 3 or 4 or 5 or 6 or 21 or 25 or 32
            ? side.Concat(targets.Where(target => (NativeSavedStatusBits(target) & 0x40) != 0))
            : side;
        if (urgentOnly && protectedEnemy is not null && CanSupportStrategicProtectedEnemy(native, protectedEnemy) && CanSelectEitherTargetSide(action) &&
            !actions.Any(command => command.TargetId == protectedEnemy.Id && GetActor(command.ActorId).IsPlayer) &&
            (ActiveAction is not { } active || active.TargetId != protectedEnemy.Id || !GetActor(active.ActorId).IsPlayer))
        {
            anchors = anchors.Append(protectedEnemy);
        }
        bool fresh = usedActions?.Contains(StrategicAutoPlayActionKey(action.Ability, action.Id)) != true;
        bool reserveForProtected = protectedEnemy is not null && action.Ability == BattleAbility.Magic && native.AttackType == 3 &&
            CanSelectEitherTargetSide(action) && !NativeActionReflects(protectedEnemy, native) &&
            allies.Count(ally => ally.IsActive && ally.CanAct && !RequiresNativeCompelledCommand(ally)) >= 2 &&
            !definition.ActionDefinitions.Any(other => other.Available && other.Ability == BattleAbility.Magic && other.NativeAction is { AttackType: 3 } alternative &&
                alternative.Power > native.Power && CanSelectEitherTargetSide(other) && !NativeActionReflects(protectedEnemy, alternative) &&
                GetAvailableMagicCasts(actor.Id, other.Id) > 0 && CanUseStrategicResource(actor.Id, other.Ability, other.Id));
        foreach (BattleCombatant target in anchors.Where(target => IsValidSelectedActionTarget(actor, action, target) &&
            (canUse || CanRepeatStrategicRecovery(actor, action, BuildActionTargetRequest(actor, target, action))) && CanUseStrategicActionWithProtectedEnemy(actor, action, target, protectedEnemy) &&
            (action.Ability is not (BattleAbility.NativeCommand or BattleAbility.LimitBreak) || IsExpandedPlayerActionTarget(actor, target, action))))
        {
            double ScoreRecipient(BattleCombatant recipient)
            {
                if (recipient == protectedEnemy)
                {
                    return ScoreStrategicProtectedRecovery(actor, recipient, action, native);
                }
                if (recipient.IsPlayer && reserveForProtected && (recipient.CurrentHp * 5L > recipient.MaximumHp || CanStabilizeWithWeakerSpell(actor, recipient, native, protectedEnemy!)))
                {
                    return 0;
                }
                return recipient.IsPlayer ? ScoreStrategicSupport(actor, recipient, action, native, urgentOnly, fresh) : urgentOnly ? 0 : ScoreStrategicOffense(actor, recipient, action, native, fresh);
            }

            double score = ScoreRecipient(target);
            if (action.AllTargets)
            {
                BattleCombatant[] recipients = target.IsPlayer ? allies.ToArray() : targets;
                score += recipients.Where(other => other != target && HasValidTargetLifeState(action, other)).Sum(ScoreRecipient);
            }
            if (score <= 0)
            {
                continue;
            }
            if (fresh)
            {
                score *= 1.5;
            }
            if (action.Ability == BattleAbility.GuardianForce)
            {
                score *= 0.75;
            }
            options.Add((StrategicAction(actor, target, action.Ability, action.Id) with { StrategicRecovery = !canUse }, score));
        }
    }

    private bool CanStabilizeWithWeakerSpell(BattleCombatant actor, BattleCombatant recipient, BattleNativeAction reserved, BattleCombatant protectedEnemy)
    {
        foreach (BattleActionDefinition spell in definition.ActionDefinitions)
        {
            if (spell is not { Available: true, Ability: BattleAbility.Magic, NativeAction: { AttackType: 3, Power: > 0 } alternative } ||
                alternative.Power >= reserved.Power || !CanUseStrategicResource(actor.Id, spell.Ability, spell.Id) ||
                GetAvailableMagicCasts(actor.Id, spell.Id) == 0 || !IsValidSelectedActionTarget(actor, spell, recipient) ||
                !CanUseStrategicActionWithProtectedEnemy(actor, spell, recipient, protectedEnemy))
            {
                continue;
            }
            if (ForecastRecoveryMagic(actor, recipient, spell) is { } forecast && (recipient.CurrentHp + forecast.ExpectedDamage) * 5 > recipient.MaximumHp)
            {
                return true;
            }
        }
        return false;
    }

    private BattleCombatant? ReadStrategicProtectedEnemy()
    {
        // Death with an immediate scripted exit can end an active fight despite a living party.
        if (!definition.UsesOriginalEnemySlots || definition.NativeFieldBattleMode is not ushort mode || (mode & 0x200) != 0)
        {
            return null;
        }
        return enemies.FirstOrDefault(enemy => enemy is { IsActive: true, IsAlive: true, SceneSlot: int slot, NativeAi.Scripts: [_, _, _, [24, _, 57, 0, ..], ..] } &&
            definition.AddedEnemySources?.ContainsKey(slot) != true);
    }

    private bool CanSupportStrategicProtectedEnemy(BattleNativeAction native, BattleCombatant target)
    {
        if ((NativeSavedStatusBits(target) & 0x40) != 0 || NativeActionReflects(target, native))
        {
            return false;
        }
        bool loneCapable = allies.Count(ally => ally.IsActive && ally.CanAct && !RequiresNativeCompelledCommand(ally)) == 1;
        return native.AttackType is 3 or 4 or 21 or 25 or 32 &&
            (loneCapable ? target.CurrentHp * 10L < target.MaximumHp * 9L : target.CurrentHp * 4L < target.MaximumHp * 3L) ||
            StrategicProtectedRecoveryStatuses(target, native) != 0;
    }

    private uint StrategicProtectedRecoveryStatuses(BattleCombatant target, BattleNativeAction native)
    {
        const uint defensiveStatuses = NativeRegenMask | 0x20 | 0x40;
        if (native is not { AttackType: 2, Power: 0, Statuses0: 0 } || (native.AppliedBattleStatuses & ~defensiveStatuses) != 0 ||
            target.LastAttackerId is not string source || !byId.TryGetValue(source, out BattleCombatant? attacker) || attacker.IsPlayer)
        {
            return 0;
        }
        uint mitigation = target.LastNativeAction?.AttackType switch { 0 => 0x20u, 1 => 0x40u, _ => 0 };
        uint desired = mitigation | (target.CurrentHp < target.MaximumHp ? NativeRegenMask : 0);
        return native.AppliedBattleStatuses & desired & ~NativeBattleStatusBits(target);
    }

    private double ScoreStrategicProtectedRecovery(BattleCombatant actor, BattleCombatant target, BattleActionDefinition action, BattleNativeAction native)
    {
        if (ForecastRecoveryMagic(actor, target, action) is { ExpectedDamage: > 0 } healing)
        {
            double urgency = target.CurrentHp * 2L < target.MaximumHp ? 6 : 2;
            return Math.Min(target.MaximumHp - target.CurrentHp, healing.ExpectedDamage) * urgency;
        }
        return BitOperations.PopCount(StrategicProtectedRecoveryStatuses(target, native)) * target.MaximumHp * 0.3;
    }

    internal bool CanUseStrategicActionWithProtectedEnemy(BattleCombatant actor, BattleActionDefinition action, BattleCombatant target, BattleCombatant? protectedEnemy)
    {
        if (protectedEnemy is null)
        {
            return true;
        }
        BattleCombatant[] recipients = ResolveBattleTargets(BuildActionTargetRequest(actor, target, action), sampleRandom: false);
        if (target == protectedEnemy)
        {
            return action.NativeAction is { } support && CanSupportStrategicProtectedEnemy(support, target) && recipients is [var recipient] && recipient == target;
        }
        return !recipients.Contains(protectedEnemy) &&
            (action.NativeAction is not { } native || !recipients.Any(recipient => recipient.IsPlayer && NativeActionReflects(recipient, native)));
    }

    private double ScoreStrategicSupport(BattleCombatant actor, BattleCombatant target, BattleActionDefinition action, BattleNativeAction native, bool urgentOnly, bool fresh = true)
    {
        if (NativeActionReflects(target, native))
        {
            return 0;
        }
        BattleStatusPresentation removable = ReadRemovableRecoveryStatuses(target.Id, action);
        if (!target.IsAlive)
        {
            if ((removable.Saved & 1) == 0)
            {
                return 0;
            }
            if (native.AttackType == 5 && definition.FormulaRules?.Revival is { } revival &&
                (native.KernelSection == 1 && revival.Magic || native.KernelSection == 7 && revival.Items))
            {
                bool doubled = native.Command is 4 or 13 && actor.IsPlayer && (actor.NativePlayerStatRules?.NativeStatusPassiveFlags & 2) == 2;
                return (double)target.MaximumHp + RevivedHp(native, target.MaximumHp, doubled);
            }
            return target.MaximumHp * (native.AttackType == 6 ? 2.0 : 1.25);
        }
        int missingHp = target.MaximumHp - target.CurrentHp;
        bool injured = urgentOnly && UsesRedGiantRecoveryPolicy
            ? target.CurrentHp * 2L < target.MaximumHp
            : target.CurrentHp * (urgentOnly ? 5L : 4L) <= target.MaximumHp * (urgentOnly ? 2L : 3L);
        ushort savedRemedies = removable.Saved;
        if ((savedRemedies & 0x20) != 0 && ShouldKeepStrategicSelfBerserk(target))
        {
            savedRemedies &= unchecked((ushort)~0x20);
        }
        double score = (BitOperations.PopCount((uint)(savedRemedies & ~EmergencyPetrify)) + BitOperations.PopCount(removable.Battle & ~(EmergencyStop | GradualPetrify))) * target.MaximumHp * 0.2;
        if (injured && ForecastRecoveryMagic(actor, target, action) is { ExpectedDamage: > 0 } recovery)
        {
            score += Math.Min(missingHp, recovery.ExpectedDamage) * (urgentOnly ? 1.5 : 0.8);
        }
        if (TreatsAsInvincibilityItem(action))
        {
            return !urgentOnly && injured && CanUseInvincibilityItem(actor, action, target) ? target.MaximumHp * 0.45 : 0;
        }
        if (!urgentOnly && fresh && native.Command == 23 && injured && (NativeBattleStatusBits(target) & 0x80000) == 0)
        {
            return target.MaximumHp * 0.35;
        }
        if (!urgentOnly && fresh && native.Command == 24 && target.CurrentHp * 4L >= target.MaximumHp * 3L &&
            enemies.Count(enemy => enemy.IsActive && enemy.IsAlive && !enemy.Untargetable) >= 2 &&
            !target.IsBerserk)
        {
            return target.MaximumHp * 0.15;
        }
        if (!urgentOnly && fresh && IsExpandedMiniMogAction(native) && ReadMiniMogFailure() is null &&
            target.EquipmentIds.Any(id => guardianForces.GetValueOrDefault(id) is { Acquired: true } gf && gf.HitPoints * 2 <= gf.MaximumHitPoints))
        {
            return target.MaximumHp * 0.35;
        }
        if (!urgentOnly && native.UsesMagicDamageFormula && native.Power == 0)
        {
            const uint beneficial = 0x60172u;
            const uint damageMitigation = 0x60u;
            uint relevantMitigation = 0;
            if ((native.AppliedBattleStatuses & damageMitigation) != 0 && target.LastAttackerId is { } attackerId && byId.TryGetValue(attackerId, out BattleCombatant? attacker) && attacker is { IsPlayer: false, IsActive: true, IsAlive: true })
            {
                relevantMitigation = events.FindLast(entry => entry.Kind == "Damage" && entry.Amount > 0 && entry.TargetId == target.Id && entry.ActorId == attackerId) switch
                {
                    { ProtectMitigatesDamage: true } => 0x20u,
                    { ShellMitigatesDamage: true } => 0x40u,
                    _ => 0
                };
                if (relevantMitigation != 0 && HasPendingStrategicMitigation(target, relevantMitigation))
                {
                    relevantMitigation = 0;
                }
            }
            uint useful = native.AppliedBattleStatuses & (relevantMitigation | (fresh ? beneficial & ~damageMitigation : 0));
            if (fresh && action.Ability == BattleAbility.GuardianForce && native.AppliedBattleStatuses == 0x80 && (NativeBattleStatusBits(target) & 0x80) == 0)
            {
                useful |= 0x80;
            }
            score += BitOperations.PopCount(useful & ~NativeBattleStatusBits(target)) * target.MaximumHp * 0.2;
        }
        return score;
    }

    private void SetStrategicSelfBerserk(string actor, bool enabled)
    {
        if (enabled)
        {
            strategicSelfBerserk = (strategicSelfBerserk ?? ImmutableHashSet<string>.Empty).Add(actor);
        }
        else if (strategicSelfBerserk is not null)
        {
            strategicSelfBerserk = strategicSelfBerserk.Remove(actor);
            if (strategicSelfBerserk.Count == 0)
            {
                strategicSelfBerserk = null;
            }
        }
    }

    private bool ShouldKeepStrategicSelfBerserk(BattleCombatant target) =>
        strategicSelfBerserk?.Contains(target.Id) == true && target.IsBerserk &&
        allies.Any(ally => ally != target && ally.IsActive && ally.CanAct && !RequiresNativeCompelledCommand(ally) && CanUseStrategicCommand(ally, BattleAbility.Magic, 2) &&
            definition.ActionDefinitions.Any(action => action is { Ability: BattleAbility.Magic, Allies: true, NativeAction.AttackType: 3 } &&
                CanUseStrategicResource(ally.Id, action.Ability, action.Id) && GetAvailableMagicCasts(ally.Id, action.Id) > 0));

    private double ScoreStrategicOffense(BattleCombatant actor, BattleCombatant target, BattleActionDefinition action, BattleNativeAction native, bool fresh = true)
    {
        ushort saved = NativeSavedStatusBits(target);
        uint statuses = NativeBattleStatusBits(target);
        if (NativeActionReflects(target, native) || NativeOffensiveContactBlocked(native, saved, statuses))
        {
            return 0;
        }
        if (IsExpandedTargetedSpecial(native))
        {
            if (!fresh || !CanTargetExpandedSpecial(native, target) || target.NativeSpecial is not { } special)
            {
                return 0;
            }
            if (native.AttackType == 17)
            {
                return (special.CommonCard != 255 || special.RareCard != 255) && target.CurrentHp * 4L <= target.MaximumHp ? target.CurrentHp * 1.5 : 0;
            }
            if (target.NativeAi is { } ai && !special.DevourEffects.IsDefaultOrEmpty && (uint)ai.LevelBand < special.DevourEffects.Length && special.DevourEffects[ai.LevelBand] is byte id &&
                id < definition.NativeDevourEffects.Length && definition.NativeDevourEffects[id] is { Effect: 30 } diet && target.CurrentHp * 2L <= actor.CurrentHp)
            {
                bool growth = diet.StatFlags != 0 || diet.HitPointBonus != 0;
                bool useful = growth ? actor.NativeGrowth is not null : actor.CurrentHp < actor.MaximumHp && diet.Quantity != 0;
                return useful && (saved & 4) == 0 ? target.CurrentHp * 1.25 : 0;
            }
            return 0;
        }
        if (native.Command == 33)
        {
            return fresh && target.Level >= actor.Level + 5 && target.CurrentHp * 2L >= target.MaximumHp && !BlocksNativeLevelChange(target)
                ? target.MaximumHp * 0.35
                : 0;
        }
        if (action.Ability == BattleAbility.Item && native.AttackType == 14)
        {
            if (!fresh || native.ActionId == 30 && (definition.NativePocketStation is not { } pocket || (pocket.Flags & 3) != 1) ||
                native.ActionId != 30 && !HasAcquiredGuardianForce ||
                native.ActionId == 31 && (definition.NativeSavedBattleFlagsKnownMask != 255 || definition.NativeFieldBattleRules is not byte rules || (rules & 0x40) != 0 ||
                    !allies.Any(member => member.IsActive && !member.IsAlive && (NativeSavedStatusBits(member) & 0x40) == 0)))
            {
                return 0;
            }
            BattleIndependentGuardianInvocation invocation = PrepareIndependentGuardianInvocation(actor, native);
            if (invocation.Action is not { } summon)
            {
                return 0;
            }
            double revival = native.ActionId == 31 ? allies.Where(member => member.IsActive && !member.IsAlive && (NativeSavedStatusBits(member) & 0x40) == 0).Sum(member => member.MaximumHp) : 0;
            action = action with { Level = invocation.Level };
            native = summon;
            return ScoreStrategicOffense(actor, target, action, native, fresh) + revival;
        }

        if ((saved & 0x40) != 0 && native.AttackType is 3 or 4 or 5 or 6 or 21 or 25 or 32)
        {
            if (native.AttackType is 3 or 5 or 6 or 21 && NativeMagicContactBlocked(native, saved, statuses))
            {
                return 0;
            }
            int damage = native.AttackType switch
            {
                3 => CalculateNativeCure(actor, native.Power, 128),
                4 => 50 * native.Power,
                5 or 6 => ForecastMagicHit(actor, target, native, actor.Magic, NativeMagicDamageSpirit(target, saved, statuses), statuses, 128),
                21 => target.MaximumHp * native.Power / 16,
                32 => target.MaximumHp * NativePercentageHealingPower(actor, native.Power) / 16,
                25 => MissingHpHealing(actor, target, native.Power),
                _ => 0
            };
            return StrategicDamageScore(target, damage, damage >= target.CurrentHp ? 0.5 : 0);
        }

        double score = 0;
        if ((native.AttackType is 2 or 22 || native.Formula?.Damage == BattleActionDamageFormula.Magic) && (native.Power > 0 || native.Formula?.TargetMissingHpPower is not null))
        {
            BattleDamageForecast forecast = ForecastMagic(actor, target, native, 1);
            score = StrategicDamageScore(target, forecast.ExpectedDamage, forecast.KillProbability);
        }
        else if (native.UsesPhysicalDamageFormula || native.UsesMagicDamageFormula || native.UsesFixedDamageFormula)
        {
            int spirit = NativeMagicDamageSpirit(target, saved, statuses);
            int damage = native.AttackType switch
            {
                _ when native.Extension is { } extension => ExtensionDamage(extension, actor, target, PrepareNativeFormulaOperands(actor, native).Power, previewRoll: 128),
                7 or 8 or 20 => ReadNativePercentageDamage(actor, target, native, PrepareNativeFormulaOperands(actor, native).Power, action.Level).Damage,
                11 or 15 => NativeBattleDamage.GuardianForce(native.AttackType == 15 ? 0 : spirit, native.Power, action.Level, native.LevelModifier ?? 0, native.PowerModifier ?? 0, action.DamagePercent, 128, varianceRadius: definition.NativeDamageStages?.DamageVarianceRadius),
                26 when target.Level % Math.Max(1, (int)(native.Hit ?? 255)) == 0 => ForecastMagicHit(actor, target, native, actor.Magic, spirit, statuses, 128),
                27 => 100 * native.Power - (native.Hit ?? 255),
                28 => target.CurrentHp - 1,
                29 => CalculateNativeFixedSummonDamage(native.Power, action.Level),
                33 when definition.NativeElapsedCounter is uint elapsed => CalculateElapsedMagicDamage(actor, PrepareNativeFormulaOperands(actor, native).Power, elapsed),
                35 => 1,
                18 => NativeKamikazeDamage(actor),
                26 or 33 => 0,
                34 when !UsesSelectedOrdinaryPhysicalDispatch(native) => 0,
                _ when native.UsesPhysicalDamageFormula && RedirectWeaponSetupAttackType(FindWeaponSetupPower(actor, native, native.Command)) => ReadRedirectedWeaponDamage(actor, target, native.Command, ReadNativePhysicalVitality(target, native, gunblade: true), NativePhysicalFormulaPower(actor, target, native), () => 128).Damage,
                _ when native.UsesPhysicalDamageFormula => CalculateNativePhysicalDamage(actor, native, ReadNativePhysicalVitality(target, native), NativePhysicalFormulaPower(actor, target, native), 128),
                _ => 0
            };
            if (native.UsesMagicDamageFormula && native.AttackType != 26)
            {
                damage = ApplyNativeLevelMatchedMagicDamage(actor, target, native.Command, ResolveNativeStatusChance(actor, native), ForecastMagicMitigation(target, native, damage, statuses));
            }
            if (native.Command == 28 && actor.CurrentHp <= actor.MaximumHp / 5)
            {
                return 0;
            }
            if (native.Command == 28)
            {
                damage *= definition.NativeDamageStages?.DarksideMultiplier ?? 3;
            }
            score = StrategicDamageScore(target, (long)damage * native.HitCount, damage >= target.CurrentHp ? 0.7 : 0);
        }
        ulong availableStatuses = native.Formula?.Statuses == BattleActionStatusOperation.Remove ? 0 : ((ulong)native.AppliedBattleStatuses << 16 | (uint)(native.Statuses0 & 0x7F)) & ~((ulong)statuses << 16 | saved);
        for (; availableStatuses != 0; availableStatuses &= availableStatuses - 1)
        {
            NativeStatusId status = (NativeStatusId)BitOperations.TrailingZeroCount(availableStatuses);
            double value = status switch
            {
                NativeStatusId.Ko or NativeStatusId.Petrify or NativeStatusId.Eject => 1,
                NativeStatusId.Stop or NativeStatusId.Vit0 or NativeStatusId.Confuse => 0.45,
                NativeStatusId.Poison or NativeStatusId.Blind or NativeStatusId.Silence or NativeStatusId.Sleep or NativeStatusId.Slow or NativeStatusId.Doom => 0.25,
                _ => 0
            };
            if (value > 0 && !BlocksAuthoredStatus(target, statuses, status))
            {
                int index = (int)status < 16 ? (int)status : (int)status - 8;
                if (NativeStatusChanceSucceeds(target, index, actor.Magic, EffectiveStat(target, BattleStatId.Spirit), ResolveWeaponMagicPower(actor, native).StatusChance, null, status == NativeStatusId.Ko ? DeathResistanceBonus(target) : 0))
                {
                    score += target.CurrentHp * value;
                }
            }
        }
        return score;
    }

    private static double StrategicDamageScore(BattleCombatant target, double damage, double killProbability) =>
        Math.Min(target.CurrentHp, damage) + target.MaximumHp * killProbability * 0.3;

    private void DriveStrategicDuel(BattleCombatant? protectedEnemy)
    {
        foreach ((string actorId, BattleNativeDuelState duel) in nativeDuelProcesses.ToArray())
        {
            if (duel.PreviousButtons != 0)
            {
                SubmitNativeDuelInput(0);
            }
            else if (duel is { Phase: BattleNativeDuelPhase.Ready, WidgetPhase: 3 or 4, PendingPulse: 0 } &&
                (RequireNativeDuelProgress().Options978!.Value & 2) == 0)
            {
                IReadOnlyList<BattleNativeDuelChoice> choices = GetNativeDuelChoices(actorId);
                BattleNativeDuelChoice? choice = choices.Where(choice => choice.Learned && !choice.Buttons.IsDefaultOrEmpty && IsSafeChoice(choice))
                    .OrderBy(choice => choice.Finisher).ThenBy(choice => choice.Buttons.Length).FirstOrDefault();
                if (choice is null)
                {
                    continue;
                }
                int matched = choice.Buttons.Length - 1;
                for (; matched > 0; matched--)
                {
                    bool prefixMatches = true;
                    for (int index = 0; index < matched; index++)
                    {
                        int ringIndex = (duel.InputCursor - matched + index + 1) & 7;
                        prefixMatches &= duel.InputRing[ringIndex] == choice.Buttons[index];
                    }
                    if (prefixMatches)
                    {
                        break;
                    }
                }
                ushort pulse = choice.Buttons[matched];
                byte cursor = (byte)((duel.InputCursor + 1) & 7);
                BattleNativeDuelChoice? selected = protectedEnemy is null ? null : choices.FirstOrDefault(candidate =>
                    NativeBattleDuelRules.Matches(candidate, duel.InputRing.SetItem(cursor, pulse), cursor, definition.Tuning.DuelManualLearnedMask));
                if (selected is null || IsSafeChoice(selected))
                {
                    SubmitNativeDuelInput(pulse);
                }

                bool IsSafeChoice(BattleNativeDuelChoice candidate) => protectedEnemy is null || candidate.ActionId < 6 ||
                    IsStrategicSingleLimitTarget(FindInstalledNativeAction(239, candidate.ActionId));
            }
        }
    }
}
