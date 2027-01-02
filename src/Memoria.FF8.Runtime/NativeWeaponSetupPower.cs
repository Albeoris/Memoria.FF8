namespace Memoria.FF8.Runtime;

public sealed record NativeBattleWeaponSetupPowerRule(NativeBattleWeaponSelector? Equipped, byte? Model, byte? CriticalHpPower, NativeBattleStatusPower? StatusPower, byte? EqualLevelPower, byte? AttackTypeFromWeapon, NativeBattlePartyKoPower? PartyKoPower)
{
    internal bool IsValid =>
        (Equipped is { IsValid: true, Weapon: not null } && Model is null || Equipped is null && Model is <= 10) &&
        (CriticalHpPower is not null || StatusPower is not null || EqualLevelPower is not null || AttackTypeFromWeapon is not null || PartyKoPower is not null) &&
        CriticalHpPower != 0 && EqualLevelPower != 0 &&
        (StatusPower is null || StatusPower.IsValid) && (PartyKoPower is null || PartyKoPower.IsValid);

    internal (NativeBattleWeaponSelector? Equipped, byte? Model) Selector => (Equipped, Model);

    internal bool Matches(BattleCombatant actor, NativeCharacterVitals? vitals)
    {
        return actor.IsPlayer && actor.MagicPoints == null && actor.NativeActorIndex is >= 0 and < 3 &&
            (MatchesSavedWeapon(actor, vitals) || Model == actor.ModelId);
    }

    private bool MatchesSavedWeapon(BattleCombatant actor, NativeCharacterVitals? vitals)
    {
        return Equipped is { } equipped && actor.LoadoutRow == equipped.Character &&
            (vitals ?? throw new NotSupportedException("Weapon setup requires the selected character's current saved weapon.")).Records[equipped.Character].Weapon == equipped.Weapon;
    }
}

public sealed record NativeBattleStatusPower(uint BattleStatus, byte AddPower)
{
    internal bool IsValid => System.Numerics.BitOperations.IsPow2(BattleStatus) && AddPower != 0;
}

public sealed record NativeBattlePartyKoPower(byte PerMember, sbyte MaximumOtherModel)
{
    internal bool IsValid => PerMember > 0 && MaximumOtherModel >= 0;
}
