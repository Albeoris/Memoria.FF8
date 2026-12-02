namespace Memoria.FF8.Runtime;

public sealed record NativeBattleWeaponSetupMemory
{
    public byte? ShotAmmo { get; init; }
    public byte? ShotStep { get; init; }
    public byte? DevourPublication { get; init; }
    public byte? DevourEffect { get; init; }
    public byte PartySlotKnockouts { get; init; }
    public byte KnownPartySlots { get; init; }
    public short? LastGunbladeContactCount { get; init; }
    public short? LastGunbladeTiming { get; init; }

    internal bool UsesSharedSelectorFallback => ShotStep > 0 || DevourPublication > 0 || DevourEffect > 0;

    public static NativeBattleWeaponSetupMemory FromColdProcess()
    {
        return new()
        {
            ShotAmmo = 0,
            ShotStep = 0,
            DevourPublication = 0,
            DevourEffect = 0,
            KnownPartySlots = 7,
            LastGunbladeContactCount = 0,
            LastGunbladeTiming = 0
        };
    }

    internal void Validate()
    {
        if (ShotAmmo > 7 || DevourPublication > 1 || KnownPartySlots > 7 || (PartySlotKnockouts & ~KnownPartySlots) != 0 || LastGunbladeContactCount < 0)
        {
            throw new InvalidDataException("Retained weapon setup operands exceed their native banks.");
        }
    }

    internal uint RequireSharedSelector()
    {
        if (ShotAmmo is not byte ammo || ShotStep is not byte step || DevourPublication is not byte publication || DevourEffect is not byte effect)
        {
            throw new NotSupportedException("The selected weapon action requires its retained Shot and Devour operands.");
        }
        return ammo | ((uint)step << 8) | ((uint)publication << 16) | ((uint)effect << 24);
    }
}

public sealed partial class BattleSession
{
    private NativeBattleWeaponSetupMemory WeaponSetupMemory => nativeActionScratch.WeaponSetupMemory ?? new();

    private void RecordWeaponSetupMemory(NativeBattleWeaponSetupMemory memory)
    {
        nativeActionScratch = nativeActionScratch with { WeaponSetupMemory = memory };
    }

    private void RecordWeaponSetupGunblade(NativeBattleTriggerReceipt receipt, short timing)
    {
        RecordWeaponSetupMemory(WeaponSetupMemory with { LastGunbladeContactCount = checked((short)receipt.TotalContacts), LastGunbladeTiming = timing });
    }

    private void RecordWeaponSetupShot(BattleActionPresentation action, BattleNativeAction native)
    {
        switch (action.NativeLimitCallback)
        {
            case NativeLimitCallback.ShotOpening when native.Command == 14:
                RecordWeaponSetupMemory(WeaponSetupMemory with { ShotAmmo = checked((byte)native.ActionId), ShotStep = 1 });
                break;
            case NativeLimitCallback.ShotEffect when native.Command == 237 && WeaponSetupMemory.ShotStep is byte step:
                RecordWeaponSetupMemory(WeaponSetupMemory with { ShotStep = unchecked((byte)(step + 1)) });
                break;
            case NativeLimitCallback.ShotEnding when native.Command == 238:
                RecordWeaponSetupMemory(WeaponSetupMemory with { ShotStep = 0 });
                break;
        }
    }

    private void RecordWeaponSetupDevour(BattleNativeSpecialContext special)
    {
        RecordWeaponSetupMemory(special is { Failed: false, DevourEffect: int effect }
            ? WeaponSetupMemory with { DevourPublication = 1, DevourEffect = checked((byte)effect) }
            : WeaponSetupMemory with { DevourPublication = 0 });
    }

    private NativeBattleActionScratch CaptureWeaponSetupMemory()
    {
        NativeBattleWeaponSetupMemory memory = WeaponSetupMemory;
        byte knockouts = memory.PartySlotKnockouts;
        byte known = memory.KnownPartySlots;
        foreach (BattleCombatant member in allies)
        {
            if (member.IsActive && member.NativeActorIndex is >= 0 and < 3)
            {
                int bit = 1 << member.NativeActorIndex.Value;
                knockouts = checked((byte)((knockouts & ~bit) | ((NativeSavedStatusBits(member) & 1) != 0 ? bit : 0)));
                known = checked((byte)(known | bit));
            }
        }
        return nativeActionScratch with { WeaponSetupMemory = memory with { PartySlotKnockouts = knockouts, KnownPartySlots = known } };
    }
}
