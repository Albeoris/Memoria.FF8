using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;

namespace Memoria.FF8.Runtime;

public sealed record BattleSmartAttackPreview(string ActorId, string TargetId, BattleAbility Ability, int ActionId, string Name, int CastCount, bool ForcePhysical, string Revision, int? TargetIndex, double ExpectedDamage, double KillProbability)
{
    public string? DrawSourceId { get; init; }
    public int? DrawSourceIndex { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BattleRosterSlot? TargetSlot { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BattleRosterSlot? DrawSourceSlot { get; init; }
}

public sealed partial class BattleSession
{
    private const ushort SavedPoisonMask = 1 << (int)NativeStatusId.Poison;
    private readonly Dictionary<(string Actor, string Target, bool ForcePhysical), BattleSmartAttackPreview> smartPreviewCache = [];

    public BattleSmartAttackPreview PreviewSmartAttack(string actorId, string targetId, bool forcePhysical = false)
    {
        return PreviewSmartAttack(actorId, targetId, forcePhysical, retainPreview: true);
    }

    private BattleSmartAttackPreview PreviewSmartAttack(string actorId, string targetId, bool forcePhysical, bool retainPreview)
    {
        BattleCombatant actor = GetActor(actorId);
        BattleCombatant target = GetActor(targetId);
        string revision = SmartRevision(actor, target);
        var key = (actorId, targetId, forcePhysical);
        if (smartPreviewCache.TryGetValue(key, out BattleSmartAttackPreview? cached) && cached.Revision == revision)
        {
            return cached;
        }
        BattleSmartAttackPreview preview = SelectSmartAttack(actor, target, forcePhysical, null);
        if (retainPreview)
        {
            smartPreviewCache[key] = preview;
        }
        return preview;
    }

    /// <summary>Exercises the first available ordinary attack forecast during detached battle preparation.</summary>
    public void PrepareInitialAttackPreview()
    {
        BattleCombatant? actor = allies.Find(actor => actor.NativeActorIndex.HasValue && actor.Abilities.Contains(BattleAbility.Attack) && CanNativeBattleActorAct(actor) && !RequiresNativeCompelledCommand(actor));
        BattleCombatant? target = enemies.Find(target => target.IsActive && target.NativeActorIndex.HasValue && IsAvailableDrawSource(target));
        if (actor is null || target is null)
        {
            return;
        }
        try
        {
            _ = PreviewSmartAttack(actor.Id, target.Id, forcePhysical: false, retainPreview: false);
        }
        catch (NotSupportedException)
        {
            // Some equipped attack formulae require native state published later during entry.
        }
    }

    public void QueueSmartAttack(string actorId, string targetId, bool forcePhysical = false)
    {
        QueueSmartAttack(PreviewSmartAttack(actorId, targetId, forcePhysical));
    }

    public void QueueSmartAttack(BattleSmartAttackPreview preview)
    {
        BattleSmartAttackPreview current = PreviewSmartAttack(preview.ActorId, preview.TargetId, preview.ForcePhysical);
        if (current != preview)
        {
            throw new InvalidOperationException("The displayed Smart Attack choice changed; select the target again.");
        }
        if (preview.Ability is BattleAbility.Magic or BattleAbility.Draw)
        {
            pendingSmartAttack = preview;
            try
            {
                if (preview.DrawSourceId is { } source)
                {
                    QueueAction(preview.ActorId, source, BattleAbility.Draw, preview.ActionId, true, drawCastTargetId: preview.TargetId);
                }
                else
                {
                    QueueAction(preview.ActorId, preview.TargetId, BattleAbility.Magic, preview.ActionId, magicTargets: preview.CastCount > 1 ? Enumerable.Repeat(preview.TargetId, preview.CastCount).ToArray() : null);
                }
            }
            finally
            {
                pendingSmartAttack = null;
            }
        }
        else
        {
            QueueAttack(preview.ActorId, preview.TargetId);
        }
    }

    private BattleSmartAttackPreview? pendingSmartAttack;

    private static byte PhysicalCommand(BattleCombatant actor)
    {
        return actor.NativeCommandSlots.IsDefaultOrEmpty ? (byte)1 : actor.NativeCommandSlots[0];
    }

    private bool HasMugItem(BattleCombatant target)
    {
        if ((target.NativeCombatantFlags & 0x800) != 0 || target.NativeMug is not { Rate: > 0 } mug)
        {
            return false;
        }
        return Enumerable.Range(0, 4).Any(slot => mug.Item(target.Level, slot) is { Id: > 0, Count: > 0 });
    }

    public bool CanSmartCast(BattleCombatant actor, BattleCombatant target)
    {
        return magicVitals is not null && actor.MagicRecordId is int row && magicVitals.MagicSystem.AttackModes[row] == MagicAttackMode.SmartMagic && actor.IsPlayer && actor.IsAlive && IsEligibleDrawOpponent(actor, target) && PhysicalCommand(actor) is 1 or 12 && (actor.Abilities.Contains(BattleAbility.Magic) || actor.Abilities.Contains(BattleAbility.Draw)) && CanNativeBattleActorAct(actor) && !RequiresNativeCompelledCommand(actor) && (NativeSavedStatusBits(actor) & 0x10) == 0 && !HasStatus(actor, BattleStatusKind.Silence);
    }

    private BattleSmartAttackPreview SelectSmartAttack(BattleCombatant actor, BattleCombatant target, bool forcePhysical, string? reservation)
    {
        BattleDamageForecast physical = ForecastPhysical(actor, target);
        string physicalName = PhysicalCommand(actor) == 12 ? actor.NativeCommands.FirstOrDefault(binding => binding.Command == 12)?.Name ?? "Mug" : actor.NativeAttack?.Name ?? "Attack";
        BattleSmartAttackPreview result = new(actor.Id, target.Id, BattleAbility.Attack, 0, physicalName, 1, forcePhysical, SmartRevision(actor, target), target.NativeActorIndex, physical.ExpectedDamage, physical.KillProbability) { TargetSlot = target.Slot };
        if (!BattleSmartAttackSelector.ShouldConsiderMagic(forcePhysical, PhysicalCommand(actor) == 12 && HasMugItem(target), physical.KillProbability) || !CanSmartCast(actor, target))
        {
            return result;
        }
        List<BattleSmartAttackCandidate> candidates = [];
        foreach (BattleActionDefinition action in definition.ActionDefinitions.Where(action => IsSmartSpell(action) && (SupportsExpandedAction(action))))
        {
            if (NativeActionReflects(target, action.NativeAction!))
            {
                continue;
            }
            if (actor.Abilities.Contains(BattleAbility.Draw) && !IsPlayerCommandSealed(actor, 6) && nativeKnownMagic?.Contains(action.Id) == true)
            {
                foreach (BattleCombatant source in enemies.Where(source => IsEligibleDrawOpponent(actor, source) && source.NativeDrawSlots.Any(slot => slot.Id == action.Id) && PreviewDrawQuantity(actor, source, action.Id, 31) > 0))
                {
                    candidates.Add(new(action, 1, 0, 1, ForecastMagic(actor, target, action.NativeAction!, 1, source), source.Id, null, CanSmartApplyParameterStatus(actor, target, action.NativeAction!)));
                }
            }
            int available = actor.Abilities.Contains(BattleAbility.Magic) && !IsPlayerCommandSealed(actor, 2) ? GetAvailableMagicCasts(actor.Id, action.Id, reservation) : 0;
            if (available > 0)
            {
                int casts = NativeBattleMagicRepetition.PlayerCounts(ProjectDoubleStatus(NativeBattleStatusBits(actor)), available, actor.NativePlayerStatRules?.NativeStatusPassiveFlags ?? 0)[^1];
                if (UsesBloodMagic(actor.Id) && (long)casts * BattleBloodMagic.Cost(actor.MaximumHp) >= actor.CurrentHp)
                {
                    continue;
                }
                candidates.Add(new(action, available, actor.MagicStocks.FirstOrDefault(stock => stock.Id == action.Id)?.Count ?? 0, casts, ForecastMagic(actor, target, action.NativeAction!, casts), CanApplyParameterStatus: CanSmartApplyParameterStatus(actor, target, action.NativeAction!)));
            }
        }
        BattleSmartAttackPreview selected = BattleSmartAttackSelector.Select(result, candidates);
        return selected.DrawSourceId is { } sourceId ? selected with { DrawSourceSlot = GetActor(sourceId).Slot } : selected;
    }

    public static bool IsSmartSpell(BattleActionDefinition action)
    {
        if (action.Ability != BattleAbility.Magic || action.Id is < 1 or > NativeMagicStock.MaximumSpellId || !action.Available || action.Allies || action.AllTargets ||
            action.NativeAction is not { Command: 2, HitCount: 1, TargetFlags: byte flags } native ||
            (native.AttackType is not (2 or 22) && native.Formula is not { Damage: BattleActionDamageFormula.Magic, Statuses: BattleActionStatusOperation.Apply }) ||
            (native.Power == 0 && native.Formula?.TargetMissingHpPower is null) ||
            (flags & 0x30) != 0x10 || (flags & 2) != 0)
        {
            return false;
        }

        return native.Statuses0 switch
        {
            0 => native.Statuses1 is 0 or NativeBattleParameterRules.DefenseReductionStatus && action.Statuses is null or [],
            SavedPoisonMask => native.Statuses1 == 0 && action.Statuses is null or [] or [BattleStatusKind.Poison],
            _ => false
        };
    }

    private bool CanSmartApplyParameterStatus(BattleCombatant actor, BattleCombatant target, BattleNativeAction action)
    {
        uint mask = action.Statuses1;
        uint statuses = NativeBattleStatusBits(target);
        ushort saved = NativeSavedStatusBits(target);
        if (mask == 0 || (statuses & mask) != 0 || (saved & 5) != 0 || (statuses & (0x200000 | ActiveInvincibilityMask)) != 0 ||
            (action.Element & 8) != 0 && (statuses & 0x2000) != 0 ||
            BlocksAuthoredStatus(target, statuses, mask, battle: true) || !StatusStatRules.TryGetStatusId(false, mask, out NativeStatusId status))
        {
            return false;
        }
        bool reducesStat = definition.StatusStatModifiers.Any(modifier => modifier.Status == status &&
            EffectiveStat(target, modifier.Stat, saved, statuses | mask) < EffectiveStat(target, modifier.Stat, saved, statuses));
        return reducesStat && NativeStatusChanceSucceeds(target, (int)status - 8, actor.Magic, EffectiveStat(target, BattleStatId.Spirit), ResolveWeaponMagicPower(actor, action).StatusChance, null);
    }

    private string SmartRevision(BattleCombatant actor, BattleCombatant target)
    {
        string state = string.Join('|', actor.Id, target.Id, SmartIndexIdentity(target), actor.Attack, actor.Magic, actor.Luck, actor.WeaponId, actor.ModelId, actor.IsActive, actor.IsAlive, actor.NativeAttack, actor.NativePlayerStatRules?.NativeStatusPassiveFlags, string.Join(',', actor.NativePlayerStatRules?.MagicJunctions ?? []), string.Join(',', actor.NativeCommandSlots), string.Join(',', actor.Abilities), actor.MagicRecordId is int row ? magicVitals?.MagicSystem.AttackModes[row] : null, target.Defense, target.Spirit, target.Evasion, target.Luck, target.CurrentHp, target.IsActive, target.Untargetable, NativeSavedStatusBits(actor), NativeBattleStatusBits(actor), NativeSavedStatusBits(target), NativeBattleStatusBits(target), target.NativeCombatantFlags, string.Join(',', target.NativeStatusResistances), string.Join(',', target.ElementDefenses), GunbladeMode, magicVitals?.MagicSystem.InfiniteMagic, magicVitals?.MagicSystem.UnlimitedMagic, magicVitals?.MagicSystem.SharedMagicStock, string.Join(',', actor.MagicStocks.Select(stock => $"{stock.Id}:{stock.Count}:{GetAvailableMagicCasts(actor.Id, stock.Id)}")));
        state += "|" + target.MaximumHp + "|" + string.Join(',', definition.StatusStatModifiers);
        if (UsesBloodMagic(actor.Id))
        {
            state += $"|{actor.CurrentHp}|{actor.MaximumHp}";
        }
        state += "|" + string.Join(',', nativeKnownMagic?.Words ?? []) + "|" + string.Join(';', enemies.Select(source => $"{source.Id}:{SmartIndexIdentity(source)}:{source.Level}:{source.IsActive}:{source.IsAlive}:{source.IsEjected}:{source.Untargetable}:{string.Join(',', source.NativeDrawSlots.Select(slot => $"{slot.Id}:{slot.Resistance}"))}")) + "|" + actor.Level;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
    }

    private string SmartIndexIdentity(BattleCombatant actor) => actor.Slot?.ToString() ?? "";

    private BattleDamageForecast ForecastMagic(BattleCombatant actor, BattleCombatant target, BattleNativeAction native, int casts, BattleCombatant? drawSource = null)
    {
        uint statuses = NativeBattleStatusBits(target);
        ushort saved = NativeSavedStatusBits(target);
        bool immune = NativeMagicContactBlocked(native, saved, statuses);
        bool removesStatuses = native.Formula?.Statuses == BattleActionStatusOperation.Remove;
        bool canApplyPoison = !removesStatuses && native.Statuses0 == SavedPoisonMask;
        uint statusMask = removesStatuses ? 0 : native.Statuses1;
        int resistanceIndex = StatusStatRules.TryGetStatusId(false, statusMask, out NativeStatusId status) ? (int)status - 8 : -1;
        byte statusChance = ResolveWeaponMagicPower(actor, native).StatusChance;
        int[] powers = new int[casts];
        List<NativeMagicStock> stocks = actor.MagicStocks.Select(stock => new NativeMagicStock((byte)stock.Id, (byte)stock.Count)).ToList();
        int castsForFirstUse = NativeBattleMagicRepetition.AffordableCasts(casts, 1, actor.NativePlayerStatRules?.NativeStatusPassiveFlags ?? 0);
        for (int cast = 0; cast < casts; cast++)
        {
            powers[cast] = cast == 0 || actor.NativePlayerStatRules is null || actor.NativeGrowth is null ? actor.Magic : actor.NativePlayerStatRules.Project(stocks, actor.NativeGrowth).Magic;
            if (!UnlimitedMagic && !InfiniteMagic && !HasStockPreservingAbility(actor) && cast + 1 >= castsForFirstUse)
            {
                int index = stocks.FindIndex(stock => stock.SpellId == native.ActionId);
                if (index >= 0)
                {
                    stocks[index] = stocks[index] with { Count = (byte)Math.Max(0, stocks[index].Count - 1) };
                }
            }
        }
        return BattleActionForecaster.FromNativePhases(draw =>
        {
            if (drawSource is not null)
            {
                int quantity = PreviewDrawQuantity(actor, drawSource, native.ActionId, draw());
                if (quantity == 0)
                {
                    return 0;
                }
            }
            if (immune)
            {
                return 0;
            }
            int total = 0;
            ushort currentSavedStatuses = saved;
            uint currentStatuses = statuses;
            for (int cast = 0; cast < casts && total < target.CurrentHp; cast++)
            {
                int spirit = EffectiveStat(target, BattleStatId.Spirit, currentSavedStatuses, currentStatuses);
                int damageSpirit = NativeMagicDamageSpirit(target, currentSavedStatuses, currentStatuses);
                int damage = ForecastMagicHit(actor, target, native, powers[cast], damageSpirit, currentStatuses, draw(), target.CurrentHp - total);
                if (canApplyPoison && (currentSavedStatuses & SavedPoisonMask) == 0 &&
                    NativeStatusChanceSucceeds(target, (int)NativeStatusId.Poison, powers[cast], spirit, statusChance, draw) && !BlocksAuthoredStatus(target, currentStatuses, SavedPoisonMask, battle: false))
                {
                    currentSavedStatuses |= SavedPoisonMask;
                }
                if (resistanceIndex >= 0 && (currentStatuses & statusMask) == 0 &&
                    NativeStatusChanceSucceeds(target, resistanceIndex, powers[cast], spirit, statusChance, draw) && !BlocksAuthoredStatus(target, currentStatuses, statusMask, battle: true))
                {
                    currentStatuses |= statusMask;
                }
                if (drawSource is not null)
                {
                    damage = NativeBattleDrawRules.ScaleCast(damage, draw, definition.DrawPolicy?.Cast);
                }
                total += Math.Clamp(damage, (native.AttackFlags & 8) != 0 ? -60_000 : -9_999, NativePrimaryDamageLimit(native.AttackFlags));
            }
            return total;
        }, Math.Max(1, target.CurrentHp));
    }

    private BattleDamageForecast ForecastPhysical(BattleCombatant actor, BattleCombatant target)
    {
        BattleNativeAction? native = actor.NativeAttack;
        uint statuses = NativeBattleStatusBits(target);
        ushort saved = NativeSavedStatusBits(target);
        bool gunblade = IsGunbladeAttack(actor, BattleAbility.Attack);
        NativeBattleWeaponRandomBonus? randomBonus = gunblade ? null : ReadNativeAttackRandomBonus(actor, native);
        return BattleActionForecaster.FromNativePhases(draw =>
        {
            int CompleteDamage(int value)
            {
                if (randomBonus is not null)
                {
                    value = randomBonus.AddToSignedAmount(value, draw());
                }
                value = ApplyFinalStatusDamageMultiplier(actor, native, value);
                int maximum = ((native?.AttackFlags ?? 0) & 8) != 0 ? 60_000 : 9_999;
                return Math.Clamp(value, -maximum, NativePrimaryDamageLimit(native?.AttackFlags ?? 0));
            }

            if (((native?.Statuses1 ?? 0) & 0x4000000) == 0 && ((saved & 4) != 0 || (statuses & (0x180000 | ActiveInvincibilityMask)) != 0))
            {
                return CompleteDamage(0);
            }
            NativeGunbladeSharedPhysical? shared = definition.NativeDamageStages?.GunbladeSharedPhysical;
            bool redirected = native is not null && RedirectWeaponSetupAttackType(FindWeaponSetupPower(actor, native, native.Command));
            bool rollsCritical = (!gunblade && !redirected) || shared is not null;
            bool rollsPhysicalHit = rollsCritical || definition.NativeDamageStages?.GunbladeChecksAccuracy == true;
            bool checkMaximumHit = definition.NativeDamageStages?.MaximumHitChecksAccuracy == true;
            int hit = native?.Hit ?? actor.Hit;
            if (rollsPhysicalHit && !NativeBattleDamage.PhysicalHits(hit, actor.Luck, target.Evasion, PhysicalTargetLuck(target), NativeSavedStatusBits(actor), statuses, NativeBattleDamage.GuaranteesPhysicalHit(hit, statuses, checkMaximumHit) ? 0 : draw(), checkMaximumHit))
            {
                return CompleteDamage(0);
            }
            bool critical = rollsCritical && NativeBattleDamage.PhysicalCritical(native?.Critical ?? 0, actor.Luck, draw());
            int vitality = ReadNativePhysicalVitality(target, native, gunblade || redirected);
            int power = native is null ? actor.PhysicalPower : NativePhysicalFormulaPower(actor, target, native, gunblade ? (byte)253 : null);
            int damage = redirected ? ReadRedirectedWeaponDamage(actor, target, native!.Command, vitality, power, () => draw()).Damage
                : gunblade ? ReadTriggeredGunbladeDamage(actor, target, 253, vitality, power, NativeGunbladeAttack.ForecastTiming(GunbladeMode, HasStatus(actor, BattleStatusKind.Blind)), () => draw(), retainSelector: true)
                : CalculateNativePhysicalDamage(actor, native, vitality, power, draw());
            if ((statuses & 0x20) != 0)
            {
                damage = definition.NativeDamageStages?.ProtectScale?.Apply(damage) ?? (damage >> 1);
            }
            if ((statuses & 0x800000) != 0)
            {
                damage *= 2;
            }
            if (critical)
            {
                damage = shared?.ScaleCritical(damage, gunblade ? (byte)253 : native?.Command ?? 1) ?? damage * 2;
            }
            if (NativePhysicalZombieMitigation(actor, saved))
            {
                damage >>= 1;
            }
            if (native is not null)
            {
                damage = ModifyNativeElement(target, native, damage, true, NativePhysicalElementPercent(actor, native, gunblade ? (byte)253 : null));
            }
            else if (actor.ElementAttack != 0)
            {
                int element = System.Numerics.BitOperations.TrailingZeroCount((uint)actor.ElementAttack);
                damage = NativeBattleDamage.Element(damage, (byte)actor.ElementAttack, target.ElementDefenses[element], true, actor.ElementAttackPercent);
            }
            return CompleteDamage(damage);
        }, Math.Max(1, target.CurrentHp));
    }

    private int ForecastMagicHit(BattleCombatant actor, BattleCombatant target, BattleNativeAction native, int magic, int spirit, uint statuses, byte roll, int? remainingHp = null)
    {
        (int initialPower, native) = PrepareNativeFormulaOperands(actor, native);
        (initialPower, native, bool ignoreSpirit) = PrepareSharedMagicDispatch(actor, native, initialPower, remainingHp ?? target.CurrentHp, target.MaximumHp);
        (int power, byte statusChance) = ResolveWeaponMagicPower(actor, native, initialPower);
        int damage = CalculateSharedMagicFormula(actor, native, magic, native.AttackType == 22 || ignoreSpirit ? 0 : spirit, initialPower, power, roll);
        return ApplyNativeLevelMatchedMagicDamage(actor, target, native.Command, statusChance, ForecastMagicMitigation(target, native, damage, statuses));
    }

    private int ForecastMagicMitigation(BattleCombatant target, BattleNativeAction native, int damage, uint statuses)
    {
        return ApplySharedMagicTargetDefense(target, native, damage, statuses);
    }
}
