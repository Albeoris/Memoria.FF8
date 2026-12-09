namespace Memoria.FF8.Runtime;

public enum BattleNativePlayerReaction
{
    Counter,
    AutoPotion,
    AngeloRush,
    AngeloRecover,
    AngeloReverse,
    AngeloPeriodic,
    AutomaticGuardian,
    PhoenixRevival
}

public static class NativeBattlePlayerReactionRules
{
    internal static IReadOnlyList<int> StandardHighMissingHpItems { get; } = [3, 1, 2, 4, 5, 9];

    public static bool CanReact(ushort saved, uint battle) => (saved & 5) == 0 && (battle & 0x4009) == 0;

    public static bool CanCounter(uint passives, bool enemy, bool physical) => enemy && physical && (passives & 4) != 0;

    public static bool HasAutoPotionCriticalHp(int hitPoints, int maximumHp, bool inclusive)
    {
        return hitPoints != 0 && BattleCombatant.IsBelowHitPointThreshold(hitPoints, maximumHp >> 1, inclusive);
    }

    public static bool CanAutoPotion(uint passives, bool damagedByOther) => damagedByOther && (passives & 0x40000) != 0;

    public static int SelectAutoPotionItem(int missing, Func<int, bool> available, IReadOnlyList<int>? highMissingHpItems = null)
    {
        if (missing <= 200)
        {
            return 0;
        }
        IReadOnlyList<int> choices = missing <= 1000 ? [1] : highMissingHpItems ?? StandardHighMissingHpItems;
        return choices.FirstOrDefault(available);
    }
}

public sealed partial class BattleSession
{
    private void InterpretNativePlayerReaction(BattleCombatant actor, int stage)
    {
        if (!actor.IsActive || actor.NativePlayerStatRules is null)
        {
            return;
        }
        if (stage == 3)
        {
            RunNativePlayerDeathSupport(actor);
            return;
        }
        if (stage != 2 || !NativeBattlePlayerReactionRules.CanReact(NativeSavedStatusBits(actor), NativeBattleStatusBits(actor)) || (actor.NativeCombatantFlags & 0x4000) != 0)
        {
            return;
        }
        uint flags = actor.NativePlayerStatRules.NativeStatusPassiveFlags ?? throw new NotSupportedException("Native player reactions require the equipped character-ability flags.");
        //48B5F0 clears B98/B99; B9E retains its physical byte until a primary commit.
        BattleCombatant? attacker = actor.LastAttackerId is { } id ? GetActor(id) : null;
        if (attacker is { IsPlayer: false } && (flags & 4) != 0)
        {
            byte attackClass = actor.LastNativeAction?.AttackType ?? throw new NotSupportedException("Native Counter requires the received attack's original class byte.");
            if (NativeBattlePlayerReactionRules.CanCounter(flags, enemy: true, physical: attackClass == 0))
            {
                QueueNativePlayerReaction(actor, BattleNativePlayerReaction.Counter, 1, 0, SelectBattleTarget(attacker, replacement: BattleTargetReplacement.UseCurrentBattlePolicy));
            }
        }
        RunNativePlayerDamageSupport(actor);
        if (!NativeBattlePlayerReactionRules.CanAutoPotion(flags, attacker != actor))
        {
            if (attacker == actor && participantCallbackObservations is not null)
            {
                diagnosticPreparedPlayerStage2SelfInputs = CaptureDiagnosticPlayerStage2SelfInputs(actor, flags);
            }
            return;
        }
        byte healing = actor.LastNativeHealing ?? throw new NotSupportedException("Native Auto-Potion requires the last primary commitment's healing byte.");
        if (healing != 0 || (NativeSavedStatusBits(actor) & 0x200) == 0)
        {
            return;
        }
        int missing = actor.MaximumHp - actor.CurrentHp;
        int item = SelectNativeAutoPotionItem(actor.Id, missing);
        if (item != 0)
        {
            QueueNativePlayerReaction(actor, BattleNativePlayerReaction.AutoPotion, 4, checked((ushort)item), SelectBattleTarget(actor));
        }
    }

    private int SelectNativeAutoPotionItem(string actorId, int missing)
    {
        IReadOnlyList<int>? configured = definition.StatusTimingPolicy?.AutoPotionHighMissingHpItems is { IsDefaultOrEmpty: false } policy ? policy : null;
        return NativeBattlePlayerReactionRules.SelectAutoPotionItem(missing, id => nativeItems.Any(stock => stock.ItemId == id && stock.Count != 0) &&
            (strategicActionUses is null || CanUseStrategicResource(actorId, BattleAbility.Item, id) ||
                UsesRedGiantRecoveryPolicy && definition.ActionDefinitions.FirstOrDefault(action => action.Ability == BattleAbility.Item && action.Id == id) is { } recovery &&
                CanUseStrategicTargetedResource(GetActor(actorId), recovery, GetActor(actorId))), configured);
    }

    private void QueueNativePlayerReaction(BattleCombatant actor, BattleNativePlayerReaction reaction, byte command, ushort id, BattleTargetRequest request)
    {
        BattleNativeAction native = FindNativeCommandAction(actor, command, id);
        ValidateNativeActionContract(native);
        if (command == 4)
        {
            byte targetFlags = native.TargetFlags.GetValueOrDefault();
            BattleTargetSelection selection = (targetFlags & 2) != 0 ? new BattleTargetSelection.RandomOnSide(actor.Side, samplesOriginalSlots: true) : request.Selection;
            request = new(selection, request.Eligibility, (targetFlags & 1) != 0 || request.AllowsKnockedOutAllies, BattleTargetReplacement.UseCurrentBattlePolicy);
        }
        BattleCombatant target = ResolveBattleTargets(request, sampleRandom: false).FirstOrDefault() ?? actor;
        BattleAbility ability = reaction == BattleNativePlayerReaction.Counter ? BattleAbility.Attack : reaction == BattleNativePlayerReaction.AutoPotion ? BattleAbility.Item : BattleAbility.EnemyAbility;
        BattleAttackCommand queued = new(actor.Id, target.Id, request, ability, id) { NativePlayerReaction = reaction, NativeQueuedCommand = command, NativeAction = native, ReservedNativeItemSlot = command == 4 ? ConsumeNativeItem(id) : null };
        if (reaction == BattleNativePlayerReaction.AutoPotion)
        {
            RecordStrategicActionUse(new BattleStrategicActionUse(actor.Id, BattleAbility.Item, id));
        }
        if (producingExpandedAiCallback)
        {
            ProduceExpandedAiCallbackCommand(queued);
            return;
        }
        //483400 bypasses4847F0: keep ATB and Defend/Charged, and do not run the compelled player-input selector.
        actor.IsBusy = true;
        actions.Enqueue(queued);
        Log("Queued", actor.Id, target.Id, id, $"{actor.Name}: {native.Name ?? reaction.ToString()} queued.");
    }

    private void ValidateNativePlayerReaction(BattleCombatant actor, BattleAbility ability, BattleNativeAction? native, BattleNativePlayerReaction? reaction)
    {
        if (reaction is null)
        {
            return;
        }
        uint? flags = actor.NativePlayerStatRules?.NativeStatusPassiveFlags;
        byte learned = definition.LimitProgress?.AngeloFlags ?? 0;
        bool supportOwner = reaction switch
        {
            BattleNativePlayerReaction.AutomaticGuardian when native is { Command: 245, ActionId: 1 } => definition.GuaranteesPhoenixRecovery || definition.EncounterId != 317 && PhoenixRecoveryUnlocked(),
            BattleNativePlayerReaction.PhoenixRevival => definition.GuaranteesPhoenixRecovery,
            BattleNativePlayerReaction.AngeloPeriodic or BattleNativePlayerReaction.AutomaticGuardian => nativeSupport is { EntryInitialized: true },
            _ => true
        };
        bool valid = actor.IsPlayer && supportOwner && (reaction switch
        {
            BattleNativePlayerReaction.Counter => flags.HasValue && ability == BattleAbility.Attack && native?.Command == 1 && native.ActionId == 0 && (flags & 4) != 0,
            BattleNativePlayerReaction.AutoPotion => flags.HasValue && ability == BattleAbility.Item && native?.Command == 4 && native.ActionId is 1 or 2 or 3 or 4 or 5 or 9 && (flags & 0x40000) != 0,
            BattleNativePlayerReaction.AngeloRush => (learned & 1) != 0 && ability == BattleAbility.EnemyAbility && HasNativeLimitFamily(actor.Id, BattleLimitFamily.Combine) && native?.Command == 240 && native.ActionId == 11,
            BattleNativePlayerReaction.AngeloRecover => (learned & 2) != 0 && ability == BattleAbility.EnemyAbility && HasNativeLimitFamily(actor.Id, BattleLimitFamily.Combine) && native?.Command == 240 && native.ActionId == 12,
            BattleNativePlayerReaction.AngeloReverse => (learned & 4) != 0 && ability == BattleAbility.EnemyAbility && HasNativeLimitFamily(actor.Id, BattleLimitFamily.Combine) && native?.Command == 240 && native.ActionId == 13,
            BattleNativePlayerReaction.AngeloPeriodic => ability == BattleAbility.EnemyAbility && native?.Command == 240 && native.ActionId is 12 or 13 or 14 && (learned & (native.ActionId == 12 ? 2 : native.ActionId == 13 ? 4 : 8)) != 0,
            BattleNativePlayerReaction.AutomaticGuardian => ability == BattleAbility.EnemyAbility && native?.Command == 245 && native.ActionId is 0 or 1 or 7 or 8 or 9 or 10,
            BattleNativePlayerReaction.PhoenixRevival => ability == BattleAbility.EnemyAbility && native?.Command == 0 && native.ActionId == 8,
            _ => false
        });
        if (!valid)
        {
            throw new InvalidDataException("Saved player reaction contradicts its native command and equipped passive ability.");
        }
    }
}
