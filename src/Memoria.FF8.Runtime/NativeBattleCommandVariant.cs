using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public enum NativeBattleCommandVariantKind
{
    Theft,
    WeaponAttack,
    RepeatedWeaponAttack,
    RearFacing
}

public sealed record NativeBattleCommandVariant(byte Command, ushort ActionId, NativeBattleCommandVariantKind Kind)
{
    public byte? Sequence { get; init; }
    public int? DamagePercent { get; init; }
    public int? HitAdjustment { get; init; }
    public string? RequiredAbility { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeRearFacingRule? RearFacing { get; init; }

    public void Validate()
    {
        bool validKind = Kind switch
        {
            NativeBattleCommandVariantKind.Theft => Command is >= 23 and <= 38 and not 28 && Sequence is null && DamagePercent is null && HitAdjustment is null && RequiredAbility is null,
            NativeBattleCommandVariantKind.WeaponAttack => Command is >= 23 and <= 38 and not 28 && Sequence is > 0 and < 32 && DamagePercent is >= 0 and <= 1000 && HitAdjustment is >= -255 and <= 255 && RequiredAbility is null,
            NativeBattleCommandVariantKind.RepeatedWeaponAttack => Command == 1 && ActionId == 0 && Sequence is > 0 and < 32 && DamagePercent is null && HitAdjustment is null && NativeGuardianForceAbilityExtension.IsStableIdentity(RequiredAbility),
            NativeBattleCommandVariantKind.RearFacing => Command is >= 23 and <= 34 and not 28 && Sequence is null && DamagePercent is null && HitAdjustment is null && RequiredAbility is null && RearFacing is not null,
            _ => false
        };
        RearFacing?.Validate();
        if (!validKind || RearFacing is not null && Kind != NativeBattleCommandVariantKind.RearFacing)
        {
            throw new InvalidDataException("A native command variant requires a supported command, selector and operation.");
        }
    }

    public bool Matches(BattleNativeAction action)
    {
        return action.Command == Command && action.ActionId == ActionId && (Kind switch
        {
            NativeBattleCommandVariantKind.Theft => action is { KernelSection: 10, AttackType: 0, HitCount: 1, Element: 0, Statuses0: 0, Statuses1: 0, Formula: null },
            NativeBattleCommandVariantKind.WeaponAttack => action is { KernelSection: 4, HitCount: 1 },
            NativeBattleCommandVariantKind.RepeatedWeaponAttack => action is { KernelSection: 4, HitCount: 1 },
            NativeBattleCommandVariantKind.RearFacing => action is { KernelSection: 10, AttackType: 1, Power: 0, HitCount: 1, AttackFlags: 0x23, Element: 0, StatusAttack: 255, Statuses0: 0, Statuses1: NativeRearFacingRule.Status, Formula: null },
            _ => false
        });
    }

    public int ApplyDamage(int damage) => checked((int)((long)damage * DamagePercent!.Value / 100));
    public byte ApplyHit(byte hit) => checked((byte)Math.Clamp(hit + HitAdjustment!.Value, 0, 255));
}
