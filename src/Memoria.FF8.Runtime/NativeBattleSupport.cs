using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Kernel29 byte15, copied to BYTE1CF8B23 and used by482F70/482F80.</summary>
public sealed record NativeBattleSupportRules([property: JsonRequired] byte Cooldown);

/// <summary>Battle-local482F70/482F80 owners, independent of gameplay or graphics frame counts.</summary>
public sealed record NativeBattleSupportState([property: JsonRequired] bool EntryInitialized, [property: JsonRequired] ushort Cooldown, [property: JsonRequired] byte GilgameshUsed)
{
    [JsonRequired]
    public byte? SelectedAction { get; init; }
    [JsonIgnore]
    public BattleTargetRequest? SelectedTargets { get; init; }
}

public sealed partial class BattleSession
{
    private sealed class NativeSupportClock
    {
        internal bool EntryInitialized { get; set; }
        internal ushort Cooldown { get; set; }
        internal byte GilgameshUsed { get; set; }
        internal byte? SelectedAction { get; set; }
        internal BattleTargetRequest? SelectedTargets { get; init; }

        internal NativeBattleSupportState Capture()
        {
            return new(EntryInitialized, Cooldown, GilgameshUsed) { SelectedAction = SelectedAction, SelectedTargets = SelectedTargets };
        }
    }

    private NativeSupportClock? nativeSupport;

    private bool AllowsAutomaticSummon(GuardianAutoSummon kind)
    {
        if (definition.MagicVitals is not { } vitals || vitals.GetAutomaticGuardianId(kind) is not int id)
        {
            return true;
        }
        // HP and acquisition can change during battle. The entry record owns the passive toggle.
        return !vitals.IsGuardianRemoved(id) && !vitals.GuardianForces[id].AutoSummonDisabled &&
            guardianForces.TryGetValue(id, out BattleGuardianForceVital? guardian) && guardian is { Acquired: true, HitPoints: > 0 };
    }

    private int? AutomaticSummonDamage(GuardianAutoSummon kind)
    {
        return definition.MagicVitals is { } vitals && vitals.GetAutomaticGuardianId(kind) is int id
            ? vitals.GetGuardianDefinition(id)!.DamagePower
            : null;
    }

    public bool HasNativeGilgameshSupport => nativeSupport is not null && AllowsAutomaticSummon(GuardianAutoSummon.Gilgamesh) &&
        (definition.NativeSavedBattleFlagsKnownMask & NativeBattleSupportPolicy.GilgameshUnlock) != 0 &&
        NativeBattleSupportPolicy.HasGilgameshUnlock(CurrentNativeSavedBattleFlags(), HasAcquiredGuardianForce);

    /// <summary>Finds the installed Odin effect for an eligible entry or an already selected automatic summon.</summary>
    public ushort? FindOdinEffectForPreparation()
    {
        if (nativeSupport is null || Outcome != BattleOutcome.Active)
        {
            return null;
        }
        if (nativeSupport.EntryInitialized)
        {
            if (ActiveAction is { NativePlayerReaction: BattleNativePlayerReaction.AutomaticGuardian, NativeAction: { Command: 245, ActionId: 0 } active })
            {
                return active.MagicId;
            }
            return actions.FirstOrDefault(command => command is { NativePlayerReaction: BattleNativePlayerReaction.AutomaticGuardian, NativeAction: { Command: 245, ActionId: 0 } })?.NativeAction?.MagicId;
        }
        const byte entryFlags = NativeBattleSupportPolicy.OdinUnlock | NativeBattleSupportPolicy.GilgameshUnlock;
        if ((definition.NativeSavedBattleFlagsKnownMask & entryFlags) != entryFlags || definition.NativeSavedBattleFlags is null ||
            !AllowsAutomaticSummon(GuardianAutoSummon.Odin) || !NativeBattleSupportPolicy.HasOdinUnlock(CurrentNativeSavedBattleFlags(), HasAcquiredGuardianForce) || IsGuardianSummonOccupied ||
            !allies.Any(actor => actor.IsActive && actor.Slot.HasValue) || !enemies.Any(actor => actor.IsAlive && !actor.Untargetable) || CheckNativeOdinTargets() != true)
        {
            return null;
        }
        BattleNativeAction? action = installedActions.FindNative(245, 0, crisis: null);
        return IsExpandedAutomaticGuardianAction(action) ? action!.MagicId : null;
    }

    private void InitializeNativeSupportState()
    {
        nativeSupport = definition.NativeSupportRules is null ? null : new();
    }

    private void RestoreNativeSupport(NativeBattleSupportState? saved)
    {
        if ((saved is null) != (definition.NativeSupportRules is null) || saved is { GilgameshUsed: > 1 } || saved is { EntryInitialized: true } && saved.Cooldown > definition.NativeSupportRules!.Cooldown || saved is { EntryInitialized: false } && (saved.Cooldown != 0 || saved.GilgameshUsed != 0 || saved.SelectedAction is not null || saved.SelectedTargets is not null))
        {
            throw new InvalidDataException("Native support callback state differs from its original battle-local owners.");
        }
        nativeSupport = saved is null ? null : new NativeSupportClock
        {
            EntryInitialized = saved.EntryInitialized,
            Cooldown = saved.Cooldown,
            GilgameshUsed = saved.GilgameshUsed,
            SelectedAction = saved.SelectedAction,
            SelectedTargets = saved.SelectedTargets
        };
    }

    private void ValidateNativeSupportEntryOwner()
    {
        if (nativeSupport is { } support && Presentation?.Graphics is { } graphics && support.EntryInitialized != graphics.EntryReady)
        {
            throw new InvalidDataException("Native support initialization differs from its original entry callback completion.");
        }
    }

    private BattleCombatant NativeSupportActor()
    {
        return allies.Where(actor => actor.IsActive && actor.Slot.HasValue).OrderBy(actor => actor.Slot!.Value.Position).FirstOrDefault() ?? throw new NotSupportedException("Native486080 requires an allocated party actor for support invocation.");
    }

    private byte NativeSupportFlags(byte mask)
    {
        if ((definition.NativeSavedBattleFlagsKnownMask & mask) != mask)
        {
            throw new NotSupportedException("Native automatic support requires its actual saved1CFE97A flags.");
        }
        return CurrentNativeSavedBattleFlags();
    }

    private void InitializeNativeSupportCallbacks()
    {
        if (nativeSupport is not { EntryInitialized: false })
        {
            return;
        }
        byte flags = NativeSupportFlags(0x0A);
        bool hasGuardianLevel = HasAcquiredGuardianForce;
        //47CCB0 case3 calls482E00,4831F0,482F70 in this order.
        if (AllowsAutomaticSummon(GuardianAutoSummon.Odin) && NativeBattleSupportPolicy.RollOdin(flags, hasGuardianLevel, IsGuardianSummonOccupied, NativeOdinTargetsEligible, NextRandomByte))
        {
            QueueNativeAutomaticGuardian(0);
        }
        byte gilgameshUsed = 0;
        if (AllowsAutomaticSummon(GuardianAutoSummon.Gilgamesh) && NativeBattleSupportPolicy.RollGilgamesh(flags, hasGuardianLevel, IsGuardianSummonOccupied, false, true, NextRandomByte) is byte gilgamesh)
        {
            QueueNativeAutomaticGuardian(gilgamesh);
            gilgameshUsed = 1;
        }
        nativeSupport.EntryInitialized = true;
        nativeSupport.Cooldown = definition.NativeSupportRules!.Cooldown;
        nativeSupport.GilgameshUsed = gilgameshUsed;
    }

    private bool NativeOdinTargetsEligible() => CheckNativeOdinTargets() ?? throw new NotSupportedException("Native Odin admission requires the monster's actual40-byte resistance bank.");

    private bool? CheckNativeOdinTargets()
    {
        if (AutomaticSummonDamage(GuardianAutoSummon.Odin).HasValue)
        {
            return enemies.Any(actor => actor.IsActive && actor.IsAlive && !actor.Untargetable);
        }
        IEnumerable<BattleCombatant> candidates = enemies.Where(actor => actor.IsActive);
        foreach (BattleCombatant actor in candidates)
        {
            //48C5C0 marks an unallocated physical monster slot KO;482E00 never reads its resistance.
            if ((NativeSavedStatusBits(actor) & 1) != 0)
            {
                continue;
            }
            if (actor.MutableNativeStatusResistances is not { Length: 40 } resistances)
            {
                return null;
            }
            //1D27E28 is enemy0 actor+168, resistance bank+24 (base+144).
            if (resistances[24] >= 200)
            {
                return false;
            }
        }
        return true;
    }

    private void QueueNativeAutomaticGuardian(byte id)
    {
        NativeSupportClock state = nativeSupport ?? throw new InvalidOperationException("Native automatic support lacks its battle-local selector owner.");
        state.SelectedAction = id;
        QueueExpandedAutomaticGuardian(id);
    }

    public static BattleNativeAction NativePhoenixRevivalAction()
    {
        //48FE20 command0/8 sets element0, status attack255, saved status1 and battle status0 before491940.
        //This executable command has no kernel record; empty immutable records express that source explicitly.
        return new(0, 8, -1, -1) { MagicId = 0, AttackType = 5, Power = 0, HitCount = 1, TargetFlags = null, AttackFlags = 3, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 255, Statuses0 = 1, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = ImmutableArray<byte>.Empty, SupplementalRecord = ImmutableArray<byte>.Empty };
    }
}
