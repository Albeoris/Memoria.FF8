namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private NativeBattleWeaponSetupPowerRule? FindWeaponSetupPower(BattleCombatant actor, BattleNativeAction native, byte command)
    {
        return native.KernelSection == 4 && command is 1 or 12 or 28 && actor.ModelId is not (0 or 6)
            ? definition.NativeWeaponDamage?.WeaponSetupPower?.FirstOrDefault(candidate => candidate.Matches(actor, magicVitals))
            : null;
    }

    private int ReadWeaponSetupPower(BattleCombatant actor, BattleCombatant target, NativeBattleWeaponSetupPowerRule rule)
    {
        int power = 0;
        if (rule.CriticalHpPower is byte critical && (NativeSavedStatusBits(actor) & 0x100) != 0)
        {
            power += critical;
        }
        if (rule.StatusPower is { } status && (NativeBattleStatusBits(actor) & status.BattleStatus) != 0)
        {
            power += status.AddPower;
        }
        if (rule.EqualLevelPower is byte matching && actor.Level == target.Level)
        {
            power += matching;
        }
        if (rule.PartyKoPower is { } party)
        {
            for (int slot = 0; slot < 3; slot++)
            {
                if (ReadOriginalPartyKo(slot, party.MaximumOtherModel))
                {
                    power += party.PerMember;
                }
            }
        }
        return power;
    }

    private bool ReadOriginalPartyKo(int slot, sbyte maximumOtherModel)
    {
        if (FindActiveNativeActor(slot) is { } member)
        {
            return (NativeSavedStatusBits(member) & 1) != 0 && (slot == 0 || unchecked((sbyte)NativeModelId(member)) <= maximumOtherModel);
        }
        NativeBattleWeaponSetupMemory memory = WeaponSetupMemory;
        int bit = 1 << slot;
        if ((memory.KnownPartySlots & bit) == 0)
        {
            throw new NotSupportedException("The selected weapon action requires the retained status of its empty physical party slot.");
        }
        return (memory.PartySlotKnockouts & bit) != 0;
    }

    private bool RedirectWeaponSetupAttackType(NativeBattleWeaponSetupPowerRule? rule)
    {
        if (rule?.AttackTypeFromWeapon is not byte weapon)
        {
            return false;
        }
        if (!definition.WeaponSetupAttackTypes.TryGetValue(weapon, out byte type) || type != 10)
        {
            throw new NotSupportedException("The selected weapon setup redirect requires an installed gunblade formula.");
        }
        return true;
    }

    private void PrepareRedirectedLegacyWeaponPresentation()
    {
        if (WeaponSetupMemory.LastGunbladeContactCount is not short count || nativeActionScratch.FinisherPendingE03 is not bool pending)
        {
            throw new NotSupportedException("The selected weapon action requires its retained gunblade contact count and finisher flag.");
        }
        bool deferred = count != 0 || pending;
        nativeActionScratch = nativeActionScratch with
        {
            DeferredEffectsE00 = deferred,
            FinisherPendingE03 = count == 0 ? false : pending
        };
        if (deferred)
        {
            SetNativeContactSequence(255);
        }
    }

    private int ResolveRedirectedWeaponDamage(BattleCombatant actor, BattleCombatant target, BattleNativeAction native, int vitality, int power)
    {
        var (damage, blocked) = ReadRedirectedWeaponDamage(actor, target, native.Command, vitality, power, NextRandomByte);
        if (blocked)
        {
            MarkNativeContactFlags(0, 4);
        }
        return damage;
    }

    private (int Damage, bool Blocked) ReadRedirectedWeaponDamage(BattleCombatant actor, BattleCombatant target, byte command, int vitality, int power, Func<int> draw)
    {
        if (definition.NativeDamageStages?.GunbladeSharedPhysical is null)
        {
            short timing = WeaponSetupMemory.LastGunbladeTiming ?? throw new NotSupportedException("The selected weapon action requires the retained gunblade timing.");
            return (CalculateNativeGunbladeDamage(actor, command, vitality, power, draw(), timing), false);
        }
        uint selector = WeaponSetupMemory.RequireSharedSelector();
        switch (selector)
        {
            case 0:
                return (CalculateNativeGunbladeDamage(actor, command, vitality, power, draw(), 0), false);
            case 1:
                if ((target.NativeCombatantFlags & 0x10000) != 0)
                {
                    return (0, true);
                }
                return (unchecked(power * target.CurrentHp) / 16, false);
            case 3:
                return (unchecked(5 * actor.MaximumHp), false);
            case 16:
                if (target.NativeActorIndex is not int recipientIndex || recipientIndex >= 3)
                {
                    return (0, false);
                }
                return (power * target.NativeKillCount, false);
            case 19:
                return (CalculateNativeGunbladeDamage(actor, command, 0, power, draw(), 0), false);
            default:
                return (target.RequireNativeActorIndex(), false);
        }
    }
}
