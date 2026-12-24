namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private (int Power, BattleNativeAction Action, bool IgnoreSpirit) PrepareSharedMagicDispatch(BattleCombatant actor, BattleNativeAction action, int power, int targetHp, int targetMaximumHp)
    {
        power += action.Formula?.TargetMissingHpPower?.Bonus(targetHp, targetMaximumHp) ?? 0;
        NativeBattleDamagePreparation? rules = definition.NativeDamagePreparation;
        if (actor.NativeActorIndex is not (>= 0 and < NativeBattleSlots.AllyCount) || rules is null)
        {
            return (power, action, false);
        }
        if (action.AttackType is 2 or 22 && (action.Statuses0 & 1) != 0 && rules.DeathMagicWeapon is { } death && death.Equipped.Matches(actor))
        {
            power = death.Power;
            action = action with { StatusAttack = unchecked((byte)(action.StatusAttack + death.AddChance)) };
        }
        bool ignoreSpirit = false;
        if (rules.MagicDispatch is { } dispatch)
        {
            ignoreSpirit = action.DrainsHitPoints && GuardianForceIsAssignedToActor(actor, dispatch.DrainSpiritGuardianForce);
            if ((action.Statuses0 & 4) != 0 && GuardianForceIsAssignedToActor(actor, dispatch.PetrifyReplacementGuardianForce))
            {
                action = action with
                {
                    Statuses0 = (ushort)(action.Statuses0 & 0xFF00),
                    Statuses1 = (action.Statuses1 & 0xFFFF00FFu) | ((uint)dispatch.ReplacementBattleStatusByte << 8)
                };
            }
        }
        return (power, action, ignoreSpirit);
    }

    private int CalculateSharedMagicFormula(BattleCombatant actor, BattleNativeAction action, int magic, int spirit, int initialPower, int resolvedPower, int roll)
    {
        NativeBattleDamagePreparation? rules = definition.NativeDamagePreparation;
        bool enemy = !actor.IsPlayer;
        NativeBattleMagicBaseScale? scale = rules?.MagicBaseScale;
        NativeBattleDamageStages? stages = definition.NativeDamageStages;
        bool half = enemy && scale?.ReplaceEnemyHalf != true && stages?.HalveEnemyMagicDamage != false;
        int damage;
        if (rules?.MissingHpMagic is { } replacement && initialPower == replacement.Power)
        {
            damage = actor.MaximumHp - actor.CurrentHp;
            if (!enemy)
            {
                damage += replacement.PartyBonus;
                if (replacement.Equipped.Matches(actor))
                {
                    damage += replacement.EquippedBonus;
                }
            }
            if (half && Difficulty.ReducesEnemyMagicDamage())
            {
                damage >>= 1;
            }
        }
        else
        {
            damage = NativeBattleDamage.Magic(magic, spirit, resolvedPower, roll, half, Difficulty, stages?.MagicPowerShift ?? 8, stages?.MagicDefenseBase ?? 265, stages?.MagicDoublesCasterStat == true, stages?.DamageVarianceRadius);
        }
        if (scale is not null)
        {
            uint statuses = NativeBattleStatusBits(actor);
            if ((statuses & scale.ExcludingBattleStatus) == 0 && (statuses & scale.RequiredBattleStatus) != 0)
            {
                damage = unchecked(damage * scale.Multiplier) >> scale.RightShift;
            }
            if (action.Command == scale.Command && (action.Element & scale.ElementMask) != 0 && GuardianForceIsAssignedToActor(actor, scale.GuardianForce))
            {
                damage = unchecked(damage * scale.GuardianMultiplier);
            }
        }
        return damage;
    }

    private int ApplySharedMagicTargetDefense(BattleCombatant target, BattleNativeAction action, int damage, uint statuses)
    {
        damage = NativeBattleDamage.MagicMitigation(damage, action.AttackFlags, statuses, definition.NativeDamageStages?.ShellScale);
        if (definition.NativeDamagePreparation?.ZombieMagic is { } rule && (statuses & rule.SkipElementBattleStatus) != 0)
        {
            return damage >> rule.AdditionalShift;
        }
        if (action.Element == 0)
        {
            return damage;
        }
        return NativeBattleDamage.Element(damage, action.Element, ReadAttackElementDefense(target, action.Element, physical: false), physical: false, elementPercent: 0);
    }

    private int ReadNativeMagicElementDefense(BattleCombatant target, int index)
    {
        if (definition.NativeDamagePreparation?.ZombieMagic is { } rule && (NativeSavedStatusBits(target) & 0x40) != 0 && (rule.ElementMask & (1 << index)) != 0)
        {
            return rule.Defense;
        }
        return EffectiveNativeElementDefense(target, index);
    }

    private int CalculateElapsedMagicDamage(BattleCombatant actor, int power, uint counter)
    {
        int damage = unchecked((int)(power * (counter / 1000)));
        if (definition.NativeDamagePreparation?.ElapsedMagicWeapon is { } rule && power == rule.Power && rule.Equipped.Matches(actor))
        {
            damage = Math.Min(rule.Maximum, unchecked(damage * rule.Multiplier) >> rule.RightShift);
        }
        return damage;
    }

    private int ApplyNativeLevelMatchedMagicDamage(BattleCombatant actor, BattleCombatant target, byte queuedCommand, byte statusAttack, int damage)
    {
        if (definition.NativeDamagePreparation?.LevelMatchedMagic is not { } rule || queuedCommand != rule.Command || statusAttack != rule.StatusAttack || actor.Level != target.Level || magicVitals is null)
        {
            return damage;
        }
        int weapon = magicVitals.Records[rule.SavedCharacterRecord].Weapon - rule.FirstWeapon;
        return (uint)weapon < (uint)rule.Multipliers.Length ? unchecked(damage * rule.Multipliers[weapon]) : damage;
    }

    private int CalculateNativeFixedSummonDamage(int power, int level)
    {
        return unchecked(1000 * (power * level / 1000 + 1) * (definition.NativeDamagePreparation?.FixedSummonMultiplier ?? 1));
    }

    private int NativePercentageHealingPower(BattleCombatant actor, int power)
    {
        if (definition.NativeDamagePreparation?.PercentageHealingWeapons.FirstOrDefault(rule => rule.BasePower == power && rule.Weapon.Matches(actor)) is { } weapon)
        {
            return power + weapon.AddPower;
        }
        return power;
    }
}
