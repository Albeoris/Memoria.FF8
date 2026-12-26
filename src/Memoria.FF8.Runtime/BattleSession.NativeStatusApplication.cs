namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private void ApplyNativeActionStatuses(BattleCombatant actor, BattleCombatant recipient, BattleNativeAction action, bool cure)
    {
        if (cure)
        {
            ushort savedMask = action.Statuses0;
            uint battleMask = action.Statuses1;
            if (!recipient.IsPlayer && recipient.NativeTemplate?.NativeStatusAllocation is { } allocation)
            {
                savedMask &= (ushort)~(allocation.Saved & 0x40);
                battleMask &= ~(allocation.Battle & 0x2000);
            }
            bool removable = (NativeSavedStatusBits(recipient) & savedMask & 0x7F) != 0;
            uint admittedBattleMask = ProtectTimedBattleStatuses(recipient, savedMask, battleMask, preservePermanent: true);
            for (int bit = 0; bit < 32; bit++)
            {
                if ((NativeBattleStatusBits(recipient) & admittedBattleMask & (1u << bit)) != 0 && (bit >= 14 || recipient.NativeStatusTimers[bit] != -1111))
                {
                    removable = true;
                }
            }
            MarkNativeContactStatusResult(recipient, action, removable || savedMask == 0 && battleMask == 0);
            RemoveNativeStatuses(recipient, savedMask, battleMask);
            return;
        }
        bool applied = false;
        uint before = NativeBattleStatusBits(recipient);
        bool physical = action.UsesPhysicalDamageFormula;
        int attack = physical ? EffectiveStat(actor, BattleStatId.Strength) : actor.Magic;
        int defense = EffectiveStat(recipient, physical ? BattleStatId.Vitality : BattleStatId.Spirit);
        for (int bit = 0; bit < 7; bit++)
        {
            uint mask = 1u << bit;
            if ((action.Statuses0 & mask) != 0 && TryApplyNativeStatus(recipient, bit, mask, false, attack, defense, action.StatusAttack, action.AttackType is 5 or 6))
            {
                applied = true;
                if (bit == (int)NativeStatusId.Berserk)
                {
                    SetStrategicSelfBerserk(recipient.Id, strategicActionUses is not null && actor == recipient && actor.IsPlayer &&
                        action is { Command: 2, KernelSection: 1, Power: 0, Statuses0: 0x20, Statuses1: 0 });
                }
            }
        }
        for (int bit = 0; bit < 32; bit++)
        {
            uint mask = 1u << bit;
            if ((action.Statuses1 & mask) != 0)
            {
                NativeRearFacingRule? direction = mask == NativeRearFacingRule.Status ? ReadNativeRearFacingRule(action) : null;
                if (direction is not null && !CanApplyNativeRearFacing(recipient, direction))
                {
                    continue;
                }
                if (TryApplyNativeStatus(recipient, bit + 8, mask, true, attack, defense, action.StatusAttack, action.AttackType is 5 or 6))
                {
                    applied = true;
                    if (direction is not null)
                    {
                        StartNativeRearFacingFreeze(recipient, direction);
                    }
                }
            }
        }
        MarkNativeContactStatusResult(recipient, action, applied);
        //48F9A0/492090 retain unchanged exclusive groups, otherwise only their newly added bits.
        uint after = recipient.NativeStatus1;
        uint speed = after & 0xE;
        uint crisis = after & 0x300;
        if (speed != (before & 0xE))
        {
            speed ^= before & 0xE;
        }
        if (crisis != (before & 0x300) && (physical || definition.StatusTimingPolicy?.AllowMagicalAuraAndCurseTogether != true))
        {
            crisis ^= before & 0x300;
        }
        recipient.NativeStatus1 = after & 0xFFFFFCF1 | speed | crisis;
    }

    private bool TryApplyNativeStatus(BattleCombatant recipient, int resistanceIndex, uint mask, bool battle, int attack, int defense, byte chance, bool revival)
    {
        uint current = battle ? NativeBattleStatusBits(recipient) : NativeSavedStatusBits(recipient);
        bool invincibility = battle && mask == ActiveInvincibilityMask;
        if ((current & mask) != 0 || BlocksGuardianStatus(recipient, mask, battle) || BlocksAngelWingStatus(recipient, mask, battle) || invincibility && HasUsedInvincibility(recipient))
        {
            return false;
        }
        int resistanceBonus = !battle && mask == 1 ? DeathResistanceBonus(recipient) : 0;
        if (!NativeStatusChanceSucceeds(recipient, resistanceIndex, attack, defense, chance, () => checked((byte)NextRandomByte()), resistanceBonus))
        {
            return false;
        }
        ushort saved = NativeSavedStatusBits(recipient);
        uint statuses = NativeBattleStatusBits(recipient);
        if (battle)
        {
            if (invincibility && !recipient.IsPlayer || (saved & 0x40) != 0 && (mask & 0x400) != 0 || (statuses & 0x2000000) != 0 && (mask & 0x4000) != 0
                || BlocksAuthoredStatus(recipient, statuses, mask, battle: true))
            {
                return false;
            }
            int bit = System.Numerics.BitOperations.TrailingZeroCount(mask);
            if (bit < 14)
            {
                recipient.NativeStatusTimers[bit] = NativeTimedStatusDuration(recipient, bit);
            }
            recipient.NativeStatus1 |= mask;
            recipient.ReceivedInvincibility |= invincibility;
        }
        else
        {
            //491940/4935A0 set E29 before492090;48F9F0 then allows revival's Death on Zombie.
            if (!revival && ((saved & 0x40) != 0 && (mask & 1) != 0 || recipient.HasAutoBerserk && (mask & 0x20) != 0
                || BlocksAuthoredStatus(recipient, statuses, mask, battle: false)) || (statuses & 0x2000000) != 0 && (mask & 0x30) != 0)
            {
                return false;
            }
            if ((statuses & 0x400) != 0 && (mask & 0x40) != 0)
            {
                recipient.NativeStatus1 &= ~0x400u;
                recipient.NativeStatusTimers[10] = -1111;
            }
            recipient.NativeStatus0 |= (ushort)mask;
            if (definition.StatusTimingPolicy?.StatusDuration is { SavedTimerCount: > 0 } timing)
            {
                for (int slot = 0; slot < timing.SavedStatuses.Length; slot++)
                {
                    BattleSavedStatusDuration configured = timing.SavedStatuses[slot];
                    if (configured.Mask == mask)
                    {
                        byte speed = definition.NativeStatusRules?.BattleSpeed ?? throw new NotSupportedException("A saved status timer requires the saved battle speed.");
                        recipient.NativeStatusTimers[14 + slot] = timing.Apply(speed, recipient.IsPlayer ? configured.PartyDuration : configured.EnemyDuration);
                        break;
                    }
                }
            }
        }
        return true;
    }

    private short NativeTimedStatusDuration(BattleCombatant recipient, int bit)
    {
        NativeBattleStatusRules rules = definition.NativeStatusRules ?? throw new NotSupportedException("Native timed status requires its installed duration table and actual saved battle-speed byte.");
        if (rules.Durations.IsDefault || rules.Durations.Length != 14)
        {
            throw new InvalidDataException("Native status duration table requires exactly fourteen original bytes.");
        }
        BattleStatusDurationRule? timing = definition.StatusTimingPolicy?.StatusDuration;
        byte duration = !recipient.IsPlayer && timing is { EnemyDurations.IsDefaultOrEmpty: false } ? timing.EnemyDurations[bit] : rules.Durations[bit];
        return timing?.Apply(rules.BattleSpeed, duration) ?? unchecked((short)(4 * (rules.BattleSpeed + 1) * duration));
    }

    private int DeathResistanceBonus(BattleCombatant recipient)
    {
        return definition.Tuning.DeathResistanceGuardianForce is int guardianForce && GuardianForceIsAssignedToActor(recipient, guardianForce) ? definition.Tuning.DeathResistanceBonus : 0;
    }

    private static bool NativeStatusChanceSucceeds(BattleCombatant recipient, int resistanceIndex, int attack, int defense, byte chance, Func<byte>? draw, int resistanceBonus = 0)
    {
        if (chance == 255)
        {
            return true;
        }
        int resistance = unchecked((byte)(GetNativeStatusResistance(recipient, resistanceIndex) + resistanceBonus));
        int effective = chance + attack / 4 - defense / 4 - resistance;
        if (resistance >= 200 || effective <= 0)
        {
            return false;
        }
        if (chance >= 250 || draw is null)
        {
            return true;
        }
        int threshold = 255 * (255 * effective / 100) / 255;
        int roll = draw();
        return threshold != 0 && threshold >= roll;
    }
}
