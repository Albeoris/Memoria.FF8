using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattlePercentageMaximumHp(byte AttackType, ushort CasterSavedStatus);
public sealed record NativeBattleResistanceShift([property: JsonRequired] ushort SavedStatus, [property: JsonRequired] byte Shift);
public sealed record NativeBattlePercentageResistance(byte AttackType, ImmutableArray<NativeBattleResistanceShift> Shifts);
public sealed record NativeBattlePreparedWeaponPower([property: JsonRequired] NativeBattleWeaponSelector Weapon, [property: JsonRequired] byte BasePower, [property: JsonRequired] byte AddPower);
public sealed record NativeBattleGuardianMagicOperand([property: JsonRequired] int GuardianForce, [property: JsonRequired] byte BasePower, byte AddPower = 0, byte? BattleStatusLow = null, byte? StatusAttack = null);

public sealed record NativeBattleMagicDispatchRule([property: JsonRequired] int DrainSpiritGuardianForce, [property: JsonRequired] int PetrifyReplacementGuardianForce, [property: JsonRequired] byte ReplacementBattleStatusByte);
public sealed record NativeBattleMissingHpMagicRule([property: JsonRequired] byte Power, [property: JsonRequired] int PartyBonus, [property: JsonRequired] NativeBattleWeaponSelector Equipped, [property: JsonRequired] int EquippedBonus);
public sealed record NativeBattleMagicBaseScale([property: JsonRequired] uint RequiredBattleStatus, [property: JsonRequired] uint ExcludingBattleStatus, [property: JsonRequired] int Multiplier, [property: JsonRequired] int RightShift,
    [property: JsonRequired] int GuardianForce, [property: JsonRequired] byte Command, [property: JsonRequired] byte ElementMask, [property: JsonRequired] int GuardianMultiplier, [property: JsonRequired] bool ReplaceEnemyHalf);
public sealed record NativeBattleZombieMagicRule([property: JsonRequired] byte ElementMask, [property: JsonRequired] int Defense, [property: JsonRequired] uint SkipElementBattleStatus, [property: JsonRequired] int AdditionalShift);
public sealed record NativeBattleDeathMagicWeapon([property: JsonRequired] NativeBattleWeaponSelector Equipped, [property: JsonRequired] byte Power, [property: JsonRequired] byte AddChance);

public sealed record NativeBattleElapsedMagicWeapon([property: JsonRequired] NativeBattleWeaponSelector Equipped, [property: JsonRequired] byte Power, [property: JsonRequired] int Multiplier, [property: JsonRequired] int RightShift, [property: JsonRequired] int Maximum);
public sealed record NativeBattleLevelMatchedMagic([property: JsonRequired] byte Command, [property: JsonRequired] byte StatusAttack, [property: JsonRequired] int SavedCharacterRecord, [property: JsonRequired] byte FirstWeapon, [property: JsonRequired] ImmutableArray<byte> Multipliers);

/// <summary>Selected changes at the native damage preparation and percentage formula boundaries.</summary>
public sealed record NativeBattleDamagePreparation
{
    public bool BypassPercentageImmunity { get; init; }
    public ImmutableArray<NativeBattlePercentageMaximumHp> MaximumHp { get; init; } = [];
    public ImmutableArray<NativeBattlePercentageResistance> Resistance { get; init; } = [];
    public ImmutableArray<NativeBattlePreparedWeaponPower> MagicWeaponPower { get; init; } = [];
    public ImmutableArray<NativeBattlePreparedWeaponPower> ItemWeaponPower { get; init; } = [];
    public ImmutableArray<NativeBattleGuardianMagicOperand> GuardianMagic { get; init; } = [];
    public NativeBattleMagicDispatchRule? MagicDispatch { get; init; }
    public NativeBattleMissingHpMagicRule? MissingHpMagic { get; init; }
    public NativeBattleMagicBaseScale? MagicBaseScale { get; init; }
    public NativeBattleZombieMagicRule? ZombieMagic { get; init; }
    public NativeBattleDeathMagicWeapon? DeathMagicWeapon { get; init; }
    public bool IgnoreCurativeShell { get; init; }
    public NativeBattleElapsedMagicWeapon? ElapsedMagicWeapon { get; init; }
    public NativeBattleLevelMatchedMagic? LevelMatchedMagic { get; init; }
    public int? FixedSummonMultiplier { get; init; }
    public bool IgnoreLevelChangeImmunity { get; init; }
    public bool SuppressLevelChangeText { get; init; }
    public ImmutableArray<NativeBattlePreparedWeaponPower> PercentageHealingWeapons { get; init; } = [];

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
