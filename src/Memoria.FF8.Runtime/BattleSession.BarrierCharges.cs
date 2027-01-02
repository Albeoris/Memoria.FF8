namespace Memoria.FF8.Runtime;

public readonly record struct NativeBattleBarrierLimits(byte? Protect, byte? Shell, byte? Reflect);

public readonly record struct NativeBattleBarrierHits(byte Protect, byte Shell, byte Reflect)
{
    internal NativeBattleBarrierHits RetainActive(uint statuses)
    {
        return new((statuses & 0x20) != 0 ? Protect : (byte)0, (statuses & 0x40) != 0 ? Shell : (byte)0, (statuses & 0x80) != 0 ? Reflect : (byte)0);
    }

    internal void Validate(uint statuses, NativeBattleBarrierLimits limits)
    {
        if (RetainActive(statuses) != this || Invalid(Protect, limits.Protect) || Invalid(Shell, limits.Shell) || Invalid(Reflect, limits.Reflect))
        {
            throw new InvalidDataException("A barrier hit count requires an active status with remaining charges.");
        }

        static bool Invalid(byte spent, byte? limit) => spent != 0 && spent >= limit.GetValueOrDefault();
    }
}

public sealed partial class BattleSession
{
    private void SpendMitigationCharge(BattleCombatant recipient, NativeStatusId status)
    {
        if (nativeContactWorking is { } contact && SpendBarrierCharge(recipient, status))
        {
            contact.BrokeBarrier = true;
        }
    }

    private NativeBattleContactPacket ResolveBarrierAfterReflection(BattleModelOwner reflector, NativeBattleContactPacket packet)
    {
        // The returning spell spends a charge only when it actually deals damage.
        if (definition.NativeDamageStages?.BarrierLimits.Reflect is not > 0 || packet.Primary.PresentedAmount == 0 || (packet.Primary.HitFlags & 5) != 0)
        {
            return packet;
        }
        BattleCombatant owner = GetActor(RequireCanonicalGraphicsActorId(reflector));
        if (!SpendBarrierCharge(owner, NativeStatusId.Reflect))
        {
            return packet;
        }
        RefreshNativePresentationStatus(owner);
        return packet with { Primary = packet.Primary with { BrokenReflector = reflector } };
    }

    private bool SpendBarrierCharge(BattleCombatant recipient, NativeStatusId status)
    {
        NativeBattleBarrierLimits limits = definition.NativeDamageStages?.BarrierLimits ?? default;
        NativeBattleBarrierHits hits = recipient.NativeBarrierHits;
        (byte? limit, byte spent) = status switch
        {
            NativeStatusId.Protect => (limits.Protect, hits.Protect),
            NativeStatusId.Shell => (limits.Shell, hits.Shell),
            NativeStatusId.Reflect => (limits.Reflect, hits.Reflect),
            _ => throw new ArgumentOutOfRangeException(nameof(status))
        };
        uint mask = 1u << ((int)status - 16);
        if (limit is not > 0 || (recipient.NativeStatus1 & mask) == 0)
        {
            return false;
        }
        if (++spent == limit)
        {
            RemoveNativeStatuses(recipient, 0, mask, preservePermanent: false);
            return true;
        }
        recipient.NativeBarrierHits = status switch
        {
            NativeStatusId.Protect => hits with { Protect = spent },
            NativeStatusId.Shell => hits with { Shell = spent },
            NativeStatusId.Reflect => hits with { Reflect = spent },
            _ => throw new ArgumentOutOfRangeException(nameof(status))
        };
        return false;
    }
}
