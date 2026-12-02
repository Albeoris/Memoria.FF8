using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattlePercentageMaximumHp(byte AttackType, ushort CasterSavedStatus);
public sealed record NativeBattleResistanceShift([property: JsonRequired] ushort SavedStatus, [property: JsonRequired] byte Shift);
public sealed record NativeBattlePercentageResistance(byte AttackType, ImmutableArray<NativeBattleResistanceShift> Shifts);
public sealed record NativeBattlePreparedWeaponPower([property: JsonRequired] NativeBattleWeaponSelector Weapon, [property: JsonRequired] byte BasePower, [property: JsonRequired] byte AddPower);
public sealed record NativeBattleGuardianMagicOperand([property: JsonRequired] int GuardianForce, [property: JsonRequired] byte BasePower, byte AddPower = 0, byte? BattleStatusLow = null, byte? StatusAttack = null);

/// <summary>Selected changes at the native damage preparation and percentage formula boundaries.</summary>
public sealed record NativeBattleDamagePreparation
{
    public bool BypassPercentageImmunity { get; init; }
    public ImmutableArray<NativeBattlePercentageMaximumHp> MaximumHp { get; init; } = [];
    public ImmutableArray<NativeBattlePercentageResistance> Resistance { get; init; } = [];
    public ImmutableArray<NativeBattlePreparedWeaponPower> MagicWeaponPower { get; init; } = [];
    public ImmutableArray<NativeBattlePreparedWeaponPower> ItemWeaponPower { get; init; } = [];
    public ImmutableArray<NativeBattleGuardianMagicOperand> GuardianMagic { get; init; } = [];

    public int ApplyPercentageResistance(int damage, byte attackType, ushort targetSavedStatus, bool enemy)
    {
        if (enemy && Resistance.FirstOrDefault(rule => rule.AttackType == attackType) is { } resistance)
        {
            foreach (NativeBattleResistanceShift shift in resistance.Shifts)
            {
                if ((targetSavedStatus & shift.SavedStatus) != 0)
                {
                    damage >>= shift.Shift;
                }
            }
        }
        return damage;
    }
}
