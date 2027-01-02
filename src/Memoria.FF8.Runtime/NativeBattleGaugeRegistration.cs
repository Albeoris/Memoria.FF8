namespace Memoria.FF8.Runtime;

public enum NativeBattleGaugeRegistrationKind
{
    None,
    Menu,
    DeferredScript,
    ForcedCommand
}

/// <summary>Transient4842B0/483EB0 result; the participant flags remain the sole retained registration owner.</summary>
public sealed record NativeBattleGaugeRegistration(NativeBattleGaugeRegistrationKind Kind, uint ActorFlags);

public static class NativeBattleGaugeRegistrations
{
    public static NativeBattleGaugeRegistration Evaluate4842B0(NativeBattleAtbState gauge, uint actorFlags, ushort savedStatuses, uint battleStatuses)
    {
        var result = EvaluateGauge4842B0(gauge.Gauge, actorFlags, savedStatuses, battleStatuses);
        return new(result.Kind, result.ActorFlags);
    }

    internal static (NativeBattleGaugeRegistrationKind Kind, uint ActorFlags) EvaluateGauge4842B0(NativeAtbGauge gauge, uint actorFlags, ushort savedStatuses, uint battleStatuses)
    {
        gauge.Validate();
        if (!NativeBattleAtbState.CanAdvance(actorFlags, savedStatuses, battleStatuses) || gauge.Current < gauge.Maximum || (actorFlags & 0xC) != 0)
        {
            return (NativeBattleGaugeRegistrationKind.None, actorFlags);
        }
        bool forced = (savedStatuses & 0x20) != 0 || (battleStatuses & 0x2004000) != 0;
        if (forced)
        {
            if ((actorFlags & 0x10) != 0)
            {
                //483EB0 registers script actors through flag200 before4842B0 adds flag4.
                return (NativeBattleGaugeRegistrationKind.DeferredScript, actorFlags | 0x204u);
            }
            return (NativeBattleGaugeRegistrationKind.ForcedCommand, actorFlags | 4u);
        }
        uint flags = actorFlags | 8u;
        if ((actorFlags & 0x10) != 0)
        {
            return (NativeBattleGaugeRegistrationKind.DeferredScript, flags | 0x200);
        }
        return (NativeBattleGaugeRegistrationKind.Menu, flags);
    }
}
