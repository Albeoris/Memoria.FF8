using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public readonly record struct Ff7BattleActionVitals(uint Hp, uint MaxHp, ushort Mp, ushort MaxMp, uint Statuses, uint StatusImmunities = 0)
{
    public ushort OriginSavedStatuses { get; init; }
    public uint AbsoluteAddStatusImmunities { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ulong AbsoluteOriginAddStatusImmunities { get; init; }
}

public readonly record struct Ff7BattleActionReceipt(Ff7BattleActionVitals Source, Ff7BattleActionVitals Target, Ff7BattleDamageResult Damage, uint AddedStatuses, uint RemovedStatuses)
{
    internal uint NativePendingStatuses { get; init; }
    internal int? GuestDrainDamageBeforeRandomScale { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PlayerTheftAdmitted { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public sbyte? NativeResultMarker { get; init; }
    public uint AddedOriginBattleStatuses { get; init; }
    public uint RemovedOriginBattleStatuses { get; init; }
    public ushort AddedOriginSavedStatuses { get; init; }
    public ushort RemovedOriginSavedStatuses { get; init; }
    public bool OffensiveRevival { get; init; }
    public int SourceHitPointDamage { get; init; }
    public Ff7BattleParameterOperation? AddedParameterStatus { get; init; }
    public uint RemovedParameterStatus { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool WithdrawTarget { get; init; }
    public bool RemovePartyTarget { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ToggleTargetRow { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool SuppressNumericPopup { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public byte? TheftEffect { get; init; }
}

/// <summary>Resolves the native target transaction. The action owner publishes the receipt and spends costs once.</summary>
public static class Ff7NativeBattleActionResolver
{
    public const uint Death = 1;
    public const uint Sleep = 4;
    public const uint Poison = 8;
    public const uint Slow = 0x200;
    public const uint Darkness = 0x04000000;
    private const uint Stop = 0x400;

    private const uint PhysicalWakeStatuses = Sleep | 0x40 | 0x00400000;
    private const uint Petrify = 0x4000;
    private const uint SupportedRecordStatuses = Death | Sleep | Poison | Ff7NativeBattleStatuses.Sadness | Ff7NativeBattleStatuses.Fury | Slow | Stop | Darkness | Ff7NativeBattleStatuses.SupportedRecordStatuses | Ff7NativeBattleStatuses.Frog | Ff7NativeBattleStatuses.Small | Petrify;
    private const uint Peerless = 0x01000000;
    private const uint DeathForce = 0x10000000;
    private const uint Resist = 0x20000000;

    public static Ff7BattleAttack ReadItem(ushort itemId, IReadOnlyList<KernelSection> kernel)
    {
        return TryReadItem(itemId, kernel) ?? throw new NotSupportedException($"FFVII item {itemId} has no supported in-battle action.");
    }

    public static Ff7BattleAttack? TryReadItem(ushort itemId, IReadOnlyList<KernelSection> kernel)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ReadOnlySpan<byte> items = kernel.Single(section => section.Type == 4).Data.Span;
        if (items.Length != 128 * Ff7BattleAttack.RecordSize)
        {
            throw new InvalidDataException("FFVII battle item requires an original consumable record.");
        }
        if (itemId >= 128)
        {
            return null;
        }
        ReadOnlySpan<byte> item = items.Slice(itemId * Ff7BattleAttack.RecordSize, Ff7BattleAttack.RecordSize);
        Ff7BattleAttack record = Ff7BattleAttack.Read(item);
        if ((item[10] & 1) != 0 || !SupportsResidentAttack(record))
        {
            return null;
        }
        return record with { Accuracy = byte.MaxValue, CastingCost = 0 };
    }

    public static bool IsRevival(Ff7BattleAttack record) => Ff7NativeBattleStatuses.ReadRecordMode(record) == 1 && (ReadStatusMask(record) & Death) != 0 && (record.SpecialFlags & 0x900) != 0x900;

    public static bool CanTarget(Ff7BattleActionVitals target, Ff7BattleAttack? record)
    {
        bool dead = (target.Statuses & Death) != 0;
        return !dead || record is { AdditionalEffect: 0x1D } || record is { SpecialFlags: var flags } && (flags & 0x900) != 0x900;
    }

    public static bool TrySpendCastingCost(Ff7BattleActionVitals source, Ff7BattleAttack record, out Ff7BattleActionVitals remaining, uint sourceConditions = 0)
    {
        ArgumentNullException.ThrowIfNull(record);
        remaining = source;
        if ((sourceConditions & 0x400) != 0)
        {
            return true;
        }
        if (record.CastingCost > source.Mp || (record.CastingCost != 0 && (source.Statuses & 0x80) != 0))
        {
            return false;
        }
        remaining = source with { Mp = (ushort)(source.Mp - record.CastingCost) };
        return true;
    }

    public static bool TrySpendItem(IReadOnlyList<Ff7InventorySlot> inventory, ushort itemId, out Ff7InventorySlot[] remaining)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        remaining = Ff7NativeInventory.Normalize(inventory);
        int index = Array.FindIndex(remaining, slot => slot.ItemId == itemId);
        if (index < 0 || remaining[index].Quantity <= 0)
        {
            return false;
        }
        if (remaining[index].Quantity == 1)
        {
            remaining = [.. remaining.AsSpan(0, index), .. remaining.AsSpan(index + 1)];
        }
        else
        {
            remaining[index] = remaining[index] with { Quantity = remaining[index].Quantity - 1 };
        }
        return true;
    }

    public static Ff7BattleActionReceipt Resolve(Ff7BattleDamageActor sourceStats, Ff7BattleActionVitals source, Ff7BattleDamageActor targetStats, Ff7BattleActionVitals target, Ff7BattleDamageAction action, Ff7BattleAttack? record, Ff7BattleRng random, bool sameActor = false, uint originBattleStatuses = 0)
        => ResolveCore(sourceStats, source, targetStats, target, action, record, random, sameActor, false, null, originBattleStatuses);

    internal static Ff7BattleActionReceipt ResolvePlayerTheftContact(Ff7BattleDamageActor sourceStats, Ff7BattleActionVitals source, Ff7BattleDamageActor targetStats, Ff7BattleActionVitals target, Ff7BattleDamageAction action, Ff7BattleAttack? record, Ff7BattleRng random, bool sameActor, uint originBattleStatuses)
        => ResolveCore(sourceStats, source, targetStats, target, action, record, random, sameActor, false, null, originBattleStatuses, requestPlayerTheft: true);

    public static Ff7BattleActionReceipt ResolveGuestContact(Ff7BattleDamageActor sourceStats, Ff7BattleActionVitals source, Ff7BattleDamageActor targetStats, Ff7BattleActionVitals target, Ff7BattleDamageAction action, Ff7BattleAttack? record, Ff7BattleRng random, bool sameActor = false, IReadOnlyList<byte>? originStatusResistances = null, uint originBattleStatuses = 0, ushort originSourceStatuses = 0, ushort originTargetStatuses = 0, bool requestPlayerTheft = false)
    {
        action.ParameterOperation?.Validate();
        if ((action.GuestOriginBattleStatuses & ~Ff7GuestBattleStatuses.SupportedOwnedOriginBattle) != 0 || (action.GuestOriginSavedStatuses & ~Ff7OriginSavedStatusRules.Supported) != 0)
        {
            throw new NotSupportedException("The guest contact contains an unsupported source status operation.");
        }
        sourceStats = sourceStats with { OriginSavedStatuses = (ushort)(sourceStats.OriginSavedStatuses | source.OriginSavedStatuses | originSourceStatuses) };
        targetStats = targetStats with { OriginSavedStatuses = (ushort)(targetStats.OriginSavedStatuses | target.OriginSavedStatuses | originTargetStatuses) };
        source = source with { OriginSavedStatuses = sourceStats.OriginSavedStatuses };
        target = target with { OriginSavedStatuses = targetStats.OriginSavedStatuses };
        if (action.GuestGroupPetrifyMiss && !action.NativeReflectPending && (target.Statuses & Petrify) != 0)
        {
            return new(source, target, new(true, false, 0), 0, 0);
        }
        if (action.GuestTargetLevelPower != 0)
        {
            bool missed = action.GuestOriginStatusAttack <= random.NextByte();
            return new(source, target, new(missed, false, 0), 0, 0) { SuppressNumericPopup = true };
        }
        Ff7BattleActionReceipt receipt = ResolveCore(sourceStats, source, targetStats, target, action, record, random, sameActor, true, originStatusResistances, originBattleStatuses);
        if (receipt.Damage.Missed)
        {
            return receipt;
        }
        uint mask = action.GuestOriginBattleStatuses;
        uint blockedBattle = (uint)(target.AbsoluteOriginAddStatusImmunities >> 16);
        if (!action.Healing)
        {
            mask = (receipt.Target.Statuses & (Death | Petrify | Peerless | Resist)) == 0 ? mask & ~blockedBattle : 0;
        }
        uint changed = 0;
        ReadOnlySpan<uint> originStatusBits = [Ff7GuestBattleStatuses.OriginAura, Ff7GuestBattleStatuses.OriginCurse, Ff7GuestBattleStatuses.OriginFloat, 0x20000, 0x40000, Ff7GuestBattleStatuses.OriginDefend];
        foreach (uint bit in originStatusBits)
        {
            if ((mask & bit) == 0 || (originBattleStatuses & bit) != 0 && !action.Healing)
            {
                continue;
            }
            if (action.Healing || action.GuestOriginStatusAttack == 255)
            {
                changed |= bit;
                continue;
            }
            int resistanceIndex = System.Numerics.BitOperations.TrailingZeroCount(bit) + 8;
            int resistance = originStatusResistances?[resistanceIndex] ?? 100;
            int effective = action.GuestOriginStatusAttack + sourceStats.Magic / 4 - targetStats.MagicDefense / 4 - resistance;
            if (resistance < 200 && effective > 0 && (action.GuestOriginStatusAttack >= 250 || random.NextByte() <= 255 * effective / 100))
            {
                changed |= bit;
            }
        }
        int percent = Math.Max(0, action.GuestDrainStatusAttack - (originStatusResistances?[23] ?? 100));
        int drainDamage = receipt.GuestDrainDamageBeforeRandomScale ?? receipt.Damage.Damage;
        int sourceDamage = action.GuestDrainStatusAttack == 0 ? 0 : checked((int)Math.Clamp(-(long)drainDamage * percent / 100, -9999, 9999));
        if (((sourceStats.OriginSavedStatuses ^ targetStats.OriginSavedStatuses) & Ff7OriginSavedStatusRules.Zombie) != 0)
        {
            sourceDamage = -sourceDamage;
        }
        Ff7BattleActionVitals nextSource = ApplyDamage(receipt.Source, sourceDamage, false);
        ushort savedChanged = 0;
        bool zombiePresent = Ff7OriginSavedStatusRules.IsZombie(targetStats.OriginSavedStatuses);
        if ((action.GuestOriginSavedStatuses & Ff7OriginSavedStatusRules.Zombie) != 0)
        {
            if (action.Healing)
            {
                savedChanged = (ushort)(targetStats.OriginSavedStatuses & Ff7OriginSavedStatusRules.Zombie);
            }
            else if (!zombiePresent && (target.AbsoluteOriginAddStatusImmunities & Ff7OriginSavedStatusRules.Zombie) == 0 && (receipt.Target.Statuses & (Death | Petrify | Peerless | Resist)) == 0)
            {
                int resistance = originStatusResistances?[6] ?? 100;
                int attack = action.UsePhysicalStats ? sourceStats.Attack : sourceStats.Magic;
                int defense = action.UsePhysicalStats ? targetStats.Defense : targetStats.MagicDefense;
                int effective = action.GuestOriginStatusAttack + attack / 4 - defense / 4 - resistance;
                if (action.GuestOriginStatusAttack == 255 || resistance < 200 && effective > 0 && (action.GuestOriginStatusAttack >= 250 || random.NextByte() <= 255 * effective / 100))
                {
                    savedChanged = Ff7OriginSavedStatusRules.Zombie;
                }
            }
        }
        ushort addedSaved = action.Healing ? (ushort)0 : savedChanged;
        ushort removedSaved = action.Healing ? savedChanged : (ushort)0;
        if ((receipt.Target.Statuses & Death) != 0)
        {
            addedSaved = 0;
            removedSaved |= (ushort)(targetStats.OriginSavedStatuses & Ff7OriginSavedStatusRules.Zombie);
        }
        if (addedSaved != 0 && (receipt.Target.Statuses & Ff7NativeBattleStatuses.DeathSentence) != 0)
        {
            receipt = receipt with { Target = receipt.Target with { Statuses = receipt.Target.Statuses & ~Ff7NativeBattleStatuses.DeathSentence }, RemovedStatuses = receipt.RemovedStatuses | (target.Statuses & Ff7NativeBattleStatuses.DeathSentence), AddedStatuses = receipt.AddedStatuses & ~Ff7NativeBattleStatuses.DeathSentence };
        }
        receipt = receipt with { Target = receipt.Target with { OriginSavedStatuses = (ushort)((targetStats.OriginSavedStatuses | addedSaved) & ~removedSaved) } };
        if (sameActor)
        {
            nextSource = ApplyDamage(receipt.Target, sourceDamage, false);
        }
        Ff7BattleParameterOperation? addedParameter = null;
        uint removedParameter = 0;
        if (action.ParameterOperation is { } parameter)
        {
            if (!action.Healing && targetStats.ParameterStatus is { } existing && existing.SourceStatusMask != parameter.SourceStatusMask)
            {
                throw new NotSupportedException("Concurrent defensive parameter statuses require independent owners.");
            }
            if (action.Healing)
            {
                removedParameter = targetStats.ParameterStatus?.SourceStatusMask == parameter.SourceStatusMask ? parameter.SourceStatusMask : 0;
            }
            else if (targetStats.ParameterStatus is null && (blockedBattle & parameter.SourceStatusMask) == 0 && (target.Statuses & (Petrify | Peerless | Resist)) == 0)
            {
                int resistance = originStatusResistances?[parameter.ResistanceIndex] ?? 100;
                int attack = action.UsePhysicalStats ? sourceStats.Attack : sourceStats.Magic;
                int defense = action.UsePhysicalStats ? targetStats.Defense : targetStats.MagicDefense;
                int effective = action.GuestOriginStatusAttack + attack / 4 - defense / 4 - resistance;
                if (action.GuestOriginStatusAttack == 255 || resistance < 200 && effective > 0 && (action.GuestOriginStatusAttack >= 250 || random.NextByte() <= 255 * effective / 100))
                {
                    addedParameter = parameter;
                }
            }
        }
        Ff7BattleActionReceipt settled = receipt with
        {
            PlayerTheftAdmitted = requestPlayerTheft,
            Source = nextSource,
            Target = sameActor ? nextSource : receipt.Target,
            AddedOriginBattleStatuses = action.Healing ? 0 : changed,
            RemovedOriginBattleStatuses = receipt.RemovedOriginBattleStatuses | (action.Healing ? changed & originBattleStatuses : (changed & Ff7GuestBattleStatuses.OriginAura) != 0 ? originBattleStatuses & Ff7GuestBattleStatuses.OriginCurse : 0),
            AddedOriginSavedStatuses = addedSaved,
            RemovedOriginSavedStatuses = removedSaved,
            SourceHitPointDamage = sourceDamage,
            AddedParameterStatus = addedParameter,
            RemovedParameterStatus = removedParameter
        };
        return ApplyConditionImmunity(source, targetStats, target, action, settled);
    }

    private static Ff7BattleActionReceipt ResolveCore(Ff7BattleDamageActor sourceStats, Ff7BattleActionVitals source, Ff7BattleDamageActor targetStats, Ff7BattleActionVitals target, Ff7BattleDamageAction action, Ff7BattleAttack? record, Ff7BattleRng random, bool sameActor, bool guestContact, IReadOnlyList<byte>? originStatusResistances, uint originBattleStatuses = 0, bool requestPlayerTheft = false)
    {
        source = source with { OriginSavedStatuses = (ushort)(source.OriginSavedStatuses | sourceStats.OriginSavedStatuses) };
        target = target with { OriginSavedStatuses = (ushort)(target.OriginSavedStatuses | targetStats.OriginSavedStatuses) };
        action = Ff7NativeBattleDamage.BindSourceVitals(action, source.Hp, source.MaxHp);
        Ff7BattleActionReceipt receipt = ResolveCoreTransaction(sourceStats, source, targetStats, target, action, record, random, sameActor, guestContact, originStatusResistances, originBattleStatuses);
        receipt = CompletePhase4(receipt, record, action);
        if (requestPlayerTheft && !receipt.Damage.Missed)
        {
            receipt = receipt with { PlayerTheftAdmitted = true };
        }
        return guestContact ? receipt : ApplyConditionImmunity(source, targetStats, target, action, receipt);
    }

    private static Ff7BattleActionReceipt CompletePhase4(Ff7BattleActionReceipt receipt, Ff7BattleAttack? record, Ff7BattleDamageAction action)
        => receipt with
        {
            WithdrawTarget = !receipt.Damage.Missed && (record is { AdditionalEffect: 0x12 or 0x1B } || record is { AdditionalEffect: 0x23 } && (receipt.AddedStatuses & Death) != 0),
            RemovePartyTarget = !receipt.Damage.Missed && record is { AdditionalEffect: 0x11 or 0x12 },
            ToggleTargetRow = !receipt.Damage.Missed && record is { AdditionalEffect: 0x19 },
            TheftEffect = !receipt.Damage.Missed && record is { AdditionalEffect: 0x06 or 0x07 } ? record.AdditionalEffect : null,
            SuppressNumericPopup = !(action.ShowStatusMiss && receipt.Damage.Missed) && SuppressesNumbers(record, action)
        };

    private static bool SuppressesNumbers(Ff7BattleAttack? record, Ff7BattleDamageAction action)
    {
        return action.Formula == 0xB0 || record is { AdditionalEffect: 0x06 or 0x07, Power: 0 } || (record is { Power: 0 } || action.Formula == 0x83) && action.Power == 0 && action.BaseDamage is null && action.FixedDamage is null && action.FractionDenominator == 0;
    }

    private static Ff7BattleActionReceipt ApplyConditionImmunity(Ff7BattleActionVitals source, Ff7BattleDamageActor targetStats, Ff7BattleActionVitals target, Ff7BattleDamageAction action, Ff7BattleActionReceipt receipt)
    {
        if (!Ff7NativeBattleDamage.IsConditionImmune(targetStats, action))
        {
            return receipt with { NativePendingStatuses = 0 };
        }
        bool pendingStatuses = (receipt.NativePendingStatuses | receipt.AddedStatuses | receipt.RemovedStatuses | receipt.AddedOriginBattleStatuses | receipt.RemovedOriginBattleStatuses | receipt.AddedOriginSavedStatuses | receipt.RemovedOriginSavedStatuses | receipt.RemovedParameterStatus) != 0 || receipt.AddedParameterStatus is not null;
        bool missed = receipt.Damage.Missed || pendingStatuses || (action.NativeElements & 8) != 0;
        return new(source, target, new(missed, false, 0), 0, 0) { RemovePartyTarget = receipt.RemovePartyTarget, WithdrawTarget = receipt.WithdrawTarget, ToggleTargetRow = receipt.ToggleTargetRow, SuppressNumericPopup = receipt.SuppressNumericPopup, TheftEffect = receipt.TheftEffect, PlayerTheftAdmitted = receipt.PlayerTheftAdmitted };
    }

    private static Ff7BattleActionReceipt ResolveCoreTransaction(Ff7BattleDamageActor sourceStats, Ff7BattleActionVitals source, Ff7BattleDamageActor targetStats, Ff7BattleActionVitals target, Ff7BattleDamageAction action, Ff7BattleAttack? record, Ff7BattleRng random, bool sameActor, bool guestContact, IReadOnlyList<byte>? originStatusResistances, uint originBattleStatuses)
    {
        ArgumentNullException.ThrowIfNull(random);
        sourceStats = sourceStats with { OriginSavedStatuses = (ushort)(sourceStats.OriginSavedStatuses | source.OriginSavedStatuses) };
        targetStats = targetStats with { OriginSavedStatuses = (ushort)(targetStats.OriginSavedStatuses | target.OriginSavedStatuses) };
        source = source with { OriginSavedStatuses = sourceStats.OriginSavedStatuses };
        target = target with { OriginSavedStatuses = targetStats.OriginSavedStatuses };
        bool zombie = Ff7OriginSavedStatusRules.IsZombie(targetStats.OriginSavedStatuses);
        bool revival = action.RequiresKnockedOutTarget || (ReadStatusMask(record) & Death) != 0 && Ff7NativeBattleStatuses.ReadRecordMode(record) == 1;
        bool offensiveRevival = zombie && revival && target.Hp != 0 && (target.Statuses & Death) == 0;
        if (offensiveRevival)
        {
            action = action with { RequiresKnockedOutTarget = false, Healing = false, Formula = 0x22, Power = 0, BaseDamage = null, FixedDamage = null, FractionNumerator = 0, FractionDenominator = 0, MinimumDamage = 0 };
            record = record is null ? throw new InvalidDataException("Offensive revival requires its status transaction.") : record with { StatusMask = Death, StatusChange = 63 };
        }
        if (action.RequiresKnockedOutTarget && target.Hp != 0 && (target.Statuses & Death) == 0 || action.RequiredTargetLevelMultiple != 0 && targetStats.Level % action.RequiredTargetLevelMultiple != 0)
        {
            return new(source, target, new(true, false, 0), 0, 0);
        }
        int mode = Ff7NativeBattleStatuses.ReadRecordMode(record);
        uint mask = ReadStatusMask(record);
        if ((mask & targetStats.WeakStatuses) != 0)
        {
            action = action with { Affinity = action.Affinity | Ff7BattleDamageAffinity.Double };
        }
        if ((mask & targetStats.AbsorbedStatuses) != 0)
        {
            action = action with { Affinity = action.Affinity | Ff7BattleDamageAffinity.Absorb };
        }
        uint supportedStatuses = guestContact ? Ff7GuestBattleStatuses.SupportedBattleStatuses : SupportedRecordStatuses;
        action = ApplyFacingEffect(action, record, targetStats.NativeConditions);
        if (!SupportsRecordEffects(record, supportedStatuses))
        {
            throw new NotSupportedException($"FFVII attack has unsupported additional effect 0x{record?.AdditionalEffect ?? byte.MaxValue:X2} (modifier 0x{record?.AdditionalEffectModifier ?? byte.MaxValue:X2}, formula 0x{action.Formula:X2}) or status mask 0x{mask:X8}.");
        }
        bool admittedStatus = mask != 0 && RollStatus(record!, action, target.Statuses, targetStats.IsEnemy, random);
        bool targetEffect = record is { AdditionalEffect: 0x11 or 0x12 or 0x15 or 0x16 or 0x17 or 0x19 or 0x1C };
        bool originOperation = action.GuestProcessBattleStatuses != 0 || action.GuestOriginBattleStatuses != 0 || action.ParameterOperation is not null || action.GuestOriginSavedStatuses != 0;
        if (!admittedStatus && !originOperation && !targetEffect && action.Power == 0 && action.BaseDamage is null && action.FixedDamage is null && action.FractionDenominator == 0 && action.Formula is not (0x00 or 0x50))
        {
            return new(source, target, new(true, false, 0), 0, 0);
        }
        Ff7BattleDamageActor projectedTarget = targetStats with { Statuses = target.Statuses, CurrentHitPoints = target.Hp, MaximumHitPoints = target.MaxHp, CurrentMagicPoints = target.Mp, MaximumMagicPoints = target.MaxMp };
        Ff7BattleDamageAffinity affinity = action.GuestElementPercent is null or 100 ? Ff7NativeBattleDamage.TargetAffinity(projectedTarget, action) : Ff7BattleDamageAffinity.Normal;
        Ff7BattleDamageAction projectedAction = action with { HasStatusOperation = admittedStatus || originOperation, AddsStatuses = mode == 0 && (mask != 0 || originOperation), HasNativeTargetEffect = targetEffect };
        uint stagedMask = admittedStatus && (mode != 0 || (target.Statuses & Petrify) == 0) ? mask : 0;
        uint admittedMask = stagedMask;
        bool nullified = (affinity & Ff7BattleDamageAffinity.Nullify) != 0;
        bool instantDeath = (affinity & Ff7BattleDamageAffinity.InstantDeath) != 0;
        sbyte? marker = null;
        if ((affinity & Ff7BattleDamageAffinity.Absorb) != 0 && stagedMask != 0 && mode is 0 or 1)
        {
            mode ^= 1;
            if ((stagedMask & Death) != 0)
            {
                admittedMask &= ~Death;
                instantDeath = mode == 0;
                nullified = false;
                marker = instantDeath ? null : (sbyte)-3;
                projectedAction = projectedAction with { IgnoreNativeAffinity = true, AlwaysHits = instantDeath || action.AlwaysHits, Healing = !instantDeath };
            }
        }
        if (instantDeath)
        {
            bool fractional = action.Formula is 0x04 or 0x23 or 0x24 or 0x83;
            nullified = fractional && (random.NextByte() >> 3) >= action.Power;
            if (!nullified)
            {
                marker = -2;
                projectedAction = projectedAction with { Healing = false };
            }
        }
        Ff7BattleDamageResult damage;
        int? damageBeforeRandomScale = null;
        if (action.Formula == 0x08)
        {
            bool absorbed = marker is null && (affinity & Ff7BattleDamageAffinity.Absorb) != 0;
            marker = absorbed || zombie ? (sbyte)-2 : (sbyte)-3;
            nullified = false;
            damage = default;
        }
        else
        {
            damage = Ff7NativeBattleDamage.Resolve(sourceStats with { Statuses = source.Statuses, CurrentHitPoints = source.Hp, MaximumHitPoints = source.MaxHp, CurrentMagicPoints = source.Mp, MaximumMagicPoints = source.MaxMp }, projectedTarget, projectedAction, random, out damageBeforeRandomScale);
        }
        if (record is { AdditionalEffect: 0x19 } && action.Power == 0 && action.BaseDamage is null && action.FixedDamage is null && action.FractionDenominator == 0 && !admittedStatus && !originOperation && (record.SpecialFlags & 0x100) == 0 && !action.NativeReflectPending && (target.Statuses & Death) == 0)
        {
            damage = damage with { Missed = true };
        }
        if (damage.Missed || !CanTarget(target, record) || marker == -2 && (target.Statuses & Death) != 0)
        {
            return new(source, target, new(true, false, 0), 0, 0);
        }
        if (nullified)
        {
            bool miss = stagedMask != 0 || (action.NativeElements & 8) != 0;
            return new(source, target, new(miss, false, 0), 0, 0);
        }
        if (zombie && mode == 0)
        {
            admittedMask &= ~(Ff7NativeBattleStatuses.DeathSentence | (offensiveRevival ? 0u : Death));
        }
        if (admittedMask != 0 && mode is 0 or 2 && originStatusResistances is not null)
        {
            admittedMask = Ff7GuestBattleStatuses.ResistIncoming(admittedMask, target.Statuses, originStatusResistances, random);
        }
        uint statuses = ApplyStatuses(target, targetStats.IsEnemy, targetStats.NativeConditions, record, action.Formula, admittedMask, mode, action.IsItem, out uint pendingStatuses);
        if (marker == -2)
        {
            statuses |= Death;
        }
        // A successful accuracy roll alone cannot admit a death-only strike.
        // The individual row drives both the group fallback and its contact effects.
        if (!guestContact && !originOperation && !targetEffect && mode == 0 && mask == Death && action.Formula == 0x22 && action.Power == 0 && damage.Damage == 0 && marker is null && (statuses & Death) == 0)
        {
            return new(source, target, new(true, false, 0), 0, 0);
        }
        if (!action.RequiresKnockedOutTarget && (target.Statuses & (Petrify | Peerless)) != 0)
        {
            damage = damage with { Damage = 0 };
            damageBeforeRandomScale = null;
        }
        Ff7BattleActionVitals initialTarget = marker == -3 ? target with { Hp = target.MaxHp, Mp = target.MaxMp } : target;
        Ff7BattleActionVitals nextTarget = ApplyDamage(initialTarget with { Hp = action.RequiresKnockedOutTarget ? 0 : initialTarget.Hp, Statuses = statuses }, damage.Damage, action.TargetsMagicPoints);
        if ((guestContact || offensiveRevival || marker == -2) && (target.Statuses & Death) == 0 && (nextTarget.Statuses & Death) != 0)
        {
            nextTarget = nextTarget with { Hp = 0 };
        }
        Ff7BattleActionVitals nextSource = sameActor ? nextTarget : source;
        if (record is { SpecialFlags: var drainFlags } && (drainFlags & 0x10) == 0 && damage.Damage != 0)
        {
            int sign = Math.Sign(damage.Damage);
            if (((sourceStats.OriginSavedStatuses ^ targetStats.OriginSavedStatuses) & Ff7OriginSavedStatusRules.Zombie) != 0)
            {
                sign = -sign;
            }
            bool bothPools = (drainFlags & 0x20) == 0;
            long amount = Math.Abs((long)damage.Damage);
            int mpCredit = 0;
            if (bothPools || action.TargetsMagicPoints)
            {
                // Dual drain uses the MP-capped operand for the subsequent HP calculation.
                amount = Math.Min(amount, target.Mp);
                mpCredit = sign * (int)amount;
            }
            if (bothPools || !action.TargetsMagicPoints)
            {
                int hpCredit = sign * checked((int)Math.Min(amount, target.Hp));
                nextSource = ApplyDamage(nextSource, -hpCredit, false);
            }
            if (mpCredit != 0)
            {
                nextSource = ApplyDamage(nextSource, -mpCredit, true);
            }
            if (sameActor)
            {
                nextTarget = nextSource;
            }
        }
        if (damage.Damage != 0 && (action.LinkedMateriaEffects & (Ff7MateriaCommandEffect.AbsorbMp | Ff7MateriaCommandEffect.AbsorbHp)) != 0)
        {
            (int hp, int mp) = LinkedRecovery(action.LinkedMateriaEffects, damage.Damage, target.Hp, target.Mp);
            if ((action.LinkedMateriaEffects & Ff7MateriaCommandEffect.AbsorbMp) != 0)
            {
                nextSource = ApplyDamage(nextSource, -mp, true);
            }
            if ((action.LinkedMateriaEffects & Ff7MateriaCommandEffect.AbsorbHp) != 0)
            {
                nextSource = ApplyDamage(nextSource, -hp, false);
            }
            if (sameActor)
            {
                nextTarget = nextSource;
            }
        }
        return new(nextSource, nextTarget, damage, nextTarget.Statuses & ~target.Statuses, target.Statuses & ~nextTarget.Statuses)
        {
            NativePendingStatuses = pendingStatuses,
            NativeResultMarker = marker,
            GuestDrainDamageBeforeRandomScale = action.GuestDrainStatusAttack != 0 ? damageBeforeRandomScale : null,
            RemovedOriginSavedStatuses = (ushort)(target.OriginSavedStatuses & ~nextTarget.OriginSavedStatuses & Ff7OriginSavedStatusRules.Supported),
            OffensiveRevival = offensiveRevival,
            RemovedOriginBattleStatuses = admittedStatus && mode == 1 && Ff7NativeBattleStatuses.RemovesBeneficialStatuses(record) && ((target.Statuses & Peerless) == 0 && (action.IsItem || (target.Statuses & Resist) == 0) || record is { SpecialFlags: var dispelFlags } && (dispelFlags & 0x80) == 0) ? originBattleStatuses & Ff7GuestBattleStatuses.SupportedOwnedOriginBattle & Ff7GuestBattleStatuses.DispellableOriginBattle : 0
        };
    }

    internal static Ff7BattleDamageAction ApplyFacingEffect(Ff7BattleDamageAction action, Ff7BattleAttack? record, uint targetConditions)
    {
        if (record is { AdditionalEffect: 4, AdditionalEffectModifier: <= 1 } facing && ((targetConditions >> 7) & 1) == facing.AdditionalEffectModifier)
        {
            return action with { BackAttack = true };
        }
        return action;
    }

    public static (int Hp, int Mp) LinkedRecovery(Ff7MateriaCommandEffect effects, int damage, long targetHp, long targetMp)
    {
        int sign = Math.Sign(damage);
        long magnitude = Math.Abs((long)damage);
        int hp = (effects & Ff7MateriaCommandEffect.AbsorbHp) != 0 ? (int)Math.Min(magnitude / 10, targetHp) : 0;
        int mp = (effects & Ff7MateriaCommandEffect.AbsorbMp) != 0 ? (int)Math.Min(magnitude / 100, targetMp) : 0;
        return (sign * hp, sign * mp);
    }

    public static bool SupportsResidentAttack(Ff7BattleAttack record)
    {
        return (record.DamageCalculation == 8 || Ff7NativeBattleDamage.SupportsFormula(record.DamageCalculation)) && SupportsRecordEffects(record.AdditionalEffect is 0 or 5 ? record with { AdditionalEffect = byte.MaxValue } : record, SupportedRecordStatuses);
    }

    // The host has already consumed command-level operations such as repeated casting.
    // Only the recipient's status projection differs for a native contact on a guest.
    internal static bool SupportsGuestContact(Ff7BattleAttack? record)
        => SupportsRecordEffects(Ff7GuestBattleStatuses.ProjectIncoming(record), Ff7GuestBattleStatuses.SupportedBattleStatuses);

    private static bool SupportsRecordEffects(Ff7BattleAttack? record, uint supportedStatuses)
    {
        // The original 0x87 entry has no handler in any native damage-resolution phase.
        return (ReadStatusMask(record) & ~supportedStatuses) == 0 && record is null or { AdditionalEffect: byte.MaxValue } or { DamageCalculation: 0x6D, AdditionalEffect: 0x87 } or { AdditionalEffect: 4, AdditionalEffectModifier: <= 1 } or { AdditionalEffect: 0x06 or 0x07 or 0x09 or 0x11 or 0x12 or 0x15 or 0x16 or 0x17 or 0x19 or 0x1B or 0x1C or 0x1D or 0x23 };
    }

    private static uint ReadStatusMask(Ff7BattleAttack? record) => Ff7NativeBattleStatuses.ReadRecordMask(record);

    public static Ff7BattleActionReceipt ApplyPreparedHpDamage(Ff7BattleActionVitals source, Ff7BattleActionVitals target, Ff7BattleDamageResult damage)
    {
        if (damage.Missed)
        {
            return new(source, target, damage, 0, 0);
        }
        Ff7BattleActionVitals next = ApplyDamage(target, damage.Damage, false);
        return new(source, next, damage, next.Statuses & ~target.Statuses, target.Statuses & ~next.Statuses);
    }

    internal static Ff7BattleActionReceipt ApplyPreparedGuestContact(Ff7BattleActionVitals source, Ff7BattleActionVitals target, Ff7BattleActionReceipt prepared, Ff7BattleDamageAction action, bool sameActor)
    {
        if (prepared.Damage.Missed)
        {
            return new(source, target, prepared.Damage, 0, 0) { SuppressNumericPopup = prepared.SuppressNumericPopup };
        }
        uint statuses = (target.Statuses & ~prepared.RemovedStatuses) | prepared.AddedStatuses;
        bool offensiveRevival = prepared.OffensiveRevival;
        ushort originSaved = (ushort)((target.OriginSavedStatuses | prepared.AddedOriginSavedStatuses) & ~prepared.RemovedOriginSavedStatuses);
        Ff7BattleActionVitals next = ApplyDamage(target with { Hp = action.RequiresKnockedOutTarget && !offensiveRevival ? 0 : target.Hp, Statuses = statuses, OriginSavedStatuses = originSaved }, prepared.Damage.Damage, action.TargetsMagicPoints);
        if ((target.Statuses & Death) == 0 && (next.Statuses & Death) != 0)
        {
            next = next with { Hp = 0 };
        }
        Ff7BattleActionVitals nextSource = ApplyDamage(sameActor ? next : source, prepared.SourceHitPointDamage, false);
        return new(nextSource, sameActor ? nextSource : next, prepared.Damage, next.Statuses & ~target.Statuses, target.Statuses & ~next.Statuses)
        {
            NativeResultMarker = prepared.NativeResultMarker,
            AddedOriginBattleStatuses = prepared.AddedOriginBattleStatuses,
            RemovedOriginBattleStatuses = prepared.RemovedOriginBattleStatuses,
            AddedOriginSavedStatuses = prepared.AddedOriginSavedStatuses,
            RemovedOriginSavedStatuses = prepared.RemovedOriginSavedStatuses,
            OffensiveRevival = prepared.OffensiveRevival,
            SourceHitPointDamage = prepared.SourceHitPointDamage,
            SuppressNumericPopup = prepared.SuppressNumericPopup,
            AddedParameterStatus = prepared.AddedParameterStatus,
            RemovedParameterStatus = prepared.RemovedParameterStatus
        };
    }

    internal static Ff7BattleActionReceipt ApplyGuestItem(Ff7BattleActionVitals source, Ff7BattleActionVitals target, Ff7BattleGuestItemEffect effect, Ff7BattleDamageResult? prepared = null, bool nullifyRecovery = false)
    {
        if (effect.ReviveDivisor is not (0 or 4 or 8) || effect.FractionRecoveryLimit is 0 or > 60000 || effect.RecoveryMultiplier is not (1 or 2) || effect.MaximumHitPointFraction == 0 && effect.RecoveryMultiplier != 1 || effect.MaximumHitPointFraction > 16 || effect.MaximumHitPointFraction != 0 && effect.ReviveDivisor != 0 || (effect.RemoveStatuses & ~Ff7GuestBattleStatuses.SupportedHost) != 0 || (effect.RemoveStatuses & Death) != 0 || (effect.RemoveOriginSavedStatuses & ~Ff7OriginSavedStatusRules.Supported) != 0)
        {
            throw new NotSupportedException("Guest recovery requires an admitted original item effect.");
        }
        bool revive = effect.ReviveDivisor != 0;
        bool dead = target.Hp == 0 || (target.Statuses & Death) != 0;
        bool zombie = Ff7OriginSavedStatusRules.IsZombie(target.OriginSavedStatuses);
        bool offensiveRevival = revive && zombie && !dead;
        bool valid = dead == revive || offensiveRevival;
        int recovery = effect.MaximumHitPointFraction != 0 ? (int)Math.Min(effect.FractionRecoveryLimit, (long)target.MaxHp * effect.MaximumHitPointFraction / 16 * effect.RecoveryMultiplier) : effect.HitPoints;
        Ff7BattleDamageResult damage = prepared ?? new(!valid, false, offensiveRevival ? 0 : (zombie && !revive ? 1 : -1) * (revive ? Math.Max(1, (int)target.MaxHp / effect.ReviveDivisor) : recovery));
        if (nullifyRecovery)
        {
            damage = damage with { Damage = 0 };
        }
        if (damage.Missed || !valid || offensiveRevival && ((target.Statuses & (Petrify | Peerless | Resist | DeathForce)) != 0 || (target.StatusImmunities & Death) != 0))
        {
            return new(source, target, new(true, false, 0), 0, 0);
        }
        uint statuses = target.Statuses & ~(effect.RemoveStatuses | (revive && !offensiveRevival ? Death : 0u));
        if (offensiveRevival)
        {
            statuses |= Death;
        }
        ushort saved = (ushort)(target.OriginSavedStatuses & ~effect.RemoveOriginSavedStatuses);
        Ff7BattleActionVitals next = ApplyDamage(target with { Statuses = statuses, Hp = offensiveRevival ? 0 : target.Hp, OriginSavedStatuses = saved }, damage.Damage, false);
        return new(source, next, damage, next.Statuses & ~target.Statuses, target.Statuses & ~next.Statuses)
        {
            RemovedParameterStatus = effect.RemoveParameterStatuses,
            RemovedOriginSavedStatuses = (ushort)(target.OriginSavedStatuses & ~next.OriginSavedStatuses),
            OffensiveRevival = offensiveRevival
        };
    }

    private static bool RollStatus(Ff7BattleAttack record, Ff7BattleDamageAction action, uint targetStatuses, bool enemy, Ff7BattleRng random)
    {
        if (Ff7NativeBattleStatuses.ReadImprisonedType(record) is not null)
        {
            return true;
        }
        uint mask = ReadStatusMask(record);
        const uint guaranteedPartyStatuses = Ff7NativeBattleStatuses.Haste | Ff7NativeBattleStatuses.Shield | Ff7NativeBattleStatuses.Berserk;
        if (mask == (targetStatuses & Ff7NativeBattleStatuses.Frog) || mask == (targetStatuses & Ff7NativeBattleStatuses.Small) || !enemy && (mask & guaranteedPartyStatuses) != 0)
        {
            return true;
        }
        int threshold = (record.StatusChange & 0x3F) * 4;
        if (threshold >= 252)
        {
            return true;
        }
        threshold += threshold * action.MpTurboLevel / 10;
        if (action.Split && (record.TargetFlags & 0xC) != 4)
        {
            threshold = threshold * 2 / 3;
        }
        if (action.QuadraMagic)
        {
            threshold >>= 1;
        }
        int roll = (random.NextByte() * 100 >> 8) + 1;
        return roll < threshold;
    }

    private static uint ApplyStatuses(Ff7BattleActionVitals target, bool enemy, uint conditions, Ff7BattleAttack? record, byte formula, uint mask, int mode, bool item, out uint pendingStatuses)
    {
        uint immunity = target.StatusImmunities;
        if (!item && (target.Statuses & Resist) != 0)
        {
            immunity |= 0x5FFFFFFF;
        }
        if (!item && (target.Statuses & DeathForce) != 0)
        {
            immunity |= Death;
        }
        if ((target.Statuses & Peerless) != 0)
        {
            immunity |= 0x7FFFFFFF;
        }
        if ((immunity & 0x300) != 0)
        {
            immunity |= 0x300;
        }
        if (!enemy && mode == 1 && (mask & Death) != 0)
        {
            immunity &= ~Death;
        }
        if ((conditions & 0x1000) != 0)
        {
            immunity |= Death;
        }
        if (record is { SpecialFlags: var flags } && (flags & 0x80) == 0)
        {
            immunity = 0;
        }

        uint proposedAdd = mode == 0 && (target.Statuses & Petrify) == 0 ? mask : 0;
        uint add = proposedAdd & ~target.AbsoluteAddStatusImmunities;
        uint remove = mode == 1 ? mask : 0;
        if ((formula >> 4) is 1 or 6 or 10 or 11)
        {
            remove |= target.Statuses & PhysicalWakeStatuses;
        }
        if ((add & Slow) != 0)
        {
            remove |= Ff7NativeBattleStatuses.Haste;
        }
        if ((add & Ff7NativeBattleStatuses.Haste) != 0)
        {
            remove |= Slow;
        }
        if ((add & Ff7NativeBattleStatuses.Sadness) != 0)
        {
            if ((target.Statuses & Ff7NativeBattleStatuses.Fury) != 0)
            {
                add &= ~Ff7NativeBattleStatuses.Sadness;
                proposedAdd &= ~Ff7NativeBattleStatuses.Sadness;
            }
            remove |= Ff7NativeBattleStatuses.Fury;
        }
        if ((add & Ff7NativeBattleStatuses.Fury) != 0)
        {
            if ((target.Statuses & Ff7NativeBattleStatuses.Sadness) != 0)
            {
                add &= ~Ff7NativeBattleStatuses.Fury;
                proposedAdd &= ~Ff7NativeBattleStatuses.Fury;
            }
            remove |= Ff7NativeBattleStatuses.Sadness;
        }
        uint proposedToggle = mode == 2 ? mask : 0;
        uint toggle = proposedToggle & ~(target.AbsoluteAddStatusImmunities & ~target.Statuses);
        pendingStatuses = proposedAdd | remove | proposedToggle;
        return ((target.Statuses | (add & ~immunity)) & ~(remove & ~immunity)) ^ (toggle & ~immunity);
    }

    private static Ff7BattleActionVitals ApplyDamage(Ff7BattleActionVitals target, int damage, bool magicPoints)
    {
        if (magicPoints)
        {
            return target with { Mp = (ushort)Math.Clamp((long)target.Mp - damage, 0, target.MaxMp) };
        }
        uint hp = (uint)Math.Clamp((long)target.Hp - damage, 0, target.MaxHp);
        uint statuses = hp == 0 && target.Hp != 0 ? target.Statuses | Death : target.Statuses;
        if ((statuses & Death) != 0 && (target.StatusImmunities & Stop) == 0)
        {
            statuses &= ~Stop;
        }
        ushort originSaved = (statuses & Death) != 0 ? (ushort)(target.OriginSavedStatuses & ~Ff7OriginSavedStatusRules.Zombie) : target.OriginSavedStatuses;
        return target with { Hp = hp, Statuses = statuses, OriginSavedStatuses = originSaved };
    }
}
