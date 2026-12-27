namespace Memoria.FF8.Runtime;

public static class NativeBattleOrdinaryCommandRules
{
    public const int DarksideMultiplier = 3;
    public const int KamikazeMultiplier = 5;

    public static bool IsMoogleDance(BattleNativeAction? action)
    {
        return action is { KernelSection: 9, KernelIndex: 6, AttackType: 24, HitCount: 1 } &&
            action is { Command: 240, ActionId: 6 } or { Command: 38, ActionId: 255 } or { Command: 254, SummonEffect.Kind: GuardianEffectKind.MiniMog };
    }

    public static int DarksideCost(int maximumHitPoints) => maximumHitPoints / 10;
    public static int ProjectLevel(int currentLevel, byte power, int maximumLevel) => Math.Clamp(power * currentLevel / 8, 1, maximumLevel);
}

public sealed partial class BattleSession
{
    private void OnNativePlayerCommandSubmitted(BattleCombatant actor, byte command)
    {
        if (!actor.IsPlayer)
        {
            return;
        }
        StopTurnAdvance();
        if (command is not (0 or 254))
        {
            actor.NativeStatus1 &= 0xFF77FFFF;
        }
    }

    private void ResolveNativeLevelChange(BattleCombatant actor, BattleCombatant recipient, BattleActionPresentation command, BattleNativeAction native)
    {
        if (BlocksNativeLevelChange(recipient) || native.StatusAttack <= NextRandomByte())
        {
            MarkNativeContactFlags(0, 4);
            Log("Miss", actor.Id, recipient.Id, 0, $"{native.Name}: level change failed.");
            return;
        }
        int previousLevel = recipient.Level;
        int missingHp = recipient.MaximumHp - recipient.CurrentHp;
        int level = ProjectNativeLevel(native, recipient.Level);
        if (!CanRebindExpandedEnemyLevel(recipient, level))
        {
            Log("Miss", actor.Id, recipient.Id, 0, $"{native.Name}: the resulting level is unavailable in this battle.");
            return;
        }
        int? previousBand = recipient.ExpandedEnemyLevels!.Levels[previousLevel - 1].AiLevelBand;
        BattleLevelChange change = new(previousLevel, level);
        MarkNativeContactFlags(1, 0);
        recipient.BindNativeLevel(level);
        recipient.CurrentHp = native.AttackType == 16 ? recipient.MaximumHp - missingHp : Math.Min(recipient.CurrentHp, recipient.MaximumHp);
        if (definition.NativeDamagePreparation?.SuppressLevelChangeText != true)
        {
            QueueNativeSpecialText(actor, recipient, change.Format(), levelChange: change);
        }
        RecordNativeActionMemory(actor, recipient, command);
        Log("LevelChanged", actor.Id, recipient.Id, Math.Abs(level - previousLevel), $"{recipient.Name}: level {previousLevel} → {level}.");
        DispatchNativeActionCounter(recipient);
        if (previousBand is int band && band != recipient.ExpandedEnemyLevels!.Levels[level - 1].AiLevelBand)
        {
            RefreshExpandedLevelDrawSlots(recipient);
        }
    }

    private bool BlocksNativeLevelChange(BattleCombatant recipient)
    {
        return (recipient.NativeCombatantFlags & 0x8000) != 0 && definition.NativeDamagePreparation?.IgnoreLevelChangeImmunity != true;
    }

    private static bool IsNativeLevelCommand(BattleNativeAction action)
    {
        return action.AttackType is 13 or 16;
    }

    private int ProjectNativeLevel(BattleNativeAction action, int currentLevel)
    {
        return NativeBattleOrdinaryCommandRules.ProjectLevel(currentLevel, action.Power, definition.LevelRules.MaximumEnemyLevel);
    }

    private bool CanRebindExpandedEnemyLevel(BattleCombatant recipient, int level, IReadOnlyList<uint>? savedLocals = null)
    {
        if (recipient.IsPlayer || recipient.ExpandedEnemyLevels is not { } profile || recipient.Level < 1 || recipient.Level > profile.Levels.Length || level < 1 || level > profile.Levels.Length)
        {
            return false;
        }
        int currentBand = profile.Levels[recipient.Level - 1].AiLevelBand;
        int destinationBand = profile.Levels[level - 1].AiLevelBand;
        if (currentBand == destinationBand)
        {
            return true;
        }
        return recipient.NativeAi is { } ai && definition.EncounterId is int formation &&
            NativeBattleExpandedAi.EvaluateRebound(ai with { LevelBand = destinationBand }, definition.NativeActions, formation, savedLocals ?? recipient.AiVariables, recipient.AiActorReferences) == ExpandedAiAdmission.Supported;
    }

    private void RefreshExpandedLevelDrawSlots(BattleCombatant enemy)
    {
        ExpandedEnemyLevelProfile profile = enemy.ExpandedEnemyLevels ?? throw new InvalidDataException("Expanded level change lacks its installed level profile.");
        int band = profile.Levels[enemy.Level - 1].AiLevelBand;
        NativeBattleDrawSlot[] slots = profile.DrawBands[band].Select(slot => slot.Id >= 64 && guardianForces.TryGetValue(slot.Id - 64, out BattleGuardianForceVital? gf) && gf.Acquired ? slot with { Id = 0 } : slot).ToArray();
        enemy.RestoreDrawSlots(slots);
    }

    private void CompleteNativeOrdinaryCommand(BattleCombatant actor, BattleActionPresentation action)
    {
        if ((action.NativeQueuedCommand ?? action.NativeAction?.Command) != 31 || (NativeSavedStatusBits(actor) & 1) != 0)
        {
            return;
        }
        //4840E0 queues0/id7;48FE20 setsEject and494410 commitsHP0/KO before493840 removes the party record.
        actor.NativeStatus1 |= 0x10000;
        ApplyDamage(null, actor, actor.CurrentHp, "Kamikaze", false, bypassDamageLimit: true, cause: EncounterHpCause.HpCost);
        actor.NativeStatus1 &= ~0x10000u;
        actor.NativeStatus0 &= 0xFFDF;
        guardianForceCasts.Remove(actor.Id);
        actor.NativeStatus1 &= 0x7FFFFFFF;
        ReleaseNativeParticipant(actor);
        actor.NativeCombatantFlags = 0;
    }

    private void CompleteNativeOrdinaryCommandCost(BattleCombatant actor, BattleActionPresentation action)
    {
        if ((action.NativeQueuedCommand ?? action.NativeAction?.Command) is not (28 or 243) || (NativeSavedStatusBits(actor) & 1) != 0)
        {
            return;
        }
        //484180 queues0/id6 before poison, even after a missed Darkside attack. No formula/status RNG is consumed.
        int damage = NativeBattleOrdinaryCommandRules.DarksideCost(actor.MaximumHp);
        if (unchecked((uint)damage) >= unchecked((uint)actor.CurrentHp) && actor.NativeAi is not null && (actor.NativeCombatantFlags & 0x20) != 0)
        {
            StoreNativeActionMemory(actor, actor, BattleAbility.EnemyAbility, 0, 6, 0, 3);
        }
        ApplyDamage(null, actor, damage, "Darkside cost", false, bypassDamageLimit: true, cause: EncounterHpCause.HpCost);
    }

    private static ushort NextNativePlayerDeathCount(BattleCombatant actor)
    {
        ushort current = actor.NativeDeathCount ?? throw new NotSupportedException("Native player KO requires its actual saved death counter WORD146.");
        return unchecked((ushort)(current + 1));
    }
}
